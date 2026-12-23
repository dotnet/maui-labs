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
        ScenarioRegistry.Register(new("open-urls", 2, context => new OpenUrlsScenario().CreateDelegate(context),
            ExpectedAssertions: 5));
}

sealed class OpenUrlsScenario : MauiRuntimeScenario
{
    readonly List<Uri> _links = [];
    readonly List<string[]> _events = [];

    public override void OnAppLinkRequestReceived(Uri uri) => _links.Add(uri);

    protected override void BeforeLaunching(NSApplicationDelegate applicationDelegate)
    {
        if (applicationDelegate.RespondsToSelector(new Selector("application:openURLs:")))
            applicationDelegate.OpenUrls(NSApplication.SharedApplication, [new NSUrl("mygallery://test/cold")]);
    }

    public override void Configure(MauiAppBuilder builder) =>
        builder.ConfigureLifecycleEvents(events => events.AddMacOS(mac => mac.OpenUrls((_, urls) =>
            _events.Add(urls.Select(url => url.AbsoluteString!).ToArray()))));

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

        evidence.Assert(_events.Count == 1 && _events[0].SequenceEqual(["mygallery://test/cold"]),
            "The cold-start lifecycle event is delivered after initialization.", "open-urls.cold-event");
        evidence.Assert(_links.Select(uri => uri.AbsoluteUri).SequenceEqual(["mygallery://test/cold"]),
            "The cold-start URL reaches the MAUI Application.", "open-urls.cold-link");
        evidence.Pass("cold-start");

        application.OpenUrls(NSApplication.SharedApplication, [new NSUrl("mygallery://test/one"), new NSUrl("mygallery://test/two")]);
        evidence.Assert(_events.Count == 2, "A warm open produces one lifecycle event.", "open-urls.event-count");
        evidence.Assert(_events[1].SequenceEqual(["mygallery://test/one", "mygallery://test/two"]),
            "The lifecycle event receives all URLs in order.", "open-urls.event-urls");
        evidence.Assert(_links.Select(uri => uri.AbsoluteUri).SequenceEqual(["mygallery://test/cold", "mygallery://test/one", "mygallery://test/two"]),
            "Each warm URL reaches the MAUI Application in order.", "open-urls.app-links");
        evidence.Pass("warm-open");
        return Task.CompletedTask;
    }
}
