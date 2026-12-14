// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.Go;

namespace Microsoft.Maui.Go.CompanionApp;

/// <summary>
/// Connects to the Comet Go dev server, receives hot reload deltas,
/// and applies them via MetadataUpdater.ApplyUpdate().
/// Auto-reconnects on disconnection with exponential backoff.
/// </summary>
public sealed class GoClient : IDisposable
{
	const int MaxHandshakeMessageBytes = 16 * 1024;
	const int MaxServerMessageBytes = 256 * 1024 * 1024;
	static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

	ClientWebSocket? _ws;
	GoSessionChannel? _channel;
	readonly CancellationTokenSource _cts = new();
	Assembly? _userAssembly;
	Uri? _connectUri;
	byte[]? _sessionKey;
	bool _autoReconnect = true;

	static readonly TimeSpan[] BackoffDelays = [
		TimeSpan.FromSeconds(1),
		TimeSpan.FromSeconds(2),
		TimeSpan.FromSeconds(4),
		TimeSpan.FromSeconds(8),
		TimeSpan.FromSeconds(15),
	];

	public event Action<string>? StatusChanged;
	public event Action<string>? ErrorReceived;
	public event Action<int>? DeltaApplied;
	public event Action<Assembly>? AssemblyLoaded;
	public event Action? Connected;
	public event Action? Disconnected;
	public event Action<string>? RestartRequired;

	public bool IsConnected => _channel is not null && _ws?.State == WebSocketState.Open;

	/// <summary>
	/// Connect to the dev server and start receiving updates.
	/// The URL must carry the dev server's session key in its fragment (<c>#key=...</c>),
	/// as printed and QR-encoded by the server. Will auto-reconnect if the connection drops.
	/// </summary>
	public async Task ConnectAsync(string serverUrl)
	{
		if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri))
			throw new ArgumentException($"\"{serverUrl}\" is not a valid URL.", nameof(serverUrl));

		var (connectUri, sessionKey) = GoSessionChannel.ParseConnectUrl(uri);
		if (sessionKey is null)
			throw new ArgumentException("The server URL is missing its session key (#key=...). Scan the QR code or copy the full URL printed by the dev server.", nameof(serverUrl));

		_connectUri = connectUri;
		_sessionKey = sessionKey;
		_autoReconnect = true;
		await ConnectOnceAsync();
	}

	async Task ConnectOnceAsync()
	{
		StatusChanged?.Invoke("Connecting...");
		Console.WriteLine($"[GoClient] Connecting to {_connectUri}...");

		try
		{
			var welcome = await ConnectAndHandshakeAsync();

			StatusChanged?.Invoke("Connected — waiting for project...");
			Connected?.Invoke();
			StatusChanged?.Invoke($"Project: {welcome.ProjectName}");

			_ = ReceiveLoopAsync();
		}
		catch (Exception ex) when (!_cts.IsCancellationRequested)
		{
			Console.WriteLine($"[GoClient] Connection failed: {ex.Message}");
			StatusChanged?.Invoke($"Connection failed — will retry...");
			_ = ReconnectLoopAsync();
		}
	}

	/// <summary>
	/// Opens the WebSocket and runs the Comet Go handshake. The server is authenticated by the
	/// first sealed frame it sends; nothing it sends is trusted before that frame verifies.
	/// </summary>
	async Task<WelcomeMessage> ConnectAndHandshakeAsync()
	{
		_channel?.Dispose();
		_channel = null;
		_ws?.Dispose();
		var lifetimeToken = _cts.Token;
		using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken);
		handshakeCts.CancelAfter(HandshakeTimeout);
		var ct = handshakeCts.Token;
		var ws = new ClientWebSocket();
		_ws = ws;
		GoSessionChannel? channel = null;
		var connected = false;

		try
		{
			await ws.ConnectAsync(_connectUri!, ct);

			var clientNonce = GoSessionChannel.GenerateNonce();
			var handshake = GoProtocol.EncodeJson(GoMessageType.ClientHandshake, new ClientHandshakeMessage
			{
				ProtocolVersion = GoSessionChannel.ProtocolVersion,
				ClientNonce = Convert.ToBase64String(clientNonce),
			});
			await ws.SendAsync(handshake, WebSocketMessageType.Binary, true, ct);

			var reply = await GoSessionChannel.ReceiveMessageAsync(ws, MaxHandshakeMessageBytes, ct)
				?? throw new InvalidDataException("Server closed the connection during the handshake.");
			var (type, payload) = GoProtocol.ParseFrame(reply);
			if (type != GoMessageType.ServerHandshake)
				throw new InvalidDataException("Unexpected handshake response from server.");

			var serverHandshake = GoProtocol.DecodeJson<ServerHandshakeMessage>(payload.Span);
			if (serverHandshake is null || serverHandshake.ProtocolVersion != GoSessionChannel.ProtocolVersion)
				throw new InvalidDataException("Unsupported Comet Go server protocol version. Update the dev server and companion app.");

			var serverNonce = Convert.FromBase64String(serverHandshake.ServerNonce);
			channel = GoSessionChannel.CreateClient(_sessionKey!, clientNonce, serverNonce);

			var hello = GoProtocol.EncodeJson(GoMessageType.Hello, new HelloMessage
			{
				DeviceId = Guid.NewGuid().ToString("N")[..8],
				DeviceName = Microsoft.Maui.Devices.DeviceInfo.Name,
				Platform = Microsoft.Maui.Devices.DeviceInfo.Platform.ToString(),
				RuntimeVersion = Environment.Version.ToString(),
				SupportsMetadataUpdate = MetadataUpdater.IsSupported,
			});
			await ws.SendAsync(channel.Seal(hello), WebSocketMessageType.Binary, true, ct);

			var welcomeFrame = await GoSessionChannel.ReceiveMessageAsync(ws, MaxHandshakeMessageBytes, ct)
				?? throw new InvalidDataException("Server closed the connection before sending a welcome message.");
			var (welcomeType, welcomePayload) = GoProtocol.ParseFrame(channel.Open(welcomeFrame));
			if (welcomeType != GoMessageType.Welcome)
				throw new InvalidDataException("Expected a welcome message from the dev server.");

			var welcome = GoProtocol.DecodeJson<WelcomeMessage>(welcomePayload.Span)
				?? throw new InvalidDataException("Server sent an empty welcome message.");
			ct.ThrowIfCancellationRequested();
			_channel = channel;
			connected = true;
			return welcome;
		}
		catch (OperationCanceledException ex) when (ct.IsCancellationRequested && !lifetimeToken.IsCancellationRequested)
		{
			throw new TimeoutException("Timed out waiting for the Comet Go session to connect.", ex);
		}
		finally
		{
			if (!connected)
			{
				channel?.Dispose();
				ws.Dispose();
			}
		}
	}

	async Task ReconnectLoopAsync()
	{
		if (!_autoReconnect || _cts.IsCancellationRequested) return;

		for (int attempt = 0; attempt < BackoffDelays.Length && !_cts.IsCancellationRequested; attempt++)
		{
			var delay = BackoffDelays[attempt];
			StatusChanged?.Invoke($"Reconnecting in {delay.TotalSeconds:0}s...");
			Console.WriteLine($"[GoClient] Reconnect attempt {attempt + 1} in {delay.TotalSeconds}s...");

			try { await Task.Delay(delay, _cts.Token); }
			catch (OperationCanceledException) { return; }

			try
			{
				var welcome = await ConnectAndHandshakeAsync();

				Console.WriteLine($"[GoClient] Reconnected successfully");
				StatusChanged?.Invoke("Reconnected");
				Connected?.Invoke();
				StatusChanged?.Invoke($"Project: {welcome.ProjectName}");

				_ = ReceiveLoopAsync();
				return; // Success — exit reconnect loop
			}
			catch (Exception ex) when (!_cts.IsCancellationRequested)
			{
				Console.WriteLine($"[GoClient] Reconnect attempt {attempt + 1} failed: {ex.Message}");
			}
		}

		// All attempts exhausted
		StatusChanged?.Invoke("Disconnected — tap to reconnect");
		Disconnected?.Invoke();
	}

	async Task ReceiveLoopAsync()
	{
		var ws = _ws;
		var channel = _channel;

		try
		{
			while (ws?.State == WebSocketState.Open && channel is not null && !_cts.IsCancellationRequested)
			{
				var message = await GoSessionChannel.ReceiveMessageAsync(ws, MaxServerMessageBytes, _cts.Token);
				if (message is null)
					break;

				// Every server message must authenticate under this connection's session keys
				// before anything in it is acted on — in particular before any code is loaded.
				var frame = channel.Open(message);
				var (type, payload) = GoProtocol.ParseFrame(frame);

				switch (type)
				{
					case GoMessageType.InitialAssembly:
						HandleInitialAssembly(payload.Span);
						break;

					case GoMessageType.Delta:
						HandleDelta(payload.Span);
						break;

					case GoMessageType.CompilationError:
						var errors = GoProtocol.DecodeJson<CompilationErrorMessage>(payload.Span);
						var errorText = string.Join("\n", errors.Errors.Select(e => $"{e.FilePath}({e.Line}): {e.Message}"));
						ErrorReceived?.Invoke(errorText);
						StatusChanged?.Invoke($"{errors.Errors.Count} compilation error(s)");
						break;

					case GoMessageType.RestartRequired:
						var restart = GoProtocol.DecodeJson<RestartRequiredMessage>(payload.Span);
						RestartRequired?.Invoke(restart.Reason);
						StatusChanged?.Invoke("Restart required");
						break;

					case GoMessageType.Ping:
						var pong = channel.Seal(GoProtocol.EncodePingPong(GoMessageType.Pong));
						await ws.SendAsync(pong, WebSocketMessageType.Binary, true, _cts.Token);
						break;
				}
			}
		}
		catch (WebSocketException ex) { Console.WriteLine($"[GoClient] WS error: {ex.Message}"); }
		catch (OperationCanceledException) { return; }
		catch (CryptographicException)
		{
			Console.WriteLine("[GoClient] Rejected a message that failed authentication; dropping connection.");
			ErrorReceived?.Invoke("Rejected data that did not come from your dev server (authentication failed).");
			try { ws?.Abort(); } catch { }
		}
		catch (Exception ex) { Console.WriteLine($"[GoClient] Receive error: {ex.Message}"); }

		// Connection lost — attempt reconnect
		if (_autoReconnect && !_cts.IsCancellationRequested)
		{
			StatusChanged?.Invoke("Connection lost — reconnecting...");
			_ = ReconnectLoopAsync();
		}
		else
		{
			StatusChanged?.Invoke("Disconnected");
			Disconnected?.Invoke();
		}
	}
	void HandleInitialAssembly(ReadOnlySpan<byte> payload)
	{
		try
		{
			var (assemblyName, pe, pdb) = GoProtocol.DecodeInitialAssembly(payload);

			_userAssembly = AssemblyLoadContext.Default.LoadFromStream(
				new MemoryStream(pe), new MemoryStream(pdb));

			Console.WriteLine($"[GoClient] Loaded assembly: {assemblyName} ({pe.Length}b PE, {pdb.Length}b PDB)");

			StatusChanged?.Invoke($"Loaded: {assemblyName}");
			AssemblyLoaded?.Invoke(_userAssembly);
		}
		catch (Exception ex)
		{
			Console.WriteLine($"[GoClient] Assembly load failed: {ex.Message}");
			ErrorReceived?.Invoke($"Assembly load failed: {ex.Message}");
		}
	}

	void HandleDelta(ReadOnlySpan<byte> payload)
	{
		if (_userAssembly is null)
		{
			ErrorReceived?.Invoke("Received delta but no assembly loaded");
			return;
		}

		var delta = GoProtocol.DecodeDelta(payload);

		try
		{
			Console.WriteLine($"[GoClient] Applying delta #{delta.Sequence} ({delta.MetadataDelta.Length}b meta, {delta.ILDelta.Length}b IL, {delta.PdbDelta.Length}b PDB)...");

			MetadataUpdater.ApplyUpdate(
				_userAssembly,
				delta.MetadataDelta,
				delta.ILDelta,
				delta.PdbDelta.Length > 0 ? delta.PdbDelta : ReadOnlySpan<byte>.Empty);

			Console.WriteLine($"[GoClient] Delta #{delta.Sequence} applied successfully");

			StatusChanged?.Invoke($"Delta #{delta.Sequence} applied");
			DeltaApplied?.Invoke(delta.Sequence);
		}
		catch (Exception ex)
		{
			Console.WriteLine($"[GoClient] Delta #{delta.Sequence} failed: {ex.GetType().Name}: {ex.Message}");
			Console.WriteLine($"[GoClient] Stack: {ex.StackTrace}");
			ErrorReceived?.Invoke($"Delta apply failed: {ex.Message}");
		}
	}

	/// <summary>
	/// Manually trigger a reconnection attempt.
	/// </summary>
	public Task ReconnectAsync()
	{
		_autoReconnect = true;
		return ConnectOnceAsync();
	}

	public void Dispose()
	{
		_autoReconnect = false;
		_cts.Cancel();
		_ws?.Dispose();
		_channel?.Dispose();
		_cts.Dispose();
	}
}
