using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
#if NET11_0_OR_GREATER
using Microsoft.AspNetCore.Components.WebView.Maui;
using MauiBlazorWebView = Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView;
#else
using MauiBlazorWebView = Microsoft.Maui.Platforms.MacOS.Controls.MacOSBlazorWebView;
#endif

namespace MacOS.RuntimeTests.Scenarios.WindowTitleBarBlazor;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(new("window-titlebar-blazor", 2,
        context => new WindowTitleBarBlazorScenario().CreateDelegate(context), ExpectedAssertions: 7, TimeoutSeconds: 150));
}

/// <summary>
/// A BlazorWebView adds a drag overlay over the titlebar band. While a window TitleBar is visible it owns the band, so
/// the overlay is removed and its passthrough controls get the clicks; hiding or removing the TitleBar reinstalls the
/// overlay at the current chrome height, not the height it had with a stacked TitleBar.
/// </summary>
sealed class WindowTitleBarBlazorScenario : MauiRuntimeScenario
{
    RuntimeTestContext _context = null!;
    Window _window = null!;
    NSWindow _nsWindow = null!;
    ContentPage _page = null!;
    MauiBlazorWebView _webView = null!;
    Button _lead = null!;
    int _assertion;

#if NET11_0_OR_GREATER
    public override void Configure(MauiAppBuilder builder) => builder.Services.AddMauiBlazorWebView();
#endif

    public override Window CreateWindow(IActivationState? activationState)
    {
        _webView = new MauiBlazorWebView();
        _page = new ContentPage { Title = "Blazor", Content = _webView };
        _window = new Window(_page) { Width = 800, Height = 500 };
        return _window;
    }

    void Check(bool condition, string message) => _context.Assert(condition, message, $"window-titlebar-blazor.{++_assertion}");

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        _context = context;
        _nsWindow = (NSWindow)window.Handler!.PlatformView!;
        await Settle();

        var band = NativeBand();
        // The overlay keeps the height of the chrome when it was installed (here with the window's initial toolbar).
        Check(Overlays().Count == 1 && Overlays()[0].Frame.Height >= band - 0.5,
            $"a BlazorWebView installs its titlebar drag overlay over the titlebar band ({Report()})");

        _lead = new Button { Text = "Lead" };
        var titleBar = new TitleBar { Title = "Blazor TitleBar", LeadingContent = _lead, BackgroundColor = Colors.Teal };
        _window.TitleBar = titleBar;
        await Settle();
        if (titleBar.Handler?.PlatformView is not NSView { Window: not null })
        {
            context.Assert(true, "Window.TitleBar has no platform view in the window.");
            context.BaselineFailure("window-titlebar.unmapped",
                "BASELINE_TITLEBAR: Window.TitleBar has no platform view on AppKit.");
            return;
        }

        var lead = (NSView)_lead.Handler!.PlatformView!;
        var leadCenter = Center(WindowRect(lead));
        Check(Overlays().Count == 0 && IsWithin(HitAt(leadCenter), lead),
            $"an inline TitleBar removes the overlay and its passthrough button gets the click ({Report()})");
        Check(WebViewTop() >= FindHost()!.Frame.GetMaxY() - 0.5,
            $"the web view starts below the inline TitleBar ({Report()})");

        var item = new ToolbarItem { Text = "Item" };
        _page.ToolbarItems.Add(item);
        await Settle();
        var stackedReserve = (double)(_nsWindow.Frame.Height - _nsWindow.ContentLayoutRect.GetMaxY());
        Check(Overlays().Count == 0 && WebViewTop() >= stackedReserve - 0.5,
            $"stacked: still no overlay, and the web view starts below the accessory ({Report()}, reservation {stackedReserve})");
        context.Pass("titlebar-owns-band");

        titleBar.IsVisible = false;
        await Settle();
        var toolbarBand = NativeBand();
        Check(Overlays().Count == 1 && Math.Abs(Overlays()[0].Frame.Height - toolbarBand) < 0.5 && toolbarBand < stackedReserve,
            $"hiding a stacked TitleBar reinstalls the overlay at the current chrome height ({Report()}, band {toolbarBand}, was {stackedReserve})");
        var below = new CGPoint(_nsWindow.Frame.Width / 2, toolbarBand + 6);
        Check(HitAt(below) is { } hit && hit.GetType().Name != "TitlebarDragOverlayView",
            $"the page below the current chrome gets its own clicks ({HitAt(below)?.GetType().Name})");

        _page.ToolbarItems.Remove(item);
        _window.TitleBar = null;
        await Settle();
        var belowBand = new CGPoint(_nsWindow.Frame.Width / 2, NativeBand() + 6);
        var inBand = new CGPoint(_nsWindow.Frame.Width / 2, NativeBand() / 2);
        Check(Overlays().Count == 1 && Math.Abs(NativeBand() - band) < 0.5 &&
            HitAt(inBand)?.GetType().Name == "TitlebarDragOverlayView" && HitAt(belowBand)?.GetType().Name != "TitlebarDragOverlayView",
            $"without the TitleBar the overlay drags in the band again and the page below it gets its clicks " +
            $"({Report()}, band hit {HitAt(inBand)?.GetType().Name}, below {HitAt(belowBand)?.GetType().Name})");
        context.Pass("overlay-restored");
    }

    double NativeBand() => (double)(_nsWindow.Frame.Height - _nsWindow.ContentLayoutRect.Height);

    List<NSView> Overlays() => _nsWindow.ContentView!.Superview!.Subviews
        .Where(view => view.GetType().Name == "TitlebarDragOverlayView").ToList();

    double WebViewTop() => WindowRect((NSView)_webView.Handler!.PlatformView!).Y;

    string Report()
    {
        var overlays = string.Join(", ", Overlays().Select(view => view.Frame.ToString()));
        var line = $"overlays [{overlays}], web view top {WebViewTop()}, band {NativeBand()}";
        _context.AppendJson("overlay.jsonl", new { line });
        return line;
    }

    NSView? FindHost()
    {
        foreach (var accessory in _nsWindow.TitlebarAccessoryViewControllers)
            if (accessory.View.GetType().Name == "MacOSTitleBarHost")
                return accessory.View;
        return _nsWindow.ContentView?.Subviews.FirstOrDefault(view => view.GetType().Name == "MacOSTitleBarHost");
    }

    CGRect WindowRect(NSView view)
    {
        var rect = view.ConvertRectToView(view.Bounds, null);
        return new CGRect(rect.X, _nsWindow.Frame.Height - rect.GetMaxY(), rect.Width, rect.Height);
    }

    NSView? HitAt(CGPoint topLeft) =>
        _nsWindow.ContentView!.Superview!.HitTest(new CGPoint(topLeft.X, _nsWindow.Frame.Height - topLeft.Y));

    static bool IsWithin(NSView? hit, NSView target) => hit != null && (hit == target || hit.IsDescendantOf(target));

    static CGPoint Center(CGRect rect) => new(rect.GetMidX(), rect.GetMidY());

    static async Task Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(80);
        }
        await RuntimeTestContext.FlushMainQueueAsync();
    }
}
