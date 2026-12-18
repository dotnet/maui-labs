using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Maui.Cli.DevFlow.Apple;
using Microsoft.Maui.Cli.DevFlow.Broker;
using Xunit;

namespace Microsoft.Maui.Cli.UnitTests;

public class IosDeviceBridgeTests
{
	const string Status = """{"agent":{"frameworkId":"maui","sessionId":"s1"},"device":{"platform":"iOS"},"app":{"name":"ProbeApp","packageId":"com.probe","processId":42}}""";

	[Fact]
	public void FindUsbDeviceId_IgnoresNetworkConnectionsAndOtherDevices()
	{
		const string udid = "00008030-000879C03EEA402E";
		static string Device(int id, string serial, string connection) =>
			$"<dict><key>DeviceID</key><integer>{id}</integer><key>Properties</key><dict>" +
			$"<key>ConnectionType</key><string>{connection}</string><key>SerialNumber</key><string>{serial}</string></dict></dict>";

		var plist = XElement.Parse(
			"<plist><dict><key>DeviceList</key><array>" +
			Device(1, udid, "Network") + Device(2, "OTHER", "USB") + Device(3, udid, "USB") +
			"</array></dict></plist>");

		Assert.Equal(3, UsbMux.FindUsbDeviceId(plist, udid));
		Assert.Null(UsbMux.FindUsbDeviceId(plist, "MISSING"));
	}

	[Fact]
	public async Task SameAppOnTwoDevices_GetsTwoAgents_AndDetachRemovesOnlyOne()
	{
		using var agentA = StartListener(out var portA);
		using var agentB = StartListener(out var portB);
		_ = ServeStatusAsync(agentA, () => true);
		_ = ServeStatusAsync(agentB, () => true);
		await using var broker = await StartBrokerAsync();

		broker.Server.AttachIosDevice("DEVICE-A", 9223, "/app/App.csproj", "net11.0-ios", ConnectTo(portA));
		broker.Server.AttachIosDevice("DEVICE-B", 9223, "/app/App.csproj", "net11.0-ios", ConnectTo(portB));

		var agents = await broker.WaitForAgentsAsync(a => a.Count == 2);
		Assert.Equal(["DEVICE-A", "DEVICE-B"], agents.Select(a => a["deviceId"]!.GetValue<string>()).Order());
		Assert.NotEqual(agents[0]["id"]!.GetValue<string>(), agents[1]["id"]!.GetValue<string>());

		Assert.True(broker.Server.DetachIosDevice("DEVICE-A"));
		var remaining = Assert.Single(await broker.WaitForAgentsAsync(a => a.Count == 1));
		Assert.Equal("DEVICE-B", remaining["deviceId"]!.GetValue<string>());
	}

	[Fact]
	public async Task BusyAgent_StaysRegistered_UntilItsListenerStops()
	{
		using var agent = StartListener(out var port);
		var answer = true;
		// Answers once, then stops answering (like an app paused in the debugger) without closing its port.
		_ = ServeStatusAsync(agent, () => { var current = answer; answer = false; return current; });
		await using var broker = await StartBrokerAsync();

		broker.Server.AttachIosDevice("DEVICE-A", 9223, null, null, ConnectTo(port));
		await broker.WaitForAgentsAsync(a => a.Count == 1);

		await Task.Delay(TimeSpan.FromSeconds(8)); // Several polls time out.
		Assert.Single(await broker.ListAgentsAsync());

		agent.Stop();
		await broker.WaitForAgentsAsync(a => a.Count == 0);
	}

	static Func<CancellationToken, Task<Stream>> ConnectTo(int port) => async ct =>
	{
		var client = new TcpClient();
		await client.ConnectAsync(IPAddress.Loopback, port, ct);
		return client.GetStream();
	};

	static int FreePort()
	{
		var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		var port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();
		return port;
	}

	static HttpListener StartListener(out int port)
	{
		port = FreePort();
		var listener = new HttpListener();
		listener.Prefixes.Add($"http://127.0.0.1:{port}/");
		listener.Start();
		return listener;
	}

	static async Task ServeStatusAsync(HttpListener agent, Func<bool> shouldAnswer)
	{
		var body = Encoding.UTF8.GetBytes(Status);
		while (agent.IsListening)
		{
			HttpListenerContext context;
			try { context = await agent.GetContextAsync(); }
			catch { return; }
			if (!shouldAnswer())
				continue; // Leave the request hanging.
			context.Response.ContentType = "application/json";
			await context.Response.OutputStream.WriteAsync(body);
			context.Response.Close();
		}
	}

	static async Task<TestBroker> StartBrokerAsync()
	{
		var server = new BrokerServer(FreePort()) { PersistState = false };
		var cts = new CancellationTokenSource();
		var run = server.RunAsync(cts.Token);
		var broker = new TestBroker(server, cts, run);
		await broker.WaitForAgentsAsync(_ => true);
		return broker;
	}

	sealed class TestBroker(BrokerServer server, CancellationTokenSource cts, Task run) : IAsyncDisposable
	{
		readonly HttpClient _http = new();

		public BrokerServer Server => server;

		public async Task<JsonArray> ListAgentsAsync() =>
			JsonNode.Parse(await _http.GetStringAsync($"http://127.0.0.1:{server.Port}/api/agents"))!.AsArray();

		public async Task<List<JsonNode>> WaitForAgentsAsync(Func<List<JsonNode>, bool> condition)
		{
			var deadline = DateTime.UtcNow.AddSeconds(20);
			while (true)
			{
				try
				{
					var agents = (await ListAgentsAsync()).Select(a => a!).ToList();
					if (condition(agents))
						return agents;
				}
				catch (HttpRequestException) when (DateTime.UtcNow < deadline)
				{
					// Broker still starting.
				}

				Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the broker's agent list.");
				await Task.Delay(200);
			}
		}

		public async ValueTask DisposeAsync()
		{
			cts.Cancel();
			try { await run; } catch (OperationCanceledException) { }
			server.Dispose();
			cts.Dispose();
			_http.Dispose();
		}
	}
}
