using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.MacOS.Controls;
using Microsoft.Maui.Platforms.MacOS.Hosting;
#if NET11_0_OR_GREATER
using Microsoft.AspNetCore.Components.WebView.Maui;
#endif

namespace MacOS.RuntimeTests.Scenarios.WindowTitleBarBlazor;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(new("window-titlebar-blazor", 3,
        context => new WindowTitleBarBlazorScenario().CreateDelegate(context), ExpectedAssertions: 12, TimeoutSeconds: 150));
}

/// <summary>
/// A BlazorWebView adds a drag overlay over the titlebar band and, with automatic insets, insets its content by the
/// chrome. While a window TitleBar is visible it owns the band: the overlay is removed, its passthrough controls get the
/// clicks and the web view gets no inset. Hiding or removing the TitleBar, toolbar changes afterwards, and a web view
/// that was off screen meanwhile, all end up with the overlay and inset of the current chrome.
/// </summary>
sealed class WindowTitleBarBlazorScenario : MauiRuntimeScenario
{
    RuntimeTestContext _context = null!;
    Window _window = null!;
    NSWindow _nsWindow = null!;
    NavigationPage _navigation = null!;
    ContentPage _page = null!;
    MacOSBlazorWebView _webView = null!;
    int _assertion;

    public override void Configure(MauiAppBuilder builder)
    {
#if NET11_0_OR_GREATER
        builder.Services.AddMauiBlazorWebView();
#endif
        builder.AddMacOSBlazorWebView();
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _webView = new MacOSBlazorWebView();
        _page = new ContentPage { Title = "Blazor", Content = _webView };
        _navigation = new NavigationPage(_page);
        _window = new Window(_navigation) { Width = 800, Height = 500 };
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

        var lead = new Button { Text = "Lead" };
        var titleBar = new TitleBar { Title = "Blazor TitleBar", LeadingContent = lead, BackgroundColor = Colors.Teal };
        _window.TitleBar = titleBar;
        await Settle();
        if (titleBar.Handler?.PlatformView is not NSView { Window: not null })
        {
            context.Assert(true, "Window.TitleBar has no platform view in the window.");
            context.BaselineFailure("window-titlebar.unmapped",
                "BASELINE_TITLEBAR: Window.TitleBar has no platform view on AppKit.");
            return;
        }

        var leadView = (NSView)lead.Handler!.PlatformView!;
        Check(Overlays().Count == 0 && IsWithin(HitAt(Center(WindowRect(leadView))), leadView),
            $"an inline TitleBar removes the overlay and its passthrough button gets the click ({Report()})");
        Check(WebViewTop() >= FindHost()!.Frame.GetMaxY() - 0.5 && InsetTop() == 0,
            $"the web view starts below the inline TitleBar with no inset of its own ({Report()})");

        var item = new ToolbarItem { Text = "Item" };
        _page.ToolbarItems.Add(item);
        await Settle();
        var stackedReserve = (double)(_nsWindow.Frame.Height - _nsWindow.ContentLayoutRect.GetMaxY());
        Check(Overlays().Count == 0 && WebViewTop() >= stackedReserve - 0.5 && InsetTop() == 0,
            $"stacked: no overlay, and the web view starts below the accessory with no inset ({Report()}, reservation {stackedReserve})");
        context.Pass("titlebar-owns-band");

        titleBar.IsVisible = false;
        await Settle();
        var toolbarBand = NativeBand();
        Check(Overlays().Count == 1 && Math.Abs(Overlays()[0].Frame.Height - toolbarBand) < 0.5 &&
            Math.Abs(InsetTop() - toolbarBand) < 0.5 && toolbarBand < stackedReserve,
            $"hiding a stacked TitleBar reinstalls the overlay and the inset at the current chrome height ({Report()}, was {stackedReserve})");
        var below = new CGPoint(_nsWindow.Frame.Width / 2, toolbarBand + 6);
        Check(HitAt(below) is { } hit && hit.GetType().Name != "TitlebarDragOverlayView",
            $"the page below the current chrome gets its own clicks ({HitAt(below)?.GetType().Name})");
        // View > Hide Toolbar changes the chrome without a MAUI toolbar rebuild.
        var toggleToolbar = new ObjCRuntime.Selector("toggleToolbarShown:");
        NSApplication.SharedApplication.SendAction(toggleToolbar, _nsWindow, _nsWindow);
        await Settle();
        var hiddenToolbar = $"{Report()}";
        var hiddenOk = Overlays().Count == 1 && Math.Abs(Overlays()[0].Frame.Height - NativeBand()) < 0.5 &&
            Math.Abs(InsetTop() - NativeBand()) < 0.5 && NativeBand() < toolbarBand;
        NSApplication.SharedApplication.SendAction(toggleToolbar, _nsWindow, _nsWindow);
        await Settle();
        Check(hiddenOk && Overlays().Count == 1 && Math.Abs(Overlays()[0].Frame.Height - toolbarBand) < 0.5 &&
            Math.Abs(InsetTop() - toolbarBand) < 0.5,
            $"hiding and showing the native toolbar resizes the overlay and the inset with it (hidden: {hiddenToolbar}; shown: {Report()})");
        _page.ToolbarItems.Remove(item);
        await Settle();
        Check(Overlays().Count == 1 && Math.Abs(Overlays()[0].Frame.Height - NativeBand()) < 0.5 &&
            Math.Abs(InsetTop() - NativeBand()) < 0.5 && NativeBand() < toolbarBand,
            $"removing the toolbar while the TitleBar is hidden shrinks the overlay and the inset with the chrome ({Report()})");
        context.Pass("chrome-follows");

        // Off screen while the TitleBar is hidden: back on screen, the web view drags the window again.
        titleBar.IsVisible = true;
        await Settle();
        await _navigation.PushAsync(new ContentPage { Title = "Other", Content = new Label { Text = "Other" } }, false);
        await Settle();
        var offscreen = ((NSView)_webView.Handler!.PlatformView!).Window == null;
        titleBar.IsVisible = false;
        await Settle();
        await _navigation.PopAsync(false);
        await Settle();
        var inBand = new CGPoint(_nsWindow.Frame.Width / 2, NativeBand() / 2);
        Check(Overlays().Count == 1 && HitAt(inBand)?.GetType().Name == "TitlebarDragOverlayView" &&
            Math.Abs(InsetTop() - NativeBand()) < 0.5,
            $"a web view that was off screen when the TitleBar was hidden gets its overlay and inset back (off screen {offscreen}, {Report()})");

        // The web view detaches (as on a tab switch) right after the hide notification queued its reconciliation and
        // before that runs: the test subscribes after the handler, so its detach runs inside the same notification.
        // A transparent titlebar keeps the chrome unchanged when the inline TitleBar hides, so no later notification
        // reaches the detached web view.
        Microsoft.Maui.Platforms.MacOS.Platform.MacOSWindow.SetTitlebarTransparent(_window, true);
        titleBar.IsVisible = true;
        await Settle();
        var container = WebView().Superview!;
        var frame = WebView().Frame;
        var detachedBeforeQueue = false;
        var changed = typeof(Microsoft.Maui.Platforms.MacOS.Platform.MacOSWindow).Assembly
            .GetType("Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation")!
            .GetEvent("Changed", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        Action<NSWindow> detach = _ =>
        {
            if (WebView().Window == null)
                return;
            WebView().RemoveFromSuperview();
            detachedBeforeQueue = true;
        };
        changed.GetAddMethod(nonPublic: true)!.Invoke(null, new object[] { detach });
        titleBar.IsVisible = false;
        await Settle();
        changed.GetRemoveMethod(nonPublic: true)!.Invoke(null, new object[] { detach });
        container.AddSubview(WebView());
        WebView().Frame = frame;
        await Settle();
        var pockets = ScrollPockets();
        Check(detachedBeforeQueue && Overlays().Count == 1 && HitAt(inBand)?.GetType().Name == "TitlebarDragOverlayView" &&
            Math.Abs(InsetTop() - NativeBand()) < 0.5 && pockets.Count > 0 && pockets.All(view => !view.Hidden),
            $"hiding the TitleBar and detaching the web view in one callback still restores the overlay and inset " +
            $"and keeps HideScrollPocketOverlay=false (detached before the queue ran {detachedBeforeQueue}, scroll pockets " +
            $"{pockets.Count}, hidden {pockets.Count(view => view.Hidden)}, {Report()})");

        _window.TitleBar = null;
        await Settle();
        var belowBand = new CGPoint(_nsWindow.Frame.Width / 2, NativeBand() + 6);
        Check(Overlays().Count == 1 && Math.Abs(NativeBand() - band) < 0.5 &&
            HitAt(inBand)?.GetType().Name == "TitlebarDragOverlayView" && HitAt(belowBand)?.GetType().Name != "TitlebarDragOverlayView",
            $"without the TitleBar the overlay drags in the band and the page below it gets its clicks " +
            $"({Report()}, below {HitAt(belowBand)?.GetType().Name})");

        // Without full-size content a stacked TitleBar leaves nothing under the chrome: no inset from before.
        _page.ToolbarItems.Add(new ToolbarItem { Text = "Item" });
        await Settle();
        var insetBeforeToggle = InsetTop();
        Microsoft.Maui.Platforms.MacOS.Platform.MacOSWindow.SetFullSizeContentView(_window, false);
        await Settle();
        var insetAfterToggle = InsetTop();
        titleBar.IsVisible = true;
        _window.TitleBar = titleBar;
        await Settle();
        Check(insetBeforeToggle > 0 && insetAfterToggle == 0 && FindHost() is { Superview: not null } && InsetTop() == 0,
            $"turning full-size content off clears the automatic inset, and a stacked TitleBar keeps it clear " +
            $"(inset {insetBeforeToggle} → {insetAfterToggle}, {Report()})");
        context.Pass("offscreen-restore");
    }

    // WebKit's scroll-pocket views, which the handler hides only when HideScrollPocketOverlay asks it to.
    List<NSView> ScrollPockets()
    {
        var found = new List<NSView>();
        void Walk(NSView view)
        {
            var name = view.Class?.Name ?? string.Empty;
            if (name.Contains("ScrollPocket") || name.Contains("BackdropView"))
            {
                found.Add(view);
                return;
            }
            foreach (var child in view.Subviews)
                Walk(child);
        }
        foreach (var child in WebView().Subviews)
            Walk(child);
        return found;
    }

    double NativeBand() => (double)(_nsWindow.Frame.Height - _nsWindow.ContentLayoutRect.Height);

    List<NSView> Overlays() => _nsWindow.ContentView!.Superview!.Subviews
        .Where(view => view.GetType().Name == "TitlebarDragOverlayView").ToList();

    NSView WebView() => (NSView)_webView.Handler!.PlatformView!;

    double WebViewTop() => WindowRect(WebView()).Y;

    [DllImport(ObjCRuntime.Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    static extern NSEdgeInsets GetEdgeInsets(IntPtr receiver, IntPtr selector);

    // WKWebView.obscuredContentInsets, which the handler sets for automatic insets.
    double InsetTop() => (double)GetEdgeInsets(WebView().Handle, ObjCRuntime.Selector.GetHandle("obscuredContentInsets")).Top;

    string Report()
    {
        var overlays = string.Join(", ", Overlays().Select(view => view.Frame.ToString()));
        var line = $"overlays [{overlays}], web view top {WebViewTop()}, inset {InsetTop()}, band {NativeBand()}";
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
