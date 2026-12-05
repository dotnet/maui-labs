using System.Diagnostics;
using System.Runtime.CompilerServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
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
        ScenarioRegistry.Register(new("border-rendering", 7, context => new BorderRenderingScenario().CreateDelegate(context),
            ExpectedAssertions: 28));
}

/// <summary>
/// Border, Frame and shape rendering, checked on a WindowServer capture: a Border inside a .NET MAUI layout keeps its
/// parent's measure, paints gradient backgrounds and strokes inside its shape, casts a shadow that its shape doesn't
/// clip while its content stays clipped, a Frame draws like iOS, and shapes honour Aspect and their bounds' origin.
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
        if (heights.Any(double.IsFinite))
        {
            context.Assert(true, "Unfixed AppKit measures a Border's content again against the Border's arranged size.");
            context.BaselineFailure("border-rendering.remeasured",
                "BASELINE_BORDER_MEASURE: the Border measured its content again against its arranged size.");
            return;
        }
        context.Assert(true, "The Border's native layout kept its parent's measure.", "border-rendering.remeasured");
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

    static Rgb Sample(RuntimeBitmap image, NSWindow window, NSView view, double x, double y)
    {
        var point = view.ConvertPointToView(new CGPoint(x, y), null);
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
            Content = _probe,
        };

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
                ColumnDefinitions = [new(220), new(220)],
                Children =
                {
                    Cell(new VerticalStackLayout { Children = { _measured } }, 0, 0),
                    Cell(_gradientBackground, 0, 1),
                    Cell(_strokeInset, 1, 0),
                    Cell(_gradientStroke, 1, 1),
                    Cell(_shadowed, 2, 0),
                    Cell(_frame, 2, 1),
                    Cell(_ellipse, 3, 0),
                    Cell(_path, 3, 1),
                },
            },
        })
        {
            Title = "AppKit border rendering regression",
            Width = 480,
            Height = 560,
        };
    }
}
