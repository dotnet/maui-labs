using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Microsoft.Maui.Cli.DevFlow.Apple;

/// <summary>
/// Makes a DevFlow agent on a physical iOS device visible to the broker. The agent can only dial its own
/// loopback, so it never reaches the Mac broker. Instead, this bridges a Mac loopback port to the agent's
/// loopback port over USB and registers the agent with the broker on its behalf.
/// </summary>
internal sealed class IosDeviceBridge : IDisposable
{
    static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    readonly Func<CancellationToken, Task<Stream>> _connectToAgent;
    readonly int _brokerPort;
    readonly string _project;
    readonly string _tfm;
    readonly Action<string>? _log;
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _cts = new();
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };

    public IosDeviceBridge(
        string udid,
        int agentPort,
        int brokerPort,
        string? project,
        string? tfm,
        Action<string>? log,
        Func<CancellationToken, Task<Stream>>? connectToAgent = null)
    {
        Udid = udid;
        AgentPort = agentPort;
        _brokerPort = brokerPort;
        _project = project ?? "";
        _tfm = tfm ?? "";
        _log = log;
        _connectToAgent = connectToAgent ?? (ct => UsbMux.ConnectAsync(udid, agentPort, ct));

        _listener.Start();
        LocalPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync(_cts.Token);
        _ = RegistrationLoopAsync(_cts.Token);
    }

    public string Udid { get; }
    public int AgentPort { get; }

    /// <summary>The Mac loopback port forwarded to the device agent; registered with the broker as the agent port.</summary>
    public int LocalPort { get; }

    async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch { return; }
            _ = PumpAsync(client, ct);
        }
    }

    async Task PumpAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                await using var device = await _connectToAgent(ct).ConfigureAwait(false);
                var local = client.GetStream();
                // Either side closing ends the tunnel, like iproxy; the other copy then fails on the disposed stream.
                var upload = local.CopyToAsync(device, ct);
                var download = device.CopyToAsync(local, ct);
                await Task.WhenAny(upload, download).ConfigureAwait(false);
                _ = upload.ContinueWith(static t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                _ = download.ContinueWith(static t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
            catch
            {
                // Device unplugged, agent not listening, or bridge disposed: the local client just sees a closed socket.
            }
        }
    }

    async Task RegistrationLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (await GetAgentStatusAsync(ct).ConfigureAwait(false) is { } status)
                    await RegisterWhileAliveAsync(status, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested)
                    return;
                _log?.Invoke($"iOS device {Udid}: registration failed: {ex.Message}");
            }

            try { await Task.Delay(PollInterval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    // Holds a broker registration for as long as the same agent process keeps answering through the bridge.
    // Closing the socket lets the broker's normal cleanup remove the agent.
    async Task RegisterWhileAliveAsync(JsonElement status, CancellationToken ct)
    {
        var processId = ProcessId(status);
        var registration = new JsonObject
        {
            ["type"] = "register",
            ["project"] = _project,
            ["tfm"] = _tfm,
            ["platform"] = Text(status, "device", "platform") ?? "iOS",
            ["appName"] = Text(status, "app", "name") ?? "",
            ["framework"] = Text(status, "agent", "frameworkId"),
            ["uiFramework"] = Text(status, "agent", "uiFramework"),
            ["version"] = Text(status, "agent", "version"),
            ["sessionId"] = Text(status, "agent", "sessionId"),
            ["processId"] = processId,
            ["currentPort"] = LocalPort
        };

        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_brokerPort}/ws/agent"), ct).ConfigureAwait(false);
        await ws.SendAsync(Encoding.UTF8.GetBytes(registration.ToJsonString()), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        var buffer = new byte[1024];
        await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
        _log?.Invoke($"iOS device {Udid}: agent registered on 127.0.0.1:{LocalPort} (device port {AgentPort})");

        // Completes when the broker closes the socket, so a restarted broker gets a fresh registration.
        var brokerClosed = ws.ReceiveAsync(buffer, ct);
        while (!brokerClosed.IsCompleted)
        {
            await Task.WhenAny(brokerClosed, Task.Delay(PollInterval, ct)).ConfigureAwait(false);
            if (brokerClosed.IsCompleted)
                break;
            var current = await GetAgentStatusAsync(ct).ConfigureAwait(false);
            if (current is null || ProcessId(current.Value) != processId)
                break;
        }

        _log?.Invoke($"iOS device {Udid}: agent unreachable or broker closed; unregistering");
        try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Agent unreachable", CancellationToken.None).ConfigureAwait(false); }
        catch { }
    }

    static int? ProcessId(JsonElement status) =>
        status.TryGetProperty("app", out var app) && app.TryGetProperty("processId", out var pid) && pid.TryGetInt32(out var value) ? value : null;

    static string? Text(JsonElement status, string section, string name) =>
        status.TryGetProperty(section, out var s) && s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    async Task<JsonElement?> GetAgentStatusAsync(CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync($"http://127.0.0.1:{LocalPort}/api/v1/agent/status", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return doc.RootElement.Clone();
        }
        catch when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        _http.Dispose();
        _cts.Dispose();
    }
}
