using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.WebViewAppPackage;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("web-view-app-package", 3, context => new WebViewAppPackageScenario().CreateDelegate(context),
            ExpectedAssertions: 6));
}

/// <summary>
/// A relative Source such as webapp/index.html was handed to WKWebView as a URL, so a page packaged with the app (in
/// the bundle's Resources, where MauiAsset files go) never loaded. Like .NET MAUI's other Apple backends, the handler
/// loads it from the app package, with read access to the package so the page's own links and style sheet work, and a
/// page from an HtmlWebViewSource without a BaseUrl resolves its relative links against the package.
/// </summary>
sealed class WebViewAppPackageScenario : MauiRuntimeScenario
{
    WebView _web = null!;

    async Task<string> LoadAsync(WebViewSource source, string script)
    {
        var navigated = new TaskCompletionSource<WebNavigationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNavigated(object? sender, WebNavigatedEventArgs e) => navigated.TrySetResult(e.Result);
        _web.Navigated += OnNavigated;
        try
        {
            _web.Source = source;
            var finished = await Task.WhenAny(navigated.Task, Task.Delay(TimeSpan.FromSeconds(20)));
            if (finished != navigated.Task)
                return "timeout";
            if (await navigated.Task != WebNavigationResult.Success)
                return "failure";
        }
        finally
        {
            _web.Navigated -= OnNavigated;
        }

        // style sheets and the like finish a moment after the document
        await Task.Delay(300);
        return await _web.EvaluateJavaScriptAsync(script) ?? "null";
    }

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(100);
        }

        const string Probe = "document.title + '|' + getComputedStyle(document.getElementById('box')).color";
        var relative = await LoadAsync(new UrlWebViewSource { Url = "webapp/index.html" }, Probe);
        evidence.WriteJson("pages.json", new { relative });
        if (relative is "timeout" or "failure" or "null")
        {
            evidence.Assert(true, $"Unfixed AppKit cannot load a relative app package path: {relative}.");
            evidence.BaselineFailure("web-view-app-package.relative-source",
                "BASELINE_WEBVIEW: a relative Source did not load from the app package.");
            return;
        }

        evidence.Assert(relative.StartsWith("App package page|"),
            $"A relative Source loads the page from the app package; got '{relative}'.",
            "web-view-app-package.page");
        evidence.Assert(relative.EndsWith("rgb(1, 2, 3)"),
            $"The page's style sheet loads too, so the package is readable; got '{relative}'.",
            "web-view-app-package.stylesheet");
        evidence.Pass("relative-source");

        var link = await LoadAsync(new UrlWebViewSource { Url = "webapp/index.html" },
            "document.getElementById('next').href");
        evidence.Assert(link.StartsWith("file://") && link.EndsWith("/webapp/next.html"),
            $"Its relative links resolve inside the app package; got '{link}'.",
            "web-view-app-package.link");

        var query = await LoadAsync(new UrlWebViewSource { Url = "webapp/index.html?q=1#intro" },
            "location.search + '|' + location.hash + '|' + document.title");
        evidence.Assert(query == "?q=1|#intro|App package page",
            $"A query and a fragment are looked up as part of the URL, not the file name; got '{query}'.",
            "web-view-app-package.query-fragment");
        evidence.Pass("links");

        var html = await LoadAsync(new HtmlWebViewSource
        {
            Html = "<html><head><link rel='stylesheet' href='webapp/style.css'></head><body><p id='box'>Inline</p></body></html>"
        }, "getComputedStyle(document.getElementById('box')).color");
        evidence.Assert(html == "rgb(1, 2, 3)",
            $"An HtmlWebViewSource without a BaseUrl resolves relative files against the app package; got '{html}'.",
            "web-view-app-package.html-default-base");
        var withBase = await LoadAsync(new HtmlWebViewSource
        {
            Html = "<html><head><link rel='stylesheet' href='style.css'></head><body><p id='box'>Inline</p></body></html>",
            BaseUrl = "webapp"
        }, "getComputedStyle(document.getElementById('box')).color");
        evidence.Assert(withBase == "rgb(1, 2, 3)",
            $"A relative BaseUrl is resolved in the app package; got '{withBase}'.",
            "web-view-app-package.html-relative-base");
        evidence.Pass("html-base-url");
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _web = new WebView { HeightRequest = 240 };
        return new(new ContentPage { Content = _web })
        {
            Title = "AppKit WebView app package",
            Width = 520,
            Height = 360
        };
    }
}
