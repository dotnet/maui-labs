using System.Reflection;
using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.SwipeViewOffset;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("swipe-view-offset", 4, context => new SwipeViewOffsetScenario().CreateDelegate(context),
            ExpectedAssertions: 12));
}

/// <summary>
/// The SwipeView handler set the native frame of its content to the container's whole bounds, at the pan offset, on every
/// arrange, pan and close, which replaced the frame MAUI arranged the content in (padding, alignment). The content now
/// keeps that frame inside a host view, and only the host moves with the swipe.
/// </summary>
sealed class SwipeViewOffsetScenario : MauiRuntimeScenario
{
    const double Padding = 10;
    const double ContentHeight = 50;

    VerticalStackLayout _stack = null!;
    SwipeView _swipe = null!;
    BoxView _content = null!;

    static async Task SettleAsync()
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(80);
        }
    }

    NSView Content => (NSView)_content.Handler!.PlatformView!;

    bool ContentFrameIs(double width) =>
        Math.Abs((double)Content.Frame.X - Padding) < 1 && Math.Abs((double)Content.Frame.Y - Padding) < 1 &&
        Math.Abs((double)Content.Frame.Width - width) < 1 && Math.Abs((double)Content.Frame.Height - ContentHeight) < 1;

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await SettleAsync();
        var container = (NSView)_swipe.Handler!.PlatformView!;
        var host = Content.Superview ?? throw new InvalidOperationException("The content has no host view.");
        var width = _swipe.Width;
        evidence.WriteJson("frames.json", new
        {
            closed = Describe(host),
            swipe = new { _swipe.Width, _swipe.Height }
        });

        evidence.Assert(ContentFrameIs(width - 2 * Padding),
            $"Closed, the content has the frame MAUI arranged inside the padding; {Content.Frame}.",
            "swipe-view-offset.closed-frame");
        evidence.Assert(Math.Abs((double)host.Frame.X) < 1,
            $"Closed, the host is not offset; x {host.Frame.X}.",
            "swipe-view-offset.closed-offset");

        var pan = _swipe.Handler.GetType().GetMethod("HandlePan", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The SwipeView handler has no HandlePan.");
        pan.Invoke(_swipe.Handler, [(nfloat)(-60), false]);
        await SettleAsync();
        evidence.WriteJson("frames.json", new { closed = Describe(host), open = Describe(host), swipe = new { _swipe.Width, _swipe.Height } });

        if (Math.Abs((double)Content.Frame.X - Padding) > 1)
        {
            evidence.BaselineFailure("swipe-view-offset.content-frame-overwritten",
                "BASELINE_SWIPE: swiping replaced the content's own frame.");
            return;
        }

        evidence.Assert(Math.Abs((double)host.Frame.X + 60) < 1,
            $"Open, the host follows the pan; x {host.Frame.X}.",
            "swipe-view-offset.open-offset");
        evidence.Assert(ContentFrameIs(width - 2 * Padding),
            $"Open, the content keeps its padded frame inside the host; {Content.Frame}.",
            "swipe-view-offset.open-frame");
        evidence.Assert(container.Subviews.Length >= 2,
            $"The actions are revealed behind the content; subviews {container.Subviews.Length}.",
            "swipe-view-offset.actions");
        evidence.Pass("open");

        _stack.WidthRequest = 300;
        await SettleAsync();
        evidence.Assert(Math.Abs((double)host.Frame.X + 60) < 1 && Math.Abs((double)host.Frame.Width - 300) < 1,
            $"A layout while open keeps the offset and resizes the host; x {host.Frame.X}, width {host.Frame.Width}.",
            "swipe-view-offset.relayout-offset");
        evidence.Assert(ContentFrameIs(300 - 2 * Padding),
            $"It arranges the content inside the new padding; {Content.Frame}.",
            "swipe-view-offset.relayout-frame");
        evidence.Pass("relayout-open");

        _swipe.Close();
        await Task.Delay(700);
        await SettleAsync();
        evidence.Assert(Math.Abs((double)host.Frame.X) < 1,
            $"Closing moves the host back; x {host.Frame.X}.",
            "swipe-view-offset.closed-again");
        evidence.Assert(ContentFrameIs(300 - 2 * Padding),
            $"The content still has its padded frame after closing; {Content.Frame}.",
            "swipe-view-offset.closed-again-frame");
        evidence.Assert(container.Subviews.Length == 1,
            $"The actions are removed; subviews {container.Subviews.Length}.",
            "swipe-view-offset.actions-removed");
        evidence.Pass("close");

        _swipe.Padding = new Thickness(0);
        await SettleAsync();
        evidence.Assert(Math.Abs((double)Content.Frame.X) < 1 && Math.Abs((double)Content.Frame.Width - 300) < 1,
            $"A padding change is applied to the content's own frame; {Content.Frame}.",
            "swipe-view-offset.padding-change");
        evidence.Assert(Math.Abs((double)host.Frame.Width - 300) < 1,
            $"The host keeps the container's size; {host.Frame.Width}.",
            "swipe-view-offset.host-size");
        evidence.Pass("padding-change");

        static object Describe(NSView view) => new { X = (double)view.Frame.X, Width = (double)view.Frame.Width };
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _content = new BoxView { Color = Colors.SeaGreen, HeightRequest = ContentHeight };
        _swipe = new SwipeView
        {
            Padding = Padding,
            Content = _content,
            RightItems = new SwipeItems { new SwipeItem { Text = "Delete", BackgroundColor = Colors.Red } }
        };
        _stack = new VerticalStackLayout { WidthRequest = 400, HorizontalOptions = LayoutOptions.Start, Children = { _swipe } };
        return new(new ContentPage { Content = _stack })
        {
            Title = "AppKit SwipeView offset",
            Width = 500,
            Height = 300
        };
    }
}
