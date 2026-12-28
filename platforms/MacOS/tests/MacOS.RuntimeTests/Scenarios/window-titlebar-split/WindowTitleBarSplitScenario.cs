using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.MacOS.Handlers;
using Microsoft.Maui.Platforms.MacOS.Platform;
using ObjCRuntime;

namespace MacOS.RuntimeTests.Scenarios.WindowTitleBarSplit;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(new("window-titlebar-split", 8,
        context => new WindowTitleBarSplitScenario().CreateDelegate(context), ExpectedAssertions: 19, TimeoutSeconds: 240));
}

sealed class NativeSidebarPage : FlyoutPage;

/// <summary>
/// Window.TitleBar on split (sidebar) roots: Shell, a native-sidebar FlyoutPage and NativeSidebarFlyoutPageHandler are
/// always stacked, never flip on a collapse, and keep the system sidebar toggle. Switching between split and plain
/// roots, with and without an open overlay modal, re-installs the plain container and re-places the TitleBar.
/// </summary>
sealed class WindowTitleBarSplitScenario : MauiRuntimeScenario
{
    const string ToggleSidebarId = "NSToolbarToggleSidebarItem";

    RuntimeTestContext _context = null!;
    Window _window = null!;
    NSWindow _nsWindow = null!;
    Shell _shell = null!;
    BoxView _marker = null!;
    TitleBar _titleBar = null!;
    int _assertion;

    public override void Configure(MauiAppBuilder builder) =>
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<NativeSidebarPage, NativeSidebarFlyoutPageHandler>());

    public override Window CreateWindow(IActivationState? activationState)
    {
        _titleBar = new TitleBar
        {
            Title = "Split TitleBar", Subtitle = "Subtitle", LeadingContent = new Button { Text = "Lead" },
            BackgroundColor = Color.FromRgb(0x10, 0x90, 0x90),
        };
        _shell = CreateShell();
        _window = new Window(_shell) { Width = 1000, Height = 600 };
        return _window;
    }

    Shell CreateShell()
    {
        _marker = new BoxView { HeightRequest = 10, Color = Colors.Magenta, VerticalOptions = LayoutOptions.Start };
#pragma warning disable CS0618 // An IgnoreSafeArea layout, as the design's page-rectangle cases use.
        var grid = new Grid { IgnoreSafeArea = true };
#pragma warning restore CS0618
        grid.Add(_marker);
        var item = new FlyoutItem { Title = "Main" };
        var one = new ContentPage { Title = "One", Content = grid };
        // A toolbar item, so the toolbar is rebuilt by diffing (which reuses unchanged items) rather than from scratch.
        one.ToolbarItems.Add(new ToolbarItem { Text = "Item" });
        item.Items.Add(new ShellSection { Title = "One", Items = { new ShellContent { Title = "One", Content = one } } });
        item.Items.Add(new ShellSection { Title = "Two", Items = { new ShellContent { Title = "Two", Content = new ContentPage { Title = "Two" } } } });
        var shell = new Shell { FlyoutBehavior = FlyoutBehavior.Flyout, FlyoutIsPresented = true };
        shell.Items.Add(item);
        return shell;
    }

    void Check(bool condition, string message) => _context.Assert(condition, message, $"window-titlebar-split.{++_assertion}");

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        _context = context;
        _nsWindow = (NSWindow)window.Handler!.PlatformView!;
        await MakeKeyAsync();
        await WaitFor(SidebarOpen);
        var itemsBefore = ToolbarIds();

        _window.TitleBar = _titleBar;
        await Settle();
        if (_titleBar.Handler?.PlatformView is not NSView { Window: not null })
        {
            context.Assert(true, "Window.TitleBar has no platform view in the window.");
            context.BaselineFailure("window-titlebar.unmapped",
                "BASELINE_TITLEBAR: Window.TitleBar has no platform view on AppKit.");
            return;
        }

        // 1. Shell: stacked over the detail column, the toggle unchanged, tabs and page below the reservation.
        var accessory = FindAccessory();
        var host = WindowRect(FindHost()!);
        var sidebarEdge = SidebarMaxX();
        Check(accessory is { LayoutAttribute: NSLayoutAttribute.Bottom } && FindHost()!.Superview != _nsWindow.ContentView,
            "a Shell root shows the TitleBar as a bottom titlebar accessory");
        Check(host.X >= sidebarEdge - 1, $"AppKit places the accessory over the detail column (host {host}, sidebar to {sidebarEdge})");
        var itemsAfter = ToolbarIds();
        static IEnumerable<string> Items(IEnumerable<string> ids) => ids.Where(id => id is not ("MauiTitle" or "NSToolbarFlexibleSpaceItem"));
        Check(itemsBefore.Contains("MauiTitle") && !itemsAfter.Contains("MauiTitle") &&
            Items(itemsAfter).SequenceEqual(Items(itemsBefore)) && itemsAfter.FirstOrDefault() == ToggleSidebarId,
            $"the toolbar is unchanged apart from the omitted page title; the system toggle leads it ([{string.Join(", ", itemsBefore)}] → [{string.Join(", ", itemsAfter)}])");
        var reserve = ReservationFromTop();
        var tabs = FindTabs();
        var markerTop = WindowRect((NSView)_marker.Handler!.PlatformView!).Y;
        Check(tabs != null && WindowRect(tabs).Y >= reserve && markerTop >= reserve && reserve >= host.GetMaxY() - 0.5,
            $"Shell's top tabs and an IgnoreSafeArea page start below the TitleBar (tabs {(tabs == null ? "none" : WindowRect(tabs).ToString())}, " +
            $"marker {markerTop}, reservation {reserve}, host bottom {host.GetMaxY()})");
        context.Capture(_nsWindow, "shell-stacked.png");
        context.Pass("shell-stacked");

        // 2. Collapsing and expanding the sidebar never flips the mode.
        var height = FindHost()!.Frame.Height;
        _shell.FlyoutIsPresented = false;
        var collapsed = await WaitFor(() => !SidebarOpen());
        Check(collapsed && FindAccessory() == accessory && FindHost()!.Frame.Height == height && ReservationFromTop() == reserve,
            $"FlyoutIsPresented=false collapses the sidebar and the TitleBar stays stacked (collapsed {collapsed}, reservation {ReservationFromTop()})");
        context.Capture(_nsWindow, "shell-collapsed.png");
        // The toolbar toggle's action, sent to the split view controller it reaches through the responder chain
        // (so the test doesn't depend on the window being key).
        NSApplication.SharedApplication.SendAction(new Selector("toggleSidebar:"), _nsWindow.ContentViewController, _nsWindow);
        var expanded = await WaitFor(SidebarOpen);
        Check(expanded && FindAccessory() == accessory && FindHost()!.Frame.Height == height,
            $"the system toggle expands it again, still stacked (expanded {expanded})");
        context.Pass("shell-collapse-no-flip");

        // 3. A non-native FlyoutPage (FlyoutPageHandler's NSSplitView inside the plain container) is a plain root:
        // with no toolbar items it is inline, and the whole page, flyout pane included, is arranged below the band.
        await CheckNonNativeFlyoutPageAsync();
        context.Pass("non-native-flyoutpage-inline");

        // 4. A native-sidebar FlyoutPage (FlyoutPageHandler) is stacked; the detail page starts below it.
        var detail = new ContentPage { Title = "Detail", Content = new Label { Text = "Detail" } };
        var flyoutPage = new FlyoutPage { Flyout = new ContentPage { Title = "Menu" }, Detail = new NavigationPage(detail), FlyoutLayoutBehavior = FlyoutLayoutBehavior.Popover, IsPresented = true };
        MacOSFlyoutPage.SetUseNativeSidebar(flyoutPage, true);
        _window.Page = flyoutPage;
        await Settle();
        await Settle();
        Check(_nsWindow.ContentViewController is NSSplitViewController && Mode() == "stacked" &&
            WindowRect((NSView)detail.Handler!.PlatformView!).Y >= ReservationFromTop() - 0.5,
            $"a native-sidebar FlyoutPage is stacked and its detail starts below the TitleBar ({Mode()}, detail " +
            $"{WindowRect((NSView)detail.Handler!.PlatformView!)}, reservation {ReservationFromTop()})");
        flyoutPage.IsPresented = false;
        await Settle();
        Check(Mode() == "stacked", "hiding its sidebar keeps it stacked");
        context.Pass("flyoutpage-stacked");

        // 5. NativeSidebarFlyoutPageHandler.
        var nativeDetail = new ContentPage { Title = "Native detail", Content = new Label { Text = "Native detail" } };
        var nativePage = new NativeSidebarPage { Flyout = new ContentPage { Title = "Native menu" }, Detail = nativeDetail };
        MacOSFlyoutPage.SetUseNativeSidebar(nativePage, true);
        _window.Page = nativePage;
        await Settle();
        await Settle();
        Check(nativePage.Handler is NativeSidebarFlyoutPageHandler && _nsWindow.ContentViewController is NSSplitViewController &&
            Mode() == "stacked" && WindowRect((NSView)nativeDetail.Handler!.PlatformView!).Y >= ReservationFromTop() - 0.5,
            $"NativeSidebarFlyoutPageHandler is stacked and its detail starts below the TitleBar ({Mode()}, detail " +
            $"{WindowRect((NSView)nativeDetail.Handler!.PlatformView!)}, reservation {ReservationFromTop()})");
        context.Pass("native-sidebar-stacked");

        // 6. Split → plain: the plain container is installed again and the TitleBar goes inline.
        var plain = new ContentPage { Title = "Plain", Content = new Label { Text = "Plain" } };
        _window.Page = plain;
        await Settle();
        await Settle();
        CheckPlain("split → plain", plain);
        await PushOverlayAsync();
        Check(OverlayCount() == 1 && OverlayFrame().Y >= ReservationFromTop() + 19.5,
            $"an overlay modal on the restored plain root is hosted in it, below the TitleBar ({OverlayFrame()})");
        context.Capture(_nsWindow, "split-to-plain.png");
        context.Pass("split-to-plain");

        // 7. Plain → split with an open overlay modal.
        _window.Page = CreateShell();
        await Settle();
        await WaitFor(() => _nsWindow.ContentViewController is NSSplitViewController);
        var separator = _nsWindow.Toolbar?.Items.OfType<NSTrackingSeparatorToolbarItem>().SingleOrDefault();
        Check(separator != null && _nsWindow.ContentViewController is NSSplitViewController current &&
            separator.SplitView == current.SplitView,
            "the toolbar's tracking separator tracks the new Shell's split view, not the one before the plain root");
        Check(_nsWindow.ContentViewController is NSSplitViewController && Mode() == "stacked" && OverlayCount() == 0 &&
            ToolbarIds().FirstOrDefault() == ToggleSidebarId,
            $"plain → split with an open overlay: the overlay is cleared, the TitleBar is stacked and the toggle is back ({Mode()}, overlays {OverlayCount()})");
        context.Pass("plain-to-split-with-modal");

        // 8. Split → plain with an open overlay modal.
        await PushOverlayAsync();
        Check(OverlayCount() == 1, "an overlay modal opens on the split root");
        var plainAgain = new ContentPage { Title = "Plain again", Content = new Label { Text = "Plain again" } };
        _window.Page = plainAgain;
        await Settle();
        await Settle();
        CheckPlain("split → plain with an open overlay", plainAgain);
        Check(OverlayCount() == 0 && _window.Navigation.ModalStack.Count == 0,
            $"the split root's overlay is cleared (overlays {OverlayCount()}, modal stack {_window.Navigation.ModalStack.Count})");
        context.Pass("split-to-plain-with-modal");
    }

    async Task CheckNonNativeFlyoutPageAsync()
    {
        var flyout = new ContentPage { Title = "Menu", Content = new BoxView { Color = Colors.Orange } };
        var detail = new ContentPage { Title = "Detail", Content = new BoxView { Color = Colors.SteelBlue } };
        var flyoutPage = new FlyoutPage
        {
            Flyout = flyout, Detail = detail, FlyoutLayoutBehavior = FlyoutLayoutBehavior.Split, IsPresented = true,
        };
        _window.Page = flyoutPage;
        await Settle();
        await Settle();

        var host = FindHost();
        var pageView = (NSView)flyoutPage.Handler!.PlatformView!;
        var ids = ToolbarIds();
        var reserve = ReservationFromTop();
        var container = WindowRect(pageView);
        Check(flyoutPage.Handler is FlyoutPageHandler && pageView is FlyoutContainerView && !MacOSFlyoutPage.GetUseNativeSidebar(flyoutPage) &&
            _nsWindow.ContentViewController == null && pageView.Superview == _nsWindow.ContentView && Mode() == "inline" &&
            _nsWindow.Toolbar == null && host != null && Math.Abs(container.Y - host.Frame.GetMaxY()) < 0.5 &&
            Math.Abs(container.GetMaxY() - _nsWindow.ContentView!.Frame.Height) < 0.5,
            $"a non-native FlyoutPage with no toolbar items is a plain root, its toolbar detached, with an inline TitleBar, arranged from the band's " +
            $"bottom to the window's ({Mode()}, controller {_nsWindow.ContentViewController?.GetType().Name ?? "none"}, " +
            $"toolbar {(_nsWindow.Toolbar == null ? "detached" : $"[{string.Join(", ", ids)}]")}, page {container}, band bottom {host?.Frame.GetMaxY()})");

        var pane = WindowRect((NSView)flyout.Handler!.PlatformView!);
        var detailRect = WindowRect((NSView)detail.Handler!.PlatformView!);
        Check(pane.Width > 1 && detailRect.Width > 1 && Math.Abs(pane.Y - reserve) < 0.5 && Math.Abs(detailRect.Y - reserve) < 0.5 &&
            pane.GetMaxX() <= detailRect.X + 1.5,
            $"the flyout pane and the detail both start at the band's bottom, side by side (pane {pane}, detail {detailRect}, " +
            $"reservation {reserve})");

        var passthrough = PassthroughViews().Select(WindowRect).ToList();
        var overlaps = passthrough.Count(rect => rect.IntersectsWith(pane) || rect.IntersectsWith(detailRect));
        var paneTop = new CGPoint(pane.GetMidX(), pane.Y + 2);
        var detailTop = new CGPoint(detailRect.GetMidX(), detailRect.Y + 2);
        Check(passthrough.Count > 0 && overlaps == 0 && IsWithin(HitAt(paneTop), (NSView)flyout.Handler!.PlatformView!) &&
            IsWithin(HitAt(detailTop), (NSView)detail.Handler!.PlatformView!),
            $"no TitleBar passthrough frame overlaps the flyout pane or the detail, and their top rows get their own clicks " +
            $"(passthrough [{string.Join(", ", passthrough)}], overlaps {overlaps}, pane hit {HitAt(paneTop)?.GetType().Name}, " +
            $"detail hit {HitAt(detailTop)?.GetType().Name})");
        _context.Capture(_nsWindow, "flyoutpage-inline.png");
    }

    IEnumerable<NSView> PassthroughViews() => ((ITitleBar)_titleBar).PassthroughElements
        .Select(element => element is IContentView { PresentedContent: IView presented } ? presented : element)
        .Select(view => view.Handler?.PlatformView as NSView)
        .OfType<NSView>()
        .Where(view => view.Window == _nsWindow && !view.IsHiddenOrHasHiddenAncestor && view.Frame.Width > 0);

    // The hit view at a point in top-left window coordinates, as the window delivers a click there.
    NSView? HitAt(CGPoint topLeft)
    {
        var frameView = _nsWindow.ContentView!.Superview!;
        return frameView.HitTest(new CGPoint(topLeft.X, _nsWindow.Frame.Height - topLeft.Y));
    }

    static bool IsWithin(NSView? hit, NSView target) => hit != null && (hit == target || hit.IsDescendantOf(target));

    void CheckPlain(string name, ContentPage page)
    {
        var content = _nsWindow.ContentView!;
        var pageView = (NSView)page.Handler!.PlatformView!;
        var ids = ToolbarIds();
        Check(_nsWindow.ContentViewController == null && content.GetType().Name == "FlippedNSView" &&
            pageView.Superview == content && pageView.Window == _nsWindow && Mode() == "inline" &&
            !ids.Contains("MauiTrackingSeparator") && !ids.Contains(ToggleSidebarId) &&
            Math.Abs(pageView.Frame.Y - FindHost()!.Frame.GetMaxY()) < 0.5,
            $"{name}: the plain container is the content view again, without the split toolbar items, and the TitleBar " +
            $"is inline above the page ({Mode()}, content {content.GetType().Name}, page {pageView.Frame}, toolbar [{string.Join(", ", ids)}])");
    }

    async Task PushOverlayAsync()
    {
        var modal = new ContentPage { Content = new Label { Text = "Overlay" } };
        MacOSPage.SetModalPresentationStyle(modal, MacOSModalPresentationStyle.Overlay);
        await _window.Navigation.PushModalAsync(modal, false);
        await Settle();
    }

    IEnumerable<NSVisualEffectView> Overlays() =>
        _nsWindow.ContentView!.Subviews.OfType<NSVisualEffectView>().Where(view => view.Layer?.CornerRadius == 10);

    int OverlayCount() => Overlays().Count();

    CGRect OverlayFrame() => Overlays().Select(WindowRect).FirstOrDefault();

    List<string> ToolbarIds() => _nsWindow.Toolbar?.Items.Select(item => (string)item.Identifier).ToList() ?? new();

    bool SidebarOpen() => _nsWindow.ContentViewController is NSSplitViewController split &&
        split.SplitViewItems.Length > 0 && !split.SplitViewItems[0].Collapsed && split.SplitViewItems[0].ViewController.View.Frame.Width > 1;

    double SidebarMaxX() => _nsWindow.ContentViewController is NSSplitViewController split && SidebarOpen()
        ? (double)WindowRect(split.SplitViewItems[0].ViewController.View).GetMaxX()
        : 0;

    NSView? FindTabs() => Find<NSSegmentedControl>(_nsWindow.ContentView!);

    static T? Find<T>(NSView view) where T : NSView
    {
        if (view is T match && !match.IsHiddenOrHasHiddenAncestor)
            return match;
        foreach (var child in view.Subviews)
            if (Find<T>(child) is { } found)
                return found;
        return null;
    }

    NSView? FindHost()
    {
        foreach (var accessory in _nsWindow.TitlebarAccessoryViewControllers)
            if (accessory.View.GetType().Name == "MacOSTitleBarHost")
                return accessory.View;
        return _nsWindow.ContentView?.Subviews.FirstOrDefault(view => view.GetType().Name == "MacOSTitleBarHost");
    }

    NSTitlebarAccessoryViewController? FindAccessory() =>
        _nsWindow.TitlebarAccessoryViewControllers.FirstOrDefault(a => a.View.GetType().Name == "MacOSTitleBarHost");

    string Mode() => FindAccessory() != null ? "stacked"
        : FindHost() is { Superview: { } parent } && parent == _nsWindow.ContentView ? "inline" : "none";

    double ReservationFromTop() => Mode() switch
    {
        "inline" => (double)FindHost()!.Frame.GetMaxY(),
        "stacked" => (double)(_nsWindow.Frame.Height - _nsWindow.ContentLayoutRect.GetMaxY()),
        _ => 0,
    };

    CGRect WindowRect(NSView view)
    {
        var rect = view.ConvertRectToView(view.Bounds, null);
        return new CGRect(rect.X, _nsWindow.Frame.Height - rect.GetMaxY(), rect.Width, rect.Height);
    }

    static async Task<bool> WaitFor(Func<bool> condition, int milliseconds = 4000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                return false;
            await Task.Delay(30);
            await RuntimeTestContext.FlushMainQueueAsync();
        }
        // Let an animated collapse or expansion finish.
        await Task.Delay(400);
        await Settle();
        return condition();
    }

    static async Task Settle()
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        await Task.Delay(60);
        await RuntimeTestContext.FlushMainQueueAsync();
    }

    async Task MakeKeyAsync()
    {
        var app = NSApplication.SharedApplication;
        var deadline = DateTime.UtcNow.AddSeconds(8);
        var hideAt = DateTime.UtcNow.AddSeconds(2);
        var hidden = false;
        while (!_nsWindow.IsKeyWindow && DateTime.UtcNow < deadline)
        {
#pragma warning disable CA1422 // The only activation that is not a request on macOS 14 and later.
            app.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
            _nsWindow.MakeKeyAndOrderFront(null);
            await Task.Delay(50);
            await RuntimeTestContext.FlushMainQueueAsync();
            if (!_nsWindow.IsKeyWindow && !hidden && DateTime.UtcNow > hideAt)
            {
                hidden = true;
                app.Hide(app);
                await Task.Delay(200);
                await RuntimeTestContext.FlushMainQueueAsync();
            }
        }
        await Settle();
        _context.AppendJson("activation.jsonl", new { key = _nsWindow.IsKeyWindow, active = app.Active, hidden });
    }
}
