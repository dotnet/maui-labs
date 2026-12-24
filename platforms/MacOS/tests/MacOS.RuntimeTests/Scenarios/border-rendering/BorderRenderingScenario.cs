using System.Diagnostics;
using System.Runtime.CompilerServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace MacOS.RuntimeTests.Scenarios.BorderRendering;

using MauiPath = Microsoft.Maui.Controls.Shapes.Path;
#pragma warning disable CS0618 // Frame is obsolete, but MAUI still exposes it and the backend draws it.
using MauiFrame = Microsoft.Maui.Controls.Frame;
#pragma warning restore CS0618

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("border-rendering", 19, context => new BorderRenderingScenario().CreateDelegate(context),
            ExpectedAssertions: 60));
}

/// <summary>
/// Border, Frame and shape rendering, checked on WindowServer captures: a Border inside a .NET MAUI layout keeps its
/// parent's measure, paints gradient backgrounds and strokes inside its shape, casts a shadow that its shape doesn't
/// clip while its content stays clipped (whatever the content's own Clip and transforms), follows bounds-only changes,
/// a Frame draws like iOS and re-insets its content when BorderColor comes and goes, a shape that throws while the
/// border resizes is logged rather than crashing AppKit, and shapes honour Aspect, their bounds' origin, MAUI's stroke
/// inset, a Background behind or instead of the Fill, and custom platform views.
/// </summary>
sealed class BorderRenderingScenario : MauiRuntimeScenario
{
    const double SampleWidth = 160;
    const double SampleHeight = 80;

    /// <summary>Records every height its parent measures it against.</summary>
    sealed class MeasureProbe : ContentView
    {
        public List<double> HeightConstraints { get; } = [];

        protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
        {
            HeightConstraints.Add(heightConstraint);
            return base.MeasureOverride(widthConstraint, heightConstraint);
        }
    }

    readonly MeasureProbe _probe = new() { Content = new Label { Text = "Measured once", TextColor = Colors.Black } };
    Border _measured = null!;
    Border _gradientBackground = null!;
    Border _strokeInset = null!;
    Border _gradientStroke = null!;
    Border _shadowed = null!;
    MauiFrame _frame = null!;
    Border _ellipse = null!;
    MauiPath _path = null!;
    Border _clippedChild = null!;
    Border _clippedShadowed = null!;
    MauiFrame _clippedFrame = null!;
    Border _translatedChild = null!;
    BoxView _translatedContent = null!;
    Border _boundsChanged = null!;
    MauiFrame _toggleFrame = null!;
    BoxView _toggleContent = null!;
    Ellipse _backgroundShape = null!;
    Ellipse _unstroked = null!;
    PlainViewRectangle _plainViewShape = null!;
    GraphicsViewRectangle _graphicsViewShape = null!;
    DrawableGraphicsViewRectangle _drawableGraphicsViewShape = null!;
    Ellipse _backgroundOnlyShape = null!;
    ThrowingShape _throwingShape = null!;
    Border _throwingBorder = null!;

    /// <summary>A 60 x 40 rectangle.</summary>
    abstract class FixedRectangle : Shape
    {
        public override PathF GetPath()
        {
            var path = new PathF();
            path.AppendRectangle(0, 0, 60, 40);
            return path;
        }
    }

    /// <summary>A shape whose handler creates a plain NSView.</summary>
    sealed class PlainViewRectangle : FixedRectangle;

    /// <summary>A shape whose handler creates a graphics view without a drawable.</summary>
    sealed class GraphicsViewRectangle : FixedRectangle;

    /// <summary>A shape whose handler creates a graphics view that already has its own drawable.</summary>
    sealed class DrawableGraphicsViewRectangle : FixedRectangle;

    /// <summary>Draws a 15-point blue square in the top-left corner.</summary>
    sealed class CornerMarker : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = Colors.Blue;
            canvas.FillRectangle(0, 0, 15, 15);
        }
    }

    /// <summary>A rectangle whose path throws once <see cref="Throw"/> is set, like a faulty custom shape.</summary>
    sealed class ThrowingShape : Shape
    {
        public ThrowingShape() => Aspect = Stretch.Fill;

        public bool Throw { get; set; }

        public override PathF GetPath()
        {
            if (Throw)
                throw new InvalidOperationException("ThrowingShape: the custom shape failed to build its path.");

            var path = new PathF();
            path.AppendRectangle(0, 0, 10, 10);
            return path;
        }
    }

    sealed class PlainViewShapeHandler : ShapeViewHandler
    {
        protected override NSView CreatePlatformView() => new() { WantsLayer = true };
    }

    sealed class GraphicsViewShapeHandler : ShapeViewHandler
    {
        protected override NSView CreatePlatformView() => new MacOSGraphicsView();
    }

    sealed class DrawableGraphicsViewShapeHandler : ShapeViewHandler
    {
        protected override NSView CreatePlatformView() => new MacOSGraphicsView { Drawable = new CornerMarker() };
    }

    public override void Configure(MauiAppBuilder builder) => builder.ConfigureMauiHandlers(handlers =>
    {
        handlers.AddHandler<PlainViewRectangle, PlainViewShapeHandler>();
        handlers.AddHandler<GraphicsViewRectangle, GraphicsViewShapeHandler>();
        handlers.AddHandler<DrawableGraphicsViewRectangle, DrawableGraphicsViewShapeHandler>();
    });

    static NSView Native(IView view) =>
        view.Handler?.PlatformView as NSView
        ?? throw new InvalidOperationException($"{view.GetType().Name} has no AppKit view.");

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        var nativeWindow = Native(_measured).Window ?? throw new InvalidOperationException("The border is not in a window.");
        var image = await CaptureAsync(context, nativeWindow, "borders.png");

        // A Border inside a .NET MAUI layout is measured by its parent, which measures its content against an
        // unbounded height here. Its native layout pass must not measure the content again against its arranged size.
        var heights = _probe.HeightConstraints.ToArray();
        context.WriteJson("measure.json", new { heightConstraints = heights.Select(h => double.IsInfinity(h) ? "Infinity" : h.ToString("0.##")) });
        context.Assert(heights.Length > 0, "The Border's parent measured its content.", "border-rendering.measured");

        // The baseline restores three regressions together: the re-measure, a stroke centred on the edge (half of it
        // clipped) and a Path that ignores its Aspect.
        var remeasured = heights.Any(double.IsFinite);
        var strokeClipped = !IsGreen(Sample(image, nativeWindow, _strokeInset, 6, 40));
        var aspectIgnored = !IsBlue(Sample(image, nativeWindow, _path, 60, 30));
        if (remeasured && strokeClipped && aspectIgnored)
        {
            context.Assert(true, "Unfixed AppKit re-measures the Border, clips half its stroke and ignores a Path's Aspect.");
            context.BaselineFailure("border-rendering.baseline",
                "BASELINE_BORDER: the Border measured its content again, clipped half its stroke, and the Path ignored its Aspect.");
            return;
        }

        context.Assert(!remeasured, "The Border's native layout kept its parent's measure.", "border-rendering.remeasured");
        // The content host is a plain view, so type checks for BorderNSView only ever match the border itself.
        var host = Native(_measured).Subviews.FirstOrDefault();
        context.Assert(host is not null && host is not BorderNSView,
            $"The Border's content host isn't itself a BorderNSView ({host?.GetType().Name}).", "border-rendering.host-type");
        context.Pass("parent-measure");

        // A gradient background, masked to the rounded shape.
        var top = Sample(image, nativeWindow, _gradientBackground, 80, 8);
        var bottom = Sample(image, nativeWindow, _gradientBackground, 80, 72);
        context.Assert(top.R > top.B + 80, $"The gradient background starts red at the top ({top}).", "border-rendering.gradient-top");
        context.Assert(bottom.B > bottom.R + 80, $"The gradient background ends blue at the bottom ({bottom}).", "border-rendering.gradient-bottom");
        context.Assert(IsWhite(Sample(image, nativeWindow, _gradientBackground, 2, 2)),
            "The gradient background is clipped to the rounded corner.", "border-rendering.gradient-masked");
        context.Pass("gradient-background");

        // An 8-point stroke lies entirely inside the bounds, on every side.
        context.Assert(IsGreen(Sample(image, nativeWindow, _strokeInset, 6, 40)), "The stroke's full width shows on the left.", "border-rendering.inset-left");
        context.Assert(IsGreen(Sample(image, nativeWindow, _strokeInset, 154, 40)), "The stroke's full width shows on the right.", "border-rendering.inset-right");
        context.Assert(IsGreen(Sample(image, nativeWindow, _strokeInset, 80, 6)), "The stroke's full width shows at the top.", "border-rendering.inset-top");
        context.Assert(IsGreen(Sample(image, nativeWindow, _strokeInset, 80, 74)), "The stroke's full width shows at the bottom.", "border-rendering.inset-bottom");
        context.Assert(IsWhite(Sample(image, nativeWindow, _strokeInset, 14, 40)), "The background shows inside the stroke.", "border-rendering.inset-inner");
        context.Pass("stroke-inset");

        // A gradient stroke.
        var left = Sample(image, nativeWindow, _gradientStroke, 4, 40);
        var right = Sample(image, nativeWindow, _gradientStroke, 156, 40);
        context.Assert(left.R > left.B + 80, $"The gradient stroke starts red on the left ({left}).", "border-rendering.stroke-left");
        context.Assert(right.B > right.R + 80, $"The gradient stroke ends blue on the right ({right}).", "border-rendering.stroke-right");
        // The content is clipped just inside the thick stroke, evenly on both sides.
        context.Assert(IsRed(Sample(image, nativeWindow, _gradientStroke, 10, 40)), "The content shows inside the left of the stroke.", "border-rendering.stroke-content-left");
        context.Assert(IsRed(Sample(image, nativeWindow, _gradientStroke, 150, 40)), "The content shows inside the right of the stroke.", "border-rendering.stroke-content-right");
        context.Pass("gradient-stroke");

        // A shadow below the border (a positive OffsetY points down) that the shape doesn't clip, while the content
        // stays clipped to the rounded corners.
        context.Assert(IsDark(Sample(image, nativeWindow, _shadowed, 80, 86)), "The shadow shows below the border.", "border-rendering.shadow-below");
        context.Assert(IsWhite(Sample(image, nativeWindow, _shadowed, 80, -6)), "No shadow shows above the border.", "border-rendering.shadow-above");
        context.Assert(IsRed(Sample(image, nativeWindow, _shadowed, 80, 40)), "The content fills the shadowed border.", "border-rendering.shadow-content");
        context.Assert(IsWhite(Sample(image, nativeWindow, _shadowed, 3, 3)), "The content is clipped to the shadowed border's corner.", "border-rendering.shadow-clip");
        context.Pass("shadow");

        // A Frame: a 1-point BorderColor stroke, a rounded background, and HasShadow's shadow.
        context.Assert(_frame.Handler is FrameHandler, "Frame uses the Frame handler.", "border-rendering.frame-handler");
        context.Assert(IsGreen(Sample(image, nativeWindow, _frame, 80, 0.5)), "The Frame draws its BorderColor.", "border-rendering.frame-border");
        context.Assert(IsYellow(Sample(image, nativeWindow, _frame, 80, 40)), "The Frame fills its BackgroundColor.", "border-rendering.frame-background");
        context.Assert(!IsYellow(Sample(image, nativeWindow, _frame, 1, 1)), "The Frame rounds its corners.", "border-rendering.frame-corner");
        var frameShadow = Sample(image, nativeWindow, _frame, 80, 82);
        context.Assert(frameShadow.R < 235, $"The Frame casts its shadow ({frameShadow}).", "border-rendering.frame-shadow");
        context.Pass("frame");

        // An Ellipse clip inset by the stroke keeps its origin, and a Path stretches as its Aspect asks.
        context.Assert(IsRed(Sample(image, nativeWindow, _ellipse, 147, 40)), "The ellipse clip is inset on the right, not moved to the origin.", "border-rendering.ellipse-clip");
        context.Assert(IsGreen(Sample(image, nativeWindow, _ellipse, 155, 40)), "The ellipse stroke is inside the bounds.", "border-rendering.ellipse-stroke");
        context.Assert(IsBlue(Sample(image, nativeWindow, _path, 60, 30)), "A Uniform Path is scaled to the view.", "border-rendering.path-center");
        context.Assert(IsBlue(Sample(image, nativeWindow, _path, 60, 55)), "A Uniform Path fills the view's height.", "border-rendering.path-bottom");
        context.Assert(IsWhite(Sample(image, nativeWindow, _path, 10, 30)), "A Uniform Path keeps its aspect ratio, centred.", "border-rendering.path-aspect");
        context.Pass("shape-geometry");

        // The clip lives on a stationary host: a child with its own (rectangular) Clip is still clipped to the
        // border's rounded top-left corner, the clip isn't flipped, and a translated child is clipped where the
        // border is rather than where the child moved.
        context.Assert(IsWhite(Sample(image, nativeWindow, _clippedChild, 3, 3)), "A child with its own Clip is clipped to the rounded corner.", "border-rendering.child-clip-corner");
        context.Assert(IsRed(Sample(image, nativeWindow, _clippedChild, 157, 3)), "The square top-right corner shows the child.", "border-rendering.child-clip-top-right");
        context.Assert(IsRed(Sample(image, nativeWindow, _clippedChild, 3, 77)), "The square bottom-left corner shows the child.", "border-rendering.child-clip-bottom-left");
        context.Pass("content-host-clip");

        // A Clip on the border itself masks its layer; the shadow is still cast outside it.
        context.Assert(IsRed(Sample(image, nativeWindow, _clippedShadowed, 80, 40)), "The clipped, shadowed border paints its background.", "border-rendering.clipped-shadow-fill");
        context.Assert(IsDark(Sample(image, nativeWindow, _clippedShadowed, 80, 86)), "A clipped border still casts its shadow below.", "border-rendering.clipped-shadow-below");
        context.Pass("clipped-border-shadow");

        // The same for a Frame, which has a shadow by default.
        var clippedFrameShadow = Sample(image, nativeWindow, _clippedFrame, 80, 82);
        context.Assert(clippedFrameShadow.R < 235, $"A clipped Frame still casts its shadow ({clippedFrameShadow}).", "border-rendering.clipped-frame-shadow");
        context.Pass("clipped-frame-shadow");

        // A shape's gradient Background paints behind its Fill rather than over it.
        var behind = Sample(image, nativeWindow, _backgroundShape, 2, 2);
        context.Assert(IsBlue(Sample(image, nativeWindow, _backgroundShape, 60, 30)), "The Fill shows over a gradient Background.", "border-rendering.background-under-fill");
        context.Assert(behind.R > 200 && behind.B < 80, $"The gradient Background paints the view behind the shape ({behind}).", "border-rendering.background-behind");
        // Without a Fill, the Background fills the shape (MAUI's ShapeDrawable fills with Fill ?? Background).
        context.Assert(IsBlue(Sample(image, nativeWindow, _backgroundOnlyShape, 60, 30)), "A Background without a Fill fills the shape.", "border-rendering.background-as-fill");
        context.Assert(IsWhite(Sample(image, nativeWindow, _backgroundOnlyShape, 2, 2)), "A Background without a Fill stays inside the shape.", "border-rendering.background-as-fill-clip");
        context.Pass("shape-background");

        // MAUI 11 only insets a standalone shape for a stroke it draws; MAUI 10 always does.
        var edge = Sample(image, nativeWindow, _unstroked, 2, 30);
#if NET11_0_OR_GREATER
        context.Assert(IsBlue(edge), $"An unstroked Ellipse fills its bounds on MAUI 11 ({edge}).", "border-rendering.unstroked-inset");
#else
        context.Assert(IsWhite(edge), $"An Ellipse is inset by its StrokeThickness on MAUI 10 ({edge}).", "border-rendering.unstroked-inset");
#endif
        context.Pass("standalone-inset");

        // Handlers that create their own platform view still draw the shape.
        context.Assert(IsGreen(Sample(image, nativeWindow, _plainViewShape, 30, 20)), "A plain NSView platform view draws the shape.", "border-rendering.custom-nsview");
        context.Assert(IsGreen(Sample(image, nativeWindow, _graphicsViewShape, 30, 20)), "A graphics view without a drawable draws the shape.", "border-rendering.custom-graphics-view");
        context.Assert(IsGreen(Sample(image, nativeWindow, _drawableGraphicsViewShape, 30, 20)), "A graphics view with its own drawable still draws the shape.", "border-rendering.custom-drawable-shape");
        context.Assert(IsBlue(Sample(image, nativeWindow, _drawableGraphicsViewShape, 5, 5)), "A graphics view's own drawable draws over the shape.", "border-rendering.custom-drawable-kept");
        context.Pass("custom-platform-views");

        // A bounds-only change (the frame stays) redraws the border for its new bounds: the logical size halves, so
        // AppKit scales the bounds up to the unchanged frame, and the border must still fill exactly that frame.
        var boundsView = Native(_boundsChanged);
        var frameBefore = boundsView.Frame;
        boundsView.Bounds = new CGRect(0, 0, frameBefore.Width / 2, frameBefore.Height / 2);
        // Translating a child afterwards (as an animation does) moves it within the border's stationary clip.
        _translatedContent.TranslationX = 30;
        // Someone else's tint on the border's layer (a CollectionView's selection) survives the border resizing.
        var tintedView = Native(_gradientBackground);
        tintedView.Layer!.BackgroundColor = NSColor.FromSrgb(0, 160 / 255f, 0, 1).CGColor;
        _gradientBackground.WidthRequest = SampleWidth - 10;
        var rescaled = await CaptureAsync(context, nativeWindow, "bounds-changed.png");
        var inside = SampleInParent(rescaled, nativeWindow, boundsView, frameBefore.Width - 10, frameBefore.Height / 2);
        var outside = SampleInParent(rescaled, nativeWindow, boundsView, frameBefore.Width + 10, frameBefore.Height / 2);
        var below = SampleInParent(rescaled, nativeWindow, boundsView, frameBefore.Width / 2, frameBefore.Height + 10);
        var boundsState = new
        {
            frameBefore = frameBefore.ToString(),
            frameAfter = boundsView.Frame.ToString(),
            boundsAfter = boundsView.Bounds.ToString(),
            inside = inside.ToString(),
            outside = outside.ToString(),
            below = below.ToString(),
        };
        context.WriteJson("bounds.json", boundsState);
        context.Assert(IsBlue(inside), $"The border still fills its frame after a bounds-only change ({inside}).", "border-rendering.bounds-inside");
        context.Assert(IsWhite(outside) && IsWhite(below), $"The border doesn't paint past its frame after a bounds-only change ({outside}, {below}).", "border-rendering.bounds-outside");
        context.Pass("bounds-change");

        context.Assert(tintedView.Bounds.Width == SampleWidth - 10 && tintedView.Layer!.BackgroundColor is not null,
            $"A resized border keeps a tint set on its layer ({tintedView.Bounds}).", "border-rendering.tint-kept");
        context.Assert(IsGreen(Sample(rescaled, nativeWindow, _gradientBackground, 1.5, 1.5)), "The tint shows outside the border's rounded corner.", "border-rendering.tint-visible");
        context.Pass("external-layer-tint");

        context.Assert(IsWhite(Sample(rescaled, nativeWindow, _translatedChild, 15, 40)), "The translated child moved right.", "border-rendering.translated-moved");
        context.Assert(IsRed(Sample(rescaled, nativeWindow, _translatedChild, 100, 40)), "The translated child shows inside the border.", "border-rendering.translated-inside");
        context.Assert(IsWhite(Sample(rescaled, nativeWindow, _translatedChild, 157, 3)), "The translated child is clipped to the border's corner.", "border-rendering.translated-corner");
        context.Assert(IsWhite(Sample(rescaled, nativeWindow, _translatedChild, 175, 40)), "The translated child is clipped at the border's edge.", "border-rendering.translated-edge");
        context.Pass("translated-content");

        // A Frame's content moves 1 point in when it gets a BorderColor.
        var contentBefore = ContentOffset(_toggleContent, _toggleFrame);
        _toggleFrame.BorderColor = Color.FromRgb(0, 160, 0);
        await CaptureAsync(context, nativeWindow, "changed.png");
        var contentAfter = ContentOffset(_toggleContent, _toggleFrame);
        context.WriteJson("frame-toggle.json", new { contentBefore = contentBefore.ToString(), contentAfter = contentAfter.ToString() });
        context.Assert(Math.Abs(contentBefore.X - 10) < 0.01, $"Without a BorderColor the Frame's content sits at its Padding ({contentBefore}).", "border-rendering.frame-toggle-before");
        context.Assert(Math.Abs(contentAfter.X - 11) < 0.01, $"With a BorderColor the Frame's content moves 1 point in ({contentAfter}).", "border-rendering.frame-toggle-after");
        context.Pass("frame-border-toggle");

        // A click on the content reaches the Border's gesture recognizer through the content host.
        var measuredView = Native(_measured);
        await SendClickAsync(nativeWindow, measuredView.ConvertPointToView(new CGPoint(measuredView.Bounds.Width / 2, measuredView.Bounds.Height / 2), null), 1);
        context.Assert(_measuredTaps == 1, $"A click on the content taps the Border ({_measuredTaps}).", "border-rendering.tap-content");
        context.Pass("border-tap");

        // A custom shape that throws while AppKit resizes the border (-setFrameSize:, -layout) is logged: the exception
        // doesn't escape the AppKit override, the border draws nothing rather than layers sized for its old bounds, and
        // the next layout at the same size draws it again once the shape works.
        var throwingView = Native(_throwingBorder);
        context.Assert(HasBorderLayers(throwingView), "The throwing shape's border draws before it throws.", "border-rendering.throwing-shape-before");
        _throwingShape.Throw = true;
        Exception? escaped = null;
        try
        {
            throwingView.SetFrameSize(new CGSize(SampleWidth - 40, SampleHeight));
        }
        catch (Exception ex)
        {
            escaped = ex;
        }
        context.Assert(escaped is null, $"A shape that throws during -setFrameSize: is logged, not thrown ({escaped?.Message}).", "border-rendering.throwing-shape");
        context.Assert(HasNoBorderLayers(throwingView), "A border whose shape throws drops its background, stroke and clip.", "border-rendering.throwing-shape-cleared");
        _throwingShape.Throw = false;
        throwingView.NeedsLayout = true;
        throwingView.LayoutSubtreeIfNeeded();
        context.Assert(HasBorderLayers(throwingView), "The border draws again on its next layout once its shape works.", "border-rendering.throwing-shape-recovered");
        var recovered = await CaptureAsync(context, nativeWindow, "throwing-shape.png");
        var recoveredStroke = SampleInParent(recovered, nativeWindow, throwingView, throwingView.Frame.Width - 2, throwingView.Frame.Height / 2);
        context.Assert(IsGreen(recoveredStroke), $"The recovered border draws its stroke at its edge ({recoveredStroke}).", "border-rendering.throwing-shape-stroke");
        context.Pass("throwing-shape");
    }

    // The border's background and stroke layers, and the clip on its content host.
    static bool HasBorderLayers(NSView border) =>
        HasSublayer(border, "MauiBorderBackground") && HasSublayer(border, "MauiBorderStroke") && HasContentClip(border);

    static bool HasNoBorderLayers(NSView border) =>
        !HasSublayer(border, "MauiBorderBackground") && !HasSublayer(border, "MauiBorderStroke") && !HasContentClip(border);

    static bool HasSublayer(NSView view, string name) => view.Layer?.Sublayers?.Any(layer => layer.Name == name) == true;

    static bool HasContentClip(NSView border) => border.Subviews.FirstOrDefault()?.Layer?.Mask is not null;

    int _measuredTaps;

    static async Task SendClickAsync(NSWindow window, CGPoint point, double time)
    {
        window.MakeKeyAndOrderFront(null);
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var monitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.LeftMouseUp, mouseEvent =>
        {
            dispatched.TrySetResult();
            return mouseEvent;
        });
        try
        {
            using var downEvent = NSEvent.MouseEvent(NSEventType.LeftMouseDown, point, 0, time, window.WindowNumber, window.GraphicsContext, 1, 1, 1);
            using var upEvent = NSEvent.MouseEvent(NSEventType.LeftMouseUp, point, 0, time + 0.05, window.WindowNumber, window.GraphicsContext, 2, 1, 0);
            NSApplication.SharedApplication.PostEvent(downEvent, false);
            NSApplication.SharedApplication.PostEvent(upEvent, false);
            await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            NSEvent.RemoveMonitor(monitor);
        }
        await RuntimeTestContext.FlushMainQueueAsync();
    }

    static CGPoint ContentOffset(View content, View container) =>
        Native(content).ConvertPointToView(CGPoint.Empty, Native(container));

    // Samples a point given in the view's frame coordinates, so a change of its bounds doesn't move it.
    static Rgb SampleInParent(RuntimeBitmap image, NSWindow window, NSView view, double x, double y)
    {
        var parent = view.Superview ?? throw new InvalidOperationException("The view has no superview.");
        var frame = view.Frame;
        var point = parent.ConvertPointToView(new CGPoint(frame.X + x, parent.IsFlipped ? frame.Y + y : frame.Bottom - y), null);
        return SampleWindowPoint(image, window, point);
    }

    async Task<RuntimeBitmap> CaptureAsync(RuntimeTestContext context, NSWindow window, string name)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            window.ContentView!.LayoutSubtreeIfNeeded();
            CATransaction.Flush();
            await Task.Delay(100);
            await RuntimeTestContext.FlushMainQueueAsync();
            var image = context.CaptureWindowBitmap(window, name);
            var fullSize = image.Width == (int)(window.Frame.Width * window.BackingScaleFactor)
                && image.Height == (int)(window.Frame.Height * window.BackingScaleFactor);
            // The Frame is the last sample laid out with a solid fill: once it shows, the window has rendered.
            if ((fullSize && IsYellow(Sample(image, window, _frame, 80, 40))) || timer.Elapsed.TotalSeconds >= 5)
            {
                context.WriteJson("capture-state.json", new
                {
                    image.Width,
                    image.Height,
                    backingScale = (double)window.BackingScaleFactor,
                    windowFrame = window.Frame.ToString(),
                    elapsed = timer.Elapsed.TotalSeconds,
                });
                if (!fullSize)
                    throw new InvalidOperationException("The WindowServer capture is not the full window.");
                return image;
            }
        }
    }

    readonly record struct Rgb(byte R, byte G, byte B)
    {
        public override string ToString() => $"rgb({R},{G},{B})";
    }

    static Rgb Sample(RuntimeBitmap image, NSWindow window, IView view, double x, double y) =>
        Sample(image, window, Native(view), x, y);

    static Rgb Sample(RuntimeBitmap image, NSWindow window, NSView view, double x, double y) =>
        SampleWindowPoint(image, window, view.ConvertPointToView(new CGPoint(x, y), null));

    static Rgb SampleWindowPoint(RuntimeBitmap image, NSWindow window, CGPoint point)
    {
        var scaleX = image.Width / window.Frame.Width;
        var scaleY = image.Height / window.Frame.Height;
        var px = Math.Clamp((int)(point.X * scaleX), 0, image.Width - 1);
        var py = Math.Clamp((int)((window.Frame.Height - point.Y) * scaleY), 0, image.Height - 1);
        var offset = py * image.BytesPerRow + px * image.SamplesPerPixel;
        return new(image.Pixels[offset], image.Pixels[offset + 1], image.Pixels[offset + 2]);
    }

    static bool IsWhite(Rgb c) => c.R > 235 && c.G > 235 && c.B > 235;
    static bool IsRed(Rgb c) => c.R > 200 && c.G < 80 && c.B < 80;
    static bool IsGreen(Rgb c) => c.G > 120 && c.R < 80 && c.B < 100;
    static bool IsBlue(Rgb c) => c.B > 200 && c.R < 80 && c.G < 80;
    static bool IsYellow(Rgb c) => c.R > 220 && c.G > 220 && c.B < 80;
    static bool IsDark(Rgb c) => c.R < 80 && c.G < 80 && c.B < 80;

    static Border CreateBorder() => new()
    {
        WidthRequest = SampleWidth,
        HeightRequest = SampleHeight,
        HorizontalOptions = LayoutOptions.Start,
        VerticalOptions = LayoutOptions.Start,
        StrokeThickness = 0,
        Padding = 0,
    };

    public override Window CreateWindow(IActivationState? activationState)
    {
        _measured = new Border
        {
            Stroke = Colors.Black,
            StrokeThickness = 2,
            Padding = 4,
            HorizontalOptions = LayoutOptions.Start,
            // The probe sits in a ContentView, whose own native layout must also see the border's host as a measuring
            // parent and keep the measure it was given.
            Content = new ContentView { Content = _probe },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _measuredTaps++;
        _measured.GestureRecognizers.Add(tap);

        _gradientBackground = CreateBorder();
        _gradientBackground.StrokeShape = new RoundRectangle { CornerRadius = 30 };
        _gradientBackground.Background = new LinearGradientBrush(
            [new GradientStop(Colors.Red, 0), new GradientStop(Colors.Blue, 1)], new Point(0, 0), new Point(0, 1));

        _strokeInset = CreateBorder();
        _strokeInset.StrokeShape = new Microsoft.Maui.Controls.Shapes.Rectangle();
        _strokeInset.Stroke = Color.FromRgb(0, 160, 0);
        _strokeInset.StrokeThickness = 8;
        _strokeInset.Background = Colors.White;

        _gradientStroke = CreateBorder();
        _gradientStroke.StrokeShape = new RoundRectangle { CornerRadius = 10 };
        _gradientStroke.StrokeThickness = 8;
        _gradientStroke.Background = Colors.White;
        _gradientStroke.Content = new BoxView { Color = Colors.Red };
        _gradientStroke.Stroke = new LinearGradientBrush(
            [new GradientStop(Colors.Red, 0), new GradientStop(Colors.Blue, 1)], new Point(0, 0), new Point(1, 0));

        _shadowed = CreateBorder();
        _shadowed.StrokeShape = new RoundRectangle { CornerRadius = 30 };
        _shadowed.Shadow = new Shadow { Brush = Colors.Black, Radius = 0, Offset = new Point(0, 12), Opacity = 1 };
        _shadowed.Content = new BoxView { Color = Colors.Red };

#pragma warning disable CS0618
        _frame = new MauiFrame
        {
            WidthRequest = SampleWidth,
            HeightRequest = SampleHeight,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Padding = 0,
            CornerRadius = 20,
            BorderColor = Color.FromRgb(0, 160, 0),
            BackgroundColor = Colors.Yellow,
            HasShadow = true,
        };
#pragma warning restore CS0618

        _ellipse = CreateBorder();
        _ellipse.StrokeShape = new Ellipse();
        _ellipse.StrokeThickness = 10;
        _ellipse.Stroke = Color.FromRgb(0, 160, 0);
        _ellipse.Content = new BoxView { Color = Colors.Red };

        _path = new MauiPath
        {
            WidthRequest = 120,
            HeightRequest = 60,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Aspect = Stretch.Uniform,
            Fill = Colors.Blue,
            Data = (Geometry)new PathGeometryConverter().ConvertFromInvariantString("M0,0 L10,0 L10,10 L0,10 Z")!,
        };

        _clippedChild = CreateBorder();
        _clippedChild.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(40, 0, 0, 0) };
        _clippedChild.Content = new BoxView
        {
            Color = Colors.Red,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, SampleWidth, SampleHeight) },
        };

        _clippedShadowed = CreateBorder();
        _clippedShadowed.Background = Colors.Red;
        _clippedShadowed.Clip = new RectangleGeometry { Rect = new Rect(0, 0, SampleWidth, SampleHeight) };
        _clippedShadowed.Shadow = new Shadow { Brush = Colors.Black, Radius = 0, Offset = new Point(0, 12), Opacity = 1 };

#pragma warning disable CS0618
        _clippedFrame = new MauiFrame
        {
            WidthRequest = SampleWidth,
            HeightRequest = SampleHeight,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Padding = 0,
            CornerRadius = 20,
            BackgroundColor = Colors.Yellow,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, SampleWidth, SampleHeight) },
        };
#pragma warning restore CS0618

        _translatedChild = CreateBorder();
        _translatedChild.StrokeShape = new RoundRectangle { CornerRadius = 30 };
        _translatedContent = new BoxView { Color = Colors.Red };
        _translatedChild.Content = _translatedContent;

        _boundsChanged = CreateBorder();
        _boundsChanged.StrokeShape = new RoundRectangle { CornerRadius = 4 };
        _boundsChanged.Background = Colors.Blue;

        _toggleContent = new BoxView { Color = Colors.Red };
#pragma warning disable CS0618
        _toggleFrame = new MauiFrame
        {
            WidthRequest = SampleWidth,
            HeightRequest = SampleHeight,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Padding = 10,
            HasShadow = false,
            BackgroundColor = Colors.White,
            Content = _toggleContent,
        };
#pragma warning restore CS0618

        _backgroundShape = new Ellipse
        {
            WidthRequest = 120,
            HeightRequest = 60,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Fill = Colors.Blue,
            Background = new LinearGradientBrush(
                [new GradientStop(Colors.Red, 0), new GradientStop(Color.FromRgb(255, 0, 40), 1)], new Point(0, 0), new Point(0, 1)),
        };

        _unstroked = new Ellipse
        {
            WidthRequest = 120,
            HeightRequest = 60,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Fill = Colors.Blue,
            StrokeThickness = 10,
        };

        _plainViewShape = new PlainViewRectangle
        {
            WidthRequest = 60,
            HeightRequest = 40,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Fill = Color.FromRgb(0, 160, 0),
        };

        _drawableGraphicsViewShape = new DrawableGraphicsViewRectangle
        {
            WidthRequest = 60,
            HeightRequest = 40,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.End,
            Fill = Color.FromRgb(0, 160, 0),
        };

        _backgroundOnlyShape = new Ellipse
        {
            WidthRequest = 120,
            HeightRequest = 60,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Background = Colors.Blue,
        };

        _throwingShape = new ThrowingShape();
        _throwingBorder = CreateBorder();
        _throwingBorder.StrokeShape = _throwingShape;
        _throwingBorder.Stroke = Color.FromRgb(0, 160, 0);
        _throwingBorder.StrokeThickness = 4;
        _throwingBorder.Background = Colors.White;

        _graphicsViewShape = new GraphicsViewRectangle
        {
            WidthRequest = 60,
            HeightRequest = 40,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Fill = Color.FromRgb(0, 160, 0),
        };

        static View Cell(View view, int row, int column)
        {
            Grid.SetRow(view, row);
            Grid.SetColumn(view, column);
            view.Margin = new Thickness(20);
            return view;
        }

        return new(new ContentPage
        {
            BackgroundColor = Colors.White,
            Content = new Grid
            {
                RowDefinitions = [new(120), new(120), new(120), new(120)],
                ColumnDefinitions = [new(200), new(200), new(200), new(200), new(200)],
                Children =
                {
                    Cell(new VerticalStackLayout { Children = { _measured } }, 0, 0),
                    Cell(_gradientBackground, 0, 1),
                    Cell(_strokeInset, 0, 2),
                    Cell(_gradientStroke, 0, 3),
                    Cell(_shadowed, 1, 0),
                    Cell(_frame, 1, 1),
                    Cell(_ellipse, 1, 2),
                    Cell(_path, 1, 3),
                    Cell(_clippedChild, 2, 0),
                    Cell(_translatedChild, 2, 1),
                    Cell(_boundsChanged, 2, 2),
                    Cell(_toggleFrame, 2, 3),
                    Cell(_clippedShadowed, 0, 4),
                    Cell(_clippedFrame, 1, 4),
                    Cell(_backgroundShape, 3, 0),
                    Cell(_unstroked, 3, 1),
                    Cell(new Grid
                    {
                        WidthRequest = SampleWidth,
                        HorizontalOptions = LayoutOptions.Start,
                        Children = { _plainViewShape, _graphicsViewShape, _drawableGraphicsViewShape },
                    }, 3, 2),
                    Cell(_backgroundOnlyShape, 3, 3),
                    Cell(_throwingBorder, 3, 4),
                },
            },
        })
        {
            Title = "AppKit border rendering regression",
            Width = 1000,
            Height = 520,
        };
    }
}
