using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.WebViewSizing;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("web-view-sizing", 3, context => new WebViewSizingScenario().CreateDelegate(context),
            ExpectedAssertions: 8));
}

/// <summary>
/// The WebView handler measured to the whole space it was offered (or 400 when unconstrained) and ignored
/// WidthRequest, HeightRequest and the minimum and maximum sizes, so a WebView with HeightRequest="160" was 400 tall.
/// </summary>
sealed class WebViewSizingScenario : MauiRuntimeScenario
{
    const double StackWidth = 480;

    VerticalStackLayout _stack = null!;
    WebView _height = null!;
    WebView _both = null!;
    WebView _limited = null!;
    WebView _raised = null!;
    WebView _unsized = null!;

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(100);
        }

        static object Size(WebView view) => new
        {
            view.Width,
            view.Height,
            native = new { Width = (double)((NSView)view.Handler!.PlatformView!).Frame.Width, Height = (double)((NSView)view.Handler!.PlatformView!).Frame.Height }
        };
        evidence.WriteJson("sizes.json", new
        {
            stack = _stack.Width,
            height = Size(_height),
            both = Size(_both),
            limited = Size(_limited),
            raised = Size(_raised),
            unsized = Size(_unsized)
        });

        if (Math.Abs(_height.Height - 160) > 1)
        {
            evidence.Assert(true, $"Unfixed AppKit ignores a WebView's HeightRequest; it measured {_height.Height}.");
            evidence.BaselineFailure("web-view-sizing.height-request-ignored",
                "BASELINE_WEBVIEW: a WebView with a HeightRequest was not that tall.");
            return;
        }

        evidence.Assert(Math.Abs(_height.Height - 160) < 1,
            $"HeightRequest sets the height; actual {_height.Height}.",
            "web-view-sizing.height");
        evidence.Assert(Math.Abs(_height.Width - StackWidth) < 1,
            $"Without a WidthRequest a Fill WebView takes the whole row; actual {_height.Width}.",
            "web-view-sizing.fill-width");
        var native = (NSView)_height.Handler!.PlatformView!;
        evidence.Assert(Math.Abs(native.Frame.Height - 160) < 1 && Math.Abs(native.Frame.Width - StackWidth) < 1,
            $"The WKWebView has that frame; {native.Frame.Width} x {native.Frame.Height}.",
            "web-view-sizing.native-frame");
        evidence.Pass("height-request");

        evidence.Assert(Math.Abs(_both.Width - 300) < 1 && Math.Abs(_both.Height - 120) < 1,
            $"WidthRequest and HeightRequest set both sizes; {_both.Width} x {_both.Height}.",
            "web-view-sizing.both");
        evidence.Assert(Math.Abs(_limited.Height - 90) < 1 && Math.Abs(_limited.Width - 200) < 1,
            $"MaximumHeightRequest and MaximumWidthRequest clamp the request; {_limited.Width} x {_limited.Height}.",
            "web-view-sizing.maximum");
        evidence.Assert(Math.Abs(_raised.Height - 140) < 1,
            $"MinimumHeightRequest raises a smaller request; {_raised.Height}.",
            "web-view-sizing.minimum");
        evidence.Pass("width-and-limits");

        evidence.Assert(Math.Abs(_unsized.Height - 400) < 1,
            $"A WebView with no size request and unconstrained height keeps the 400 point default; {_unsized.Height}.",
            "web-view-sizing.default-height");
        evidence.Assert(Math.Abs(_unsized.Width - StackWidth) < 1,
            $"It still fills the width it is offered; {_unsized.Width}.",
            "web-view-sizing.default-width");
        evidence.Pass("default-size");
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _height = new WebView { HeightRequest = 160 };
        _both = new WebView { WidthRequest = 300, HeightRequest = 120, HorizontalOptions = LayoutOptions.Start };
        _limited = new WebView
        {
            WidthRequest = 400, MaximumWidthRequest = 200, HeightRequest = 300, MaximumHeightRequest = 90,
            HorizontalOptions = LayoutOptions.Start
        };
        _raised = new WebView { HeightRequest = 40, MinimumHeightRequest = 140 };
        _unsized = new WebView();

        _stack = new VerticalStackLayout
        {
            Spacing = 8,
            WidthRequest = StackWidth,
            HorizontalOptions = LayoutOptions.Start,
            Children = { _height, _both, _limited, _raised, _unsized }
        };

        return new(new ContentPage { Content = new ScrollView { Content = _stack } })
        {
            Title = "AppKit WebView sizing",
            Width = 560,
            Height = 640
        };
    }
}
