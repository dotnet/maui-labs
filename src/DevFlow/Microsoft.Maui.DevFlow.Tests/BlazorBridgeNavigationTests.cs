using Microsoft.Maui.DevFlow.Blazor;

namespace Microsoft.Maui.DevFlow.Tests;

public class BlazorBridgeNavigationTests
{
    [Fact]
    public async Task Navigation_ReusesEmbeddedLoaderWithoutRepeatingFailedScriptProbes()
    {
        var embeddedScript = ChobitsuDebugScript.GetEmbeddedChobitsuJs();
        var loadScript = ChobitsuDebugScript.GetLoadScript();
        var loaded = false;
        var probes = 0;
        var hostLoadAttempts = 0;
        var embeddedLoads = 0;
        var renderChecks = 0;
        using var service = new TestService(script =>
        {
            if (script == embeddedScript)
            {
                loaded = true;
                embeddedLoads++;
            }
            else if (script == loadScript)
            {
                hostLoadAttempts++;
            }
            else if (script.StartsWith("typeof chobitsu"))
            {
                probes++;
                return Task.FromResult<string?>(loaded ? "loaded" : "waiting");
            }
            else if (script.StartsWith("document.querySelector"))
            {
                renderChecks++;
                return Task.FromResult<string?>("Rendered");
            }
            return Task.FromResult<string?>("ready");
        });
        var bridge = service.Bridges[0];
        await bridge.InjectDebugScriptAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(bridge.IsReady);

        service.StartNavigation();
        loaded = false;
        bridge.CompleteNavigation();
        var previousProbes = probes;
        await bridge.InjectDebugScriptAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(bridge.IsReady);
        Assert.Equal(2, probes - previousProbes);
        Assert.Equal(1, hostLoadAttempts);
        Assert.Equal(2, embeddedLoads);
        Assert.Equal(2, renderChecks);
    }

    [Fact]
    public async Task Navigation_ClearsReadinessUntilTheNewDocumentIsInitialized()
    {
        using var service = new TestService(_ => Task.FromResult<string?>("loaded"));
        var bridge = service.Bridges[0];
        await bridge.InjectDebugScriptAsync();
        Assert.True(bridge.IsReady);

        service.StartNavigation();
        Assert.False(bridge.IsReady);
        await bridge.InjectDebugScriptAsync();
        Assert.False(bridge.IsReady);

        bridge.CompleteNavigation();
        await bridge.InjectDebugScriptAsync();
        Assert.True(bridge.IsReady);
    }

    [Fact]
    public async Task Navigation_DoesNotReuseAnOldDocumentInjection()
    {
        var oldInjection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var injectionStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var injections = 0;
        using var service = new TestService(script =>
        {
            if (script.Contains("window.__chobitsuDebugEnabled") && Interlocked.Increment(ref injections) == 1)
            {
                injectionStarted.SetResult();
                return oldInjection.Task;
            }
            return Task.FromResult<string?>("loaded");
        });
        var bridge = service.Bridges[0];
        var first = bridge.InjectDebugScriptAsync();
        await injectionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        service.StartNavigation();
        bridge.CompleteNavigation();
        await bridge.InjectDebugScriptAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(bridge.IsReady);
        Assert.Equal(2, injections);

        service.StartNavigation();
        oldInjection.SetResult("ready");
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(bridge.IsReady);
    }

    [Fact]
    public async Task Navigation_OldInjectionCannotPublishAfterNavigationCompletes()
    {
        var oldInjection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var injections = 0;
        using var service = new TestService(script =>
        {
            if (script.Contains("window.__chobitsuDebugEnabled") && Interlocked.Increment(ref injections) == 1)
            {
                started.SetResult();
                return oldInjection.Task;
            }
            return Task.FromResult<string?>("loaded");
        });
        var bridge = service.Bridges[0];
        var pending = bridge.InjectDebugScriptAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        service.StartNavigation();
        bridge.CompleteNavigation();
        oldInjection.SetResult("ready");
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(bridge.IsReady);

        await bridge.InjectDebugScriptAsync();
        Assert.True(bridge.IsReady);
    }

    [Fact]
    public async Task Deactivation_DuringInjection_DoesNotRestoreReadiness()
    {
        var injection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new TestService(script =>
        {
            if (script.Contains("window.__chobitsuDebugEnabled"))
            {
                started.SetResult();
                return injection.Task;
            }
            return Task.FromResult<string?>("loaded");
        });
        var bridge = service.Bridges[0];
        var pending = bridge.InjectDebugScriptAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        bridge.Deactivate();
        injection.SetResult("ready");
        await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(bridge.IsActive);
        Assert.False(bridge.IsReady);
    }

    [Fact]
    public async Task Navigation_InFlightCommandFailsWithoutReplayOrResettingTheNewDocument()
    {
        var sendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = 0;
        using var service = new TestService(script =>
        {
            if (script.Contains("__cdp_pending__"))
            {
                Interlocked.Increment(ref sends);
                sendStarted.TrySetResult();
                return Task.FromResult<string?>("__cdp_pending__");
            }
            if (script.Contains("hasOwnProperty.call(bridge.replies"))
                return Task.FromResult<string?>(null);
            return Task.FromResult<string?>("loaded");
        });
        var bridge = service.Bridges[0];
        await bridge.InjectDebugScriptAsync();
        Assert.True(bridge.IsReady);

        var command = bridge.SendCdpCommandAsync("""{"id":5,"method":"Runtime.evaluate","params":{"expression":"1"}}""");
        await sendStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        service.StartNavigation();
        bridge.CompleteNavigation();
        await bridge.InjectDebugScriptAsync().WaitAsync(TimeSpan.FromSeconds(5));

        var reply = await command.WaitAsync(TimeSpan.FromSeconds(5));
        using var doc = System.Text.Json.JsonDocument.Parse(reply);
        Assert.Equal(5, doc.RootElement.GetProperty("id").GetInt32());
        Assert.Contains("navigated", doc.RootElement.GetProperty("error").GetProperty("message").GetString());
        Assert.Equal(1, sends);
        Assert.True(bridge.IsReady);
    }

    [Fact]
    public async Task Navigation_QueuedSendIsNotExecutedOnTheReplacementDocument()
    {
        var sends = 0;
        using var service = new TestService(script =>
        {
            if (script.Contains("__cdp_pending__"))
            {
                Interlocked.Increment(ref sends);
                return Task.FromResult<string?>("__cdp_pending__");
            }
            if (script.Contains("hasOwnProperty.call(bridge.replies"))
                return Task.FromResult<string?>(null);
            return Task.FromResult<string?>("loaded");
        });
        var bridge = service.Bridges[0];
        await bridge.InjectDebugScriptAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.DispatchGate = release;

        var command = bridge.SendCdpCommandAsync("""{"id":6,"method":"Runtime.evaluate","params":{"expression":"1"}}""");
        await service.DispatchEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        service.StartNavigation();
        bridge.CompleteNavigation();
        await bridge.InjectDebugScriptAsync().WaitAsync(TimeSpan.FromSeconds(5));
        release.SetResult();

        var reply = await command.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("navigated", reply);
        Assert.Contains("\"id\":6", reply);
        Assert.Equal(0, sends);
        Assert.True(bridge.IsReady);
    }

    private sealed class TestService : BlazorWebViewDebugServiceBase
    {
        internal TestService(Func<string, Task<string?>> evaluate)
            => AddWebViewBridge(evaluate, () => { }, _ => { });

        internal void StartNavigation() => BeginBridgeNavigation(0);

        internal TaskCompletionSource? DispatchGate;
        internal readonly TaskCompletionSource DispatchEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<T> RunOnMainThreadAsync<T>(Func<Task<T>> func)
        {
            if (Interlocked.Exchange(ref DispatchGate, null) is { } gate)
            {
                DispatchEntered.TrySetResult();
                await gate.Task;
            }
            return await func();
        }

        public override void ConfigureHandler() { }
    }

    [Fact]
    public void NavigationTracker_AttachedMidNavigation_ReinitializesEveryCompletionUntilAStartIsTracked()
    {
        var tracker = new BridgeNavigationTracker();

        // start A, start B, attach, complete A, complete B: B owns the final document, so it must still reinitialize.
        Assert.Equal(BridgeNavigationOutcome.RestartAndReinitialize, tracker.Completed(1));
        Assert.Equal(BridgeNavigationOutcome.RestartAndReinitialize, tracker.Completed(2));

        tracker.Started(3);
        Assert.Equal(BridgeNavigationOutcome.Ignore, tracker.Completed(2));
        Assert.Equal(BridgeNavigationOutcome.Reinitialize, tracker.Completed(3));
    }

    [Fact]
    public void NavigationTracker_IgnoresCompletionOfSupersededNavigation()
    {
        var tracker = new BridgeNavigationTracker();
        tracker.Started(1);
        tracker.Started(2);

        Assert.Equal(BridgeNavigationOutcome.Ignore, tracker.Completed(1));
        Assert.Equal(BridgeNavigationOutcome.Reinitialize, tracker.Completed(2));
    }

    [Fact]
    public void NavigationTracker_ReadinessFollowsTheDisplayedDocument()
    {
        var tracker = new BridgeNavigationTracker();

        // Network failure: the browser error page replaces the document.
        tracker.Started(3);
        tracker.ContentLoading(isErrorPage: true);
        Assert.Equal(BridgeNavigationOutcome.Unavailable, tracker.Completed(3));

        // A cancelled navigation commits no content, so the error page is still displayed.
        tracker.Started(4);
        Assert.Equal(BridgeNavigationOutcome.Unavailable, tracker.Completed(4));

        // An app-served page (even with an HTTP error status) is a real document.
        tracker.Started(5);
        tracker.ContentLoading(isErrorPage: false);
        Assert.Equal(BridgeNavigationOutcome.Reinitialize, tracker.Completed(5));

        // A cancelled navigation (e.g. an external link) keeps that usable document.
        tracker.Started(6);
        Assert.Equal(BridgeNavigationOutcome.Reinitialize, tracker.Completed(6));
    }

    [Fact]
    public void NavigationTracker_ErrorPageWhileUntracked_IsUnavailable()
    {
        var tracker = new BridgeNavigationTracker();
        tracker.ContentLoading(isErrorPage: true);

        Assert.Equal(BridgeNavigationOutcome.Unavailable, tracker.Completed(1));
    }
}