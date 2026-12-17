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
    const int UnreachableLimit = 2;

    readonly Func<CancellationToken, Task<Stream>> _connectToAgent;
    readonly int _brokerPort;
    readonly string _project;
    readonly string _tfm;
    readonly Action<string>? _log;
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _cts = new();
    // The device controls these responses, so never follow redirects or use a proxy: requests stay on the bridge.
    readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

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
                var (probe, status) = await ProbeAgentAsync(ct).ConfigureAwait(false);
                if (probe == AgentProbe.Reachable)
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

    // Holds a broker registration while the same agent process stays reachable through the bridge.
    // A status timeout keeps it: the agent answers status on the UI thread, which a breakpoint or busy
    // UI stalls. Only refused/reset connections (app exited, device unplugged) remove it.
    async Task RegisterWhileAliveAsync(JsonElement status, CancellationToken ct)
    {
        var identity = Identity(status);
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
            ["processId"] = ProcessId(status),
            ["deviceId"] = Udid,
            ["currentPort"] = LocalPort
        };

        // Disposing the socket (no close handshake) lets the broker's normal disconnect cleanup remove the agent.
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_brokerPort}/ws/agent"), ct).ConfigureAwait(false);
        await ws.SendAsync(Encoding.UTF8.GetBytes(registration.ToJsonString()), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        var buffer = new byte[1024];
        await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
        _log?.Invoke($"iOS device {Udid}: agent registered on 127.0.0.1:{LocalPort} (device port {AgentPort})");

        var brokerClosed = ws.ReceiveAsync(buffer, ct);
        var unreachable = 0;
        while (unreachable < UnreachableLimit)
        {
            await Task.WhenAny(brokerClosed, Task.Delay(PollInterval, ct)).ConfigureAwait(false);
            if (brokerClosed.IsCompleted)
                break;

            var (probe, current) = await ProbeAgentAsync(ct).ConfigureAwait(false);
            if (probe == AgentProbe.Reachable && Identity(current) != identity)
                break;
            unreachable = probe == AgentProbe.Unreachable ? unreachable + 1 : 0;
        }

        _ = brokerClosed.ContinueWith(static t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        _log?.Invoke($"iOS device {Udid}: agent exited, changed, or broker closed; unregistering");
    }

    enum AgentProbe { Reachable, Busy, Unreachable }

    async Task<(AgentProbe Probe, JsonElement Status)> ProbeAgentAsync(CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync($"http://127.0.0.1:{LocalPort}/api/v1/agent/status", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return (AgentProbe.Unreachable, default);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return (AgentProbe.Reachable, doc.RootElement.Clone());
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            // Connected through USB but no answer in time.
            return (AgentProbe.Busy, default);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            return (AgentProbe.Unreachable, default);
        }
    }

    static int? ProcessId(JsonElement status) =>
        status.TryGetProperty("app", out var app) && app.TryGetProperty("processId", out var pid) && pid.TryGetInt32(out var value) ? value : null;

    static string? Text(JsonElement status, string section, string name) =>
        status.TryGetProperty(section, out var s) && s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static (int?, string?, string?) Identity(JsonElement status) =>
        (ProcessId(status), Text(status, "agent", "sessionId"), Text(status, "app", "packageId"));

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        _http.Dispose();
        _cts.Dispose();
    }
}
