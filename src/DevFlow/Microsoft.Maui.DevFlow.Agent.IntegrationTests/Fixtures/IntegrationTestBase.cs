using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Maui.Cli.DevFlow;
using Microsoft.Maui.DevFlow.Driver;
using Xunit.Abstractions;

namespace Microsoft.Maui.DevFlow.Agent.IntegrationTests.Fixtures;

/// <summary>
/// Base class for all agent integration tests. Provides AgentClient access
/// plus raw HTTP helpers for endpoints not wrapped by the client.
/// </summary>
public abstract class IntegrationTestBase
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    protected AppFixture App { get; }
    protected AgentClient Client => App.Client;
    protected HttpClient Http => App.Http;
    protected ITestOutputHelper Output { get; }
    protected string Platform => App.Platform;

    protected IntegrationTestBase(AppFixture app, ITestOutputHelper output)
    {
        App = app;
        Output = output;
    }

    protected async Task<(int ExitCode, string Stdout, string Stderr)> InvokeCliCommandAsync(params string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var originalExitCode = Environment.ExitCode;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var errorField = typeof(DevFlowCommands).GetField("_errorOccurred", BindingFlags.Static | BindingFlags.NonPublic)!;
        var exitCodeField = typeof(DevFlowCommands).GetField("_requestedExitCode", BindingFlags.Static | BindingFlags.NonPublic)!;
        var labelField = typeof(DevFlowCommands).GetField("_agentLabelEmitted", BindingFlags.Static | BindingFlags.NonPublic)!;
        var previousError = errorField.GetValue(null);
        var previousExitCode = exitCodeField.GetValue(null);
        var previousLabel = labelField.GetValue(null);

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            errorField.SetValue(null, false);
            exitCodeField.SetValue(null, null);
            labelField.SetValue(null, false);
            var exitCode = await Microsoft.Maui.Cli.Program.Main([
                "devflow", .. args,
                "--agent-host", new Uri(App.AgentBaseUrl).Host,
                "--agent-port", App.AgentPort.ToString()
            ]);
            return (exitCode, stdout.ToString().TrimEnd(), stderr.ToString().TrimEnd());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            Environment.ExitCode = originalExitCode;
            errorField.SetValue(null, previousError);
            exitCodeField.SetValue(null, previousExitCode);
            labelField.SetValue(null, previousLabel);
        }
    }

    protected async Task<(int ExitCode, string Stdout, string Stderr)> InvokeCliCommandWithLeaseAsync(params string[] args)
    {
        var released = await Client.ControlMutationLeaseAsync("release");
        Assert.True(released.Ok, released.Error);

        try
        {
            return await InvokeCliCommandAsync(args);
        }
        finally
        {
            var cliLeaseId = (string)typeof(DevFlowCommands)
                .GetField("s_cliMutationLeaseId", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            try
            {
                var cliReleased = await Client.ControlMutationLeaseAsync("release", leaseId: cliLeaseId);
                Assert.True(cliReleased.Ok, cliReleased.Error);
            }
            finally
            {
                var restored = await Client.ControlMutationLeaseAsync("claim");
                Assert.True(restored.YouHold, restored.Error);
            }
        }
    }

    protected async Task<JsonElement> GetJsonAsync(string path)
    {
        return await SendHttpWithTransportRetryAsync(() => AppFixture.ReadCaptureAsync(Http, path));
    }

    protected Task<HttpResponseMessage> GetRawAsync(string path)
        => SendHttpWithTransportRetryAsync(() => Http.GetAsync(path));

    protected async Task<JsonElement> PostJsonAsync(string path, object? body = null)
    {
        using var response = await SendMutationRawAsync(HttpMethod.Post, path, body);
        response.EnsureSuccessStatusCode();
        var responseBody = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<JsonElement>(responseBody, JsonOptions);
    }

    protected Task<HttpResponseMessage> PostRawAsync(string path, object? body = null)
        => SendMutationRawAsync(HttpMethod.Post, path, body);

    /// <summary>
    /// Posts once, without transport retries, for requests that must not be replayed: a resend
    /// after a dropped connection could repeat an action the app already received.
    /// </summary>
    protected Task<HttpResponseMessage> PostRawOnceAsync(string path, object? body = null)
        => SendMutationRawAsync(HttpMethod.Post, path, body, retryTransport: false);

    protected async Task<JsonElement> PutJsonAsync(string path, object? body = null)
    {
        using var response = await SendMutationRawAsync(HttpMethod.Put, path, body);
        response.EnsureSuccessStatusCode();
        var responseBody = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<JsonElement>(responseBody, JsonOptions);
    }

    protected Task<HttpResponseMessage> DeleteRawAsync(string path)
        => SendMutationRawAsync(HttpMethod.Delete, path);

    protected async Task<JsonElement> DeleteJsonAsync(string path)
    {
        using var response = await SendMutationRawAsync(HttpMethod.Delete, path);
        response.EnsureSuccessStatusCode();
        var responseBody = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<JsonElement>(responseBody, JsonOptions);
    }

    async Task<HttpResponseMessage> SendMutationRawAsync(
        HttpMethod method,
        string path,
        object? body = null,
        bool retryTransport = true)
    {
        for (var attempt = 0; ; attempt++)
        {
            var lease = await Client.ControlMutationLeaseAsync("claim");
            if (!lease.YouHold)
                throw new MutationLeaseException(lease);

            Func<Task<HttpResponseMessage>> send = async () =>
            {
                using var request = new HttpRequestMessage(method, path);
                request.Headers.TryAddWithoutValidation("X-DevFlow-Lease", Client.MutationLeaseId);
                request.Headers.TryAddWithoutValidation("X-DevFlow-Holder", Client.MutationLeaseHolderKind);
                if (!string.IsNullOrWhiteSpace(Client.MutationLeaseLabel))
                    request.Headers.TryAddWithoutValidation("X-DevFlow-Label", Client.MutationLeaseLabel);
                request.Content = CreateJsonContent(body);
                return await Http.SendAsync(request);
            };
            var response = retryTransport
                ? await SendHttpWithTransportRetryAsync(send)
                : await send();

            if (attempt > 0 || !await IsLeaseConflictAsync(response))
                return response;

            response.Dispose();
        }
    }

    static async Task<bool> IsLeaseConflictAsync(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.Conflict)
            return false;

        var responseBody = await response.Content.ReadAsStringAsync();
        try
        {
            var json = JsonSerializer.Deserialize<JsonElement>(responseBody, JsonOptions);
            return json.TryGetProperty("reason", out var reason) &&
                reason.GetString() == "lease";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    static StringContent? CreateJsonContent(object? body)
        => body != null
            ? new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json")
            : null;

    async Task<T> SendHttpWithTransportRetryAsync<T>(Func<Task<T>> send)
    {
        var retryCount = Platform == "android" ? 8 : 0;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await send();
            }
            catch (Exception ex) when (IsTransientTransportException(ex) && attempt < retryCount)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 * Math.Min(attempt + 1, 5)));
            }
        }
    }

    static bool IsTransientTransportException(Exception ex)
        => ex switch
        {
            HttpRequestException { InnerException: SocketException } => true,
            IOException => true,
            TaskCanceledException tce when tce.InnerException is not null and not TimeoutException => true,
            _ => ex.InnerException is not null && IsTransientTransportException(ex.InnerException),
        };

    protected async Task<ElementInfo> FindElementAsync(string automationId, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        List<ElementInfo>? results = null;

        while (DateTime.UtcNow < deadline)
        {
            var remainingMs = Math.Max(1, (int)(deadline - DateTime.UtcNow).TotalMilliseconds);
            var capture = await SendHttpWithTransportRetryAsync(() => AppFixture.ReadCaptureAsync(
                Http, $"/api/v1/ui/elements?automationId={Uri.EscapeDataString(automationId)}", remainingMs));
            results = capture.Deserialize<List<ElementInfo>>(JsonOptions)
                ?? throw new JsonException("The element query returned a null capture.");
            if (results.Count > 0)
                return results[0];
            await Task.Delay(250);
        }

        throw new TimeoutException(
            $"Element with AutomationId '{automationId}' not found within {timeoutMs}ms. " +
            $"Last query returned {results?.Count ?? 0} results.");
    }

    protected async Task<ElementInfo?> TryFindElementAsync(string automationId)
    {
        var results = await Client.QueryAsync(automationId: automationId);
        return results.Count > 0 ? results[0] : null;
    }

    /// <summary>
    /// The control type name a "button" reports on the framework and platform under test.
    /// MAUI normalises every platform to <c>Button</c>; the native backends report the real
    /// platform type, which differs per OS.
    /// </summary>
    protected string ButtonTypeName => TestFramework.IsNative
        ? App.Platform switch
        {
            "android" => "Button",
            "ios" or "maccatalyst" => "UIButton",
            "macos" => "NSButton",
            var other => throw new InvalidOperationException($"No native button type for '{other}'."),
        }
        : "Button";

    protected async Task NavigateToPageAsync(string route, string? expectedAutomationId = null, int timeoutMs = 5000)
    {
        // Routes are Shell navigation, which only the MAUI sample has. The native samples are a
        // single screen carrying the same ids, so a route request degrades to "wait for the anchor".
        if (!TestFramework.IsNative)
        {
            Assert.True(await Client.NavigateAsync(route), $"Navigation to '{route}' failed.");
        }

        if (expectedAutomationId != null)
            await FindElementAsync(expectedAutomationId, timeoutMs);
    }

    protected Task NavigateToMainPageAsync() => NavigateToPageAsync("//native", "AddButton");

    protected async Task WaitForAsync(Func<Task<bool>> condition, int timeoutMs = 5000, int pollIntervalMs = 250)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
                return;
            await Task.Delay(pollIntervalMs);
        }

        throw new TimeoutException($"Condition not met within {timeoutMs}ms.");
    }

    protected static Task SettleAsync(int ms = 500) => Task.Delay(ms);

    protected async Task<bool> WaitForCdpReadyAsync(int timeoutMs = 15000, int pollIntervalMs = 500)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var probe = await Client.SendCdpCommandAsync(
                    "Runtime.evaluate",
                    JsonNode.Parse("""{"expression":"1 + 1"}"""));

                var probeText = probe.ToString();
                if (!probeText.Contains("\"error\"", StringComparison.OrdinalIgnoreCase) &&
                    probeText.Contains("2", StringComparison.Ordinal))
                {
                    try
                    {
                        var source = await Client.GetCdpSourceAsync();
                        if (!string.IsNullOrWhiteSpace(source) && source.Contains('<'))
                            return true;
                    }
                    catch
                    {
                        // Source can lag slightly behind CDP availability on hosted runners.
                    }

                    return true;
                }
            }
            catch
            {
                // Not ready yet.
            }

            await Task.Delay(pollIntervalMs);
        }

        return false;
    }
}
