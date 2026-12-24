// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Cryptography;
using Microsoft.Maui.Go;
using Xunit;

namespace Microsoft.Maui.Cli.UnitTests;

public class GoSessionChannelTests
{
	static (GoSessionChannel Client, GoSessionChannel Server) CreatePair(byte[]? clientKey = null, byte[]? serverKey = null)
	{
		var key = GoSessionChannel.GenerateSessionKey();
		var clientNonce = GoSessionChannel.GenerateNonce();
		var serverNonce = GoSessionChannel.GenerateNonce();
		return (
			GoSessionChannel.CreateClient(clientKey ?? key, clientNonce, serverNonce),
			GoSessionChannel.CreateServer(serverKey ?? key, clientNonce, serverNonce));
	}

	static byte[] InitialAssemblyFrame() =>
		GoProtocol.EncodeInitialAssembly("App", [0x4D, 0x5A, 1, 2, 3], [9, 8, 7]);

	[Fact]
	public void SealOpen_SameSessionKey_RoundTripsBothDirections()
	{
		var (client, server) = CreatePair();
		var hello = GoProtocol.EncodeJson(GoMessageType.Hello, new HelloMessage { DeviceName = "phone" });
		var init = InitialAssemblyFrame();

		Assert.Equal(hello, server.Open(client.Seal(hello)));
		Assert.Equal(init, client.Open(server.Seal(init)));
		Assert.Equal(init, client.Open(server.Seal(init)));
	}

	[Fact]
	public void Open_FrameFromPeerWithoutSessionKey_Throws()
	{
		// A rogue server (or client) that doesn't know the key can't produce frames the peer accepts.
		var (client, rogueServer) = CreatePair(serverKey: GoSessionChannel.GenerateSessionKey());

		Assert.ThrowsAny<CryptographicException>(() => client.Open(rogueServer.Seal(InitialAssemblyFrame())));
	}

	[Fact]
	public void Open_TamperedFrame_Throws()
	{
		var (client, server) = CreatePair();
		var sealedFrame = server.Seal(InitialAssemblyFrame());
		sealedFrame[GoProtocol.HeaderSize + 3] ^= 0xFF;

		Assert.ThrowsAny<CryptographicException>(() => client.Open(sealedFrame));
	}

	[Fact]
	public void Open_ReplayedFrame_Throws()
	{
		var (client, server) = CreatePair();
		var sealedFrame = server.Seal(InitialAssemblyFrame());

		client.Open(sealedFrame);
		Assert.ThrowsAny<CryptographicException>(() => client.Open(sealedFrame));
	}

	[Fact]
	public void Open_FrameRecordedFromAnotherConnection_Throws()
	{
		var key = GoSessionChannel.GenerateSessionKey();
		var oldServer = GoSessionChannel.CreateServer(key, GoSessionChannel.GenerateNonce(), GoSessionChannel.GenerateNonce());
		var client = GoSessionChannel.CreateClient(key, GoSessionChannel.GenerateNonce(), GoSessionChannel.GenerateNonce());

		Assert.ThrowsAny<CryptographicException>(() => client.Open(oldServer.Seal(InitialAssemblyFrame())));
	}

	[Fact]
	public void Open_UnsealedFrame_Throws()
	{
		var (client, _) = CreatePair();

		Assert.ThrowsAny<CryptographicException>(() => client.Open(InitialAssemblyFrame()));
	}

	[Fact]
	public void ParseConnectUrl_UrlWithKeyFragment_ReturnsKeyAndUrlWithoutFragment()
	{
		var key = GoSessionChannel.GenerateSessionKey();
		var url = GoSessionChannel.BuildConnectUrl("ws://192.168.1.2:9000/maui-go", key);

		var (connectUri, parsedKey) = GoSessionChannel.ParseConnectUrl(new Uri(url));

		Assert.Equal(key, parsedKey);
		Assert.Equal("ws://192.168.1.2:9000/maui-go", connectUri.ToString());
		Assert.Empty(connectUri.Fragment);
	}

	[Theory]
	[InlineData("ws://192.168.1.2:9000/maui-go")]
	[InlineData("ws://192.168.1.2:9000/maui-go#key=")]
	[InlineData("ws://192.168.1.2:9000/maui-go#key=c2hvcnQ")]
	[InlineData("ws://192.168.1.2:9000/maui-go?key=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
	public void ParseConnectUrl_MissingOrInvalidKey_ReturnsNullKey(string url)
	{
		var (_, key) = GoSessionChannel.ParseConnectUrl(new Uri(url));

		Assert.Null(key);
	}

	[Fact]
	public void ParseFrame_LengthBeyondBuffer_Throws()
	{
		var frame = InitialAssemblyFrame();

		Assert.Throws<InvalidDataException>(() => GoProtocol.ParseFrame(frame.AsMemory(0, frame.Length - 1)));
	}
}
