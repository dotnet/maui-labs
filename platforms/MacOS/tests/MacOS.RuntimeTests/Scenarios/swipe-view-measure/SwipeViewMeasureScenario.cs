using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.SwipeViewMeasure;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("swipe-view-measure", 3, context => new SwipeViewMeasureScenario().CreateDelegate(context),
            ExpectedAssertions: 9));
}

/// <summary>
/// The SwipeView handler never measured or arranged its content, so a SwipeView without a HeightRequest measured
/// 0 x 0 and its content (and the content's own children) was never laid out.
/// </summary>
sealed class SwipeViewMeasureScenario : MauiRuntimeScenario
{
    const double RowHeight = 56;

    SwipeView _swipe = null!;
    Grid _row = null!;
    Label _label = null!;
    SwipeView _sized = null!;
    SwipeView _padded = null!;
    BoxView _paddedContent = null!;
    VerticalStackLayout _stack = null!;

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(100);
        }

        var native = _swipe.Handler?.PlatformView as NSView
            ?? throw new InvalidOperationException("SwipeView has no AppKit platform view.");
        evidence.WriteJson("sizes.json", new
        {
            swipe = new { _swipe.Width, _swipe.Height, native = new { Width = (double)native.Frame.Width, Height = (double)native.Frame.Height } },
            row = new { _row.X, _row.Y, _row.Width, _row.Height },
            label = new { _label.X, _label.Y, _label.Width, _label.Height },
            sized = new { _sized.Width, _sized.Height },
            padded = new { _padded.Height, content = new { _paddedContent.X, _paddedContent.Y, _paddedContent.Width } },
            stack = _stack.Width
        });

        if (_swipe.Height < 1)
        {
            evidence.Assert(true, "Unfixed AppKit measures a SwipeView without a HeightRequest as zero tall.");
            evidence.BaselineFailure("swipe-view-measure.collapsed",
                "BASELINE_SWIPE: a SwipeView without a HeightRequest measured 0 tall.");
            return;
        }

        evidence.Assert(Math.Abs(_swipe.Height - RowHeight) < 1,
            $"A SwipeView takes its content's height; expected {RowHeight}, actual {_swipe.Height}.",
            "swipe-view-measure.height");
        evidence.Assert(Math.Abs(_swipe.Width - _stack.Width) < 1,
            $"A Fill SwipeView takes the whole row; actual {_swipe.Width}.",
            "swipe-view-measure.width");
        evidence.Assert(Math.Abs(native.Frame.Height - RowHeight) < 1,
            $"The native container has the measured height; actual {native.Frame.Height}.",
            "swipe-view-measure.native-height");
        evidence.Pass("measure");

        evidence.Assert(Math.Abs(_row.Width - _swipe.Width) < 1 && Math.Abs(_row.Height - RowHeight) < 1,
            $"The content is arranged to the SwipeView's size; {_row.Width} x {_row.Height}.",
            "swipe-view-measure.content-arranged");
        evidence.Assert(_label.Width > 1 && _label.Height > 1 && _label.X >= 0,
            $"The content's own children are laid out; label {_label.Width} x {_label.Height} at {_label.X}.",
            "swipe-view-measure.children-arranged");
        evidence.Assert(Math.Abs(_row.X) < 1 && Math.Abs(_row.Y) < 1,
            $"The content starts at the SwipeView's origin; {_row.X},{_row.Y}.",
            "swipe-view-measure.content-origin");
        evidence.Pass("arrange");

        evidence.Assert(Math.Abs(_sized.Height - 80) < 1,
            $"A HeightRequest still wins over the content; actual {_sized.Height}.",
            "swipe-view-measure.height-request");
        evidence.Assert(Math.Abs(_padded.Height - (RowHeight + 20)) < 1,
            $"Padding is part of the measured size; actual {_padded.Height}.",
            "swipe-view-measure.padding-height");
        evidence.Assert(Math.Abs(_paddedContent.X - 10) < 1 && Math.Abs(_paddedContent.Y - 10) < 1 &&
                Math.Abs(_paddedContent.Width - (_padded.Width - 20)) < 1,
            $"The content is arranged inside the padding; {_paddedContent.X},{_paddedContent.Y} width {_paddedContent.Width}.",
            "swipe-view-measure.padding-arrange");
        evidence.Pass("request-and-padding");
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _label = new Label { Text = "Swipe me", VerticalOptions = LayoutOptions.Center, Margin = new Thickness(12, 0) };
        _row = new Grid { HeightRequest = RowHeight, BackgroundColor = Colors.LightSteelBlue, Children = { _label } };
        _swipe = new SwipeView
        {
            Content = _row,
            RightItems = new SwipeItems { new SwipeItem { Text = "Delete", BackgroundColor = Colors.Red } }
        };
        _sized = new SwipeView { HeightRequest = 80, Content = new BoxView { Color = Colors.Orange, HeightRequest = 30 } };
        _paddedContent = new BoxView { Color = Colors.SeaGreen, HeightRequest = RowHeight };
        _padded = new SwipeView { Padding = 10, Content = _paddedContent };

        _stack = new VerticalStackLayout { Spacing = 8, Children = { _swipe, _sized, _padded } };
        return new(new ContentPage { Content = _stack })
        {
            Title = "AppKit SwipeView measure",
            Width = 500,
            Height = 420
        };
    }
}
