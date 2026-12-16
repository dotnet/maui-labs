// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace Microsoft.Maui.Go;

/// <summary>
/// Isolates a Comet Go dev server session using an authenticated, encrypted channel.
///
/// The dev server generates a random per-run session key and hands it to the companion app
/// out of band, in the fragment of the URL it prints and encodes in its QR code
/// (<c>ws://host:port/maui-go#key=...</c>). URL fragments are never sent over the network.
///
/// Handshake (plaintext, carries no secrets):
///   Client → Server: ClientHandshake { protocolVersion, clientNonce }
///   Server → Client: ServerHandshake { protocolVersion, serverNonce }
///
/// Both sides then derive one AES-256-GCM key per direction with HKDF-SHA256 over the session
/// key, salted with both nonces. Every following message is a <see cref="GoMessageType.Sealed"/>
/// frame whose plaintext is a regular Go frame. GCM nonces come from a per-direction counter,
/// so a frame that is forged, modified, reordered, replayed, or recorded from another
/// connection fails authentication. The first sealed frame from the client (its Hello) proves
/// it knows the session key; the server sends nothing else until it has verified it.
/// </summary>
public sealed class GoSessionChannel : IDisposable
{
	public const int ProtocolVersion = 1;
	public const int SessionKeySize = 32;
	public const int NonceSize = 32;
	public const string UrlKeyParameter = "key";

	const int TagSize = 16;
	const int GcmNonceSize = 12;
	static readonly byte[] ClientToServerInfo = Encoding.UTF8.GetBytes("comet-go/v1 client->server");
	static readonly byte[] ServerToClientInfo = Encoding.UTF8.GetBytes("comet-go/v1 server->client");

	readonly AesGcm _sendCipher;
	readonly AesGcm _receiveCipher;
	ulong _sendCounter;
	ulong _receiveCounter;

	GoSessionChannel(byte[] sendKey, byte[] receiveKey)
	{
		_sendCipher = new AesGcm(sendKey, TagSize);
		_receiveCipher = new AesGcm(receiveKey, TagSize);
		CryptographicOperations.ZeroMemory(sendKey);
		CryptographicOperations.ZeroMemory(receiveKey);
	}

	/// <summary>Generate a new random session key.</summary>
	public static byte[] GenerateSessionKey() => RandomNumberGenerator.GetBytes(SessionKeySize);

	/// <summary>Generate a new random handshake nonce.</summary>
	public static byte[] GenerateNonce() => RandomNumberGenerator.GetBytes(NonceSize);

	/// <summary>Create the client side of a channel after the handshake nonces were exchanged.</summary>
	public static GoSessionChannel CreateClient(ReadOnlySpan<byte> sessionKey, ReadOnlySpan<byte> clientNonce, ReadOnlySpan<byte> serverNonce)
	{
		var (c2s, s2c) = DeriveKeys(sessionKey, clientNonce, serverNonce);
		return new GoSessionChannel(c2s, s2c);
	}

	/// <summary>Create the server side of a channel after the handshake nonces were exchanged.</summary>
	public static GoSessionChannel CreateServer(ReadOnlySpan<byte> sessionKey, ReadOnlySpan<byte> clientNonce, ReadOnlySpan<byte> serverNonce)
	{
		var (c2s, s2c) = DeriveKeys(sessionKey, clientNonce, serverNonce);
		return new GoSessionChannel(s2c, c2s);
	}

	static (byte[] ClientToServer, byte[] ServerToClient) DeriveKeys(ReadOnlySpan<byte> sessionKey, ReadOnlySpan<byte> clientNonce, ReadOnlySpan<byte> serverNonce)
	{
		if (sessionKey.Length != SessionKeySize)
			throw new ArgumentException($"Session key must be {SessionKeySize} bytes.", nameof(sessionKey));
		if (clientNonce.Length != NonceSize || serverNonce.Length != NonceSize)
			throw new InvalidDataException($"Handshake nonces must be {NonceSize} bytes.");

		var salt = new byte[NonceSize * 2];
		clientNonce.CopyTo(salt);
		serverNonce.CopyTo(salt.AsSpan(NonceSize));

		var c2s = new byte[32];
		var s2c = new byte[32];
		HKDF.DeriveKey(HashAlgorithmName.SHA256, sessionKey, c2s, salt, ClientToServerInfo);
		HKDF.DeriveKey(HashAlgorithmName.SHA256, sessionKey, s2c, salt, ServerToClientInfo);
		return (c2s, s2c);
	}

	/// <summary>
	/// Encrypt and authenticate a complete Go frame, returning a <see cref="GoMessageType.Sealed"/> frame.
	/// Calls must be serialized and made in the same order the frames are sent.
	/// </summary>
	public byte[] Seal(ReadOnlySpan<byte> innerFrame)
	{
		var payloadLen = innerFrame.Length + TagSize;
		var frame = new byte[GoProtocol.HeaderSize + payloadLen];
		BinaryPrimitives.WriteInt32BigEndian(frame, payloadLen + 1);
		frame[4] = (byte)GoMessageType.Sealed;

		Span<byte> nonce = stackalloc byte[GcmNonceSize];
		WriteNonce(nonce, _sendCounter++);

		var ciphertext = frame.AsSpan(GoProtocol.HeaderSize, innerFrame.Length);
		var tag = frame.AsSpan(GoProtocol.HeaderSize + innerFrame.Length, TagSize);
		_sendCipher.Encrypt(nonce, innerFrame, ciphertext, tag, frame.AsSpan(0, GoProtocol.HeaderSize));
		return frame;
	}

	/// <summary>
	/// Verify and decrypt a <see cref="GoMessageType.Sealed"/> frame, returning the inner Go frame.
	/// Throws <see cref="CryptographicException"/> if the frame was not produced by the peer holding
	/// the session key for this connection, or is out of sequence.
	/// </summary>
	public byte[] Open(ReadOnlySpan<byte> sealedFrame)
	{
		if (sealedFrame.Length < GoProtocol.HeaderSize + TagSize || (GoMessageType)sealedFrame[4] != GoMessageType.Sealed)
			throw new CryptographicException("Expected an authenticated (sealed) Comet Go frame.");
		if (BinaryPrimitives.ReadInt32BigEndian(sealedFrame) != sealedFrame.Length - GoProtocol.HeaderSize + 1)
			throw new CryptographicException("Sealed frame length mismatch.");

		var innerLen = sealedFrame.Length - GoProtocol.HeaderSize - TagSize;
		var inner = new byte[innerLen];

		Span<byte> nonce = stackalloc byte[GcmNonceSize];
		WriteNonce(nonce, _receiveCounter);

		_receiveCipher.Decrypt(
			nonce,
			sealedFrame.Slice(GoProtocol.HeaderSize, innerLen),
			sealedFrame.Slice(GoProtocol.HeaderSize + innerLen, TagSize),
			inner,
			sealedFrame[..GoProtocol.HeaderSize]);

		_receiveCounter++;
		return inner;
	}

	static void WriteNonce(Span<byte> nonce, ulong counter)
	{
		nonce.Clear();
		BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], counter);
	}

	/// <summary>Encode a session key for use in a URL fragment.</summary>
	public static string EncodeSessionKey(ReadOnlySpan<byte> key) =>
		Convert.ToBase64String(key).TrimEnd('=').Replace('+', '-').Replace('/', '_');

	/// <summary>Decode a session key from its URL-fragment form; returns null if it is malformed.</summary>
	public static byte[]? DecodeSessionKey(string? encoded)
	{
		if (string.IsNullOrEmpty(encoded))
			return null;

		var base64 = encoded.Replace('-', '+').Replace('_', '/');
		base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
		try
		{
			var key = Convert.FromBase64String(base64);
			return key.Length == SessionKeySize ? key : null;
		}
		catch (FormatException)
		{
			return null;
		}
	}

	/// <summary>Build the URL shown to the user / encoded in the QR code, carrying the key in its fragment.</summary>
	public static string BuildConnectUrl(string serverUrl, ReadOnlySpan<byte> sessionKey) =>
		$"{serverUrl}#{UrlKeyParameter}={EncodeSessionKey(sessionKey)}";

	/// <summary>
	/// Split a connect URL into the URL to dial (without fragment) and the session key from its fragment.
	/// The returned key is null when the fragment is missing or malformed.
	/// </summary>
	public static (Uri ConnectUri, byte[]? SessionKey) ParseConnectUrl(Uri url)
	{
		byte[]? key = null;
		var fragment = url.Fragment.TrimStart('#');
		foreach (var part in fragment.Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			var eq = part.IndexOf('=');
			if (eq > 0 && part[..eq] == UrlKeyParameter)
				key = DecodeSessionKey(Uri.UnescapeDataString(part[(eq + 1)..]));
		}

		var builder = new UriBuilder(url) { Fragment = string.Empty };
		return (builder.Uri, key);
	}

	/// <summary>
	/// Receive one complete WebSocket binary message, up to <paramref name="maxBytes"/>.
	/// Returns null when the peer closes the connection.
	/// </summary>
	public static async Task<byte[]?> ReceiveMessageAsync(WebSocket ws, int maxBytes, CancellationToken ct)
	{
		var buffer = new byte[Math.Min(maxBytes, 64 * 1024)];
		var total = 0;
		while (true)
		{
			if (total == buffer.Length)
			{
				if (buffer.Length >= maxBytes)
					throw new InvalidDataException($"Comet Go message exceeds the {maxBytes}-byte limit.");
				Array.Resize(ref buffer, (int)Math.Min((long)buffer.Length * 2, maxBytes));
			}

			var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer, total, buffer.Length - total), ct);
			if (result.MessageType == WebSocketMessageType.Close)
				return null;
			if (result.MessageType != WebSocketMessageType.Binary)
				throw new InvalidDataException("Comet Go messages must be binary.");

			total += result.Count;
			if (result.EndOfMessage)
				return buffer.AsSpan(0, total).ToArray();
		}
	}

	public void Dispose()
	{
		_sendCipher.Dispose();
		_receiveCipher.Dispose();
	}
}

/// <summary>
/// Client → Server: first (plaintext) handshake message.
/// </summary>
public sealed class ClientHandshakeMessage
{
	public int ProtocolVersion { get; set; }
	public string ClientNonce { get; set; } = "";
}

/// <summary>
/// Server → Client: plaintext handshake reply.
/// </summary>
public sealed class ServerHandshakeMessage
{
	public int ProtocolVersion { get; set; }
	public string ServerNonce { get; set; } = "";
}
