using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace MacOS.RuntimeTests.Scenarios.WindowTitleBar;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(new("window-titlebar", 11,
        context => new WindowTitleBarScenario().CreateDelegate(context), ExpectedAssertions: 71, TimeoutSeconds: 300));
}

/// <summary>
/// Window.TitleBar on a plain root (design record: platforms/MacOS/docs/design/window-titlebar.md). Observes only
/// native state: the host view, the titlebar accessory, toolbar items, frames, hit tests and WindowServer pixels.
/// </summary>
sealed class WindowTitleBarScenario : MauiRuntimeScenario
{
    const string TitleText = "TitleBar title";
    static readonly Color LightBand = Color.FromRgb(0x10, 0x90, 0x90);
    static readonly Color DarkBand = Color.FromRgb(0xA0, 0x50, 0x10);
    static readonly Color LightPage = Color.FromRgb(0xF8, 0xF4, 0xE0);
    static readonly Color DarkPage = Color.FromRgb(0x20, 0x20, 0x38);

    RuntimeTestContext _context = null!;
    Window _window = null!;
    NSWindow _nsWindow = null!;
    NavigationPage _navigation = null!;
    ContentPage _home = null!;
    BoxView _ignoreSafeAreaMarker = null!;
    TitleBar _titleBar = null!;
    Button _lead = null!;
    Button _trail = null!;
    SearchBar _search = null!;
    int _assertion;

    public override Window CreateWindow(IActivationState? activationState)
    {
        _ignoreSafeAreaMarker = new BoxView { HeightRequest = 12, Color = Colors.Magenta, VerticalOptions = LayoutOptions.Start };
#pragma warning disable CS0618 // The ISafeAreaView kind the design calls an IgnoreSafeArea page.
        var content = new Grid { IgnoreSafeArea = true };
#pragma warning restore CS0618
        content.Add(_ignoreSafeAreaMarker);
        content.Add(new Label { Text = "Page content", Margin = new Thickness(20, 40) });
        _home = new ContentPage { Title = "Home page", Content = content };
        _home.SetAppThemeColor(VisualElement.BackgroundColorProperty, LightPage, DarkPage);
        _navigation = new NavigationPage(_home);
        _window = new Window(_navigation) { Width = 900, Height = 560 };
        _titleBar = CreateTitleBar();
        return _window;
    }

    TitleBar CreateTitleBar()
    {
        _lead = new Button { Text = "Lead" };
        _trail = new Button { Text = "Trail" };
        _search = new SearchBar { Placeholder = "Search", WidthRequest = 180 };
        var titleBar = new TitleBar
        {
            Title = TitleText,
            Subtitle = "Subtitle",
            LeadingContent = _lead,
            Content = _search,
            TrailingContent = _trail,
        };
        titleBar.SetAppThemeColor(VisualElement.BackgroundColorProperty, LightBand, DarkBand);
        return titleBar;
    }

    void Check(bool condition, string message) => _context.Assert(condition, message, $"window-titlebar.{++_assertion}");

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        _context = context;
        _nsWindow = (NSWindow)window.Handler!.PlatformView!;
        NSApplication.SharedApplication.Appearance = NSAppearance.GetAppearance(NSAppearance.NameAqua);
        await MakeKeyAsync(_nsWindow);
        await Settle();

        // 1. Without a TitleBar nothing changes; these rectangles are compared again after removal.
        var before = Snapshot();
        Check(FindHost() == null && Mode() == "none", "a window without a TitleBar has no TitleBar host");
        Check(RootPageView().Frame == Container().Bounds,
            $"without a TitleBar the page frame is the full container bounds ({RootPageView().Frame} vs {Container().Bounds})");
        Check(!_nsWindow.TitlebarAppearsTransparent && _nsWindow.TitleVisibility == NSWindowTitleVisibility.Hidden &&
            _nsWindow.StyleMask.HasFlag(NSWindowStyle.FullSizeContentView),
            "without a TitleBar the window keeps the backend's default chrome");
        var overlayBefore = await OverlayFrameAsync();
        var safe = Container().SafeAreaRect;
        Check(overlayBefore == new CGRect(safe.X + 20, safe.Y + 20, safe.Width - 40, safe.Height - 40),
            $"without a TitleBar an overlay modal takes the safe area inset by 20 pt ({overlayBefore}, safe {safe})");
        var sheetBefore = await SheetTopAsync();
        context.Pass("no-titlebar-unchanged");

        // 2. Inline: an empty toolbar on a plain root.
        _window.TitleBar = _titleBar;
        await Settle();
        if (_titleBar.Handler?.PlatformView is not NSView { Window: not null })
        {
            context.Assert(true, "Window.TitleBar has no platform view in the window.");
            context.BaselineFailure("window-titlebar.unmapped",
                "BASELINE_TITLEBAR: Window.TitleBar has no platform view on AppKit.");
            return;
        }

        var host = FindHost()!;
        var height = host.Frame.Height;
        var nativeBand = _nsWindow.Frame.Height - _nsWindow.ContentLayoutRect.Height;
        Check(Mode() == "inline" && host.Frame.X == 0 && host.Frame.Y == 0 && host.Frame.Width == Container().Bounds.Width,
            $"with an empty toolbar the TitleBar is inline across the top of the content ({Mode()}, {host.Frame})");
        Check(height >= nativeBand && Math.Abs(height - Math.Max(Math.Ceiling(_titleBar.DesiredSize.Height), nativeBand)) < 1,
            $"the inline height is max(measured, native band) (height {height}, measured {_titleBar.DesiredSize.Height}, band {nativeBand})");
        Check(_nsWindow.TitlebarAppearsTransparent && _nsWindow.TitleVisibility == NSWindowTitleVisibility.Hidden &&
            _nsWindow.StyleMask.HasFlag(NSWindowStyle.FullSizeContentView) &&
            _nsWindow.TitlebarSeparatorStyle == NSTitlebarSeparatorStyle.None,
            "inline chrome: full-size content, transparent titlebar, hidden native title, no separator");
        Check(_nsWindow.Toolbar == null && _nsWindow.Title == "Home page",
            $"no toolbar title item is shown, and NSWindow.Title still follows the page ('{_nsWindow.Title}')");
        CheckRectangles("inline", height);
        CheckTemplateInset("inline");
        await CheckHitTestsAsync("inline-ltr");
        await CheckPixelsAsync();
        // A TitleBar shorter than the native band still paints the whole band it reserves.
        _titleBar.HeightRequest = 20;
        await Settle();
        var shortHost = WindowRect(FindHost()!);
        var shortBitmap = context.CaptureWindowBitmap(_nsWindow, "inline-short.png");
        var shortScale = shortBitmap.Width / (double)_nsWindow.Frame.Width;
        Check(shortHost.Height == height && Near(shortBitmap, (int)((shortHost.GetMaxX() - 20) * shortScale), (int)((shortHost.GetMaxY() - 2) * shortScale), LightBand) &&
            Near(shortBitmap, (int)((shortHost.GetMaxX() - 20) * shortScale), (int)((shortHost.Y + 2) * shortScale), LightBand),
            $"a 20 pt TitleBar fills the {height} pt band it reserves, top to bottom (host {shortHost})");
        // Filling the band keeps the TitleBar's own transforms.
        _titleBar.TranslationX = 10;
        await Settle();
        var translated = ((NSView)_titleBar.Handler!.PlatformView!).Frame;
        Check(Math.Abs(translated.X - 10) < 0.5 && translated.Height == height,
            $"a translated 20 pt TitleBar keeps its translation while filling the band ({translated})");
        _titleBar.TranslationX = 0;
        _titleBar.HeightRequest = -1;
        await Settle();
        context.Pass("inline");

        // 3. Stacked: a pushed page brings Back, items, search and More into the toolbar.
        var details = CreateDetailsPage();
        await _navigation.PushAsync(details, false);
        await RuntimeTestContext.FlushMainQueueAsync();
        // Mode switches aren't animated: the accessory is in place right after the navigation.
        var accessory = FindAccessory();
        Check(Mode() == "stacked" && accessory is { LayoutAttribute: NSLayoutAttribute.Bottom, AutomaticallyAdjustsSize: false },
            $"a toolbar with items moves the TitleBar to a bottom titlebar accessory at once ({Mode()})");
        await Settle();
        accessory = FindAccessory()!;
        host = FindHost()!;
        Check(Math.Abs(host.Frame.Height - Math.Ceiling(_titleBar.DesiredSize.Height)) < 1 &&
            accessory.FullScreenMinHeight == host.Frame.Height,
            $"the accessory has the measured height and the same full-screen minimum ({host.Frame.Height}, measured " +
            $"{_titleBar.DesiredSize.Height}, min {accessory.FullScreenMinHeight})");
        Check(!HasPageTitleItem() && _nsWindow.TitleVisibility == NSWindowTitleVisibility.Hidden &&
            !_nsWindow.TitlebarAppearsTransparent,
            "stacked: no page-title toolbar item, native chrome as configured");
        _context.Capture(_nsWindow, "stacked-light.png");
        _titleBar.HeightRequest = 60;
        await Settle();
        Check(host.Frame.Height == 60 && accessory.FullScreenMinHeight == 60,
            $"a re-measure resizes the accessory and its full-screen minimum ({host.Frame.Height}, {accessory.FullScreenMinHeight})");
        var reserve = ReservationFromTop();
        Check(Container().SafeAreaInsets.Top >= reserve - 0.5 && reserve >= nativeBand + 60,
            $"the root safe area includes the accessory (safe top {Container().SafeAreaInsets.Top}, reservation {reserve})");
        _titleBar.HeightRequest = -1;
        await Settle();
        CheckTemplateInset("stacked");
        context.Pass("stacked");

        // 4. Collision matrix at three widths, LTR and RTL, in both modes.
        foreach (var direction in new[] { FlowDirection.LeftToRight, FlowDirection.RightToLeft })
        {
            _window.FlowDirection = direction;
            foreach (var width in new[] { 900, 600, 420 })
            {
                _window.Width = width;
                await Settle();
                Check(CollisionFree("stacked", out var stackedReport), $"stacked {width} pt {direction}: {stackedReport}");
                await _navigation.PopAsync(false);
                await Settle();
                Check(CollisionFree("inline", out var inlineReport), $"inline {width} pt {direction}: {inlineReport}");
                if (width == 600 && direction == FlowDirection.RightToLeft)
                {
                    await CheckHitTestsAsync("inline-rtl");
                    context.Capture(_nsWindow, "inline-rtl.png");
                }
                await _navigation.PushAsync(details, false);
            }
        }
        _window.FlowDirection = FlowDirection.LeftToRight;
        _window.Width = 900;
        await _navigation.PopAsync(false);
        await Settle();
        context.Pass("collision-matrix");

        // 5. The mode follows the toolbar on a plain root, without animation.
        var item = new ToolbarItem { Text = "Added" };
        _home.ToolbarItems.Add(item);
        await RuntimeTestContext.FlushMainQueueAsync();
        Check(Mode() == "stacked" && !HasPageTitleItem(), $"adding a ToolbarItem stacks the TitleBar at once ({Mode()})");
        await Settle();
        CheckRectangles("stacked", ReservationFromTop());
        _home.ToolbarItems.Remove(item);
        await RuntimeTestContext.FlushMainQueueAsync();
        Check(Mode() == "inline" && _nsWindow.Toolbar == null, $"removing it returns inline at once ({Mode()})");
        await _navigation.PushAsync(details, false);
        await RuntimeTestContext.FlushMainQueueAsync();
        Check(Mode() == "stacked", $"pushing a page with Back stacks it ({Mode()})");
        await _navigation.PopAsync(false);
        await RuntimeTestContext.FlushMainQueueAsync();
        Check(Mode() == "inline", $"popping back returns inline ({Mode()})");
        await _navigation.PushAsync(details, false);
        await _navigation.PushAsync(CreateDetailsPage(), false);
        await RuntimeTestContext.FlushMainQueueAsync();
        await _navigation.PopToRootAsync(false);
        await RuntimeTestContext.FlushMainQueueAsync();
        Check(Mode() == "inline" && _nsWindow.Toolbar == null,
            $"PopToRootAsync detaches the toolbar and returns the TitleBar inline ({Mode()}, toolbar {_nsWindow.Toolbar != null})");
        var other = new ContentPage { Title = "Other root", Content = new Label { Text = "Other root" } };
        _window.Page = other;
        await Settle();
        var otherFrame = ((NSView)other.Handler!.PlatformView!).Frame;
        Check(Mode() == "inline" && Math.Abs(otherFrame.Y - FindHost()!.Frame.Height) < 0.5 && FindHost()!.Superview == Container() &&
            Container().Subviews.Last() == FindHost(),
            $"replacing the plain root keeps the TitleBar above a page laid out below it, with no resize ({otherFrame})");
        _window.Page = _navigation;
        await Settle();
        context.Pass("mode-switching");

        // 6. Modals: overlay and sheet rectangles, and a height change while an overlay is open.
        await Settle();
        height = FindHost()!.Frame.Height;
        await OverlayFrameAsync(async () =>
        {
            var open = OverlayEffectView()!.Frame;
            _titleBar.HeightRequest = 70;
            await Settle();
            var grown = OverlayEffectView()!.Frame;
            Check(open == ExpectedOverlay(height) && grown == ExpectedOverlay(70),
                $"an open overlay takes the available bounds inset by 20 pt and follows a height change ({open} → {grown})");
            _titleBar.HeightRequest = -1;
            await Settle();
        });
        var sheetTop = await SheetTopAsync();
        // AppKit attaches a sheet below the titlebar (or, since macOS 26, centres it); either way it starts below the TitleBar.
        Check(sheetTop >= FindHost()!.Frame.Height - 0.5,
            $"a sheet starts below the inline TitleBar (sheet top {sheetTop}, TitleBar bottom {FindHost()!.Frame.Height})");
        // A TitleBar taller than AppKit's sheet position: the sheet attaches below it; removed while that sheet is
        // open, the sheet moves back up out of its strip.
        _titleBar.HeightRequest = 300;
        await Settle();
        var clampedSheet = await SheetTopsAsync(async () => { _window.TitleBar = null; await Settle(); });
        _window.TitleBar = _titleBar;
        _titleBar.HeightRequest = -1;
        await Settle();
        var tallSheetTop = clampedSheet[0];
        // One open sheet in its own position: the TitleBar grows past it, shrinks back, grows again and is removed.
        var openSheet = await SheetTopsAsync(
            async () => { _titleBar.HeightRequest = 300; await Settle(); },
            async () => { _titleBar.HeightRequest = -1; await Settle(); },
            async () => { _titleBar.HeightRequest = 300; await Settle(); },
            async () => { _window.TitleBar = null; await Settle(); });
        _window.TitleBar = _titleBar;
        _titleBar.HeightRequest = -1;
        await Settle();
        var sheetNatural = openSheet[0];
        Check(Math.Abs(tallSheetTop - 300) < 1.5 && clampedSheet.Count == 2 && clampedSheet[1] < 299 && clampedSheet[1] >= 0 &&
            openSheet.Count == 5 && openSheet[1] >= 299.5 && Math.Abs(openSheet[2] - sheetNatural) < 1.5 &&
            openSheet[3] >= 299.5 && Math.Abs(openSheet[4] - sheetNatural) < 1.5,
            $"a sheet attaches below a 300 pt TitleBar and leaves its strip when it is removed ({string.Join(" → ", clampedSheet)}); " +
            $"an open sheet moves below one that grows and back when it shrinks or is removed ({string.Join(" → ", openSheet)})");
        var grownSheetTop = openSheet.ElementAtOrDefault(1);
        // AppKit repositions an open sheet when the window resizes; that becomes its own position.
        _titleBar.HeightRequest = 300;
        await Settle();
        var resizedSheet = await SheetTopsAsync(
            async () => { _titleBar.IsVisible = false; await Settle(); },
            async () => { _window.Height = 640; await Settle(); await Task.Delay(300); await Settle(); },
            async () => { _titleBar.HeightRequest = -1; _titleBar.IsVisible = true; await Settle(); });
        Check(resizedSheet.Count == 4 && Math.Abs(resizedSheet[0] - 300) < 1.5 &&
            Math.Abs(resizedSheet[3] - resizedSheet[2]) < 1.5,
            $"after AppKit repositions an open sheet for a resize, a short TitleBar coming back leaves it there ({string.Join(" → ", resizedSheet)})");
        _window.Height = 560;
        await Settle();
        // A sheet taller than the space below a growing TitleBar is shortened to fit, and gets its height back.
        var tallSheet = await SheetFramesAsync(400,
            async () => { _titleBar.HeightRequest = 260; await Settle(); },
            async () => { _titleBar.HeightRequest = -1; await Settle(); });
        // A full-height sheet opened under a tall TitleBar gets back the frame AppKit gives it without one (macOS
        // versions differ in how far they let a sheet that tall extend).
        _titleBar.IsVisible = false;
        await Settle();
        var fullSheetReference = (await SheetFramesAsync(560))[0];
        _titleBar.IsVisible = true;
        _titleBar.HeightRequest = 180;
        await Settle();
        var fullSheet = await SheetFramesAsync(560, async () => { _titleBar.IsVisible = false; await Settle(); });
        _titleBar.IsVisible = true;
        _titleBar.HeightRequest = -1;
        await Settle();
        Check(tallSheet.Count == 3 && tallSheet[1].Top >= 259.5 && tallSheet[1].Top + tallSheet[1].Height <= 560.5 &&
            Math.Abs(tallSheet[2].Height - tallSheet[0].Height) < 0.5 && Math.Abs(tallSheet[2].Top - tallSheet[0].Top) < 1.5 &&
            fullSheet.Count == 2 && fullSheet[0].Top >= 179.5 && fullSheet[0].Top + fullSheet[0].Height <= 560.5 &&
            fullSheetReference.Height > 0 && Math.Abs(fullSheet[1].Height - fullSheetReference.Height) < 0.5 &&
            Math.Abs(fullSheet[1].Top - fullSheetReference.Top) < 1.5,
            $"a tall open sheet fits below a 260 pt TitleBar inside the window and is restored afterwards " +
            $"({string.Join(" → ", tallSheet.Select(f => $"{f.Top}+{f.Height}"))}); a full-height sheet under a 180 pt " +
            $"TitleBar gets back the frame it has without one when it is hidden ({string.Join(" → ", fullSheet.Select(f => $"{f.Top}+{f.Height}"))}; " +
            $"without a TitleBar {fullSheetReference.Top}+{fullSheetReference.Height})");
        // AppKit passes and takes the sheet's attachment point in window coordinates, so a window away from the
        // screen origin attaches it at the same window-relative position below the TitleBar.
        var homeFrame = _nsWindow.Frame;
        var screenFrame = _nsWindow.Screen?.VisibleFrame ?? NSScreen.MainScreen!.VisibleFrame;
        // 100 pt in from the visible frame's corner, sized to the rest of it so AppKit doesn't clamp the window; a sheet
        // under a 300 pt TitleBar needs 460 pt of window.
        var offsetTarget = new CGRect(screenFrame.X + 100, screenFrame.Y + 100,
            Math.Min((double)homeFrame.Width, (double)screenFrame.Width - 100),
            Math.Min((double)homeFrame.Height, (double)screenFrame.Height - 100));
        if (offsetTarget.Width < 400 || offsetTarget.Height < 480 || Math.Abs((double)offsetTarget.X) < 100 ||
            Math.Abs((double)offsetTarget.Y) < 100)
        {
            _context.WriteJson("blocked-sheet-offset.json", new { reason = "the display can't fit the offset window", screenFrame = screenFrame.ToString() });
            Check(true, $"SKIPPED (visible frame {screenFrame} too small): a sheet in a window away from the screen origin");
        }
        else
        {
            _nsWindow.SetFrame(offsetTarget, true);
            _titleBar.HeightRequest = 300;
            await Settle();
            var offsetFrame = _nsWindow.Frame;
            nfloat offsetSheetMidX = -1;
            var offsetSheet = await SheetTopsAsync(async () =>
            {
                offsetSheetMidX = _nsWindow.AttachedSheet?.Frame.GetMidX() ?? -1;
                await Task.CompletedTask;
            });
            var offsetWindowMidX = _nsWindow.Frame.GetMidX();
            _titleBar.HeightRequest = -1;
            _nsWindow.SetFrame(homeFrame, true);
            await Settle();
            static bool SameFrame(CGRect a, CGRect b) => Math.Abs((double)(a.X - b.X)) < 1 && Math.Abs((double)(a.Y - b.Y)) < 1 &&
                Math.Abs((double)(a.Width - b.Width)) < 1 && Math.Abs((double)(a.Height - b.Height)) < 1;
            Check(SameFrame(offsetFrame, offsetTarget) && offsetSheet.Count == 2 &&
                Math.Abs(offsetSheet[0] - 300) < 1.5 && Math.Abs((double)(offsetSheetMidX - offsetWindowMidX)) < 1.5,
                $"with the window away from the screen origin ({homeFrame} → {offsetFrame}, target {offsetTarget}, screen {screenFrame}) " +
                $"a sheet still attaches just below a 300 pt TitleBar, centred on the window (sheet top {string.Join(" → ", offsetSheet)}, " +
                $"sheet mid-x {offsetSheetMidX}, window mid-x {offsetWindowMidX})");
        }
        await _navigation.PushAsync(details, false);
        await Settle();
        var stackedSheetTop = await SheetTopAsync();
        context.WriteJson("sheets.json", new { sheetBefore, sheetTop, tallSheetTop, grownSheetTop, stackedSheetTop, reservation = ReservationFromTop() });
        Check(stackedSheetTop >= ReservationFromTop() - 0.5,
            $"a sheet starts below the stacked TitleBar (sheet top {stackedSheetTop}, reservation {ReservationFromTop()})");
        MacOSWindow.SetFullSizeContentView(_window, false);
        await Settle();
        Check(Mode() == "stacked" && ReservationFromTop() == 0 && RootPageView().Frame == Container().Bounds,
            $"stacked with FullSizeContentView=false reserves nothing (reservation {ReservationFromTop()}, page {RootPageView().Frame})");
        // Mode switches with FullSizeContentView=false toggle the style mask, but never move or resize the window.
        var configuredFrame = _nsWindow.Frame;
        var frames = new List<CGRect>();
        for (var i = 0; i < 2; i++)
        {
            await _navigation.PopAsync(false);
            await Settle();
            frames.Add(_nsWindow.Frame);
            await _navigation.PushAsync(details, false);
            await Settle();
            frames.Add(_nsWindow.Frame);
        }
        Check(frames.All(frame => frame == configuredFrame),
            $"inline ↔ stacked with FullSizeContentView=false keeps the window frame ({configuredFrame} → {string.Join(", ", frames)})");
        MacOSWindow.SetFullSizeContentView(_window, true);
        await _navigation.PopAsync(false);
        await Settle();
        context.Pass("modals");

        // 7. Double-click applies the system action; the argument domain overrides the user's setting.
        await CheckDoubleClickAsync();
        context.Pass("double-click");

        // 8. IsVisible, replace, remove and re-add, with the no-TitleBar rectangles restored each time.
        _titleBar.IsVisible = false;
        await Settle();
        Check(Mode() == "none" && SameAs(before) && TemplateRoot(_titleBar).Margin == new Thickness(0, 0, 150, 0),
            $"IsVisible=false restores every rectangle, the chrome and the template ({Snapshot()} vs {before})");
        _titleBar.IsVisible = true;
        await Settle();
        Check(Mode() == "inline", "IsVisible=true shows it again");

        var first = _titleBar;
        var replacement = CreateTitleBar();
        _window.TitleBar = replacement;
        await Settle();
        Check(first.Handler == null && TemplateRoot(first).Margin == new Thickness(0, 0, 150, 0) &&
            Mode() == "inline" && replacement.Handler?.PlatformView is NSView { Window: not null },
            "replacing the TitleBar disconnects the old one and restores its template");
        _window.TitleBar = null;
        await Settle();
        Check(Mode() == "none" && SameAs(before) && replacement.Handler == null,
            $"removing the TitleBar restores the window ({Snapshot()} vs {before})");
        var sheetAfter = await SheetTopAsync();
        var overlayAfter = await OverlayFrameAsync();
        Check(Math.Abs(sheetAfter - sheetBefore) < 1.5 && overlayAfter == overlayBefore,
            $"after removal sheets and overlays are back at their original rectangles (sheet {sheetAfter} vs {sheetBefore}, " +
            $"overlay {overlayAfter} vs {overlayBefore})");

        _titleBar = first;
        _window.TitleBar = _titleBar;
        await Settle();
        var root = TemplateRoot(_titleBar);
        var inlineMargin = root.Margin;
        _titleBar.FlowDirection = FlowDirection.RightToLeft;
        await Settle();
        Check(Mode() == "inline" && FlowState(_titleBar) == "TitleBarRightToLeft" &&
            root.Margin == new Thickness(inlineMargin.Right, 0, inlineMargin.Left, 0),
            $"a re-added TitleBar still follows FlowDirection (state {FlowState(_titleBar)}, margin {Fmt(root.Margin)})");
        _titleBar.FlowDirection = FlowDirection.MatchParent;
        await Settle();
        // An entry the app added itself survives template changes.
        var appPassthrough = new BoxView();
        ((ITitleBar)_titleBar).PassthroughElements.Add(appPassthrough);
        var passthroughBefore = ((ITitleBar)_titleBar).PassthroughElements.Count;
        var customTemplate = new ControlTemplate(() =>
        {
            var custom = new Grid { BackgroundColor = Colors.Orange };
            Microsoft.Maui.Controls.Internals.NameScope.SetNameScope(custom, new Microsoft.Maui.Controls.Internals.NameScope());
            return custom;
        });
        _titleBar.ControlTemplate = customTemplate;
        await Settle();
        var customMargin = TemplateRoot(_titleBar).Margin;
        _titleBar.ControlTemplate = TitleBar.DefaultTemplate;
        // Two more round trips in one callback.
        _titleBar.ControlTemplate = customTemplate;
        _titleBar.ControlTemplate = TitleBar.DefaultTemplate;
        _titleBar.ControlTemplate = customTemplate;
        _titleBar.ControlTemplate = TitleBar.DefaultTemplate;
        await Settle();
        await Settle();
        var defaultAgain = TemplateRoot(_titleBar);
        var titleAgain = FindLabel(FindHost()!, TitleText);
        var leadAgain = (NSView)((View)_titleBar.LeadingContent!).Handler!.PlatformView!;
        var passthroughAfter = ((ITitleBar)_titleBar).PassthroughElements.Count;
        var appEntryKept = ((ITitleBar)_titleBar).PassthroughElements.Contains(appPassthrough);
        ((ITitleBar)_titleBar).PassthroughElements.Remove(appPassthrough);
        Check(titleAgain is { IsHiddenOrHasHiddenAncestor: false } && titleAgain.Frame.Width > 0 &&
            IsWithin(HitAt(Center(WindowRect(leadAgain))), leadAgain) && FindHost()!.Frame.Height >= 24 &&
            passthroughAfter == passthroughBefore && appEntryKept,
            $"back on the default template the title shows, the leading button gets the click and the old template's " +
            $"passthrough presenters are gone (host {FindHost()!.Frame}, passthrough {passthroughBefore} → {passthroughAfter})");
        Check(customMargin == Thickness.Zero && defaultAgain != root && defaultAgain.Margin == inlineMargin &&
            ActiveState(_titleBar) == (_nsWindow.IsKeyWindow ? "TitleBarTitleActive" : "TitleBarTitleInactive"),
            $"a custom template gets no inset, and switching back to the default template adapts the new root " +
            $"(custom {Fmt(customMargin)}, default {Fmt(defaultAgain.Margin)} vs {Fmt(inlineMargin)}, {ActiveState(_titleBar)})");

        var otherWindow = new NSWindow(new CGRect(0, 0, 200, 120), NSWindowStyle.Titled, NSBackingStore.Buffered, false)
        { ReleasedWhenClosed = false, Title = "Other" };
        var otherKey = await MakeKeyAsync(otherWindow) && !_nsWindow.IsKeyWindow;
        // Window.Activated is app-wide on AppKit; it mustn't mark a window that isn't key as active.
        if (_window.IsActivated)
            ((IWindow)_window).Deactivated();
        ((IWindow)_window).Activated();
        await Settle();
        var stateWhileOtherKey = ActiveState(_titleBar);
        otherWindow.Close();
        // The same TitleBar stays attached: only the key-window notification can make it active again.
        var regained = await MakeKeyAsync(_nsWindow);
        var stateAfterRegain = ActiveState(_titleBar);
        if (!(otherKey && regained) && Blocked("activation", "WindowServer did not switch the key window"))
            Check(true, "SKIPPED (no key window in this session): the active state follows this window's key status");
        else
            Check(otherKey && stateWhileOtherKey == "TitleBarTitleInactive" && regained && stateAfterRegain == "TitleBarTitleActive",
                $"the active state follows this window's key status, not app-wide activation (other key {otherKey}: " +
                $"{stateWhileOtherKey}; key again {regained}: {stateAfterRegain})");

        // A fresh TitleBar keeps its own Window.Activated handler, which runs after the backend's.
        var fresh = CreateTitleBar();
        _window.TitleBar = fresh;
        await Settle();
        var freshOther = new NSWindow(new CGRect(0, 0, 200, 120), NSWindowStyle.Titled, NSBackingStore.Buffered, false)
        { ReleasedWhenClosed = false, Title = "Other" };
        var freshOtherKey = await MakeKeyAsync(freshOther) && !_nsWindow.IsKeyWindow;
        if (_window.IsActivated)
            ((IWindow)_window).Deactivated();
        ((IWindow)_window).Activated();
        await Settle();
        var freshState = ActiveState(fresh);
        var freshKey = _nsWindow.IsKeyWindow;
        freshOther.Close();
        _window.TitleBar = _titleBar;
        await Settle();
        await MakeKeyAsync(_nsWindow);
        if (!freshOtherKey && Blocked("fresh-activation", "WindowServer did not make another window key"))
            Check(true, "SKIPPED (no key window in this session): a fresh replacement TitleBar stays inactive after app activation");
        else
            Check(freshOtherKey && !freshKey && freshState == "TitleBarTitleInactive",
                $"with another window key, a fresh replacement TitleBar stays inactive after app activation ({freshState}, key {freshKey})");
        context.Pass("lifecycle");

        // 9. A TitleBar moves between two windows, and a removed one is collected.
        var second = new Window(new ContentPage { Title = "Second" }) { Width = 500, Height = 300 };
        Application.Current!.OpenWindow(second);
        await Settle();
        _window.TitleBar = null;
        second.TitleBar = _titleBar;
        await Settle();
        var secondNative = (NSWindow)second.Handler!.PlatformView!;
        Check(Mode() == "none" && FindHost(secondNative) is { Window: { } w } && w == secondNative,
            "a TitleBar removed from one window shows in another");
        second.TitleBar = null;
        Application.Current.CloseWindow(second);
        await Settle();
        _window.TitleBar = _titleBar;
        await Settle();
        Check(Mode() == "inline", "it returns to the first window");
        var collected = await CollectedAfterRemovalAsync();
        Check(collected, "a removed TitleBar is not kept alive");
        context.Pass("move-and-leaks");

        // 10. Full screen, inline and stacked.
        await CheckFullScreenAsync();
        context.Pass("full-screen");

        // 11. The page-title item comes back while the TitleBar is hidden.
        await _navigation.PushAsync(details, false);
        await Settle();
        _titleBar.IsVisible = false;
        await Settle();
        Check(Mode() == "none" && HasPageTitleItem(), "hiding the TitleBar brings the page-title toolbar item back");
        _titleBar.IsVisible = true;
        await Settle();
        Check(Mode() == "stacked" && !HasPageTitleItem(), "showing it omits the item again");
        await _navigation.PopAsync(false);
        await Settle();
        context.Pass("page-title-item");
    }

    ContentPage CreateDetailsPage()
    {
        var page = new ContentPage { Title = "Details", Content = new Label { Text = "Details" } };
        page.SetAppThemeColor(VisualElement.BackgroundColorProperty, LightPage, DarkPage);
        page.ToolbarItems.Add(new ToolbarItem { Text = "Text item" });
        page.ToolbarItems.Add(new ToolbarItem
        {
            Text = "Icon", IconImageSource = new FontImageSource { Glyph = "★", Color = Colors.DarkGreen },
        });
        page.ToolbarItems.Add(new ToolbarItem { Text = "More item", Order = ToolbarItemOrder.Secondary });
        MacOSToolbar.SetSearchItem(page, new MacOSSearchToolbarItem { Placeholder = "Find" });
        return page;
    }

    NSView Container() => _nsWindow.ContentView!;

    NSView RootPageView() => (NSView)_navigation.Handler!.PlatformView!;

    static View TemplateRoot(TitleBar titleBar) => (View)((IContentView)titleBar).PresentedContent!;

    NSView? FindHost(NSWindow? window = null)
    {
        window ??= _nsWindow;
        foreach (var accessory in window.TitlebarAccessoryViewControllers)
            if (accessory.View.GetType().Name == "MacOSTitleBarHost")
                return accessory.View;
        return window.ContentView?.Subviews.FirstOrDefault(view => view.GetType().Name == "MacOSTitleBarHost");
    }

    NSTitlebarAccessoryViewController? FindAccessory() =>
        _nsWindow.TitlebarAccessoryViewControllers.FirstOrDefault(a => a.View.GetType().Name == "MacOSTitleBarHost");

    string Mode()
    {
        if (FindAccessory() != null)
            return "stacked";
        return FindHost() is { Superview: { } parent } && parent == Container() ? "inline" : "none";
    }

    bool HasPageTitleItem() => _nsWindow.Toolbar?.Items.Any(item => item.Identifier == "MauiTitle") == true;

    // The reservation, in points from the top of the content view.
    double ReservationFromTop()
    {
        var container = Container();
        return Mode() switch
        {
            "inline" => (double)FindHost()!.Frame.GetMaxY(),
            "stacked" => Math.Max(0, (double)(container.Frame.GetMaxY() - _nsWindow.ContentLayoutRect.GetMaxY())),
            _ => 0,
        };
    }

    void CheckRectangles(string mode, double reserve)
    {
        var bounds = Container().Bounds;
        var page = RootPageView().Frame;
        var marker = _ignoreSafeAreaMarker.Handler?.PlatformView as NSView;
        var markerTop = marker == null ? -1 : (double)Container().ConvertRectFromView(marker.Bounds, marker).Y;
        var homeView = (NSView)_home.Handler!.PlatformView!;
        var pageSafeTop = homeView.SafeAreaInsets.Top;
        Check(Math.Abs(page.Y - reserve) < 0.5 && Math.Abs(page.Height - (bounds.Height - reserve)) < 0.5 &&
            page.Width == bounds.Width && markerTop >= reserve - 0.5 && pageSafeTop == 0,
            $"{mode}: the page frame is the available bounds and an IgnoreSafeArea layout starts below the TitleBar " +
            $"with no native top inset (page {page}, reservation {reserve}, marker top {markerTop}, safe top {pageSafeTop})");
    }

    void CheckTemplateInset(string mode)
    {
        var root = TemplateRoot(_titleBar);
        var lights = LightsInContent();
        var rootFrame = WindowRect((NSView)root.Handler!.PlatformView!);
        if (mode == "inline")
            Check(root.Margin.Right == 0 && root.Margin.Left > 0 && rootFrame.X >= lights.GetMaxX(),
                $"inline: the default template's Windows space is gone and the traffic lights get room (margin {Fmt(root.Margin)}, " +
                $"root x {rootFrame.X}, lights to {lights.GetMaxX()})");
        else
            Check(root.Margin == Thickness.Zero, $"stacked: the row below the lights needs no inset (margin {Fmt(root.Margin)})");
    }

    CGRect LightsInContent()
    {
        CGRect? union = null;
        foreach (var kind in new[] { NSWindowButton.CloseButton, NSWindowButton.MiniaturizeButton, NSWindowButton.ZoomButton })
        {
            if (_nsWindow.StandardWindowButton(kind) is not { Hidden: false } button || button.Window != _nsWindow)
                continue;
            var rect = WindowRect(button);
            union = union is { } u ? u.UnionWith(rect) : rect;
        }
        return union ?? CGRect.Empty;
    }

    // A view's rectangle in top-left window coordinates.
    CGRect WindowRect(NSView view)
    {
        var rect = view.ConvertRectToView(view.Bounds, null);
        return new CGRect(rect.X, _nsWindow.Frame.Height - rect.GetMaxY(), rect.Width, rect.Height);
    }

    NSView? HitAt(CGPoint topLeft)
    {
        var theme = Container().Superview!;
        return theme.HitTest(new CGPoint(topLeft.X, _nsWindow.Frame.Height - topLeft.Y));
    }

    static bool IsWithin(NSView? hit, NSView target) => hit != null && (hit == target || hit.IsDescendantOf(target));

    IEnumerable<NSView> PassthroughViews() => ((ITitleBar)_titleBar).PassthroughElements
        .Select(element => element is IContentView { PresentedContent: IView presented } ? presented : element)
        .Select(view => view.Handler?.PlatformView as NSView)
        .OfType<NSView>()
        .Where(view => view.Window == _nsWindow && !view.IsHiddenOrHasHiddenAncestor && view.Frame.Width > 0);

    async Task CheckHitTestsAsync(string name)
    {
        await Settle();
        var host = FindHost()!;
        var lead = (NSView)_lead.Handler!.PlatformView!;
        var leadRect = WindowRect(lead);
        var titleRect = WindowRect(FindLabel(host, TitleText)!);
        var hostRect = WindowRect(host);
        var close = _nsWindow.StandardWindowButton(NSWindowButton.CloseButton)!;
        var closeRect = WindowRect(close);
        var search = (NSView)_search.Handler!.PlatformView!;
        var searchRect = WindowRect(search);
        var empty = EmptyBandPoint();
        var report = new
        {
            name, lead = leadRect.ToString(), title = titleRect.ToString(), host = hostRect.ToString(),
            empty = empty.ToString(), search = searchRect.ToString(),
            leadHit = HitAt(Center(leadRect))?.GetType().Name, titleHit = HitAt(Center(titleRect))?.GetType().Name,
            emptyHit = HitAt(empty)?.GetType().Name, closeHit = HitAt(Center(closeRect))?.GetType().Name,
            searchHit = HitAt(Center(searchRect))?.GetType().Name,
        };
        _context.AppendJson("hit-tests.jsonl", report);
        Check(IsWithin(HitAt(Center(leadRect)), lead) && IsWithin(HitAt(Center(searchRect)), search) &&
            HitAt(Center(titleRect)) == host && HitAt(empty) == host && HitAt(Center(closeRect)) == close,
            $"{name}: passthrough Lead and search get the hit; the title and empty band drag (host); the close light " +
            $"keeps its own ({report})");
    }

    // Empty band, in top-left window coordinates: just past the title block, towards the search field.
    CGPoint EmptyBandPoint()
    {
        var host = FindHost()!;
        var titleRect = WindowRect(FindLabel(host, TitleText)!);
        var subtitleRect = WindowRect(FindLabel(host, "Subtitle")!);
        var x = _window.FlowDirection == FlowDirection.RightToLeft
            ? Math.Min(titleRect.X, subtitleRect.X) - 3
            : Math.Max(titleRect.GetMaxX(), subtitleRect.GetMaxX()) + 3;
        return new CGPoint(x, WindowRect(host).GetMidY());
    }

    static string Fmt(Thickness t) => $"{t.Left},{t.Top},{t.Right},{t.Bottom}";

    static CGPoint Center(CGRect rect) => new(rect.GetMidX(), rect.GetMidY());

    static NSTextField? FindLabel(NSView view, string text)
    {
        if (view is NSTextField field && field.StringValue == text)
            return field;
        foreach (var child in view.Subviews)
            if (FindLabel(child, text) is { } found)
                return found;
        return null;
    }

    bool CollisionFree(string expectedMode, out string report)
    {
        var mode = Mode();
        var passthrough = PassthroughViews().Select(WindowRect).ToList();
        var lights = LightsInContent();
        var items = _nsWindow.Toolbar?.Items
            .Where(item => item.View is { IsHiddenOrHasHiddenAncestor: false } view && view.Window == _nsWindow &&
                view.Frame.Width > 0)
            .ToList() ?? new();
        var itemRects = items.Select(item => WindowRect(item.View!)).ToList();
        var overlaps = passthrough.Count(p => itemRects.Any(i => i.IntersectsWith(p)) || p.IntersectsWith(lights));
        var misses = items.Count(item => !IsWithin(HitAt(Center(WindowRect(item.View!))), item.View!));
        var root = (NSView)TemplateRoot(_titleBar).Handler!.PlatformView!;
        var rootRect = WindowRect(root);
        var titleLabel = FindLabel(FindHost()!, TitleText);
        var titleVisible = titleLabel is { IsHiddenOrHasHiddenAncestor: false } && titleLabel.Frame.Width > 0 &&
            !HasPageTitleItem() && _nsWindow.TitleVisibility == NSWindowTitleVisibility.Hidden;
        var clearOfLights = mode != "inline" || rootRect.X >= lights.GetMaxX() - 0.5;
        report = $"mode {mode}, passthrough {passthrough.Count}, items with views {items.Count}, overlaps {overlaps}, " +
            $"missed item hits {misses}, title visible {titleVisible}, template root x {rootRect.X} vs lights {lights.GetMaxX()}";
        _context.AppendJson("collisions.jsonl", new { report, width = (double)_nsWindow.Frame.Width, direction = _window.FlowDirection.ToString() });
        var enoughItems = expectedMode == "inline" ? items.Count == 0 : items.Count >= 2;
        return mode == expectedMode && passthrough.Count >= 2 && overlaps == 0 && misses == 0 && enoughItems &&
            titleVisible && clearOfLights;
    }

    async Task CheckPixelsAsync()
    {
        var light = await CaptureBandAsync(NSAppearance.NameAqua, "inline-light.png");
        var dark = await CaptureBandAsync(NSAppearance.NameDarkAqua, "inline-dark.png");
        NSApplication.SharedApplication.Appearance = NSAppearance.GetAppearance(NSAppearance.NameAqua);
        Application.Current!.UserAppTheme = AppTheme.Light;
        await Settle();
        _context.WriteJson("pixels.json", new { light, dark });
        Check(light.Band && light.UnderLights && light.Page && light.Glyphs > 30 &&
            dark.Band && dark.UnderLights && dark.Page && dark.Glyphs > 30,
            $"light and dark: the band colour fills the TitleBar, including under the traffic lights, the page starts " +
            $"below it and the title is drawn (light {light}, dark {dark})");
    }

    async Task<BandPixels> CaptureBandAsync(NSString appearance, string file)
    {
        NSApplication.SharedApplication.Appearance = NSAppearance.GetAppearance(appearance);
        Application.Current!.UserAppTheme = appearance == NSAppearance.NameDarkAqua ? AppTheme.Dark : AppTheme.Light;
        await Settle();
        await Task.Delay(300);
        await Settle();
        var dark = appearance == NSAppearance.NameDarkAqua;
        var band = dark ? DarkBand : LightBand;
        var page = dark ? DarkPage : LightPage;
        var bitmap = _context.CaptureWindowBitmap(_nsWindow, file);
        var scale = bitmap.Width / (double)_nsWindow.Frame.Width;
        var host = WindowRect(FindHost()!);
        var title = WindowRect(FindLabel(FindHost()!, TitleText)!);
        var glyphs = 0;
        for (var y = (int)(title.Y * scale); y < (int)(title.GetMaxY() * scale); y++)
            for (var x = (int)(title.X * scale); x < (int)(title.GetMaxX() * scale); x++)
                if (!Near(bitmap, x, y, band, 60))
                    glyphs++;
        return new BandPixels(
            Near(bitmap, (int)((host.GetMaxX() - 20) * scale), (int)((host.Y + 3) * scale), band),
            Near(bitmap, (int)(4 * scale), (int)((host.GetMaxY() - 3) * scale), band),
            Near(bitmap, (int)(_nsWindow.Frame.Width / 2 * scale), (int)((host.GetMaxY() + 30) * scale), page),
            glyphs);
    }

    static bool Near(RuntimeBitmap bitmap, int x, int y, Color color, int tolerance = 24)
    {
        if (x < 0 || y < 0 || x >= bitmap.Width || y >= bitmap.Height)
            return false;
        var p = y * bitmap.BytesPerRow + x * bitmap.SamplesPerPixel;
        return Math.Abs(bitmap.Pixels[p] - color.Red * 255) <= tolerance &&
            Math.Abs(bitmap.Pixels[p + 1] - color.Green * 255) <= tolerance &&
            Math.Abs(bitmap.Pixels[p + 2] - color.Blue * 255) <= tolerance;
    }

    sealed record BandPixels(bool Band, bool UnderLights, bool Page, int Glyphs);

    NSView? OverlayEffectView() => Container().Subviews.OfType<NSVisualEffectView>().LastOrDefault();

    CGRect ExpectedOverlay(double reserve)
    {
        var safe = Container().SafeAreaRect;
        var top = Math.Max(reserve, (double)safe.Y);
        return new CGRect(safe.X + 20, top + 20, safe.Width - 40, safe.GetMaxY() - top - 40);
    }

    async Task<CGRect> OverlayFrameAsync(Func<Task>? whileOpen = null)
    {
        var modal = new ContentPage { Content = new Label { Text = "Overlay" } };
        MacOSPage.SetModalPresentationStyle(modal, MacOSModalPresentationStyle.Overlay);
        await _window.Navigation.PushModalAsync(modal, false);
        await Settle();
        var frame = OverlayEffectView()?.Frame ?? CGRect.Empty;
        if (whileOpen != null)
            await whileOpen();
        await _window.Navigation.PopModalAsync(false);
        await Settle();
        return frame;
    }

    async Task<double> SheetTopAsync() => (await SheetTopsAsync())[0];

    async Task<List<double>> SheetTopsAsync(params Func<Task>[] steps) =>
        (await SheetFramesAsync(160, steps)).Select(frame => frame.Top).ToList();

    // The sheet's top edge (in points from the top of the parent window) and height, when it opens and after each step.
    async Task<List<(double Top, double Height)>> SheetFramesAsync(double height, params Func<Task>[] steps)
    {
        var tops = new List<(double Top, double Height)>();
        var modal = new ContentPage { Content = new Label { Text = "Sheet" } };
        MacOSPage.SetModalPresentationStyle(modal, MacOSModalPresentationStyle.Sheet);
        MacOSPage.SetModalSheetWidth(modal, 300);
        MacOSPage.SetModalSheetHeight(modal, height);
        await _window.Navigation.PushModalAsync(modal, false);
        var sheet = await WaitForAsync(() => _nsWindow.AttachedSheet, 3000);
        if (sheet != null)
        {
            // Wait for the attach animation to settle.
            var last = sheet.Frame;
            for (var i = 0; i < 40; i++)
            {
                await Task.Delay(50);
                await RuntimeTestContext.FlushMainQueueAsync();
                if (sheet.Frame == last && i > 6)
                    break;
                last = sheet.Frame;
            }
            tops.Add(((double)(_nsWindow.Frame.GetMaxY() - sheet.Frame.GetMaxY()), (double)sheet.Frame.Height));
            foreach (var step in steps)
            {
                await step();
                tops.Add(((double)(_nsWindow.Frame.GetMaxY() - sheet.Frame.GetMaxY()), (double)sheet.Frame.Height));
            }
        }
        await _window.Navigation.PopModalAsync(false);
        await WaitForAsync(() => _nsWindow.AttachedSheet == null ? _nsWindow : null, 3000);
        await Settle();
        if (tops.Count == 0)
            tops.Add((-1, -1));
        return tops;
    }

    async Task CheckDoubleClickAsync()
    {
        var host = FindHost()!;
        var empty = EmptyBandPoint();
        var point = new CGPoint(empty.X, _nsWindow.Frame.Height - empty.Y);
        var domain = NSUserDefaults.ArgumentDomain;
        var saved = NSUserDefaults.StandardUserDefaults.GetVolatileDomain(domain);
        void Setting(string value) => NSUserDefaults.StandardUserDefaults.SetVolatileDomain(
            NSDictionary.FromObjectAndKey(new NSString(value), new NSString("AppleActionOnDoubleClick")), domain);
        void DoubleClick() => host.MouseDown(NSEvent.MouseEvent(NSEventType.LeftMouseDown, point, 0,
            NSProcessInfo.ProcessInfo.SystemUptime, _nsWindow.WindowNumber, null!, 0, 2, 1));
        try
        {
            Check(HitAt(empty) == host, "the double-click point is empty band");
            var frame = _nsWindow.Frame;
            Setting("None");
            DoubleClick();
            await Settle();
            Check(!_nsWindow.IsZoomed && !_nsWindow.IsMiniaturized && _nsWindow.Frame == frame, "None: a double-click does nothing");

            Setting("Maximize");
            DoubleClick();
            var zoomed = await WaitForAsync(() => _nsWindow.IsZoomed ? _nsWindow : null, 3000) != null;
            DoubleClick();
            var restored = await WaitForAsync(() => _nsWindow.IsZoomed ? null : _nsWindow, 3000) != null;
            Check(zoomed && restored, $"Maximize: a double-click zooms and a second one restores (zoomed {zoomed}, restored {restored})");

            Setting("Minimize");
            DoubleClick();
            var minimized = await WaitForAsync(() => _nsWindow.IsMiniaturized ? _nsWindow : null, 5000) != null;
            _nsWindow.Deminiaturize(null);
            await WaitForAsync(() => _nsWindow.IsMiniaturized ? null : _nsWindow, 5000);
            Check(minimized, "Minimize: a double-click minimizes the window");
        }
        finally
        {
            if (saved != null)
                NSUserDefaults.StandardUserDefaults.SetVolatileDomain(saved, domain);
            else
                NSUserDefaults.StandardUserDefaults.RemoveVolatileDomain(domain);
        }
        await MakeKeyAsync(_nsWindow);
        _window.Width = 900;
        _window.Height = 560;
        await Settle();
    }

    async Task<bool> CollectedAfterRemovalAsync()
    {
        var reference = await AddAndRemoveTemporaryAsync();
        for (var i = 0; i < 6 && reference.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(50);
            await RuntimeTestContext.FlushMainQueueAsync();
        }
        return !reference.IsAlive;
    }

    async Task<WeakReference> AddAndRemoveTemporaryAsync()
    {
        var current = _titleBar;
        var temporary = new TitleBar { Title = "Temporary" };
        _window.TitleBar = temporary;
        await Settle();
        var shown = Mode() == "inline";
        _window.TitleBar = current;
        await Settle();
        Check(shown && Mode() == "inline", "a temporary TitleBar shows and is replaced");
        return new WeakReference(temporary);
    }

    async Task CheckFullScreenAsync()
    {
        _nsWindow.CollectionBehavior |= NSWindowCollectionBehavior.FullScreenPrimary;
        await MakeKeyAsync(_nsWindow);
        var inlineMargin = TemplateRoot(_titleBar).Margin;
        var entered = await ToggleFullScreenAsync(true);
        if (!entered && Blocked("full-screen", $"the window did not enter full screen ({KeyState()})"))
        {
            Check(true, "SKIPPED (no interactive session): the window enters full screen");
            Check(true, "SKIPPED (no interactive session): full screen, inline and stacked");
            return;
        }
        Check(entered, $"the window enters full screen ({KeyState()})");
        var host = FindHost()!;
        var fullScreenInline = Mode() == "inline" && host.Frame.Y == 0 && host.Frame.Height >= 20 &&
            TemplateRoot(_titleBar).Margin == Thickness.Zero &&
            Math.Abs(RootPageView().Frame.Y - host.Frame.GetMaxY()) < 0.5;
        _context.Capture(_nsWindow, "fullscreen-inline.png");
        _context.WriteJson("fullscreen-inline.json", new
        {
            mode = Mode(), host = host.Frame.ToString(), margin = Fmt(TemplateRoot(_titleBar).Margin),
            page = RootPageView().Frame.ToString(), window = _nsWindow.Frame.ToString(),
        });
        await _navigation.PushAsync(CreateDetailsPage(), false);
        await Settle();
        await Task.Delay(500);
        await Settle();
        var accessory = FindAccessory();
        host = FindHost()!;
        var fullScreenStacked = InFullScreen() && Mode() == "stacked" && accessory != null && host.Frame.Height >= 20 &&
            accessory.FullScreenMinHeight == host.Frame.Height && host.Window != null &&
            host.VisibleRect().Height == host.Frame.Height;
        _context.WriteJson("fullscreen-stacked.json", new
        {
            mode = Mode(), host = host.Frame.ToString(), min = (double)(accessory?.FullScreenMinHeight ?? -1),
            visible = host.VisibleRect().ToString(), page = RootPageView().Frame.ToString(),
        });
        await _navigation.PopAsync(false);
        await Settle();
        var stillFullScreen = InFullScreen();
        var exited = stillFullScreen && await ToggleFullScreenAsync(false);
        await Settle();
        Check(fullScreenInline && fullScreenStacked && exited && Mode() == "inline" &&
            TemplateRoot(_titleBar).Margin == inlineMargin,
            $"full screen: inline stays at the top with no traffic-light inset, stacked keeps its whole row visible, and " +
            $"leaving restores the inset (inline {fullScreenInline}, stacked {fullScreenStacked}, exited {exited}, " +
            $"margin {Fmt(TemplateRoot(_titleBar).Margin)} vs {Fmt(inlineMargin)})");
    }

    bool InFullScreen() => _nsWindow.StyleMask.HasFlag(NSWindowStyle.FullScreenWindow);

    async Task<bool> ToggleFullScreenAsync(bool enter)
    {
        if (InFullScreen() == enter)
            return true;
        var done = new TaskCompletionSource<bool>();
        var name = enter ? NSWindow.DidEnterFullScreenNotification : NSWindow.DidExitFullScreenNotification;
        var observer = NSNotificationCenter.DefaultCenter.AddObserver(name, _ => done.TrySetResult(true), _nsWindow);
        try
        {
            _nsWindow.ToggleFullScreen(null);
            await Task.WhenAny(done.Task, Task.Delay(8000));
        }
        finally
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        }
        await Task.Delay(600);
        await Settle();
        return InFullScreen() == enter;
    }

    static string? FlowState(TitleBar titleBar) => VisualStateManager.GetVisualStateGroups(TemplateRoot(titleBar))
        .FirstOrDefault(group => group.Name == "FlowDirectionGroup")?.CurrentState?.Name;

    static string? ActiveState(TitleBar titleBar) => VisualStateManager.GetVisualStateGroups(TemplateRoot(titleBar))
        .FirstOrDefault(group => group.States.Any(state => state.Name == "TitleBarTitleActive"))?.CurrentState?.Name;

    sealed record Rectangles(string Page, bool Transparent, NSTitlebarSeparatorStyle Separator, NSWindowTitleVisibility Visibility);

    Rectangles Snapshot() => new(RootPageView().Frame.ToString(), _nsWindow.TitlebarAppearsTransparent,
        _nsWindow.TitlebarSeparatorStyle, _nsWindow.TitleVisibility);

    bool SameAs(Rectangles before) => Snapshot() == before && FindHost() is not { Superview: not null };

    static async Task<T?> WaitForAsync<T>(Func<T?> probe, int milliseconds) where T : class
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (true)
        {
            if (probe() is { } value)
                return value;
            if (DateTime.UtcNow > deadline)
                return null;
            await Task.Delay(30);
            await RuntimeTestContext.FlushMainQueueAsync();
        }
    }

    static async Task Settle()
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        await Task.Delay(60);
        await RuntimeTestContext.FlushMainQueueAsync();
    }

    async Task<bool> MakeKeyAsync(NSWindow window)
    {
        var app = NSApplication.SharedApplication;
        var hideAt = DateTime.UtcNow.AddSeconds(2);
        var deadline = DateTime.UtcNow.AddSeconds(8);
        var hidden = false;
        while (true)
        {
#pragma warning disable CA1422 // The only activation that is not a request on macOS 14 and later.
            app.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
            window.MakeKeyAndOrderFront(null);
            await Task.Delay(50);
            await RuntimeTestContext.FlushMainQueueAsync();
            if (window.IsKeyWindow || DateTime.UtcNow > deadline)
                break;
            if (!hidden && DateTime.UtcNow > hideAt)
            {
                hidden = true;
                app.Hide(app);
                await Task.Delay(200);
                await RuntimeTestContext.FlushMainQueueAsync();
            }
        }
        await Settle();
        _context.AppendJson("activation.jsonl", new { hidden, state = KeyState() });
        return window.IsKeyWindow;
    }

    // A locked or non-interactive console can't make a window key or enter full screen. Locally that is recorded as
    // blocked and skipped; on CI (CI=true) the strict check runs and fails.
    bool Blocked(string name, string reason)
    {
        if (Environment.GetEnvironmentVariable("CI") == "true")
            return false;
        _context.WriteJson($"blocked-{name}.json", new { reason, state = KeyState() });
        Console.WriteLine($"SKIP {name}: {reason}");
        return true;
    }

    static string KeyState()
    {
        var app = NSApplication.SharedApplication;
        return $"active {app.Active}, key '{app.KeyWindow?.Title}'";
    }
}
