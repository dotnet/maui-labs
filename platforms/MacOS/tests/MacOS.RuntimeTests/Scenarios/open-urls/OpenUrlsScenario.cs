using System.Runtime.CompilerServices;
using AppKit;
using Foundation;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.LifecycleEvents;
using Microsoft.Maui.Platforms.MacOS.Platform;
using ObjCRuntime;

namespace MacOS.RuntimeTests.Scenarios.OpenUrls;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("open-urls", 4, context => new OpenUrlsScenario().CreateDelegate(context),
            ExpectedAssertions: 12));
}

sealed class OpenUrlsScenario : MauiRuntimeScenario
{
    readonly List<Uri> _links = [];
    readonly List<string[]> _events = [];
    readonly List<string[]> _files = [];
    bool _forward = true;

    protected override NSApplicationDelegate CreateApplicationDelegate(RuntimeTestContext context) =>
        new FileAwareDelegate(this, context);

    public override void OnAppLinkRequestReceived(Uri uri) => _links.Add(uri);

    protected override void BeforeLaunching(NSApplicationDelegate applicationDelegate)
    {
        if (applicationDelegate.RespondsToSelector(new Selector("application:openURLs:")))
            applicationDelegate.OpenUrls(NSApplication.SharedApplication,
                [new NSUrl("file:///Users/Shared/Cold%20File.txt"), new NSUrl("mygallery://test/cold")]);
    }

    public override void Configure(MauiAppBuilder builder) =>
        builder.ConfigureLifecycleEvents(events => events.AddMacOS(mac => mac.OpenUrls((_, urls) =>
        {
            _events.Add(urls.Select(url => url.AbsoluteString!).ToArray());
            if (_forward)
            {
                foreach (var url in urls)
                {
                    if (Uri.TryCreate(url.AbsoluteString, UriKind.Absolute, out var uri))
                        Application.Current?.SendOnAppLinkRequestReceived(uri);
                }
            }
        })));

    public override Window CreateWindow(IActivationState? activationState) =>
        new(new ContentPage { Content = new Label { Text = "Open URLs" } });

    public override Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        var application = (MacOSMauiApplication)IPlatformApplication.Current!;
        var selector = new Selector("application:openURLs:");
        if (!application.RespondsToSelector(selector))
        {
            evidence.Assert(true, "AppKit does not expose the open URLs delegate callback.");
            evidence.BaselineFailure("open-urls.missing-delegate", "BASELINE_OPEN_URLS: AppKit does not handle application:openURLs:.");
            return Task.CompletedTask;
        }

        var coldEvents = _events.Select(urls => urls.ToArray()).ToArray();
        var coldLinks = _links.Select(uri => uri.AbsoluteUri).ToArray();
        var coldFiles = _files.Select(paths => paths.ToArray()).ToArray();
        _forward = false;
        application.OpenUrls(NSApplication.SharedApplication,
            [new NSUrl("file:///Users/Shared/Warm%20One.txt"), new NSUrl("mygallery://test/one"),
             new NSUrl("mygallery://test/two"), new NSUrl("file:///Users/Shared/Warm%20Two.txt")]);
        var warmEvents = _events.Select(urls => urls.ToArray()).ToArray();
        var warmLinks = _links.Select(uri => uri.AbsoluteUri).ToArray();
        var warmFiles = _files.Select(paths => paths.ToArray()).ToArray();
        _forward = true;
        application.OpenUrls(NSApplication.SharedApplication, [new NSUrl("mygallery://test/forwarded")]);
        var fileOnly = new FileOnlyDelegate();
        fileOnly.OpenUrls(NSApplication.SharedApplication,
            [new NSUrl("file:///Users/Shared/Single%20One.txt"), new NSUrl("file:///Users/Shared/Single%20Two.txt")]);
        evidence.WriteJson("delivery.json", new { coldEvents, coldLinks, coldFiles, warmEvents, warmLinks, warmFiles,
            events = _events, links = _links.Select(uri => uri.AbsoluteUri), singleFiles = fileOnly.Files });

        evidence.Assert(application.RespondsToSelector(new Selector("application:openFiles:")),
            "The application has an overridden OpenFiles callback.", "open-urls.open-files-selector");
        evidence.Assert(coldEvents.Length == 1 && coldEvents[0].SequenceEqual(["mygallery://test/cold"]),
            "The cold-start lifecycle event is delivered after initialization.", "open-urls.cold-event");
        evidence.Assert(coldLinks.SequenceEqual(["mygallery://test/cold"]),
            "The cold-start URL is forwarded once by the subscriber.", "open-urls.cold-link");
        evidence.Assert(coldFiles.Length == 1 && coldFiles[0].SequenceEqual(["/Users/Shared/Cold File.txt"]),
            "The cold-start file URL reaches OpenFiles.", "open-urls.cold-file");
        evidence.Pass("cold-start");

        evidence.Assert(warmEvents.Length == 2 && warmEvents[1].SequenceEqual(["mygallery://test/one", "mygallery://test/two"]),
            "The warm lifecycle event contains only non-file URLs in order.", "open-urls.event-urls");
        evidence.Assert(warmFiles.Length == 2 && warmFiles[1].SequenceEqual(["/Users/Shared/Warm One.txt", "/Users/Shared/Warm Two.txt"]),
            "Warm file URLs reach OpenFiles as decoded paths.", "open-urls.warm-files");
        evidence.Assert(warmLinks.SequenceEqual(["mygallery://test/cold"]),
            "The backend does not automatically forward app links.", "open-urls.no-auto-forward");
        evidence.Pass("warm-open");

        evidence.Assert(_events.Count == 3 && _events[2].SequenceEqual(["mygallery://test/forwarded"]),
            "Explicit forwarding still receives the event.", "open-urls.forwarded-event");
        evidence.Assert(_links.Select(uri => uri.AbsoluteUri).SequenceEqual(["mygallery://test/cold", "mygallery://test/forwarded"]),
            "Explicit app-link forwarding happens exactly once.", "open-urls.forwarded-link");
        evidence.Pass("explicit-forwarding");

        evidence.Assert(fileOnly.RespondsToSelector(new Selector("application:openFile:")) &&
            !fileOnly.RespondsToSelector(new Selector("application:openFiles:")),
            "The fallback delegate implements only OpenFile.", "open-urls.open-file-selector");
        evidence.Assert(fileOnly.Files.SequenceEqual(["/Users/Shared/Single One.txt", "/Users/Shared/Single Two.txt"]),
            "Each file reaches an OpenFile-only delegate.", "open-urls.open-file-fallback");
        evidence.Assert(_events.SelectMany(urls => urls).All(url => !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)),
            "No file URL reaches lifecycle subscribers.", "open-urls.no-file-event");
        evidence.Pass("single-file-fallback");
        return Task.CompletedTask;
    }

    sealed class FileAwareDelegate(OpenUrlsScenario scenario, RuntimeTestContext context) : RuntimeMauiDelegate(scenario, context)
    {
        public override void OpenFiles(NSApplication sender, string[] filenames) => scenario._files.Add(filenames);
    }

    sealed class FileOnlyDelegate : MacOSMauiApplication
    {
        public List<string> Files { get; } = [];
        protected override MauiApp CreateMauiApp() => throw new NotSupportedException();
        public override bool OpenFile(NSApplication sender, string filename)
        {
            Files.Add(filename);
            return true;
        }
    }
}
