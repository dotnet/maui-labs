using System.Runtime.CompilerServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.MacOS.Handlers;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace MacOS.RuntimeTests.Scenarios.ShellFlyoutBackground;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(new("shell-flyout-background", 10,
        context => new ShellFlyoutBackgroundScenario().CreateDelegate(context), ExpectedAssertions: 21));
}

// Shell.FlyoutBackgroundColor and FlyoutBackground paint the whole sidebar column, including the strip under the
// traffic lights above the FlyoutContent, instead of the sidebar material drawing over them.
sealed class ShellFlyoutBackgroundScenario : MauiRuntimeScenario
{
    const string SidebarColorKey = "SidebarColor";
    static readonly Color Light = Color.FromRgb(0xFF, 0xD6, 0xE8);
    static readonly Color Dark = Color.FromRgb(0x12, 0x3A, 0x20);
    static readonly Color Recolored = Color.FromRgb(0x20, 0x40, 0xA0);
    readonly Shell _shell = CreateShell(FlyoutBehavior.Locked, nativeSidebar: false);
    RuntimeTestContext _context = null!;
    Window? _nextWindow;

    protected override void Prepare(RuntimeTestContext context)
    {
        _shell.Resources[SidebarColorKey] = Light;
        _shell.SetDynamicResource(Shell.FlyoutBackgroundColorProperty, SidebarColorKey);
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        if (_nextWindow is { } next)
        {
            _nextWindow = null;
            return next;
        }
        return new(_shell) { Width = 900, Height = 600, Title = "Shell flyout background" };
    }

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        _context = context;
        var application = Application.Current!;
        application.UserAppTheme = AppTheme.Light;
        var nativeWindow = (NSWindow)window.Handler!.PlatformView!;
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
        nativeWindow.MakeKeyAndOrderFront(null);

        var light = await Measure(nativeWindow, "light");
        if (!Matches(light.Strip, Light))
        {
            context.Assert(true, $"The title-bar strip above the sidebar shows {light.Strip}, not FlyoutBackgroundColor {ToRgb(Light)}.");
            context.BaselineFailure("shell-flyout-background.material-over-color",
                "BASELINE_FLYOUT_BACKGROUND: the sidebar material covers Shell.FlyoutBackgroundColor under the title bar.");
            return;
        }
        context.Assert(Matches(light.Strip, Light), $"The strip under the traffic lights is FlyoutBackgroundColor ({light.Strip}).");
        context.Assert(Matches(light.Body, Light), $"The sidebar below the FlyoutContent is FlyoutBackgroundColor ({light.Body}).");
        context.Pass("light");

        // The background only paints: the strip under the traffic lights still hit-tests to the sidebar itself, as
        // without a background, so title-bar drags and clicks there behave as before.
        var sidebarView = ((NSSplitViewController)nativeWindow.ContentViewController!).SplitViewItems[0].ViewController.View;
        var top = new CGPoint(sidebarView.Bounds.GetMidX(), sidebarView.IsFlipped ? 6 : sidebarView.Bounds.Height - 6);
        var hit = sidebarView.HitTest(sidebarView.Superview!.ConvertPointFromView(top, sidebarView));
        context.Assert(ReferenceEquals(hit, sidebarView),
            $"The painted strip hit-tests to the sidebar, not to its background view ({hit?.GetType().Name}).");
        context.Pass("hit-test");

        // The theme switch the gallery does: the app theme changes and the DynamicResource follows it.
        application.UserAppTheme = AppTheme.Dark;
        _shell.Resources[SidebarColorKey] = Dark;
        var dark = await Measure(nativeWindow, "dark");
        context.Assert(nativeWindow.EffectiveAppearance.Name == NSAppearance.NameDarkAqua, "The window follows the dark app theme.");
        context.Assert(Matches(dark.Strip, Dark), $"After the theme switch the strip is the new colour ({dark.Strip}).");
        context.Assert(Matches(dark.Body, Dark), $"After the theme switch the sidebar body is the new colour ({dark.Body}).");
        context.Pass("theme-switch");

        // As on .NET MAUI's other platforms, a FlyoutBackground brush wins over FlyoutBackgroundColor.
        _shell.FlyoutBackground = new LinearGradientBrush(
            [new GradientStop(Colors.Red, 0), new GradientStop(Colors.Blue, 1)], new Point(0, 0), new Point(0, 1));
        var gradient = await Measure(nativeWindow, "gradient");
        context.Assert(gradient.Strip is { R: > 200, B: < 60 }, $"The gradient starts red at the top, under the title bar ({gradient.Strip}).");
        context.Assert(gradient.Body is { B: > 150, R: < 100 }, $"The gradient ends blue at the bottom of the sidebar ({gradient.Body}).");
        context.Pass("gradient");

        // MAUI raises these changes on the brush, not on Shell.FlyoutBackground.
        ((GradientBrush)_shell.FlyoutBackground).GradientStops.Clear();
        var emptied = await Measure(nativeWindow, "gradient-emptied");
        context.Assert(Matches(emptied.Strip, Dark) && Matches(emptied.Body, Dark),
            $"Emptying the assigned gradient's stops falls back to FlyoutBackgroundColor ({emptied.Strip}, {emptied.Body}).");
        var solid = new SolidColorBrush(Colors.Orange);
        _shell.FlyoutBackground = solid;
        await Measure(nativeWindow, "solid-brush");
        solid.Color = Recolored;
        var recolored = await Measure(nativeWindow, "solid-brush-recolored");
        context.Assert(Matches(recolored.Strip, Recolored) && Matches(recolored.Body, Recolored),
            $"Changing the assigned SolidColorBrush's Color repaints the sidebar ({recolored.Strip}, {recolored.Body}).");

        // An equal brush assigned in its place raises no FlyoutBackground change (BindableProperty compares with
        // Equals), as for VisualElement.Background. A change to the previous instance repaints from the Shell's brush
        // and follows that instance from then on.
        var equal = new SolidColorBrush(Recolored);
        _shell.FlyoutBackground = equal;
        solid.Color = Colors.Orange;
        var previous = await Measure(nativeWindow, "equal-brush-previous-changed");
        context.Assert(ReferenceEquals(_shell.FlyoutBackground, equal) && Matches(previous.Strip, Recolored),
            $"A change to the replaced brush repaints from the equal brush the Shell holds ({previous.Strip}).");
        equal.Color = Light;
        var followed = await Measure(nativeWindow, "equal-brush-recolored");
        context.Assert(Matches(followed.Strip, Light) && Matches(followed.Body, Light),
            $"The sidebar then follows the equal brush's own changes ({followed.Strip}, {followed.Body}).");
        context.Pass("brush-in-place");

        // A brush changed on a worker thread repaints the sidebar on the main thread; AppKit rejects views touched
        // elsewhere.
        NSApplication.CheckForIllegalCrossThreadCalls = true;
        var offMain = new LinearGradientBrush(
            [new GradientStop(Colors.Red, 0), new GradientStop(Colors.Blue, 1)], new Point(0, 0), new Point(0, 1));
        _shell.FlyoutBackground = offMain;
        await Measure(nativeWindow, "gradient-off-main");
        var failure = await Task.Run(() =>
        {
            try
            {
                offMain.GradientStops.Clear();
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        });
        var offMainEmptied = await Measure(nativeWindow, "gradient-emptied-off-main");
        context.Assert(failure == null && Matches(offMainEmptied.Strip, Dark) && Matches(offMainEmptied.Body, Dark),
            $"Emptying the gradient on a worker thread repaints FlyoutBackgroundColor on the main thread ({failure?.GetType().Name}: {failure?.Message}; {offMainEmptied.Strip}).");
        context.Pass("brush-off-main");

        _shell.ClearValue(Shell.FlyoutBackgroundProperty);
        // Setting a value replaces the DynamicResource, which ClearValue alone would leave in place.
        _shell.FlyoutBackgroundColor = null;
        var cleared = await Measure(nativeWindow, "cleared");
        // The material blends what is behind the window, so it is only required to be none of the colours set before.
        context.Assert(new[] { Light, Dark, Recolored, Colors.Orange }.All(color => !Matches(cleared.Strip, color, 8)),
            $"Without a flyout background the sidebar material shows again ({cleared.Strip}).");
        context.Assert(Math.Abs(cleared.Strip.R - cleared.Strip.G) < 20 && Math.Abs(cleared.Strip.G - cleared.Strip.B) < 20,
            $"The material is the neutral sidebar material, not a leftover colour or gradient ({cleared.Strip}).");
        context.Pass("cleared");

        // The native source-list sidebar, in a Flyout Shell opened after it starts collapsed.
        var nativeShell = CreateShell(FlyoutBehavior.Flyout, nativeSidebar: true);
        nativeShell.FlyoutBackgroundColor = Dark;
        var other = new Window(nativeShell) { Width = 900, Height = 600, Title = "Native sidebar background" };
        _nextWindow = other;
        application.OpenWindow(other);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (other.Handler?.PlatformView is not NSWindow && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        var otherWindow = (NSWindow)other.Handler!.PlatformView!;
        otherWindow.MakeKeyAndOrderFront(null);
        await Settle(otherWindow);
        var split = (NSSplitViewController)otherWindow.ContentViewController!;
        context.Assert(split.SplitViewItems[0].Collapsed, "The Flyout sidebar starts collapsed.");
        nativeShell.FlyoutIsPresented = true;
        await Task.Delay(500);
        var native = await Measure(otherWindow, "native-flyout");
        context.Assert(!split.SplitViewItems[0].Collapsed && Matches(native.Strip, Dark),
            $"The reopened native sidebar has FlyoutBackgroundColor under the traffic lights ({native.Strip}).");
        context.Assert(Matches(native.Body, Dark), $"The native sidebar's body below its rows is FlyoutBackgroundColor ({native.Body}).");
        application.CloseWindow(other);
        await Settle(nativeWindow);
        context.Pass("native-flyout");

        // A disconnected handler reused for another Shell builds a new sidebar, which must get its own background.
        var first = CreateShell(FlyoutBehavior.Locked, nativeSidebar: false);
        first.FlyoutBackgroundColor = Light;
        var handler = new ShellHandler();
        handler.SetMauiContext(window.Handler.MauiContext!);
        handler.SetVirtualView(first);
        var firstSidebar = SidebarOf(handler.PlatformView);
        ((IElementHandler)handler).DisconnectHandler();
        var second = CreateShell(FlyoutBehavior.Locked, nativeSidebar: false);
        second.FlyoutBackgroundColor = Recolored;
        handler.SetVirtualView(second);
        var secondSidebar = SidebarOf(handler.PlatformView);
        var painted = secondSidebar.Subviews.Any(view => !view.Hidden && view.Layer?.BackgroundColor is { } color &&
            Matches(new((int)Math.Round(color.Components[0] * 255), (int)Math.Round(color.Components[1] * 255),
                (int)Math.Round(color.Components[2] * 255)), Recolored, 1));
        context.Assert(!ReferenceEquals(firstSidebar, secondSidebar) && painted,
            "A reconnected handler paints the second Shell's FlyoutBackgroundColor in its new sidebar.");
        ((IElementHandler)handler).DisconnectHandler();
        context.Pass("reconnect");

        // A Shell the app leaves alone gets MAUI's default white (dark: black) FlyoutBackgroundColor binding, which
        // other platforms paint. On AppKit it keeps the sidebar material.
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            application.UserAppTheme = theme;
            var untouched = CreateShell(FlyoutBehavior.Locked, nativeSidebar: false);
            var untouchedWindow = new Window(untouched) { Width = 900, Height = 600, Title = $"Default sidebar {theme}" };
            _nextWindow = untouchedWindow;
            application.OpenWindow(untouchedWindow);
            var openBy = DateTime.UtcNow.AddSeconds(5);
            while (untouchedWindow.Handler?.PlatformView is not NSWindow && DateTime.UtcNow < openBy)
                await Task.Delay(50);
            var untouchedNative = (NSWindow)untouchedWindow.Handler!.PlatformView!;
            untouchedNative.MakeKeyAndOrderFront(null);
            var shown = await Measure(untouchedNative, $"default-{theme.ToString().ToLowerInvariant()}");
            var themeDefault = theme == AppTheme.Dark ? Colors.Black : Colors.White;
            var backgroundShown = SidebarOf(untouched.Handler!.PlatformView as NSView ?? throw new InvalidOperationException("No Shell view."))
                .Subviews.Any(view => !view.Hidden && view.GetType().Name == "SidebarBackgroundView");
            context.Assert(Equals(untouched.FlyoutBackgroundColor, themeDefault) && !backgroundShown && !Matches(shown.Strip, themeDefault, 3),
                $"An untouched Shell's default {theme} FlyoutBackgroundColor keeps the sidebar material ({untouched.FlyoutBackgroundColor}, painted={backgroundShown}, {shown.Strip}).");
            application.CloseWindow(untouchedWindow);
            await Settle(nativeWindow);
        }
        context.Pass("default-color");
    }

    static NSVisualEffectView SidebarOf(NSView view) => FindSidebar(view)
        ?? throw new InvalidOperationException("The Shell has no sidebar effect view.");

    static NSVisualEffectView? FindSidebar(NSView view) => view is NSVisualEffectView { Material: NSVisualEffectMaterial.Sidebar } sidebar
        ? sidebar
        : view.Subviews.Select(FindSidebar).FirstOrDefault(found => found != null);

    // The strip is the sidebar's part of the title bar, right of the traffic lights and the toggle-sidebar button;
    // the body is the bottom of the sidebar, below the FlyoutContent or the outline's rows.
    async Task<(Rgb Strip, Rgb Body)> Measure(NSWindow window, string name)
    {
        await Settle(window);
        window.DisplayIfNeeded();
        CATransaction.Flush();
        await Task.Delay(150);
        await RuntimeTestContext.FlushMainQueueAsync();
        var split = (NSSplitViewController)window.ContentViewController!;
        var sidebar = split.SplitViewItems[0].ViewController.View;
        var bitmap = _context.CaptureWindowBitmap(window, $"{name}.png");
        var scale = bitmap.Width / (double)window.Frame.Width;
        var height = (double)window.Frame.Height;
        var rect = sidebar.ConvertRectToView(sidebar.Bounds, null);
        var titlebarBottom = height - (double)window.ContentLayoutRect.GetMaxY();
        var sidebarTop = height - (double)rect.GetMaxY();
        var sidebarBottom = height - (double)rect.Y;
        var strip = Average(bitmap, scale, (double)rect.GetMaxX() - 100, sidebarTop + 8, (double)rect.GetMaxX() - 12, titlebarBottom - 8);
        var body = Average(bitmap, scale, (double)rect.X + 40, sidebarBottom - 100, (double)rect.GetMaxX() - 12, sidebarBottom - 40);
        _context.AppendJson("states.jsonl", new { name, rect = rect.ToString(), titlebarBottom, strip = strip.ToString(), body = body.ToString() });
        return (strip, body);
    }

    static Rgb Average(RuntimeBitmap bitmap, double scale, double x0, double y0, double x1, double y1)
    {
        long r = 0, g = 0, b = 0, count = 0;
        for (var y = (int)Math.Ceiling(y0 * scale); y < (int)(y1 * scale); y++)
        for (var x = (int)Math.Ceiling(x0 * scale); x < (int)(x1 * scale); x++)
        {
            var p = y * bitmap.BytesPerRow + x * bitmap.SamplesPerPixel;
            r += bitmap.Pixels[p];
            g += bitmap.Pixels[p + 1];
            b += bitmap.Pixels[p + 2];
            count++;
        }
        if (count == 0)
            throw new InvalidOperationException("Empty sample region.");
        return new((int)(r / count), (int)(g / count), (int)(b / count));
    }

    static bool Matches(Rgb actual, Color expected, int tolerance = 6)
    {
        var e = ToRgb(expected);
        return Math.Abs(actual.R - e.R) <= tolerance && Math.Abs(actual.G - e.G) <= tolerance && Math.Abs(actual.B - e.B) <= tolerance;
    }

    static Rgb ToRgb(Color color) => new((int)Math.Round(color.Red * 255), (int)Math.Round(color.Green * 255), (int)Math.Round(color.Blue * 255));

    static Shell CreateShell(FlyoutBehavior behavior, bool nativeSidebar)
    {
        var shell = new Shell { FlyoutBehavior = behavior, FlyoutWidth = 280 };
        MacOSShell.SetUseNativeSidebar(shell, nativeSidebar);
        if (!nativeSidebar)
            shell.FlyoutContent = new VerticalStackLayout { Children = { new Label { Text = "Sidebar content", Margin = 12 } } };
        foreach (var title in new[] { "Inbox", "Archive" })
            shell.Items.Add(new ShellContent
            {
                Title = title,
                Content = new ContentPage { Title = title, Content = new Label { Text = $"{title} page" } },
            });
        return shell;
    }

    static async Task Settle(NSWindow window)
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        window.ContentView?.LayoutSubtreeIfNeeded();
        await Task.Delay(200);
        await RuntimeTestContext.FlushMainQueueAsync();
    }

    readonly record struct Rgb(int R, int G, int B)
    {
        public override string ToString() => $"rgb({R}, {G}, {B})";
    }
}
