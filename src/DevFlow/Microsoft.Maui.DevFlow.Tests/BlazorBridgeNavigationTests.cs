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

    private sealed class TestService : BlazorWebViewDebugServiceBase
    {
        internal TestService(Func<string, Task<string?>> evaluate)
            => AddWebViewBridge(evaluate, () => { }, _ => { });

        internal void StartNavigation() => BeginBridgeNavigation(0);

        public override void ConfigureHandler() { }
    }
}
