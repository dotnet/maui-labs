using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Maui.Cli.DevFlow.Apple;
using Xunit;

namespace Microsoft.Maui.Cli.UnitTests;

public class IosDeviceBridgeTests
{
	const string Udid = "00008030-000879C03EEA402E";

	[Fact]
	public void FindUsbDeviceId_IgnoresNetworkConnectionsAndOtherDevices()
	{
		static string Device(int id, string serial, string connection) =>
			$"<dict><key>DeviceID</key><integer>{id}</integer><key>Properties</key><dict>" +
			$"<key>ConnectionType</key><string>{connection}</string><key>SerialNumber</key><string>{serial}</string></dict></dict>";

		var plist = XElement.Parse(
			"<plist><dict><key>DeviceList</key><array>" +
			Device(1, Udid, "Network") + Device(2, "OTHER", "USB") + Device(3, Udid, "USB") +
			"</array></dict></plist>");

		Assert.Equal(3, UsbMux.FindUsbDeviceId(plist, Udid));
		Assert.Null(UsbMux.FindUsbDeviceId(plist, "MISSING"));
	}

	[Fact]
	public async Task Bridge_RegistersReachableAgent_AndUnregistersWhenItStops()
	{
		using var agent = StartListener(out var agentPort);
		_ = ServeStatusAsync(agent);
		using var broker = StartListener(out var brokerPort);
		var brokerSide = AcceptRegistrationAsync(broker);

		using var bridge = new IosDeviceBridge(Udid, 9223, brokerPort, "/app/App.csproj", "net11.0-ios", log: null,
			connectToAgent: async ct =>
			{
				var client = new TcpClient();
				await client.ConnectAsync(IPAddress.Loopback, agentPort, ct);
				return client.GetStream();
			});

		var (registration, closed) = await brokerSide.WaitAsync(TimeSpan.FromSeconds(15));
		Assert.Equal(bridge.LocalPort, registration["currentPort"]!.GetValue<int>());
		Assert.Equal("/app/App.csproj", registration["project"]!.GetValue<string>());
		Assert.Equal("ProbeApp", registration["appName"]!.GetValue<string>());
		Assert.Equal(42, registration["processId"]!.GetValue<int>());

		agent.Stop();
		await closed.WaitAsync(TimeSpan.FromSeconds(15));
	}

	static HttpListener StartListener(out int port)
	{
		var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();

		var listener = new HttpListener();
		listener.Prefixes.Add($"http://127.0.0.1:{port}/");
		listener.Start();
		return listener;
	}

	static async Task ServeStatusAsync(HttpListener agent)
	{
		var body = Encoding.UTF8.GetBytes("""{"agent":{"frameworkId":"maui"},"device":{"platform":"iOS"},"app":{"name":"ProbeApp","processId":42}}""");
		while (agent.IsListening)
		{
			HttpListenerContext context;
			try { context = await agent.GetContextAsync(); }
			catch { return; }
			context.Response.ContentType = "application/json";
			await context.Response.OutputStream.WriteAsync(body);
			context.Response.Close();
		}
	}

	static async Task<(JsonObject Registration, Task Closed)> AcceptRegistrationAsync(HttpListener broker)
	{
		var context = await broker.GetContextAsync();
		var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
		var buffer = new byte[4096];
		var result = await ws.ReceiveAsync(buffer, CancellationToken.None);
		var registration = JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, result.Count))!.AsObject();
		await ws.SendAsync("""{"type":"registered","port":1}"""u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
		return (registration, ws.ReceiveAsync(buffer, CancellationToken.None));
	}
}
