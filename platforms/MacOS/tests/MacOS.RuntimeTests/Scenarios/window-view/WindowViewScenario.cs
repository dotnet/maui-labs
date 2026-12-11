using System.Runtime.CompilerServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Platforms.MacOS.Handlers;
using Microsoft.Maui.Controls.Shapes;

namespace MacOS.RuntimeTests.Scenarios.WindowView;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("window-view", 13, context => new WindowViewScenario().CreateDelegate(context),
            ExpectedAssertions: 44));
}

sealed class WindowViewScenario : MauiRuntimeScenario
{
    sealed class Probe : View;

    sealed class ProbeHandler() : MacOSViewHandler<Probe, NSView>(ViewMapper)
    {
        protected override NSView CreatePlatformView() => new();
    }

    sealed class CachedProbe : View;

    // A handler that reuses a cached native view, so a replacement handler connects to the same NSView
    // before the replaced handler is disconnected.
    sealed class CachedProbeHandler() : MacOSViewHandler<CachedProbe, NSView>(ViewMapper)
    {
        static NSView? s_cached;
        protected override NSView CreatePlatformView() => s_cached ??= new();
    }

    readonly VerticalStackLayout _root = new() { Spacing = 12, Padding = 20 };
    readonly HorizontalStackLayout _directional = new() { FlowDirection = FlowDirection.RightToLeft };
    readonly BoxView _leading = new() { Color = Colors.Red, WidthRequest = 60, HeightRequest = 30 };
    readonly ContentView _content = new() { MaximumWidthRequest = 140, HorizontalOptions = LayoutOptions.Start };
    readonly FlexLayout _flex = new() { WidthRequest = 150, HorizontalOptions = LayoutOptions.Start, Wrap = FlexWrap.Wrap };
    readonly Grid _gradient = new() { HeightRequest = 60 };
    readonly BoxView _rotated = new() { Color = Colors.Blue };
    Rect _whenCreated;
    int _sizesChanged;

    public override void Configure(MauiAppBuilder builder) =>
        builder.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<Probe, ProbeHandler>();
            handlers.AddHandler<CachedProbe, CachedProbeHandler>();
        });

    public override Window CreateWindow(IActivationState? activationState)
    {
        _directional.Children.Add(_leading);
        _directional.Children.Add(new BoxView { Color = Colors.Green, WidthRequest = 40, HeightRequest = 30 });
        var drawing = new AbsoluteLayout { HeightRequest = 90 };
        AbsoluteLayout.SetLayoutBounds(_rotated, new Rect(70, 10, 44, 26));
        drawing.Children.Add(_rotated);
        _gradient.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Blue, 0), new(Colors.Orange, 1),
        }, new Point(0, 0), new Point(1, 0));
        _content.Background = new RadialGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.Orange, 1),
        });
        var inner = new FlexLayout { Wrap = FlexWrap.Wrap };
        for (var i = 0; i < 3; i++)
        {
            _flex.Children.Add(Tile());
            inner.Children.Add(Tile());
        }
        _content.Content = inner;
        _root.Children.Add(_directional);
        _root.Children.Add(drawing);
        _root.Children.Add(_gradient);
        _root.Children.Add(_flex);
        _root.Children.Add(_content);

        var window = new Window(new ContentPage { Content = _root, BackgroundColor = Colors.White })
        {
            Width = 680,
            Height = 500,
            X = 32,
            Y = 64,
        };
        window.Created += (_, _) => _whenCreated = ManagedFrame(window);
        window.SizeChanged += (_, _) => _sizesChanged++;
        return window;
    }

    static BoxView Tile() => new()
    {
        WidthRequest = 60,
        HeightRequest = 26,
        Margin = 4,
        Color = Colors.Purple,
    };

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        await SettleAsync();
        var nativeWindow = (NSWindow)window.Handler!.PlatformView!;
        var initial = NativeFrame(nativeWindow);
        nativeWindow.SetFrame(new CGRect(nativeWindow.Frame.X + 20, nativeWindow.Frame.Y - 20,
            nativeWindow.Frame.Width + 50, nativeWindow.Frame.Height + 30), true);
        await SettleAsync();
        var resized = NativeFrame(nativeWindow);
        var measured = ManagedFrame(window);
        context.WriteJson("window.json", new { _whenCreated, initial, resized, measured, _sizesChanged });
        if (initial == measured && resized != measured && _sizesChanged == 0)
        {
            context.Assert(initial == _whenCreated, "Requested initial frame was applied before reproducing stale resize.");
            var lost = await DisconnectReplacedHandlerLateAsync(context, window, nativeWindow);
            context.Assert(!lost.MappingKept && !lost.Native && lost.Erased,
                "The stale handler's mappings and late disconnect did not clear the replacement handler's shadow.",
                "window-view.baseline-shadow-takeover");
            context.BaselineFailure("window-view.baseline",
                "The native resize did not update the MAUI window frame, and a replaced handler cleared another handler's shadow.");
            return;
        }

        context.Assert(_whenCreated == new Rect(32, 64, 680, 500) && initial == _whenCreated,
            $"Initial request changed during creation: {_whenCreated} vs {initial}.", "window-view.initial");
        context.Assert(measured == resized && _sizesChanged > 0,
            $"Native resize {resized} did not update managed frame {measured}.", "window-view.resize");
        window.X = 75;
        window.Y = 90;
        await SettleAsync();
        context.Assert(NativeFrame(nativeWindow).Location == new Point(75, 90),
            "Managed X/Y did not round-trip via the primary screen.", "window-view.roundtrip");
        context.Pass("window-frame");

        var opacityCalls = 0;
        var visibilityCalls = 0;
        // Each scenario runs in its own process, so these global mapper customizations are not undone.
        ViewHandler.ViewMapper.AppendToMapping(nameof(IView.Opacity), (_, view) =>
        {
            if (view is Probe)
                opacityCalls++;
        });
        ViewHandler.ViewMapper.ModifyMapping(nameof(IView.Visibility), (handler, view, next) =>
        {
            next?.Invoke(handler, view);
            if (view is Probe)
                visibilityCalls++;
        });
        var probe = new Probe { Opacity = 0.5, HeightRequest = 18, BackgroundColor = Colors.Green };
        _root.Children.Add(probe);
        await SettleAsync();
        context.Assert(opacityCalls == 1 && visibilityCalls == 1 && Native(probe).AlphaValue == 0.5,
            "Loading a new closed handler lost or repeated app mapper customizations.", "window-view.mapper");
        probe.Opacity = 0.25;
        context.Assert(opacityCalls == 2 && Native(probe).AlphaValue == 0.25,
            "The shared mapping did not apply the native update and app callback once.", "window-view.mapper-update");
        context.Pass("shared-mappings");

        var gradient = Gradient(_gradient);
        var radial = Gradient(_content);
        context.Assert(gradient is { LayerType: CAGradientLayerType.Axial } && gradient.Frame == Native(_gradient).Layer!.Bounds,
            "The linear gradient doesn't fill the resized layout.", "window-view.linear-gradient");
        context.Assert(radial is { LayerType: CAGradientLayerType.Radial } && radial.Frame == Native(_content).Layer!.Bounds,
            "The radial gradient doesn't fill the content view.", "window-view.radial-gradient");
        probe.Shadow = NewShadow();
        _content.Shadow = NewShadow();
        await SettleAsync();
        var probeShadow = Native(probe).Shadow;
        var contentShadow = Native(_content).Shadow;
        context.Assert(!Native(probe).IsFlipped && probeShadow?.ShadowOffset == new CGSize(5, -8) &&
            Native(_content).IsFlipped && contentShadow?.ShadowOffset == new CGSize(5, 8) &&
            contentShadow?.ShadowBlurRadius == 3 && contentShadow.ShadowColor is NSColor color &&
            Math.Abs(color.AlphaComponent - 0.3) < 0.01,
            "AppKit shadow opacity, blur, or downward offset was lost.", "window-view.shadow");
        context.Capture(nativeWindow, "paint.png");
        _gradient.Background = new SolidColorBrush(Colors.Lime);
        _content.Background = null;
        probe.ClearValue(VisualElement.ShadowProperty);
        _content.ClearValue(VisualElement.ShadowProperty);
        context.Assert(Gradient(_gradient) is null && Native(_gradient).Layer!.BackgroundColor is not null
            && Gradient(_content) is null && Native(_content).Layer!.BackgroundColor is null,
            "Changing away from gradient left stale paint.", "window-view.gradient-clear");
        context.Assert(Native(probe).Shadow is null && Native(_content).Shadow is null,
            "Removing Shadow left the native shadow installed.", "window-view.shadow-clear");
        context.Pass("gradient-and-shadow");

        context.Assert(Near(Native(_leading).Frame.X, Native(_directional).Bounds.Width - 60),
            "RTL did not mirror the first child's frame.", "window-view.rtl");
        _directional.FlowDirection = FlowDirection.LeftToRight;
        await SettleAsync();
        context.Assert(Near(Native(_leading).Frame.X, 0), "LTR didn't reset the child frame.", "window-view.ltr");
        _rotated.AnchorX = _rotated.AnchorY = 0;
        _rotated.Scale = 1.3;
        _rotated.TranslationX = 20;
        _rotated.Rotation = 90;
        await SettleAsync();
        var marker = Native(_rotated);
        var origin = marker.ConvertPointToView(new CGPoint(0, marker.IsFlipped ? 0 : marker.Bounds.Height), marker.Superview);
        var right = marker.ConvertPointToView(new CGPoint(marker.Bounds.Width, marker.IsFlipped ? 0 : marker.Bounds.Height), marker.Superview);
        context.WriteJson("geometry.json", new { origin = origin.ToString(), right = right.ToString(),
            flex = _flex.Children.Select(child => Native(child).Frame.ToString()).ToArray(),
            content = ((FlexLayout)_content.Content!).Children.Select(child => Native(child).Frame.ToString()).ToArray() });
        context.Assert(Near(origin.X, 90) && Near(origin.Y, 10) && Near(right.X, origin.X) && right.Y > origin.Y + 50,
            $"Rotation didn't preserve the translated anchor or rotate clockwise: {origin}, {right}.", "window-view.rotation");
        context.Capture(nativeWindow, "rotation.png");
        _rotated.Scale = 1;
        _rotated.AnchorX = 1;
        var newAnchor = marker.ConvertPointToView(new CGPoint(marker.Bounds.Width, marker.IsFlipped ? 0 : marker.Bounds.Height), marker.Superview);
        context.Assert(Near(newAnchor.X, 134) && Near(newAnchor.Y, 10),
            $"An anchor-only update did not move the rotation pivot: {newAnchor}.", "window-view.anchor-update");
        _rotated.Rotation = 0;
        await SettleAsync();
        context.Assert(marker.FrameRotation == 0 && Near(marker.Frame.X, 90),
            "Resetting rotation lost translation or kept native rotation.", "window-view.rotation-reset");
        context.Pass("rtl-and-rotation");

        context.Assert(WrapsAndPreservesHeight(_flex), "WidthRequest did not wrap or preserve flex item height.",
            "window-view.layout-measure");
        context.Assert(WrapsAndPreservesHeight((FlexLayout)_content.Content!),
            "MaximumWidthRequest did not constrain the content measurement before arranging.",
            "window-view.content-measure");
        context.Pass("container-constraints");

        await VerifyNarrowSlotAsync(context, window);
        await VerifyClampedContainerRequestsAsync(context, window);
        await VerifyNestedMutationsAsync(context, window);
        await VerifyNativeFramesAsync(context, window);
        await VerifyCompositingAsync(context, window, nativeWindow);
        await VerifyShadowAttachmentAsync(context, window, nativeWindow);
        await VerifyUnclippedShadowDirectionAsync(context, window, nativeWindow);

        var takeover = await DisconnectReplacedHandlerLateAsync(context, window, nativeWindow);
        context.Assert(takeover.MappingKept,
            "A shadow mapping from the replaced handler changed the shadow of the handler that took over its native view.",
            "window-view.shadow-takeover-mapping");
        context.Assert(takeover.Native && takeover.Rendered,
            "A late disconnect of the replaced handler cleared the shadow of the handler that took over its native view.",
            "window-view.shadow-takeover");
        context.Assert(takeover.Cleared,
            "Disconnecting the handler that owns the native view left its shadow installed.", "window-view.shadow-takeover-clear");
        context.Pass("late-disconnect-keeps-replacement-shadow");
    }

    // Replaces a view whose handler reuses a cached NSView, then lets the still-connected replaced handler map its
    // shadow and disconnect afterwards, as a page teardown would. Only the handler that currently owns the native
    // view may change or clear its shadow.
    static async Task<(bool MappingKept, bool Native, bool Rendered, bool Erased, bool Cleared)> DisconnectReplacedHandlerLateAsync(
        RuntimeTestContext context, Window window, NSWindow nativeWindow)
    {
        Shadow Cast(Color color) => new() { Brush = new SolidColorBrush(color), Opacity = 1, Radius = 0, Offset = new Point(10, 14) };
        var replaced = new CachedProbe { BackgroundColor = Colors.Lime, Shadow = Cast(Colors.Red) };
        var replacement = new CachedProbe { BackgroundColor = Colors.Lime, Shadow = Cast(Colors.Blue) };
        AbsoluteLayout.SetLayoutBounds(replaced, new Rect(60, 80, 100, 60));
        AbsoluteLayout.SetLayoutBounds(replacement, new Rect(60, 80, 100, 60));
        var host = new AbsoluteLayout { BackgroundColor = Colors.White, Children = { replaced } };
        SetScene(window, host);
        await SettleAsync();
        var replacedHandler = replaced.Handler!;

        host.Children[0] = replacement;
        var view = Native(replacement);
        var before = await CaptureCompositedAsync(context, nativeWindow, "shadow-takeover-before.png");
        context.Assert(ReferenceEquals(view, replacedHandler.PlatformView) && replacement.Handler != replacedHandler &&
            view.Superview == Native(host) && view.Shadow is not null && Samples(before).All(IsBlue),
            "The replacement handler did not take over the cached native view with its own shadow.", "window-view.shadow-takeover-setup");

        replaced.Shadow = Cast(Colors.Red);
        var restyled = Samples(await CaptureCompositedAsync(context, nativeWindow, "shadow-takeover-stale-shadow.png"));
        replaced.Shadow = null;
        var removed = Samples(await CaptureCompositedAsync(context, nativeWindow, "shadow-takeover-stale-removal.png"));
        var mappingKept = restyled.All(IsBlue) && removed.All(IsBlue);

        // Reapply the replacement's shadow so the late disconnect is checked independently of the mappings.
        replacement.Shadow = Cast(Colors.Blue);
        await SettleAsync();
        replacedHandler.DisconnectHandler();
        var after = Samples(await CaptureCompositedAsync(context, nativeWindow, "shadow-takeover.png"));
        var native = view.Shadow is not null;
        var rendered = after.All(IsBlue);
        var erased = after.All(IsWhite);
        context.WriteJson("shadow-takeover.json", new { mappingKept, native, rendered, erased,
            restyled = restyled.Select(p => p.ToString()).ToArray(), removed = removed.Select(p => p.ToString()).ToArray(),
            samples = after.Select(p => p.ToString()).ToArray() });

        replacement.Handler!.DisconnectHandler();
        await SettleAsync();
        return (mappingKept, native, rendered, erased, view.Shadow is null);

        (byte R, byte G, byte B)[] Samples(RuntimeBitmap bitmap) =>
            [Pixel(bitmap, nativeWindow, view, 50, 67), Pixel(bitmap, nativeWindow, view, 105, 30)];
    }

    // NSShadow documents a positive height as "up"; check that AppKit's own shadow still falls down and right on
    // both a flipped container and an unflipped view, as MAUI's offset means.
    static async Task VerifyUnclippedShadowDirectionAsync(RuntimeTestContext context, Window window, NSWindow nativeWindow)
    {
        Shadow Cast() => new() { Brush = new SolidColorBrush(Colors.Black), Opacity = 1, Radius = 0, Offset = new Point(10, 14) };
        var flipped = new ContentView { BackgroundColor = Colors.Lime, Shadow = Cast() };
        var unflipped = new Probe { BackgroundColor = Colors.Lime, Shadow = Cast() };
        var host = new AbsoluteLayout { BackgroundColor = Colors.White };
        AbsoluteLayout.SetLayoutBounds(flipped, new Rect(60, 80, 100, 60));
        AbsoluteLayout.SetLayoutBounds(unflipped, new Rect(240, 80, 100, 60));
        host.Children.Add(flipped);
        host.Children.Add(unflipped);
        SetScene(window, host);
        var bitmap = await CaptureCompositedAsync(context, nativeWindow, "shadow-direction.png");

        bool FallsDownAndRight(View view) =>
            Native(view).Shadow is not null &&
            IsDark(Pixel(bitmap, nativeWindow, Native(view), 50, 67)) &&
            IsDark(Pixel(bitmap, nativeWindow, Native(view), 105, 30)) &&
            IsWhite(Pixel(bitmap, nativeWindow, Native(view), 50, -7)) &&
            IsWhite(Pixel(bitmap, nativeWindow, Native(view), -5, 30));

        context.Assert(Native(flipped).IsFlipped && FallsDownAndRight(flipped),
            "A flipped view's unclipped shadow did not fall below and right of it.", "window-view.shadow-direction-flipped");
        context.Assert(!Native(unflipped).IsFlipped && FallsDownAndRight(unflipped),
            "An unflipped view's unclipped shadow did not fall below and right of it.", "window-view.shadow-direction-unflipped");
        context.Pass("unclipped-shadow-direction");
    }

    static async Task VerifyNarrowSlotAsync(RuntimeTestContext context, Window window)
    {
        var layout = new VerticalStackLayout { WidthRequest = 300, HeightRequest = 120 };
        var content = new ContentView { WidthRequest = 300, HeightRequest = 120 };
        var host = new AbsoluteLayout();
        AbsoluteLayout.SetLayoutBounds(layout, new Rect(20, 60, 200, 90));
        AbsoluteLayout.SetLayoutBounds(content, new Rect(20, 210, 200, 90));
        host.Children.Add(layout);
        host.Children.Add(content);
        SetScene(window, host);
        await SettleAsync();

        var (layoutConstraint, _) = MeasureContainer(layout, new Size(200, 90));
        context.Assert(layoutConstraint == new Size(300, 120),
            $"Layout measured at {layoutConstraint} instead of its explicit size.", "window-view.explicit-layout");
        var (contentConstraint, _) = MeasureContainer(content, new Size(200, 90));
        context.Assert(contentConstraint == new Size(300, 120),
            $"ContentView measured at {contentConstraint} instead of its explicit size.", "window-view.explicit-content");
        context.Pass("explicit-container-constraints");
    }

    static async Task VerifyClampedContainerRequestsAsync(RuntimeTestContext context, Window window)
    {
        var label = new Label
        {
            Text = "One two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen.",
            LineBreakMode = LineBreakMode.WordWrap,
        };
        var outer = new VerticalStackLayout
        {
            WidthRequest = 300,
            MaximumWidthRequest = 120,
            HorizontalOptions = LayoutOptions.Start,
            Children = { new VerticalStackLayout { Children = { label } } },
        };
        var horizontal = new HorizontalStackLayout { Children = { new BoxView { WidthRequest = 40, HeightRequest = 200 } } };
        var content = new ContentView
        {
            HeightRequest = 300,
            MaximumHeightRequest = 120,
            Content = horizontal,
        };
        SetScene(window, new VerticalStackLayout { Children = { outer, content } });
        await SettleAsync();

        var narrowHeight = ((IViewHandler)label.Handler!).GetDesiredSize(120, double.PositiveInfinity).Height;
        var wideHeight = ((IViewHandler)label.Handler!).GetDesiredSize(300, double.PositiveInfinity).Height;
        context.Assert(Near(outer.Width, 120) && Near(label.Width, 120),
            $"The stack and label should arrange at 120 DIP, got {outer.Width} and {label.Width}.", "window-view.capped-layout-width");
        context.Assert(narrowHeight > wideHeight && Near(label.Height, narrowHeight) && outer.Height >= label.Height - 0.5,
            $"Nested wrapping needs {narrowHeight} DIP at 120 vs {wideHeight} at 300; layout and label arranged at {outer.Height} and {label.Height}.",
            "window-view.capped-layout-wrap");

        var (heightConstraint, heightResult) = MeasureContainer(content, new Size(300, 200));
        context.Assert(Near(heightConstraint.Height, 120) && Near(heightResult.Height, 120) && Near(content.Height, 120),
            $"ContentView should measure and arrange at the 120 DIP cap, got {heightConstraint.Height}, {heightResult.Height}, {content.Height}.",
            "window-view.capped-content-height");

        content.HeightRequest = 60;
        content.MaximumHeightRequest = 200;
        content.MinimumHeightRequest = 140;
        var (minConstraint, minResult) = MeasureContainer(content, new Size(300, 90));
        context.Assert(Near(minConstraint.Height, 140) && Near(minResult.Height, 140),
            $"ContentView should measure and return the 140 DIP minimum, got {minConstraint.Height} and {minResult.Height}.",
            "window-view.minimum-content-height");
        context.Pass("clamped-container-requests");
    }

    static (Size Constraint, Size Result) MeasureContainer(IView view, Size available)
    {
        var native = (Microsoft.Maui.Platforms.MacOS.Platform.MacOSContainerView)Native(view);
        var original = native.CrossPlatformMeasure!;
        var constraint = Size.Zero;
        try
        {
            native.CrossPlatformMeasure = (width, height) =>
            {
                constraint = new Size(width, height);
                return original(width, height);
            };
            var result = ((IViewHandler)view.Handler!).GetDesiredSize(available.Width, available.Height);
            return (constraint, result);
        }
        finally
        {
            native.CrossPlatformMeasure = original;
        }
    }

    static async Task VerifyNestedMutationsAsync(RuntimeTestContext context, Window window)
    {
        var label = new Label { Text = "Short", LineBreakMode = LineBreakMode.WordWrap };
        var stack = new VerticalStackLayout { WidthRequest = 160, Children = { label } };
        var grid = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) } };
        Grid.SetRow(stack, 1);
        grid.Children.Add(stack);
        SetScene(window, grid);
        await SettleAsync();

        var initialHeight = Native(label).Frame.Height;
        var added = new BoxView { HeightRequest = 64, Color = Colors.Green };
        stack.Children.Add(added);
        await SettleAsync();
        context.Assert(Near(Native(added).Frame.Height, 64),
            $"Dynamic child arranged at {Native(added).Frame.Height} DIP, expected 64.", "window-view.nested-add");

        label.Text = string.Join(" ", Enumerable.Repeat("New wrapping content", 12));
        await SettleAsync();
        context.Assert(Native(label).Frame.Height > initialHeight + 20 && Near(Native(added).Frame.Y, Native(label).Frame.GetMaxY()),
            $"Growing text did not remeasure the stack: {Native(label).Frame}, {Native(added).Frame}.", "window-view.nested-grow");

        stack.Children.Remove(label);
        await SettleAsync();
        context.Assert(Near(Native(added).Frame.Y, 0) && Near(Native(stack).Bounds.Height, 64),
            $"Removing text left stale positions or height: {Native(added).Frame}, {Native(stack).Bounds}.", "window-view.nested-remove");
        context.Pass("nested-container-mutations");
    }

    static async Task VerifyNativeFramesAsync(RuntimeTestContext context, Window window)
    {
        var swipeContent = new Grid { BackgroundColor = Colors.Orange };
        var swipe = new SwipeView { FlowDirection = FlowDirection.RightToLeft, Content = swipeContent };
        var scrollContent = new Grid { BackgroundColor = Colors.Blue, WidthRequest = 350 };
        var scroll = new ScrollView
        {
            FlowDirection = FlowDirection.RightToLeft,
            Orientation = ScrollOrientation.Horizontal,
            Padding = new Thickness(17, 0, 43, 0),
            Content = scrollContent,
        };
        var host = new AbsoluteLayout();
        AbsoluteLayout.SetLayoutBounds(swipe, new Rect(20, 60, 250, 80));
        AbsoluteLayout.SetLayoutBounds(scroll, new Rect(20, 170, 250, 80));
        host.Children.Add(swipe);
        host.Children.Add(scroll);
        SetScene(window, host);
        await SettleAsync();

        var handler = (Microsoft.Maui.Platforms.MacOS.Handlers.SwipeViewHandler)swipe.Handler!;
        // Drive the native pan callback directly without depending on synthetic AppKit input.
        var pan = handler.GetType().GetMethod("HandlePan",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        double SwipeContentX() => Native(swipeContent).ConvertRectToView(Native(swipeContent).Bounds, Native(swipe)).X;
        var startX = SwipeContentX();
        pan.Invoke(handler, [(nfloat)32, false]);
        context.Assert(Near(SwipeContentX(), startX + 32),
            $"RTL moved swipe content from {startX} to {SwipeContentX()} for a positive pan.", "window-view.rtl-swipe");
        swipeContent.TranslationX = 7;
        context.Assert(Near(SwipeContentX(), startX + 39),
            "A later transform mirrored the native swipe frame.", "window-view.rtl-swipe-transform");
        context.Assert(Near(Native(scrollContent).Frame.X, 17),
            $"RTL moved scroll content off the physical left padding: {Native(scrollContent).Frame.X}.", "window-view.rtl-scroll");
        context.Pass("rtl-native-frames");
    }

    static async Task VerifyCompositingAsync(RuntimeTestContext context, Window window, NSWindow nativeWindow)
    {
        var negativeZ = new BoxView { Color = Colors.Blue, ZIndex = int.MinValue };
        var linear = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Gold, 0), new(Colors.Orange, 1),
        }, new Point(0, 0), new Point(1, 0));
        var radial = new RadialGradientBrush(new GradientStopCollection
        {
            new(Colors.Gold, 0), new(Colors.Orange, 1),
        });
        var gradient = new AbsoluteLayout { Background = linear };
        AbsoluteLayout.SetLayoutBounds(negativeZ, new Rect(70, 20, 40, 35));
        gradient.Children.Add(negativeZ);

        var image = new Image
        {
            BackgroundColor = Colors.Blue,
            Clip = new EllipseGeometry { Center = new Point(40, 40), RadiusX = 40, RadiusY = 40 },
            Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Black), Opacity = 1, Radius = 2, Offset = new Point(0, 14) },
        };
        var card = new AbsoluteLayout
        {
            BackgroundColor = Colors.Lime, IsClippedToBounds = true,
            Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Black), Opacity = 1, Radius = 2, Offset = new Point(0, 14) },
        };
        var overflow = new BoxView { Color = Colors.Magenta };
        AbsoluteLayout.SetLayoutBounds(overflow, new Rect(60, 20, 40, 20));
        card.Children.Add(overflow);
        var host = new AbsoluteLayout { BackgroundColor = Colors.White };
        AbsoluteLayout.SetLayoutBounds(gradient, new Rect(35, 65, 180, 80));
        AbsoluteLayout.SetLayoutBounds(image, new Rect(40, 205, 80, 80));
        AbsoluteLayout.SetLayoutBounds(card, new Rect(180, 205, 80, 80));
        host.Children.Add(gradient);
        host.Children.Add(image);
        host.Children.Add(card);
        SetScene(window, host);
        var initial = await CaptureCompositedAsync(context, nativeWindow, "review-linear-and-clipped.png");
        context.Assert(IsBlue(Pixel(initial, nativeWindow, Native(negativeZ), 20, 16)),
            "The linear background hid a child at the minimum ZIndex.", "window-view.linear-zindex");
        context.Assert(IsBlue(Pixel(initial, nativeWindow, Native(image), 40, 40)) &&
            IsWhite(Pixel(initial, nativeWindow, Native(image), 3, 3)) &&
            IsDark(Pixel(initial, nativeWindow, Native(image), 40, 88)) &&
            IsWhite(Pixel(initial, nativeWindow, Native(image), 3, 88)),
            "Ellipse clip and its curved external shadow did not render together.", "window-view.clipped-image-shadow");
        context.Assert(IsMagenta(Pixel(initial, nativeWindow, Native(card), 72, 30)) &&
            IsWhite(Pixel(initial, nativeWindow, Native(card), 87, 30)) &&
            IsDark(Pixel(initial, nativeWindow, Native(card), 40, 88)),
            "The bounded layout did not clip overflow independently of its shadow.", "window-view.clipped-layout-shadow");

        gradient.Background = radial;
        image.TranslationX = 35;
        card.ClearValue(VisualElement.ShadowProperty);
        var updated = await CaptureCompositedAsync(context, nativeWindow, "review-radial-and-moved.png");
        context.Assert(IsBlue(Pixel(updated, nativeWindow, Native(negativeZ), 20, 16)),
            "The radial background hid a child at the minimum ZIndex.", "window-view.radial-zindex");
        context.Assert(IsDark(Pixel(updated, nativeWindow, Native(image), 40, 88)) &&
            IsWhite(Pixel(updated, nativeWindow, Native(image), 5, 88)) &&
            IsWhite(Pixel(updated, nativeWindow, Native(card), 40, 88)),
            "A detached shadow did not move with its view or clear when removed.", "window-view.shadow-updates");

        image.ClearValue(VisualElement.ClipProperty);
        context.Assert(Native(image).Shadow is not null,
            "Removing the clip did not restore AppKit's ordinary shadow.", "window-view.shadow-unclip");
        image.Clip = new EllipseGeometry { Center = new Point(40, 40), RadiusX = 40, RadiusY = 40 };
        await SettleAsync();
        var imageBounds = Native(image).ConvertRectToView(Native(image).Bounds, Native(host));
        host.Children.Remove(image);
        var removed = await CaptureCompositedAsync(context, nativeWindow, "review-shadow-removed.png");
        context.Assert(IsWhite(Pixel(removed, nativeWindow, Native(host), imageBounds.X + 40, imageBounds.Y + 88)),
            "Removing the view left its shadow behind.", "window-view.shadow-detach");
        context.Pass("composited-shadows-and-zindex");
    }

    static async Task VerifyShadowAttachmentAsync(RuntimeTestContext context, Window window, NSWindow nativeWindow)
    {
        var host = new AbsoluteLayout { BackgroundColor = Colors.White };
        SetScene(window, host);
        await SettleAsync();

        var attached = 0;
        var removed = 0;
        for (var cycle = 0; cycle < 8; cycle++)
        {
            var image = new Image
            {
                BackgroundColor = Colors.Blue,
                Clip = new EllipseGeometry { Center = new Point(30, 30), RadiusX = 30, RadiusY = 30 },
                Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Red), Opacity = 1, Radius = 2, Offset = new Point(0, 12) },
            };
            var x = 30 + cycle * 75;
            AbsoluteLayout.SetLayoutBounds(image, new Rect(x, 60, 60, 60));
            host.Children.Add(image);
            var frame = await CaptureCompositedAsync(context, nativeWindow, $"shadow-attach-{cycle}.png");
            var shadowPoint = Native(image).ConvertPointToView(new CGPoint(30, 66), Native(host));
            var pixel = Pixel(frame, nativeWindow, Native(host), shadowPoint.X, shadowPoint.Y);
            if (pixel.R > 180 && pixel.G < 70 && pixel.B < 70)
                attached++;
            host.Children.Remove(image);
            var cleared = await CaptureCompositedAsync(context, nativeWindow, $"shadow-detach-{cycle}.png");
            if (IsWhite(Pixel(cleared, nativeWindow, Native(host), shadowPoint.X, shadowPoint.Y)))
                removed++;
            image.Handler?.DisconnectHandler();
        }

        context.Assert(attached == 8, $"Only {attached}/8 inserted clipped native views rendered their shadow.",
            "window-view.shadow-stress-attach");
        context.Assert(removed == 8, $"Only {removed}/8 shadow positions became clear after removal.",
            "window-view.shadow-stress-detach");
        context.Pass("repeated-clipped-shadow-attachment");
    }

    static async Task<RuntimeBitmap> CaptureCompositedAsync(RuntimeTestContext context, NSWindow window, string name)
    {
        await SettleAsync();
        window.ContentView!.LayoutSubtreeIfNeeded();
        CATransaction.Flush();
        await SettleAsync();
        return context.CaptureWindowBitmap(window, name);
    }

    static void SetScene(Window window, Microsoft.Maui.Controls.Layout layout)
    {
        var page = (ContentPage)window.Page!;
        page.Content = layout;
        Native(page).NeedsLayout = true;
        Native(page).LayoutSubtreeIfNeeded();
    }

    static (byte R, byte G, byte B) Pixel(RuntimeBitmap bitmap, NSWindow window, NSView view, double x, double y)
    {
        var point = view.ConvertPointToView(new CGPoint(x, view.IsFlipped ? y : view.Bounds.Height - y), null);
        var scale = bitmap.Width / window.Frame.Width;
        var index = (int)((window.Frame.Height - point.Y) * scale) * bitmap.BytesPerRow +
            (int)(point.X * scale) * bitmap.SamplesPerPixel;
        return (bitmap.Pixels[index], bitmap.Pixels[index + 1], bitmap.Pixels[index + 2]);
    }

    static bool IsBlue((byte R, byte G, byte B) p) => p.R < 40 && p.G < 40 && p.B > 180;
    static bool IsMagenta((byte R, byte G, byte B) p) => p.R > 180 && p.G < 40 && p.B > 180;
    static bool IsWhite((byte R, byte G, byte B) p) => p.R > 235 && p.G > 235 && p.B > 235;
    static bool IsDark((byte R, byte G, byte B) p) => p.R < 160 && p.G < 160 && p.B < 160;

    static Shadow NewShadow() => new()
    {
        Brush = new SolidColorBrush(new Color(0, 0, 0, 0.6f)),
        Opacity = 0.5f,
        Radius = 3,
        Offset = new Point(5, 8)
    };
    static bool WrapsAndPreservesHeight(FlexLayout layout) =>
        Native(layout.Children[2]).Frame.Y > Native(layout.Children[0]).Frame.Y &&
        layout.Children.All(child => Near(Native(child).Bounds.Height, 26));
    static bool Near(double value, double expected) => Math.Abs(value - expected) < 0.5;
    static NSView Native(IView view) => (NSView)view.Handler!.PlatformView!;
    static CAGradientLayer? Gradient(IView view) =>
        Native(view).Layer?.Sublayers?.OfType<CAGradientLayer>().FirstOrDefault();
    static Rect ManagedFrame(Window window) => new(window.X, window.Y, window.Width, window.Height);

    static Rect NativeFrame(NSWindow window)
    {
        var frame = window.Frame;
        return new(frame.X, NSScreen.Screens[0].Frame.GetMaxY() - frame.GetMaxY(), frame.Width, frame.Height);
    }

    static async Task SettleAsync()
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        await Task.Delay(50);
    }
}
