using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace MacOS.RuntimeTests.Scenarios.ShellFlyoutReopenWidth;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(new("shell-flyout-reopen-width", 4,
        context => new ShellFlyoutReopenWidthScenario().CreateDelegate(context), ExpectedAssertions: 9));
}

// A Flyout sidebar collapsed again while the toggle is still animating it open must reopen later at the width it was
// opening to (FlyoutWidth, or the width the user dragged it to), not at the partly opened width AppKit keeps.
sealed class ShellFlyoutReopenWidthScenario : MauiRuntimeScenario
{
    const double FlyoutWidth = 288;
    // The gallery's path: docked (Locked) in a wide window, then a Flyout once the window is narrowed.
    readonly Shell _shell = new() { FlyoutBehavior = FlyoutBehavior.Locked, FlyoutWidth = FlyoutWidth };
    RuntimeTestContext _context = null!;
    NSWindow _window = null!;
    NSSplitViewController _split = null!;
    NSView _content = null!;

    protected override void Prepare(RuntimeTestContext context)
    {
        _shell.FlyoutContent = new VerticalStackLayout { Children = { new Label { Text = "Sidebar content", Margin = 12 } } };
        foreach (var title in new[] { "Inbox", "Archive" })
            _shell.Items.Add(new ShellContent
            {
                Title = title,
                Content = new ContentPage { Title = title, Content = new Label { Text = $"{title} page" } },
            });
    }

    public override Window CreateWindow(IActivationState? activationState) =>
        new(_shell) { Width = 1280, Height = 720, Title = "Shell flyout reopen width" };

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        _context = context;
        _window = (NSWindow)window.Handler!.PlatformView!;
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
        _window.MakeKeyAndOrderFront(null);
        await Settle();
        _split = (NSSplitViewController)_window.ContentViewController!;
        _content = _split.SplitViewItems[1].ViewController.View;
        Record("locked-wide");
        _window.SetFrame(new CGRect(_window.Frame.X, _window.Frame.Y, 900, _window.Frame.Height), true);
        _shell.FlyoutBehavior = FlyoutBehavior.Flyout;
        _shell.FlyoutIsPresented = false;
        await WaitFor(Collapsed);
        Record("flyout-narrow");

        // The toggle clicked again while the sidebar is still opening.
        await InterruptToggleOpening(() => _split.ToggleSidebar(_split), "toggle");
        context.Assert(Collapsed() && !_shell.FlyoutIsPresented, "The second toggle collapses the opening sidebar.");
        _split.ToggleSidebar(_split);
        var reopened = await WaitFor(() => Open(FlyoutWidth));
        Record("toggle-reopened");
        if (!reopened && !Collapsed() && Leading() < FlyoutWidth - 1)
        {
            context.Assert(true, $"After an interrupted reopening the sidebar reopens at {Leading()} instead of FlyoutWidth {FlyoutWidth}.");
            context.BaselineFailure("shell-flyout-reopen-width.partial-width-kept",
                "BASELINE_REOPEN_WIDTH: a sidebar collapsed while reopening reopens at its partly opened width.");
            return;
        }
        context.Assert(reopened && _shell.FlyoutIsPresented,
            $"The toggle reopens the sidebar at FlyoutWidth after an interrupted reopening ({Leading()}).");
        _shell.FlyoutIsPresented = false;
        await WaitFor(Collapsed);
        _shell.FlyoutIsPresented = true;
        context.Assert(await WaitFor(() => Open(FlyoutWidth)), $"FlyoutIsPresented reopens it at FlyoutWidth as well ({Leading()}).");
        context.Pass("interrupted-toggle");

        // FlyoutIsPresented set back while the toggle animates the sidebar open.
        _shell.FlyoutIsPresented = false;
        await WaitFor(Collapsed);
        await InterruptToggleOpening(() => _shell.FlyoutIsPresented = false, "presented");
        context.Assert(Collapsed(), "FlyoutIsPresented=false collapses the opening sidebar.");
        _split.ToggleSidebar(_split);
        context.Assert(await WaitFor(() => Open(FlyoutWidth)) && _shell.FlyoutIsPresented,
            $"The sidebar reopens at FlyoutWidth after FlyoutIsPresented interrupted its reopening ({Leading()}).");
        context.Pass("interrupted-presented");

        // A width the user dragged the divider to is the one an interrupted reopening keeps.
        _split.SplitView.SetPositionOfDivider(250, 0);
        await Settle();
        _split.ToggleSidebar(_split);
        await WaitFor(Collapsed);
        await InterruptToggleOpening(() => _split.ToggleSidebar(_split), "dragged");
        _split.ToggleSidebar(_split);
        context.Assert(await WaitFor(() => Open(250)),
            $"After an interrupted reopening the sidebar keeps the width it was dragged to ({Leading()}).");
        _split.SplitView.SetPositionOfDivider(320, 0);
        await Settle();
        _split.ToggleSidebar(_split);
        await WaitFor(Collapsed);
        _split.ToggleSidebar(_split);
        context.Assert(await WaitFor(() => Open(320)),
            $"Once the reopened sidebar has settled it can be dragged again, and keeps that width ({Leading()}).");
        context.Pass("dragged-width");

        // A FlyoutWidth set while the sidebar is reopening replaces the width an interrupted reopening keeps.
        _split.ToggleSidebar(_split);
        await WaitFor(Collapsed);
        _split.ToggleSidebar(_split);
        await Task.Delay(80);
        Record("width-change-opening");
        _shell.FlyoutWidth = 340;
        _shell.FlyoutIsPresented = false;
        await WaitFor(Collapsed);
        Record("width-change-interrupted");
        context.Assert(Collapsed() && !_shell.FlyoutIsPresented, "FlyoutIsPresented=false collapses the reopening sidebar.");
        _split.ToggleSidebar(_split);
        context.Assert(await WaitFor(() => Open(340)) && _shell.FlyoutIsPresented,
            $"The sidebar reopens at the FlyoutWidth set while it was reopening ({Leading()}).");
        context.Pass("width-during-reopening");
    }

    async Task InterruptToggleOpening(Action collapse, string name)
    {
        _split.ToggleSidebar(_split);
        await Task.Delay(80);
        Record($"{name}-opening");
        collapse();
        await WaitFor(Collapsed);
        Record($"{name}-interrupted");
    }

    bool Collapsed() => _split.SplitViewItems[0].Collapsed && Leading() < 1;

    bool Open(double width) => !_split.SplitViewItems[0].Collapsed && Math.Abs(Leading() - width) < 1;

    double Leading() => (double)_content.ConvertRectToView(_content.Bounds, null).X;

    void Record(string step) => _context.AppendJson("states.jsonl", new
    {
        step,
        window = (double)_window.Frame.Width,
        collapsed = _split.SplitViewItems[0].Collapsed,
        leading = Leading(),
        sidebar = (double)_split.SplitViewItems[0].ViewController.View.Frame.Width,
        presented = _shell.FlyoutIsPresented,
        min = (double)_split.SplitViewItems[0].MinimumThickness,
        max = (double)_split.SplitViewItems[0].MaximumThickness,
    });

    async Task<bool> WaitFor(Func<bool> condition, int milliseconds = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
            await RuntimeTestContext.FlushMainQueueAsync();
        }
        // Let the animation finish, and the held width be released, before measuring.
        await Task.Delay(600);
        await Settle();
        return condition();
    }

    async Task Settle()
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        _window.ContentView?.LayoutSubtreeIfNeeded();
        await RuntimeTestContext.FlushMainQueueAsync();
    }
}
