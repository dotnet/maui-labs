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

namespace MacOS.RuntimeTests.Scenarios.WindowView;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("window-view", 5, context => new WindowViewScenario().CreateDelegate(context),
            ExpectedAssertions: 17));
}

sealed class WindowViewScenario : MauiRuntimeScenario
{
    sealed class Probe : View;

    sealed class ProbeHandler() : MacOSViewHandler<Probe, NSView>(ViewMapper)
    {
        protected override NSView CreatePlatformView() => new();
    }

    readonly VerticalStackLayout _root = new() { Spacing = 12, Padding = 20 };
    readonly HorizontalStackLayout _directional = new() { FlowDirection = FlowDirection.RightToLeft };
    readonly BoxView _leading = new() { BackgroundColor = Colors.Red, WidthRequest = 60, HeightRequest = 30 };
    readonly ContentView _content = new() { MaximumWidthRequest = 140, HorizontalOptions = LayoutOptions.Start };
    readonly FlexLayout _flex = new() { WidthRequest = 150, HorizontalOptions = LayoutOptions.Start, Wrap = FlexWrap.Wrap };
    readonly Grid _gradient = new() { HeightRequest = 60 };
    readonly BoxView _rotated = new() { BackgroundColor = Colors.Blue };
    Rect _whenCreated;
    int _sizesChanged;

    public override void Configure(MauiAppBuilder builder) =>
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Probe, ProbeHandler>());

    public override Window CreateWindow(IActivationState? activationState)
    {
        _directional.Children.Add(_leading);
        _directional.Children.Add(new BoxView { BackgroundColor = Colors.Green, WidthRequest = 40, HeightRequest = 30 });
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
        BackgroundColor = Colors.Purple,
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
            context.BaselineFailure("window-view.stale-frame", "The native resize did not update the MAUI window frame.");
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
    }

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
