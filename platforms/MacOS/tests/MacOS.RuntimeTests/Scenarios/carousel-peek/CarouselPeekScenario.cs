using System.Runtime.CompilerServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.CarouselPeek;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("carousel-peek", 4, context => new CarouselPeekScenario().CreateDelegate(context),
            ExpectedAssertions: 25));
}

/// <summary>
/// The CarouselView handler made every item as wide as the carousel, so PeekAreaInsets and ItemSpacing never
/// showed the neighbouring items and snapping assumed that full width.
/// </summary>
sealed class CarouselPeekScenario : MauiRuntimeScenario
{
    const double Width = 400;
    const double Height = 120;

    CarouselView _carousel = null!;

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await SettleAsync();
        var native = (NSScrollView)_carousel.Handler!.PlatformView!;
        var nativeWindow = native.Window ?? throw new InvalidOperationException("The carousel has no window.");

        var pages = Pages(native);
        evidence.WriteJson("initial.json", new { pages = pages.Select(p => new { p.X, p.Width }).ToArray() });
        if (pages.Length != 3 || Math.Abs(pages[0].Width - Width) < 1)
        {
            evidence.Assert(true, "Unfixed AppKit makes every item as wide as the carousel.");
            evidence.BaselineFailure("carousel-peek.full-width",
                "BASELINE_CAROUSEL_PEEK: PeekAreaInsets did not narrow the items.");
            return;
        }

        // 40 point insets and 10 points of spacing: the first item rests at x=40 and the next shows from x=370.
        evidence.Assert(pages.Length == 3, $"Three items are realized; found {pages.Length}.", "carousel-peek.count");
        evidence.Assert(Near(pages[0].X, 40) && Near(pages[0].Width, 320),
            $"The first item is inset from both edges; x={pages[0].X} width={pages[0].Width}.", "carousel-peek.item-frame");
        evidence.Assert(Near(pages[1].X - (pages[0].X + pages[0].Width), 10),
            $"ItemSpacing separates the items; gap {pages[1].X - (pages[0].X + pages[0].Width)}.", "carousel-peek.spacing");
        evidence.Assert(pages.All(p => Near(p.Width, 320)),
            $"Every item has the narrowed width; {string.Join(", ", pages.Select(p => p.Width))}.", "carousel-peek.item-widths");

        var shot = await CaptureAsync(evidence, nativeWindow, "rest.png");
        evidence.Assert(IsWhite(Sample(shot, nativeWindow, native, 20)),
            "The leading inset stays empty before the first item.", "carousel-peek.leading-inset");
        evidence.Assert(IsRed(Sample(shot, nativeWindow, native, 200)),
            "The first item is shown.", "carousel-peek.first-item");
        evidence.Assert(IsWhite(Sample(shot, nativeWindow, native, 365)),
            "The spacing between the first and second items is empty.", "carousel-peek.gap");
        evidence.Assert(IsGreen(Sample(shot, nativeWindow, native, 390)),
            "The second item peeks in the trailing inset.", "carousel-peek.trailing-peek");
        evidence.Pass("peek-layout");

        _carousel.Position = 1;
        await Task.Delay(900);
        await SettleAsync();
        shot = await CaptureAsync(evidence, nativeWindow, "position-1.png");
        evidence.Assert(Near(native.ContentView.Bounds.X, 330),
            $"Position 1 scrolls exactly one item and its spacing; scroll x={native.ContentView.Bounds.X}.", "carousel-peek.scroll-offset");
        evidence.Assert(IsRed(Sample(shot, nativeWindow, native, 15)),
            "The previous item peeks in the leading inset.", "carousel-peek.leading-peek");
        evidence.Assert(IsGreen(Sample(shot, nativeWindow, native, 200)),
            "The second item rests in the middle.", "carousel-peek.second-item");
        evidence.Assert(IsBlue(Sample(shot, nativeWindow, native, 390)),
            "The third item peeks in the trailing inset.", "carousel-peek.next-peek");

        // A drag that settles between items snaps by the item pitch, not by the carousel width.
        native.ContentView.ScrollToPoint(new CGPoint(180, 0));
        native.ReflectScrolledClipView(native.ContentView);
        await Task.Delay(1200);
        await SettleAsync();
        evidence.Assert(_carousel.Position == 1,
            $"A scroll to x=180 snaps to the second item; Position={_carousel.Position}.", "carousel-peek.snap-position");
        evidence.Assert(Near(native.ContentView.Bounds.X, 330),
            $"The snap rests on the item pitch; scroll x={native.ContentView.Bounds.X}.", "carousel-peek.snap-offset");
        evidence.Assert(ReferenceEquals(_carousel.CurrentItem, _carousel.ItemsSource.Cast<object>().ElementAt(1)),
            "CurrentItem follows the snapped position.", "carousel-peek.snap-item");

        _carousel.Position = 2;
        await Task.Delay(900);
        await SettleAsync();
        evidence.Assert(Near(native.ContentView.Bounds.X, 660),
            $"The last item rests at the leading inset; scroll x={native.ContentView.Bounds.X}.", "carousel-peek.last-offset");
        shot = await CaptureAsync(evidence, nativeWindow, "position-2.png");
        evidence.Assert(IsBlue(Sample(shot, nativeWindow, native, 200)) && IsWhite(Sample(shot, nativeWindow, native, 390)),
            "Nothing peeks after the last item.", "carousel-peek.last-item");
        evidence.Pass("snap-and-position");

        _carousel.Position = 0;
        await Task.Delay(900);
        _carousel.PeekAreaInsets = new Thickness(20, 0, 60, 0);
        await SettleAsync();
        pages = Pages(native);
        evidence.Assert(Near(pages[0].X, 20) && Near(pages[0].Width, 320),
            $"Live asymmetric insets move the first item to the leading inset; x={pages[0].X} width={pages[0].Width}.", "carousel-peek.live-insets");
        shot = await CaptureAsync(evidence, nativeWindow, "asymmetric.png");
        evidence.Assert(IsGreen(Sample(shot, nativeWindow, native, 390)),
            "The next item shows in the larger trailing inset.", "carousel-peek.live-peek");

        _carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 30 };
        await SettleAsync();
        pages = Pages(native);
        evidence.Assert(Near(pages[1].X - (pages[0].X + pages[0].Width), 30),
            $"A new ItemsLayout changes the spacing; gap {pages[1].X - (pages[0].X + pages[0].Width)}.", "carousel-peek.new-layout");
        ((LinearItemsLayout)_carousel.ItemsLayout).ItemSpacing = 0;
        await SettleAsync();
        pages = Pages(native);
        evidence.Assert(Near(pages[1].X, pages[0].X + pages[0].Width),
            $"Changing ItemSpacing in place applies live; gap {pages[1].X - (pages[0].X + pages[0].Width)}.", "carousel-peek.live-spacing");

        _carousel.PeekAreaInsets = new Thickness(0);
        await SettleAsync();
        pages = Pages(native);
        evidence.Assert(Near(pages[0].X, 0) && Near(pages[0].Width, Width),
            $"Clearing the insets restores full-width items; x={pages[0].X} width={pages[0].Width}.", "carousel-peek.cleared");
        shot = await CaptureAsync(evidence, nativeWindow, "cleared.png");
        evidence.Assert(IsRed(Sample(shot, nativeWindow, native, 20)) && IsRed(Sample(shot, nativeWindow, native, 390)),
            "Without insets the first item fills the carousel.", "carousel-peek.cleared-pixels");
        evidence.Pass("live-changes");

        // Non-finite values from a binding or custom code are ignored instead of reaching the native frames.
        _carousel.PeekAreaInsets = new Thickness(double.NaN, 0, double.PositiveInfinity, 0);
        ((LinearItemsLayout)_carousel.ItemsLayout).ItemSpacing = double.PositiveInfinity;
        await SettleAsync();
        pages = Pages(native);
        var finite = pages.All(p => double.IsFinite(p.X) && double.IsFinite(p.Width)) &&
            double.IsFinite(native.ContentView.Bounds.X) && double.IsFinite(native.DocumentView!.Frame.Width);
        evidence.Assert(finite, $"Non-finite insets and spacing keep every native frame finite; {string.Join(", ", pages)}.",
            "carousel-peek.non-finite-frames");
        evidence.Assert(finite && Near(pages[0].X, 0) && Near(pages[0].Width, Width) && Near(pages[1].X, Width),
            $"Non-finite insets and spacing count as zero; {string.Join(", ", pages)}.", "carousel-peek.non-finite-zero");
        evidence.Pass("non-finite");
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _carousel = new CarouselView
        {
            WidthRequest = Width,
            HeightRequest = Height,
            Loop = false,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            PeekAreaInsets = new Thickness(40, 0),
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 },
            ItemsSource = new[] { Colors.Red, Colors.Lime, Colors.Blue },
            ItemTemplate = new DataTemplate(() =>
            {
                var box = new BoxView();
                box.SetBinding(BoxView.ColorProperty, ".");
                return box;
            }),
        };
        return new(new ContentPage { Content = _carousel })
        {
            Title = "AppKit CarouselView peek",
            Width = 500,
            Height = 300
        };
    }

    static (double X, double Width)[] Pages(NSScrollView scroll) =>
        ((NSView)scroll.DocumentView!).Subviews[0].Subviews
            .Select(v => ((double)v.Frame.X, (double)v.Frame.Width)).ToArray();

    static async Task<RuntimeBitmap> CaptureAsync(RuntimeTestContext context, NSWindow window, string name)
    {
        await SettleAsync();
        window.ContentView!.LayoutSubtreeIfNeeded();
        CATransaction.Flush();
        await SettleAsync();
        return context.CaptureWindowBitmap(window, name);
    }

    static (byte R, byte G, byte B) Sample(RuntimeBitmap bitmap, NSWindow window, NSView view, double x)
    {
        var y = view.Bounds.Height / 2;
        var point = view.ConvertPointToView(new CGPoint(x, view.IsFlipped ? y : view.Bounds.Height - y), null);
        var scale = bitmap.Width / window.Frame.Width;
        var index = (int)((window.Frame.Height - point.Y) * scale) * bitmap.BytesPerRow +
            (int)(point.X * scale) * bitmap.SamplesPerPixel;
        return (bitmap.Pixels[index], bitmap.Pixels[index + 1], bitmap.Pixels[index + 2]);
    }

    static async Task SettleAsync()
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(100);
        }
    }

    static bool Near(double value, double expected) => Math.Abs(value - expected) < 1;
    static bool IsRed((byte R, byte G, byte B) p) => p.R > 200 && p.G < 60 && p.B < 60;
    static bool IsGreen((byte R, byte G, byte B) p) => p.R < 60 && p.G > 200 && p.B < 60;
    static bool IsBlue((byte R, byte G, byte B) p) => p.R < 60 && p.G < 60 && p.B > 200;
    static bool IsWhite((byte R, byte G, byte B) p) => p.R > 235 && p.G > 235 && p.B > 235;
}
