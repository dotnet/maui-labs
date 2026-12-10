using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.WebViewFileAccess;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("web-view-file-access", 3, context => new WebViewFileAccessScenario().CreateDelegate(context),
            ExpectedAssertions: 8));
}

/// <summary>
/// A WebView loads files from the app package, and only from it: a path is resolved with symbolic links followed and has
/// to stay inside the bundle's Resources folder, and a file outside the package does not load, since WebKit would expose its
/// whole folder to the page. A base URL that does not resolve is not read as a path of the working folder.
/// </summary>
sealed class WebViewFileAccessScenario : MauiRuntimeScenario
{
    const string Probe = "getComputedStyle(document.getElementById('box')).color";

    WebView _web = null!;
    string _outside = null!;

    async Task<string> LoadAsync(WebViewSource source, string script)
    {
        var navigated = new TaskCompletionSource<WebNavigationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNavigated(object? sender, WebNavigatedEventArgs e) => navigated.TrySetResult(e.Result);
        _web.Navigated += OnNavigated;
        try
        {
            _web.Source = source;
            if (await Task.WhenAny(navigated.Task, Task.Delay(TimeSpan.FromSeconds(20))) != navigated.Task)
                return "timeout";
            if (await navigated.Task != WebNavigationResult.Success)
                return "failure";
        }
        finally
        {
            _web.Navigated -= OnNavigated;
        }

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

        // A page and a style sheet outside the app package, reachable from it through a symbolic link.
        // Under the temporary folder, which WebKit's content process may read without being granted access (hosted
        // runners do not allow reading the user's folders, which hides a leak), so only the app can withhold it.
        _outside = Path.Combine(Path.GetTempPath(), "appkit-web-view-file-access-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_outside, "page.html"),
            "<html><head><title>Outside page</title><link rel='stylesheet' href='style.css'></head><body><p id='box'>Outside</p></body></html>");
        File.WriteAllText(Path.Combine(_outside, "style.css"), "#box { color: rgb(4, 5, 6); }");
        var resources = Foundation.NSBundle.MainBundle.ResourcePath
            ?? throw new InvalidOperationException("The running app has no resource directory.");
        Directory.CreateDirectory(resources);
        var link = Path.Combine(resources, "escape");
        if (Directory.Exists(link) || File.Exists(link))
            File.Delete(link);
        File.CreateSymbolicLink(link, _outside);
        var inPackage = Path.Combine(resources, "fileaccess");
        Directory.CreateDirectory(inPackage);
        File.WriteAllText(Path.Combine(inPackage, "page.html"),
            "<html><head><title>In package</title><link rel='stylesheet' href='style.css'></head><body><p id='box'>In</p></body></html>");
        File.WriteAllText(Path.Combine(inPackage, "style.css"), "#box { color: rgb(7, 8, 9); }");

        var escaped = await LoadAsync(new UrlWebViewSource { Url = "escape/page.html" }, "document.title");
        evidence.WriteJson("pages.json", new { escaped });
        if (escaped == "Outside page")
        {
            evidence.Assert(true, "Unfixed AppKit follows a symbolic link out of the app package.");
            evidence.BaselineFailure("web-view-file-access.symlink-escape",
                "BASELINE_FILES: a path through a symbolic link left the app package.");
            return;
        }

        evidence.Assert(escaped == "failure",
            $"A symbolic link out of the app package does not resolve; got '{escaped}'.",
            "web-view-file-access.symlink");
        var parent = await LoadAsync(new UrlWebViewSource { Url = "../Info.plist" }, "document.title");
        evidence.Assert(parent == "failure",
            $"A path with .. cannot leave the app package; got '{parent}'.",
            "web-view-file-access.parent");
        evidence.Pass("package-escape");

        var outsideUrl = new Uri(Path.Combine(_outside, "page.html")).AbsoluteUri;
        var external = await LoadAsync(new UrlWebViewSource { Url = outsideUrl + "?q=2#top" }, "document.title");
        if (external == "Outside page")
        {
            evidence.Assert(true, "Unfixed AppKit loads a file outside the app package and exposes its whole folder.");
            evidence.BaselineFailure("web-view-file-access.external-file",
                "BASELINE_FILES: a file URL outside the app package was loaded.");
            return;
        }

        evidence.Assert(external == "failure",
            $"A file URL outside the package does not load; got '{external}'.",
            "web-view-file-access.external");
        var inside = await LoadAsync(new UrlWebViewSource { Url = new Uri(Path.Combine(resources, "fileaccess", "page.html")).AbsoluteUri + "?q=2#top" },
            "document.title + '|' + location.search + '|' + location.hash + '|' + " + Probe);
        evidence.Assert(inside == "In package|?q=2|#top|rgb(7, 8, 9)",
            $"A file URL in the package loads with its query and fragment and can read its style sheet; got '{inside}'.",
            "web-view-file-access.inside");
        evidence.Pass("file-urls");

        var missing = await LoadAsync(new HtmlWebViewSource { Html = "<html><body><p id='box'>x</p></body></html>", BaseUrl = "does/not/exist" },
            "document.baseURI");
        evidence.Assert(missing == "about:blank",
            $"A relative base URL that is not in the package is not read as a path of the working folder; got '{missing}'.",
            "web-view-file-access.missing-base");
        var outsideBase = await LoadAsync(new HtmlWebViewSource
        {
            Html = "<html><head><link rel='stylesheet' href='style.css'></head><body><p id='box'>x</p></body></html>",
            BaseUrl = new Uri(_outside + "/").AbsoluteUri
        }, Probe);
        evidence.Assert(outsideBase == "rgb(0, 0, 0)",
            $"A file base URL outside the package gives the page no access to its folder; got '{outsideBase}'.",
            "web-view-file-access.outside-base");
        var escapedBase = await LoadAsync(new HtmlWebViewSource
        {
            Html = "<html><head><link rel='stylesheet' href='style.css'></head><body><p id='box'>x</p></body></html>",
            BaseUrl = "escape"
        }, Probe);
        evidence.Assert(escapedBase == "rgb(0, 0, 0)",
            $"A relative base URL through a symbolic link does not reach the outside folder; got '{escapedBase}'.",
            "web-view-file-access.escaped-base");
        evidence.Assert(File.Exists(Path.Combine(_outside, "style.css")),
            "The outside style sheet exists, so the checks above prove access was withheld.",
            "web-view-file-access.premise");
        evidence.Pass("base-url");

        File.Delete(link);
        Directory.Delete(inPackage, true);
        Directory.Delete(_outside, true);
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _web = new WebView { HeightRequest = 240 };
        return new(new ContentPage { Content = _web })
        {
            Title = "AppKit WebView file access",
            Width = 520,
            Height = 360
        };
    }
}
