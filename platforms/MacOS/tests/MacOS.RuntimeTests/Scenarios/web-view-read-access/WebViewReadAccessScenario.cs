using System.Runtime.CompilerServices;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.MacOS.Hosting;
using Microsoft.Maui.Platforms.MacOS.Platform;
using Microsoft.Maui.Storage;

namespace MacOS.RuntimeTests.Scenarios.WebViewReadAccess;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("web-view-read-access", 4, context => new WebViewReadAccessScenario().CreateDelegate(context),
            ExpectedAssertions: 15));
}

/// <summary>
/// A directory added with ConfigureMacOSWebView lets a file URL inside it load, with read access to that directory and
/// nothing beyond it. Folders shared with other apps are refused when added and again when a link is retargeted to one.
/// The folders are in the user's Caches folder, not the temporary folder, which WebKit's content process can always read.
/// </summary>
sealed class WebViewReadAccessScenario : MauiRuntimeScenario
{
    const string Colors = "['own','up','out'].map(i => i + '=' + getComputedStyle(document.getElementById(i)).color).join(' ')";
    const string Body = "<body><p id='own'>own folder (red when readable)</p><p id='up'>whole directory (green when readable)</p><p id='out'>next to the directory (blue would be a leak)</p></body>";

    readonly string _base = Path.Combine(
        NSSearchPath.GetDirectories(NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User)[0],
        "com.microsoft.maui.appkit.runtimetests", "web-view-read-access-" + Guid.NewGuid().ToString("N"));

    WebView _web = null!;
    string Web => Path.Combine(_base, "web");
    string Outside => Path.Combine(_base, "outside");
    string Link => Path.Combine(_base, "link");
    string Linked => Path.Combine(_base, "linked");
    const string DataSystemLibrary = "/System/Volumes/Data/System/Library";

    // A text file WebKit displays, of the sealed system volume's /System/Library, which the Data folder does not hold.
    static string? FindSystemFile() => new[] { "*.txt", "*.html" }
        .SelectMany(pattern => Directory.EnumerateFiles("/System/Library", pattern,
            new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true }))
        .FirstOrDefault(file => !File.Exists("/System/Volumes/Data" + file));

    static string Url(string path) => new Uri(path).AbsoluteUri;

    protected override void Prepare(RuntimeTestContext context)
    {
        Directory.CreateDirectory(Path.Combine(Web, "sub"));
        Directory.CreateDirectory(Outside);
        Directory.CreateDirectory(Linked);
        var outsideCss = Url(Path.Combine(Outside, "outside.css"));
        File.WriteAllText(Path.Combine(Web, "style.css"), "#own { color: rgb(200, 30, 30); } #up { color: rgb(30, 140, 30); }");
        File.WriteAllText(Path.Combine(Web, "page.html"),
            $"<html><head><title>Web page</title><link rel='stylesheet' href='style.css'><link rel='stylesheet' href='{outsideCss}'></head>{Body}</html>");
        File.WriteAllText(Path.Combine(Web, "sub", "page.html"),
            $"<html><head><title>Sub page</title><link rel='stylesheet' href='../style.css'><link rel='stylesheet' href='{outsideCss}'></head>{Body}</html>");
        File.WriteAllText(Path.Combine(Outside, "outside.css"), "#out { color: rgb(30, 30, 200); }");
        File.WriteAllText(Path.Combine(Outside, "page.html"), "<html><head><title>Outside page</title></head><body></body></html>");
        File.WriteAllText(Path.Combine(Linked, "page.html"), "<html><head><title>Linked page</title></head><body></body></html>");
        File.CreateSymbolicLink(Path.Combine(Web, "escape"), Outside);
        File.CreateSymbolicLink(Link, Linked);
    }

    public override void Configure(MauiAppBuilder builder)
    {
        builder.ConfigureMacOSWebView(o => o.AddReadAccessDirectory(Web));
        builder.ConfigureMacOSWebView(o => o.AddReadAccessDirectory(Link));
        // A folder of the Data volume that is not what /System/Library leads to, though both end in System/Library.
        builder.ConfigureMacOSWebView(o => o.AddReadAccessDirectory(DataSystemLibrary));
    }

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

    static string? Rejection(Action add)
    {
        try
        {
            add();
            return null;
        }
        catch (Exception ex)
        {
            return ex.GetType().Name;
        }
    }

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(100);
        }

        try
        {
            await RunCasesAsync(evidence, window);
        }
        finally
        {
            Directory.Delete(_base, true);
        }
    }

    async Task RunCasesAsync(RuntimeTestContext evidence, Window window)
    {
        var pages = new Dictionary<string, string>();

        // Before any file page has loaded in this view: a base URL in the directory is kept, with no read access to it.
        var htmlBase = await LoadAsync(new HtmlWebViewSource
        {
            Html = $"<html><head><link rel='stylesheet' href='style.css'></head>{Body}</html>",
            BaseUrl = Url(Web + "/")
        }, "document.baseURI + '|' + " + Colors);
        pages["htmlBase"] = htmlBase;
        evidence.Assert(htmlBase == Url(Web + "/") + "|own=rgb(0, 0, 0) up=rgb(0, 0, 0) out=rgb(0, 0, 0)",
            $"An HtmlWebViewSource based in a read access directory keeps its base but gets no read access; got '{htmlBase}'.",
            "web-view-read-access.html-base");
        evidence.Pass("html-base");

        var page = await LoadAsync(new UrlWebViewSource { Url = Url(Path.Combine(Web, "page.html")) + "?q=1#top" },
            "document.title + '|' + location.search + '|' + location.hash + '|' + " + Colors);
        pages["page"] = page;
        evidence.WriteJson("pages.json", pages);
        if (page == "failure")
        {
            evidence.Assert(true, "Unfixed AppKit refuses a file URL in a read access directory the app added.");
            evidence.BaselineFailure("web-view-read-access.allowed-file",
                "BASELINE_READ_ACCESS: a file URL in a read access directory did not load.");
            return;
        }

        evidence.Assert(page == "Web page|?q=1|#top|own=rgb(200, 30, 30) up=rgb(30, 140, 30) out=rgb(0, 0, 0)",
            $"A file URL in a read access directory loads with its query and fragment and reads its folder, but not the one next to it; got '{page}'.",
            "web-view-read-access.page");
        evidence.Capture((AppKit.NSWindow)window.Handler!.PlatformView!, "page.png");
        var sub = await LoadAsync(new UrlWebViewSource { Url = Url(Path.Combine(Web, "sub", "page.html")) }, "document.title + '|' + " + Colors);
        pages["sub"] = sub;
        evidence.Assert(sub == "Sub page|own=rgb(200, 30, 30) up=rgb(30, 140, 30) out=rgb(0, 0, 0)",
            $"A page in a subfolder reads the whole directory, not only its own folder; got '{sub}'.",
            "web-view-read-access.subfolder");
        var linked = await LoadAsync(new UrlWebViewSource { Url = Url(Path.Combine(Linked, "page.html")) }, "document.title");
        pages["linked"] = linked;
        evidence.Assert(linked == "Linked page",
            $"A directory added through a symbolic link allows the files of its target; got '{linked}'.",
            "web-view-read-access.linked");
        // The same file spelled through the Data volume's firmlink is the same file of the directory.
        var dataVolume = await LoadAsync(new UrlWebViewSource { Url = Url("/System/Volumes/Data" + Path.Combine(Web, "page.html")) }, "document.title");
        pages["dataVolume"] = dataVolume;
        evidence.Assert(dataVolume == "Web page",
            $"A file URL spelled through /System/Volumes/Data loads like its firmlinked path; got '{dataVolume}'.",
            "web-view-read-access.data-volume");
        evidence.Pass("allowed-files");

        var outside = await LoadAsync(new UrlWebViewSource { Url = Url(Path.Combine(Outside, "page.html")) }, "document.title");
        var escaped = await LoadAsync(new UrlWebViewSource { Url = Url(Path.Combine(Web, "escape", "page.html")) }, "document.title");
        var relative = await LoadAsync(new UrlWebViewSource { Url = "page.html" }, "document.title");
        pages["outside"] = outside;
        pages["escaped"] = escaped;
        pages["relative"] = relative;
        evidence.Assert(outside == "failure", $"A file URL next to the directory does not load; got '{outside}'.",
            "web-view-read-access.outside");
        evidence.Assert(escaped == "failure",
            $"A symbolic link inside the directory does not lead out of it; got '{escaped}'.", "web-view-read-access.escaped");
        evidence.Assert(relative == "failure",
            $"A relative Source is still only looked up in the app package; got '{relative}'.", "web-view-read-access.relative");

        // The added link now points at the user's Caches folder, which contains the outside page.
        File.Delete(Link);
        File.CreateSymbolicLink(Link, NSSearchPath.GetDirectories(NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User)[0]);
        var retargeted = await LoadAsync(new UrlWebViewSource { Url = Url(Path.Combine(Outside, "page.html")) }, "document.title");
        pages["retargeted"] = retargeted;
        evidence.Assert(retargeted == "failure",
            $"A directory link retargeted to the Caches folder is refused when loading; got '{retargeted}'.",
            "web-view-read-access.retargeted");
        var systemPath = FindSystemFile();
        var systemFile = systemPath == null ? "no system file" : await LoadAsync(new UrlWebViewSource { Url = Url(systemPath) }, "document.body.innerText.length > 0");
        pages["systemFile"] = systemPath + ": " + systemFile;
        evidence.Assert(systemFile == "failure" && Directory.Exists(DataSystemLibrary),
            $"A Data volume folder is not taken for a different folder with the same path at the root; {systemPath} got '{systemFile}'.",
            "web-view-read-access.data-volume-distinct");
        evidence.Assert(File.Exists(Path.Combine(Outside, "outside.css")),
            "The outside style sheet and page exist, so the checks above prove access was withheld.", "web-view-read-access.premise");
        evidence.Pass("refused-files");

        var options = window.Handler!.MauiContext!.Services.GetRequiredService<MacOSWebViewOptions>();
        evidence.Assert(options.ReadAccessDirectories.SequenceEqual([Web, Link, DataSystemLibrary]),
            $"Both ConfigureMacOSWebView calls added their directory; got '{string.Join(", ", options.ReadAccessDirectories)}'.",
            "web-view-read-access.composed");
        evidence.Assert(Rejection(() => options.AddReadAccessDirectory(Path.Combine(_base, "late"))) == nameof(InvalidOperationException),
            "The options are fixed once the app is built.", "web-view-read-access.frozen");
        var rejected = new Dictionary<string, string?>
        {
            ["cache"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory(FileSystem.CacheDirectory)),
            ["appData"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory(FileSystem.AppDataDirectory)),
            ["temp"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory(Path.GetTempPath())),
            ["home"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))),
            ["users"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory("/Users")),
            ["dataVolume"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory("/System/Volumes/Data")),
            ["dataVolumeHome"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory(
                "/System/Volumes/Data" + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))),
            ["dataVolumeCache"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory("/System/Volumes/Data" + FileSystem.CacheDirectory)),
            ["system"] = Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory("/System")),
        };
        evidence.WriteJson("rejected.json", rejected);
        evidence.Assert(rejected.Values.All(v => v == nameof(ArgumentException)),
            $"FileSystem.CacheDirectory, AppDataDirectory, the temporary and home folders, /Users and their /System/Volumes/Data spellings are refused; got {string.Join(", ", rejected.Select(r => r.Key + "=" + r.Value))}.",
            "web-view-read-access.protected");
        evidence.Assert(Rejection(() => new MacOSWebViewOptions().AddReadAccessDirectory(Path.Combine(FileSystem.CacheDirectory, "MyApp", "web"))) == null,
            "A folder of the app's own inside the Caches folder is accepted.", "web-view-read-access.app-folder");
        evidence.Pass("options");
        evidence.WriteJson("pages.json", pages);
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _web = new WebView { HeightRequest = 240 };
        return new(new ContentPage { Content = _web })
        {
            Title = "AppKit WebView read access",
            Width = 520,
            Height = 360
        };
    }
}
