using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Foundation;
using Microsoft.Maui.Controls;
using WebKit;

namespace MacOS.RuntimeTests.Scenarios.HybridWebView;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("hybrid-web-view", 1, context => new HybridWebViewScenario().CreateDelegate(context),
            ExpectedAssertions: 31));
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
        var pendingStarted = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var frameRaw = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var foreignRaw = false;
        view.RawMessageReceived += (_, args) =>
        {
            if (args.Message?.StartsWith("ready:", StringComparison.Ordinal) == true)
                ready.TrySetResult(args.Message);
            if (args.Message?.StartsWith("reply:", StringComparison.Ordinal) == true)
                reply.TrySetResult(args.Message);
            if (args.Message == "pending:2")
                pendingStarted.TrySetResult(args.Message);
            if (args.Message == "frame:same-origin")
                frameRaw.TrySetResult(args.Message);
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

        const string unicode = "✨ 你好";
        var unicodeResults = new Dictionary<string, string?>();
        foreach (var method in new[] { "callDotNet", "echoAsync" })
        {
            try
            {
                unicodeResults[method] = await Invoke(view, method, unicode);
            }
            catch (Exception ex)
            {
                unicodeResults[method] = $"{ex.GetType().Name}: {ex.Message}";
            }
        }
        evidence.WriteJson("unicode-invocations.json", unicodeResults);
        evidence.Assert(unicodeResults["callDotNet"] == $"dotnet:{unicode}",
            "JavaScript invokes .NET with a non-Latin-1 argument and receives its exact Unicode result.");
        evidence.Assert(unicodeResults["echoAsync"] == $"js:{unicode}",
            ".NET invokes JavaScript and receives its exact non-Latin-1 return value.");

        var lexicalResults = new Dictionary<string, string?>();
        foreach (var method in new[] { "computeTotal", "api.add" })
        {
            try
            {
                lexicalResults[method] = await Invoke(view, method, "sample");
            }
            catch (Exception ex)
            {
                lexicalResults[method] = $"{ex.GetType().Name}: {ex.Message}";
            }
        }
        evidence.WriteJson("lexical-methods.json", lexicalResults);
        evidence.Assert(lexicalResults["computeTotal"] == "total:sample",
            "InvokeJavaScriptAsync resolves a top-level const function, not just window properties.");
        evidence.Assert(lexicalResults["api.add"] == "added:sample",
            "InvokeJavaScriptAsync resolves a method on a top-level const object.");

        var scriptFailure = await Failure(() => Invoke(view, "throwFromJavaScript", "ignored"));
        evidence.Assert(scriptFailure is InvalidOperationException { Message: "javascript fixture exploded" } &&
            scriptFailure.Data["JavaScriptErrorName"] as string == "TypeError",
            "A JavaScript exception reaches .NET with its message and error name.");
        evidence.Assert((await Invoke(view, "callThrowingDotNet", "ignored"))?.Contains(
            "dotnet fixture exploded", StringComparison.Ordinal) == true,
            "A .NET exception rejects the JavaScript InvokeDotNet promise with its message.");
        evidence.Assert(await Invoke(view, "returnNull", "ignored") == null,
            "A JavaScript null result becomes .NET null.");
        evidence.Assert(await Invoke(view, "returnUndefined", "ignored") == null,
            "A JavaScript undefined result becomes .NET null.");

        foreach (var method in new[] { "api['add']", "echoAsync);window.injected=true;//", "echoAsync\n", "" })
            evidence.Assert(await Failure(() => Invoke(view, method, "ignored")) is ArgumentException,
                $"A method name outside the identifier/dotted-path grammar is rejected: {method}");
        evidence.Assert(await view.EvaluateJavaScriptAsync("typeof window.injected") == "undefined",
            "An invalid method expression did not execute JavaScript.");

        var expected = Enumerable.Range(0, 8).Select(i => $"item-{i}").ToArray();
        var concurrent = await Task.WhenAll(expected.Select(value => Invoke(view, "callDotNet", value)));
        evidence.Assert(concurrent.SequenceEqual(expected.Select(value => $"dotnet:{value}")),
            "Concurrent invocations are correlated with their own results.");
        evidence.Assert(await Invoke(view, "probeForeignFrame", "ignored") == "blocked",
            "A cross-origin iframe cannot invoke the .NET target.");
        evidence.Assert(target.ForeignCalls == 0, "The foreign iframe did not execute managed code.");
        evidence.Assert(!foreignRaw, "The foreign iframe cannot deliver a raw message.");
        await view.EvaluateJavaScriptAsync("loadSameOriginFrame()");
        evidence.Assert(await Task.WhenAny(frameRaw.Task, Task.Delay(TimeSpan.FromSeconds(10))) == frameRaw.Task,
            "A same-origin app iframe delivers a raw message, as on iOS and Mac Catalyst.");
        evidence.Assert(await Invoke(view, "probeInvokeRoute", "ignored") == "405|403",
            "The invoke endpoint rejects non-POST requests and POSTs without the MAUI marker.");

        var native = (WKWebView)view.Handler!.PlatformView!;
        await CheckSchemeRequests(evidence, native, target);

        var pending = new[] { Invoke(view, "neverComplete", "one"), Invoke(view, "neverComplete", "two") };
        await pendingStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        view.Handler.DisconnectHandler();
        await Task.WhenAll(pending.Select(async task => await Failure(async () => await task)));
        evidence.Assert(pending.All(task => task.IsCanceled),
            "Disconnect cancels every in-flight JavaScript invoke after its promise has started.");
        evidence.Pass("packaged-page-and-bridge");
    }

    static async Task<Exception?> Failure(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    static async Task CheckSchemeRequests(RuntimeTestContext evidence, WKWebView webView, BridgeTarget target)
    {
        var scheme = webView.Configuration.GetUrlSchemeHandler("app")
            ?? throw new InvalidOperationException("The HybridWebView scheme handler is missing.");
        var resources = NSBundle.MainBundle.ResourcePath!;
        var outside = Path.Combine(resources, "review-secret.txt");
        var link = Path.Combine(resources, "hybrid-test", "review-link.txt");
        File.WriteAllText(outside, "not part of HybridRoot");
        File.CreateSymbolicLink(link, outside);
        try
        {
            foreach (var path in new[] { "..%2freview-secret.txt", "%2e%2e%5creview-secret.txt", "review-link.txt" })
            {
                using var request = new NSUrlRequest(new NSUrl("app://0.0.0.1/" + path));
                using var task = new SchemeTask(request);
                scheme.StartUrlSchemeTask(webView, task);
                await task.Finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
                evidence.Assert(task.Status == 404 && task.Content.Length == 0,
                    $"A traversal or symlink outside HybridRoot is a bodyless 404: {path}");
            }
        }
        finally
        {
            File.Delete(link);
            File.Delete(outside);
        }

        // Call the actual registered scheme handler so CORS cannot short-circuit the Origin check.
        // The trusted Referer must not override an explicit foreign Origin.
        foreach (var origin in new[] { "https://foreign.invalid", "app://0.0.0.1" })
        {
            using var request = new NSMutableUrlRequest(new NSUrl("app://0.0.0.1/__hwvInvokeDotNet"))
            {
                HttpMethod = "POST",
                Body = NSData.FromString("""{"MethodName":"Echo","ParamValues":["\"foreign\""]}""")
            };
            request["Origin"] = origin;
            request["Referer"] = "app://0.0.0.1/";
            request["X-Maui-Invoke-Token"] = "HybridWebView";
            using var task = new SchemeTask(request);
            scheme.StartUrlSchemeTask(webView, task);
            await task.Finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var trusted = origin == "app://0.0.0.1";
            evidence.Assert(trusted
                ? task.Status == 200 && task.Content.Contains("dotnet:foreign", StringComparison.Ordinal) && target.ForeignCalls == 1
                : task.Status == 403 && task.Content.Length == 0 && target.ForeignCalls == 0,
                trusted ? "The identical POST with a trusted Origin reaches .NET and returns 200."
                    : "A foreign-Origin POST reaches the scheme handler but returns 403 without calling .NET.");
        }
    }

    static Task<string?> Invoke(Microsoft.Maui.Controls.HybridWebView view, string method, string value) =>
        view.InvokeJavaScriptAsync(method, BridgeJson.Default.String, [value], [BridgeJson.Default.String])
            .WaitAsync(TimeSpan.FromSeconds(15));
}

public sealed class BridgeTarget
{
    public int ForeignCalls { get; private set; }

    public string Throw() => throw new InvalidOperationException("dotnet fixture exploded");

    public async Task<string> Echo(string value)
    {
        if (value == "foreign")
            ForeignCalls++;
        await Task.Delay((value.Length + value[^1]) % 5 * 10);
        return $"dotnet:{value}";
    }
}

sealed class SchemeTask(NSUrlRequest request) : NSObject, IWKUrlSchemeTask
{
    public NSUrlRequest Request { get; } = request;
    public nint Status { get; private set; }
    public string Content { get; private set; } = "";
    public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void DidReceiveResponse(NSUrlResponse response) => Status = ((NSHttpUrlResponse)response).StatusCode;
    public void DidReceiveData(NSData data) => Content += System.Text.Encoding.UTF8.GetString(data.ToArray());
    public void DidFinish() => Finished.TrySetResult();
    public void DidFailWithError(NSError error) => Finished.TrySetException(new NSErrorException(error));
}

[JsonSerializable(typeof(string))]
partial class BridgeJson : JsonSerializerContext;
