using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.WebViewAppPackage;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("web-view-app-package", 4, context => new WebViewAppPackageScenario().CreateDelegate(context),
            ExpectedAssertions: 10));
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
        var unencoded = await LoadAsync(new UrlWebViewSource { Url = "webapp/index.html?q=a b&r=%41#x y" },
            "location.search + '|' + location.hash + '|' + document.title");
        evidence.Assert(unencoded == "?q=a%20b&r=%41|#x%20y|App package page",
            $"Characters a URL cannot hold as is, such as spaces, are encoded and escapes are kept; got '{unencoded}'.",
            "web-view-app-package.unencoded-query");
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
        var rootBase = await LoadAsync(new HtmlWebViewSource
        {
            Html = "<html><head><link rel='stylesheet' href='webapp/style.css'></head><body><p id='box'>Inline</p></body></html>",
            BaseUrl = "."
        }, "getComputedStyle(document.getElementById('box')).color");
        evidence.Assert(rootBase == "rgb(1, 2, 3)",
            $"A BaseUrl naming the package folder itself resolves there; got '{rootBase}'.",
            "web-view-app-package.html-root-base");
        evidence.Pass("html-base-url");

        // A page based in the package can show its files (style sheets, images, scripts) but, as on iOS, WebKit gives
        // every file URL its own origin, so its script cannot read them. BaseUrl about:blank gives it no package access.
        const string Isolated = "<html><head><link rel='stylesheet' href='webapp/style.css'></head><body><p id='box'>Inline</p></body></html>";
        await LoadAsync(new HtmlWebViewSource { Html = Isolated },
            "window.fetchResult = 'pending'; fetch('webapp/style.css').then(r => r.text()).then(" +
            "t => window.fetchResult = 'read ' + t.length, e => window.fetchResult = 'blocked'); 'started'");
        var fetched = "pending";
        for (var i = 0; i < 100 && fetched == "pending"; i++)
        {
            await Task.Delay(50);
            fetched = await _web.EvaluateJavaScriptAsync("window.fetchResult") ?? "null";
        }
        var requested = await _web.EvaluateJavaScriptAsync(
            "(function () { var x = new XMLHttpRequest(); try { x.open('GET', 'webapp/style.css', false); x.send(); " +
            "return x.responseText.length > 0 ? 'read' : 'blocked'; } catch (e) { return 'blocked'; } })()") ?? "null";
        evidence.Assert(fetched == "blocked" && requested == "blocked",
            $"Script in a page without a BaseUrl cannot read package files; fetch '{fetched}', XMLHttpRequest '{requested}'.",
            "web-view-app-package.html-script-isolation");

        // The same absolute package URL styles a page based in the package, and not one based at about:blank.
        var absoluteStyle = new Uri(Path.Combine(Foundation.NSBundle.MainBundle.ResourcePath!, "webapp", "style.css")).AbsoluteUri;
        var absolute = "<html><head><link rel='stylesheet' href='" + absoluteStyle + "'></head><body><p id='box'>Inline</p></body></html>";
        const string Style = "document.baseURI + '|' + getComputedStyle(document.getElementById('box')).color";
        var packaged = await LoadAsync(new HtmlWebViewSource { Html = absolute }, Style);
        var blank = await LoadAsync(new HtmlWebViewSource { Html = absolute, BaseUrl = "about:blank" }, Style);
        evidence.Assert(packaged.EndsWith("|rgb(1, 2, 3)") && blank == "about:blank|rgb(0, 0, 0)",
            $"BaseUrl about:blank keeps a page away from the package, even by absolute URL; in the package '{packaged}', about:blank '{blank}'.",
            "web-view-app-package.html-about-blank");
        evidence.Pass("html-isolation");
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
