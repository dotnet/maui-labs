using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Microsoft.Maui.Controls;
using WebKit;

namespace MacOS.RuntimeTests.Scenarios.HybridWebView;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("hybrid-web-view", 1, context => new HybridWebViewScenario().CreateDelegate(context),
            ExpectedAssertions: 11));
}

sealed class HybridWebViewScenario : MauiRuntimeScenario
{
    readonly ContentPage _page = new();

    public override Window CreateWindow(IActivationState? activationState) => new(_page);

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        var view = new Microsoft.Maui.Controls.HybridWebView { HybridRoot = "hybrid-test", DefaultFile = "start.html" };
        var ready = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var foreignRaw = false;
        view.RawMessageReceived += (_, args) =>
        {
            if (args.Message?.StartsWith("ready:", StringComparison.Ordinal) == true)
                ready.TrySetResult(args.Message);
            if (args.Message?.StartsWith("reply:", StringComparison.Ordinal) == true)
                reply.TrySetResult(args.Message);
            foreignRaw |= args.Message == "foreign";
        };
        var target = new BridgeTarget();
#if NET11_0_OR_GREATER
        view.SetInvokeJavaScriptTarget(target, BridgeJson.Default);
#else
        view.SetInvokeJavaScriptTarget(target);
#endif

        try
        {
            _page.Content = view;
        }
        catch (NotImplementedException ex) when (ex.StackTrace?.Contains(
            "Microsoft.Maui.Handlers.HybridWebViewHandler.CreatePlatformView", StringComparison.Ordinal) == true)
        {
            evidence.Assert(true, "Without AppKit registration, the default MAUI handler cannot create its platform view.");
            evidence.BaselineFailure("hybrid-web-view.missing-platform-handler",
                "BASELINE_HYBRID_WEBVIEW: the default handler throws in CreatePlatformView.");
            return;
        }
        evidence.Assert(view.Handler?.PlatformView is WKWebView, "Ordinary HybridWebView resolves to an AppKit WKWebView.");
        evidence.Assert(await ready.Task.WaitAsync(TimeSpan.FromSeconds(15)) == "ready:rgb(24, 55, 96)",
            "The custom root and default page load along with packaged CSS and the MAUI bridge; JS sends a raw message.");

        const string payload = "first|second\n✨ %";
        view.SendRawMessage(payload);
        evidence.Assert(await reply.Task.WaitAsync(TimeSpan.FromSeconds(10)) == $"reply:{payload}",
            "Raw messages round trip without losing punctuation, Unicode or newlines.");

        evidence.Assert(await view.EvaluateJavaScriptAsync("document.title") == "AppKit hybrid fixture",
            "EvaluateJavaScriptAsync returns the script result.");
        evidence.Assert(await Invoke(view, "callDotNet", "sample") == "dotnet:sample",
            "JavaScript fetch invokes the configured .NET target and deserializes its result.");
        evidence.Assert(await Invoke(view, "echoAsync", "sample") == "js:sample",
            ".NET InvokeJavaScriptAsync awaits and deserializes an async JS function.");

        var expected = Enumerable.Range(0, 8).Select(i => $"item-{i}").ToArray();
        var concurrent = await Task.WhenAll(expected.Select(value => Invoke(view, "callDotNet", value)));
        evidence.Assert(concurrent.SequenceEqual(expected.Select(value => $"dotnet:{value}")),
            "Concurrent invocations are correlated with their own results.");
        evidence.Assert(await Invoke(view, "probeForeignFrame", "ignored") == "blocked",
            "A cross-origin iframe cannot invoke the .NET target.");
        evidence.Assert(target.ForeignCalls == 0, "The foreign iframe did not execute managed code.");
        evidence.Assert(!foreignRaw, "The foreign iframe cannot deliver a raw message.");
        evidence.Assert(await Invoke(view, "probeInvokeRoute", "ignored") == "405|403",
            "The invoke endpoint rejects non-POST requests and POSTs without the MAUI marker.");
        evidence.Pass("packaged-page-and-bridge");
    }

    static Task<string?> Invoke(Microsoft.Maui.Controls.HybridWebView view, string method, string value) =>
        view.InvokeJavaScriptAsync(method, BridgeJson.Default.String, [value], [BridgeJson.Default.String])
            .WaitAsync(TimeSpan.FromSeconds(15));
}

public sealed class BridgeTarget
{
    public int ForeignCalls { get; private set; }

    public async Task<string> Echo(string value)
    {
        if (value == "foreign")
            ForeignCalls++;
        await Task.Delay((value.Length + value[^1]) % 5 * 10);
        return $"dotnet:{value}";
    }
}

[JsonSerializable(typeof(string))]
partial class BridgeJson : JsonSerializerContext;
