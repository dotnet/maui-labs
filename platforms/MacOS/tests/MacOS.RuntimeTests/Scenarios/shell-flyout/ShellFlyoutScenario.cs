using AppKit;
using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.MacOS.Handlers;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace MacOS.RuntimeTests.Scenarios.ShellFlyout;

static class ShellFlyoutRegistration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(
        new("shell-flyout", ExpectedCases: 17,
            CreateDelegate: context => new ShellFlyoutScenario().CreateDelegate(context),
            ExpectedAssertions: 138));
}

sealed class ShellFlyoutScenario : MauiRuntimeScenario
{
    static readonly string ToggleSidebarId = NSToolbar.NSToolbarToggleSidebarItemIdentifier;
    readonly Shell _shell = new() { FlyoutBehavior = FlyoutBehavior.Flyout };
    readonly MenuBarItem _viewMenu = new() { Text = "View" };
    readonly List<bool> _presentedChanges = new();
    RuntimeTestContext _context = null!;
    NSWindow _window = null!;
    NSSplitViewItem _sidebar = null!;
    NSView _content = null!;
    NSOutlineView _outline = null!;
    Window? _nextWindow;

    protected override void Prepare(RuntimeTestContext context)
    {
        MacOSShell.SetUseNativeSidebar(_shell, true);
        // Set while the default Flyout sidebar is still collapsed.
        _shell.FlyoutWidth = 360;
        var item = new FlyoutItem { Title = "Library" };
        foreach (var title in new[] { "Inbox", "Archive" })
            item.Items.Add(new ShellContent
            {
                Title = title,
                Content = new ContentPage { Title = title, Content = new Label { Text = $"{title} page", FontSize = 28 } },
            });
        _shell.Items.Add(item);
        _viewMenu.Add(new MenuFlyoutItem { Text = "Zoom In" });
        _shell.MenuBarItems.Add(_viewMenu);
        _shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Shell.FlyoutIsPresented))
                _presentedChanges.Add(_shell.FlyoutIsPresented);
        };
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        if (_nextWindow is { } next)
        {
            _nextWindow = null;
            return next;
        }
        return new(_shell) { Width = 900, Height = 600, Title = "Shell flyout sidebar" };
    }

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        _context = context;
        _window = (NSWindow)window.Handler!.PlatformView!;
        await Settle();
        var split = _window.ContentViewController as NSSplitViewController
            ?? throw new InvalidOperationException("Shell is not the window's split view controller.");
        _sidebar = split.SplitViewItems[0];
        _content = split.SplitViewItems[1].ViewController.View;
        _outline = Descendants(_sidebar.ViewController.View).OfType<NSOutlineView>().Single();
        Record("initial");
        _context.Capture(_window, "initial.png");

        var toggle = FindToggle();
        if (toggle == null)
        {
            // The pre-fix handler also reopens the collapsed sidebar when it maps FlyoutWidth, so only the
            // missing toggle is the regression sentinel.
            _context.Assert(_shell.FlyoutBehavior == FlyoutBehavior.Flyout && !_shell.FlyoutIsPresented,
                "The Flyout Shell is not presented.");
            _context.Assert(_window.Toolbar?.Items.All(item => item.Identifier != ToggleSidebarId) != false,
                "The toolbar has no toggle-sidebar item, so a collapsed sidebar cannot be reopened.");
            _context.BaselineFailure("shell-flyout.toggle-missing",
                "BASELINE_SIDEBAR_TOGGLE: a Flyout Shell has no toggle-sidebar toolbar item.");
            return;
        }

        // Flyout starts closed, as on iOS and Mac Catalyst, and the toolbar offers AppKit's toggle-sidebar button.
        Require(!_shell.FlyoutIsPresented && IsClosed(),
            "Flyout starts with FlyoutIsPresented=false and a collapsed sidebar");
        Require(toggle.Action?.Name == "toggleSidebar:", "the toggle item sends toggleSidebar:");
        // The View menu's sidebar command follows the key (or main) window, so the app must be active.
        Require(await MakeKeyAsync(_window), $"the window becomes key in the active app ({KeyState()})");
        // Clicks start at the first responder; the window itself is the shortest chain to the split view controller.
        _window.MakeFirstResponder(null);
        Require(IsLeading(toggle), "the toggle item leads the toolbar, ahead of the sidebar tracking separator");
        Require(Validate(toggle), "the toggle item is enabled for a collapsible sidebar");
        Require(_sidebar.CanCollapse, "a Flyout sidebar can be collapsed by the user");
        _context.Pass("flyout-starts-closed");

        await Click(toggle);
        Require(await WaitFor(IsOpen), "clicking the toggle item expands the sidebar");
        Require(_shell.FlyoutIsPresented, "expanding from the toolbar sets FlyoutIsPresented=true");
        Require(IsShown(_outline), "the expanded sidebar shows its source list");
        Require(Math.Abs(SidebarWidth() - 360) < 1,
            $"the sidebar reopens at the FlyoutWidth set while it was collapsed (actual {SidebarWidth()})");
        Require(FindToggle() is { } shown && IsLeading(shown), "the toggle item stays in the toolbar while expanded");
        Record("toolbar-opened");
        _context.Capture(_window, "toolbar-opened.png");

        await Click(FindToggle()!);
        Require(await WaitFor(IsClosed), "clicking the toggle item again collapses the sidebar");
        Require(!_shell.FlyoutIsPresented, "collapsing from the toolbar sets FlyoutIsPresented=false");
        Require(_presentedChanges.SequenceEqual(new[] { true, false }),
            $"FlyoutIsPresented follows each native toggle once (actual {string.Join(",", _presentedChanges)})");
        Record("toolbar-closed");
        _context.Capture(_window, "toolbar-closed.png");
        var page = _shell.CurrentPage;
        var pageWidth = page.Width;
        var pageWidths = new List<double>();
        void OnPageSizeChanged(object? sender, EventArgs e) => pageWidths.Add(page.Width);
        page.SizeChanged += OnPageSizeChanged;
        _shell.FlyoutWidth = 340;
        await Settle();
        page.SizeChanged -= OnPageSizeChanged;
        Require(IsClosed(), "changing FlyoutWidth keeps a collapsed sidebar collapsed");
        Require(pageWidths.Count == 0 && page.Width == pageWidth,
            $"changing FlyoutWidth while collapsed lays the page out at no hidden width (page {pageWidth}, SizeChanged widths [{string.Join(", ", pageWidths)}])");
        await Click(FindToggle()!);
        Require(await WaitFor(IsOpen) && Math.Abs(SidebarWidth() - 340) < 1,
            $"the toggle item reopens the sidebar at a FlyoutWidth set while collapsed (actual {SidebarWidth()})");
        await Click(FindToggle()!);
        Require(await WaitFor(IsClosed) && !_shell.FlyoutIsPresented, "the toggle item collapses it again");
        _context.Pass("toolbar-toggle");

        _shell.FlyoutWidth = 320;
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen), "FlyoutIsPresented=true expands the sidebar");
        Require(IsShown(_outline) && Math.Abs(SidebarWidth() - 320) < 1,
            $"the presented sidebar shows its source list at the FlyoutWidth set while collapsed (actual {SidebarWidth()})");
        split.SplitView.SetPositionOfDivider(250, 0);
        await Settle();
        _shell.FlyoutIsPresented = false;
        Require(await WaitFor(IsClosed), "FlyoutIsPresented=false collapses a resized sidebar");
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen) && Math.Abs(SidebarWidth() - 250) < 1,
            $"reopening keeps the width the user dragged to (actual {SidebarWidth()})");
        _shell.FlyoutIsPresented = false;
        Require(await WaitFor(IsClosed), "FlyoutIsPresented=false collapses the sidebar");
        Require(FindToggle() != null, "the toggle item stays available after a programmatic collapse");

        // AppKit may resize the hidden sidebar to a width set while collapsed before it reopens, so no frame change
        // follows the reopening; the sidebar must still become resizable again, whichever way it reopens.
        _shell.FlyoutWidth = 330;
        await Settle();
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen) && Math.Abs(SidebarWidth() - 330) < 1,
            $"FlyoutIsPresented reopens a sidebar collapsed at a dragged width at the FlyoutWidth set since (actual {SidebarWidth()})");
        split.SplitView.SetPositionOfDivider(260, 0);
        await Settle();
        Require(Math.Abs(SidebarWidth() - 260) < 1,
            $"the divider can be dragged again after FlyoutIsPresented reopens the sidebar (actual {SidebarWidth()})");
        await Click(FindToggle()!);
        Require(await WaitFor(IsClosed), "the toggle item collapses the dragged sidebar");
        _shell.FlyoutWidth = 310;
        await Settle();
        await Click(FindToggle()!);
        Require(await WaitFor(IsOpen) && Math.Abs(SidebarWidth() - 310) < 1,
            $"the toggle item reopens it at the FlyoutWidth set since (actual {SidebarWidth()})");
        split.SplitView.SetPositionOfDivider(270, 0);
        await Settle();
        Require(Math.Abs(SidebarWidth() - 270) < 1,
            $"the divider can be dragged again after the toggle item reopens the sidebar (actual {SidebarWidth()})");
        _shell.FlyoutIsPresented = false;
        Require(await WaitFor(IsClosed), "FlyoutIsPresented=false collapses the sidebar again");
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen), "FlyoutIsPresented=true reopens the collapsed sidebar");
        Record("property");

        // Dragging the divider past the sidebar's minimum width collapses it like the toggle does.
        split.SplitView.SetPositionOfDivider(0, 0);
        Require(await WaitFor(IsClosed), "dragging the divider closed collapses the sidebar");
        Require(await WaitFor(() => !_shell.FlyoutIsPresented),
            "dragging the divider closed sets FlyoutIsPresented=false");
        Record("divider-closed");
        _context.Pass("flyout-is-presented");

        // The menu command follows the key window; another app may have been activated meanwhile.
        await MakeKeyAsync(_window);
        var main = NSApplication.SharedApplication.MainMenu!;
        var viewMenus = main.Items.Where(item => item.Title == "View").ToList();
        Require(viewMenus.Count == 1, "the Shell's View menu and the sidebar command share one View menu");
        var viewMenu = viewMenus[0].Submenu!;
        var showSidebar = viewMenu.Items.SingleOrDefault(item => item.Action?.Name == "toggleSidebar:");
        Require(showSidebar is { KeyEquivalent: "s" } && showSidebar.KeyEquivalentModifierMask ==
            (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask),
            "View has a toggleSidebar: item with Control-Command-S");
        Require(viewMenu.Items.Any(item => item.Title == "Zoom In"), "the app's own View items are kept");
        viewMenu.Update();
        Require(showSidebar!.Enabled && showSidebar.Title == "Show Sidebar",
            $"the collapsed sidebar's command reads Show Sidebar (actual '{showSidebar.Title}', enabled {showSidebar.Enabled}, {KeyState()})");
        NSApplication.SharedApplication.SendAction(showSidebar.Action!, showSidebar.Target, showSidebar);
        Require(await WaitFor(IsOpen), "View > Show Sidebar expands the sidebar");
        Require(_shell.FlyoutIsPresented, "the menu command sets FlyoutIsPresented=true");
        viewMenu.Update();
        Require(showSidebar.Title == "Hide Sidebar",
            $"the expanded sidebar's command reads Hide Sidebar (actual '{showSidebar.Title}')");
        _context.Pass("view-menu");

        await MakeKeyAsync(_window);
        _shell.FlyoutBehavior = FlyoutBehavior.Locked;
        _shell.FlyoutIsPresented = false;
        await Settle();
        Record("locked");
        Require(IsOpen(), "Locked keeps the sidebar open when FlyoutIsPresented is set to false");
        Require(_shell.FlyoutIsPresented,
            "FlyoutIsPresented=false set from code while Locked is written back to true, matching the open sidebar");
        Require(!_sidebar.CanCollapse, "a Locked sidebar cannot be collapsed by the user");
        Require(FindToggle() == null, "Locked shows no toggle-sidebar item");
        Require(_window.Toolbar?.Items.Any(item => item.Identifier == "MauiTrackingSeparator") == true,
            "Locked keeps the sidebar tracking separator");
        await MakeKeyAsync(_window);
        Require(SidebarCommands().Count == 0, "Locked removes View > Show Sidebar");
        NSApplication.SharedApplication.SendAction(new ObjCRuntime.Selector("toggleSidebar:"), split, _window);
        await Task.Delay(700);
        await Settle();
        Require(IsOpen(), "toggleSidebar: does not collapse a Locked sidebar");
        split.SplitView.SetPositionOfDivider(0, 0);
        await Task.Delay(300);
        await Settle();
        Require(IsOpen(), "dragging the divider cannot collapse a Locked sidebar");
        Require(_shell.FlyoutIsPresented, "native attempts leave FlyoutIsPresented true when Locked");
        Record("locked-after-attempts");
        _context.Capture(_window, "locked.png");
        _context.Pass("locked");

        _shell.FlyoutBehavior = FlyoutBehavior.Disabled;
        await Settle();
        Record("disabled");
        Require(IsClosed(), "Disabled hides the sidebar");
        _shell.FlyoutIsPresented = true;
        await Settle();
        Require(IsClosed() && !_shell.FlyoutIsPresented,
            "FlyoutIsPresented=true set from code while Disabled is written back to false, matching the hidden sidebar");
        Require(FindToggle() == null, "Disabled shows no toggle-sidebar item");
        await MakeKeyAsync(_window);
        Require(SidebarCommands().Count == 0, "Disabled has no View > Show Sidebar");

        _shell.FlyoutBehavior = FlyoutBehavior.Flyout;
        await Settle();
        Record("flyout-again");
        Require(IsClosed() && FindToggle() is { } again && IsLeading(again),
            "switching back to Flyout keeps the unpresented sidebar collapsed and restores the toggle");
        // The menu command follows the key window; another app may have been activated meanwhile.
        await MakeKeyAsync(_window);
        Require(SidebarCommands().Count == 1, $"switching back to Flyout restores View > Show Sidebar ({KeyState()})");
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen), "a live Flyout switch still follows FlyoutIsPresented");

        // Without an app View menu the backend adds one after Edit, as other Mac apps have.
        _shell.MenuBarItems.Remove(_viewMenu);
        await Settle();
        await MakeKeyAsync(_window);
        var titles = NSApplication.SharedApplication.MainMenu!.Items.Select(item => item.Title).ToList();
        Require(titles.Count(title => title == "View") == 1 && titles.IndexOf("View") == titles.IndexOf("Edit") + 1,
            $"a default View menu follows Edit (actual {string.Join(", ", titles)})");
        Require(SidebarCommands() is [{ Title: "Hide Sidebar" or "Show Sidebar" } command] &&
            command.Menu?.Count == 1, "the default View menu holds only the sidebar command");
        _context.Capture(_window, "flyout-again.png");
        _context.Pass("live-behavior-changes");

        await VerifyPageOverride();
        await VerifyBehaviorRoundTrips();
        await VerifyExplicitToggle();
        await VerifyKeyWindowTarget((Application)window.Parent!);
        await VerifyRebind(split);
        await VerifyRebindWidth(split);
        await VerifyBindTimeOverride();
        await VerifyFixedWidthSidebar((Application)window.Parent!);
        await VerifyCustomSidebar((Application)window.Parent!);
        await VerifyWidthPin((Application)window.Parent!);
        await VerifyViewMenuOption();
    }

    // IncludeDefaultViewMenu=false leaves the View menu to the app, e.g. one with another title, and frees
    // Control-Command-S, while the other default menus stay.
    async Task VerifyViewMenuOption()
    {
        await MakeKeyAsync(_window);
        Require(_shell.FlyoutBehavior == FlyoutBehavior.Flyout && SidebarCommands().Count == 1,
            "a Flyout Shell has View > Show Sidebar with the default menu options");
        var display = new MenuBarItem { Text = "Display" };
        display.Add(new MenuFlyoutItem { Text = "Actual Size" });
        MenuBarManager.SetupDefaultMenuBar(new MacOSMenuBarOptions { IncludeDefaultViewMenu = false });
        _shell.MenuBarItems.Add(display);
        await Settle();
        await MakeKeyAsync(_window);
        var titles = NSApplication.SharedApplication.MainMenu!.Items.Select(item => item.Title).ToList();
        Require(SidebarCommands().Count == 0 && !titles.Contains("View") && titles.Contains("Display"),
            $"IncludeDefaultViewMenu=false adds no View menu or sidebar command next to the app's Display menu (menus {string.Join(", ", titles)})");
        Require(titles.Contains("Edit") && titles.Contains("Window"), "the other default menus stay");
        _shell.MenuBarItems.Add(_viewMenu);
        await Settle();
        await MakeKeyAsync(_window);
        var view = NSApplication.SharedApplication.MainMenu!.Items.Where(item => item.Title == "View").ToList();
        Require(view.Count == 1 && view[0].Submenu!.Items.Any(item => item.Title == "Zoom In") && SidebarCommands().Count == 0,
            "an app View menu keeps only its own items with IncludeDefaultViewMenu=false");
        MenuBarManager.SetupDefaultMenuBar(new MacOSMenuBarOptions());
        _shell.MenuBarItems.Remove(display);
        _shell.MenuBarItems.Remove(_viewMenu);
        await Settle();
        await MakeKeyAsync(_window);
        Require(SidebarCommands().Count == 1, "the default options bring View > Show Sidebar back");
        _context.Pass("view-menu-option");
    }

    // A FlyoutWidth held while the sidebar is collapsed keeps to the resizable range and is always released once the
    // sidebar has reopened, even when AppKit puts the divider on a different pixel than the requested width.
    async Task VerifyWidthPin(Application application)
    {
        var shell = CreateShell(FlyoutBehavior.Flyout);
        var (window, sidebar, content) = await OpenShellWindowAsync(application, shell, "Width pin");
        var view = sidebar.ViewController.View;
        var split = (NSSplitViewController)window.ContentViewController!;
        var widths = new List<double>();
        view.PostsFrameChangedNotifications = true;
        var observer = Foundation.NSNotificationCenter.DefaultCenter.AddObserver(
            NSView.FrameChangedNotification, _ => widths.Add((double)view.Frame.Width), view);
        double Width() => (double)view.Frame.Width;
        bool Open() => !sidebar.Collapsed && Leading(content) >= 150;
        bool Closed() => sidebar.Collapsed && Leading(content) < 1;
        try
        {
            Require(Closed(), "the width-pin Shell starts collapsed");
            shell.FlyoutWidth = 500;
            await Settle();
            split.ToggleSidebar(split);
            Require(await WaitFor(Open) && Math.Abs(Width() - 400) < 1 && widths.All(width => width <= 400.5),
                $"a FlyoutWidth above the maximum set while collapsed reopens at 400 without passing it (actual {Width()}, frames [{string.Join(", ", widths)}])");
            split.SplitView.SetPositionOfDivider(220, 0);
            await Settle();
            Require(Math.Abs(Width() - 220) < 1, $"the clamped sidebar can be dragged after reopening (actual {Width()})");

            // A width between the display's pixels (half a point on a 1x display) is aligned to them, so the release
            // doesn't depend on AppKit putting the divider exactly at the requested width.
            split.ToggleSidebar(split);
            Require(await WaitFor(Closed), "the width-pin sidebar collapses");
            shell.FlyoutWidth = 287.4;
            await Settle();
            shell.FlyoutIsPresented = true;
            var expected = Math.Round(287.4 * (double)window.BackingScaleFactor) / (double)window.BackingScaleFactor;
            Require(await WaitFor(Open) && Math.Abs(Width() - expected) < 0.01,
                $"a fractional FlyoutWidth reopens on the display's pixel grid (expected {expected}, actual {Width()})");
            split.SplitView.SetPositionOfDivider(240, 0);
            await Settle();
            Require(Math.Abs(Width() - 240) < 1 && sidebar.MinimumThickness < 200 && sidebar.MaximumThickness > 300,
                $"a sidebar reopened at a fractional FlyoutWidth can be dragged (actual {Width()}, limits {sidebar.MinimumThickness}-{sidebar.MaximumThickness})");
            _context.Capture(window, "width-pin.png");
        }
        finally
        {
            Foundation.NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        }
        application.CloseWindow(FindMauiWindow(application, window));
        await Settle();
        _context.Pass("width-pin");
    }

    // Shell.FlyoutBehavior set on the displayed page overrides the Shell's, as IFlyoutView.FlyoutBehavior reports.
    async Task VerifyPageOverride()
    {
        await MakeKeyAsync(_window);
        _shell.FlyoutIsPresented = false;
        Require(await WaitFor(IsClosed), "the Flyout sidebar is collapsed before the page override");
        var page = _shell.CurrentPage;
        Shell.SetFlyoutBehavior(page, FlyoutBehavior.Locked);
        await Settle();
        Record("page-locked");
        Require(((IFlyoutView)_shell).FlyoutBehavior == FlyoutBehavior.Locked && IsOpen() && !_sidebar.CanCollapse,
            "a page-level Locked override opens the sidebar and makes it non-collapsible");
        await MakeKeyAsync(_window);
        Require(FindToggle() == null && SidebarCommands().Count == 0,
            "a page-level Locked override removes the toggle item and View > Show Sidebar");
        page.ClearValue(Shell.FlyoutBehaviorProperty);
        await Settle();
        Record("page-cleared");
        await MakeKeyAsync(_window);
        Require(_sidebar.CanCollapse && FindToggle() != null && SidebarCommands().Count == 1,
            "clearing the override restores the Shell's Flyout toggle and command");
        Require(IsClosed() && !_shell.FlyoutIsPresented,
            "after a page-level Locked override ends, the sidebar the user had closed is closed again");
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen), "the restored Flyout sidebar follows FlyoutIsPresented");

        // A page-level Disabled override hides an open sidebar only while that page shows it.
        Shell.SetFlyoutBehavior(page, FlyoutBehavior.Disabled);
        await Settle();
        Record("page-disabled");
        Require(IsClosed() && !_shell.FlyoutIsPresented,
            "a page-level Disabled override hides the open sidebar and writes FlyoutIsPresented=false");
        page.ClearValue(Shell.FlyoutBehaviorProperty);
        await Settle();
        Record("page-disabled-cleared");
        Require(await WaitFor(IsOpen) && _shell.FlyoutIsPresented,
            "after a page-level Disabled override ends, the sidebar the user had open is open again");

        // A FlyoutIsPresented the app sets while the override lasts is its latest request, so that's what returns.
        Shell.SetFlyoutBehavior(page, FlyoutBehavior.Locked);
        await Settle();
        _shell.FlyoutIsPresented = false;
        await Settle();
        Require(IsOpen() && _shell.FlyoutIsPresented, "FlyoutIsPresented=false set during a Locked page override is written back");
        page.ClearValue(Shell.FlyoutBehaviorProperty);
        await Settle();
        Require(await WaitFor(IsClosed) && !_shell.FlyoutIsPresented,
            "after the override ends, the app's FlyoutIsPresented=false from during it applies, not the earlier open state");
        Shell.SetFlyoutBehavior(page, FlyoutBehavior.Disabled);
        await Settle();
        _shell.FlyoutIsPresented = true;
        await Settle();
        page.ClearValue(Shell.FlyoutBehaviorProperty);
        await Settle();
        Require(await WaitFor(IsOpen) && _shell.FlyoutIsPresented,
            "after a Disabled page override ends, the app's FlyoutIsPresented=true from during it applies, not the earlier closed state");

        // Once the Shell itself is Disabled, ShellFlyoutRenderer's semantics apply: Disabled closed the flyout, and
        // the open state from before the page override no longer returns, even though the effective behavior stayed
        // Disabled until the Shell switched back.
        Shell.SetFlyoutBehavior(page, FlyoutBehavior.Disabled);
        await Settle();
        _shell.FlyoutBehavior = FlyoutBehavior.Disabled;
        await Settle();
        page.ClearValue(Shell.FlyoutBehaviorProperty);
        await Settle();
        _shell.FlyoutBehavior = FlyoutBehavior.Flyout;
        await Settle();
        Record("page-then-shell-disabled");
        Require(IsClosed() && !_shell.FlyoutIsPresented,
            "a Shell-level Disabled during a page override ends it: back to Flyout, the sidebar stays closed");
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen), "FlyoutIsPresented=true reopens it");
        _context.Pass("page-override");
    }

    // As in ShellFlyoutRenderer, Locked presents the flyout and Disabled dismisses it, and a later switch back
    // to Flyout keeps that state instead of restoring the earlier one.
    async Task VerifyBehaviorRoundTrips()
    {
        Require(IsOpen() && _shell.FlyoutIsPresented, "the Flyout sidebar is open before the round trips");
        _shell.FlyoutBehavior = FlyoutBehavior.Disabled;
        await Settle();
        Require(IsClosed() && !_shell.FlyoutIsPresented, "switching to Disabled writes FlyoutIsPresented=false");
        _shell.FlyoutBehavior = FlyoutBehavior.Flyout;
        await Settle();
        Record("open-disabled-flyout");
        Require(IsClosed() && !_shell.FlyoutIsPresented, "back to Flyout from Disabled, the flyout stays closed");
        _shell.FlyoutBehavior = FlyoutBehavior.Locked;
        await Settle();
        Require(IsOpen() && _shell.FlyoutIsPresented, "switching to Locked writes FlyoutIsPresented=true");
        _shell.FlyoutBehavior = FlyoutBehavior.Flyout;
        await Settle();
        Record("closed-locked-flyout");
        Require(IsOpen() && _shell.FlyoutIsPresented, "back to Flyout from Locked, the flyout stays open");
        _context.Pass("behavior-round-trips");
    }

    // An explicitly placed toggle follows the Shell behavior like the automatic one.
    async Task VerifyExplicitToggle()
    {
        var page = _shell.CurrentPage;
        MacOSToolbar.SetSidebarLayout(page, new List<MacOSToolbarLayoutItem> { MacOSToolbarLayoutItem.ToggleSidebar });
        await Settle();
        Require(FindToggle() is { } placed && IsLeading(placed),
            "an explicitly placed toggle replaces the automatic one under Flyout");
        _shell.FlyoutBehavior = FlyoutBehavior.Locked;
        await Settle();
        Record("explicit-locked");
        Require(FindToggle() == null, "Locked hides an explicitly placed toggle");
        _shell.FlyoutBehavior = FlyoutBehavior.Disabled;
        await Settle();
        Require(FindToggle() == null, "Disabled hides an explicitly placed toggle");
        _shell.FlyoutBehavior = FlyoutBehavior.Flyout;
        await Settle();
        Require(FindToggle() != null, "back to Flyout the explicitly placed toggle returns");
        page.ClearValue(MacOSToolbar.SidebarLayoutProperty);
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen) && FindToggle() != null, "without the layout the automatic toggle remains");
        _context.Pass("explicit-toggle");
    }

    // A utility panel is key while a second Shell window is main; the command must act on the main window,
    // not on the first MAUI window, and is disabled once no eligible window remains.
    async Task VerifyKeyWindowTarget(Application application)
    {
        var otherShell = new Shell { FlyoutBehavior = FlyoutBehavior.Flyout };
        MacOSShell.SetUseNativeSidebar(otherShell, true);
        otherShell.Items.Add(new ShellContent
        {
            Title = "Other",
            Content = new ContentPage { Title = "Other", Content = new Label { Text = "Other window" } },
        });
        var other = new Window(otherShell) { Width = 700, Height = 500, Title = "Second Shell window" };
        _nextWindow = other;
        application.OpenWindow(other);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (other.Handler?.PlatformView is not NSWindow && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            await RuntimeTestContext.FlushMainQueueAsync();
        }
        var otherWindow = (NSWindow)other.Handler!.PlatformView!;
        var otherSidebar = ((NSSplitViewController)otherWindow.ContentViewController!).SplitViewItems[0];
        using var panel = new NSPanel(new CoreGraphics.CGRect(80, 80, 240, 120),
            NSWindowStyle.Titled | NSWindowStyle.Utility, NSBackingStore.Buffered, false) { Title = "Utility panel" };
        await MakeKeyAsync(otherWindow);
        Require(await MakeKeyAsync(panel) && otherWindow.IsMainWindow,
            $"a utility panel is key while the second Shell window is main ({KeyState()})");
        await Task.Delay(100);
        await Settle();
        var command = SidebarCommands().SingleOrDefault();
        Require(command != null && otherSidebar.Collapsed && !_sidebar.Collapsed,
            "the sidebar command is offered while the first window's sidebar is open and the main window's is collapsed");
        NSApplication.SharedApplication.SendAction(command!.Action!, command.Target, command);
        Require(await WaitFor(() => !otherSidebar.Collapsed) && otherShell.FlyoutIsPresented,
            $"Control-Command-S opens the main window's sidebar (first window collapsed {_sidebar.Collapsed})");
        Require(!_sidebar.Collapsed && _shell.FlyoutIsPresented, "the first MAUI window's sidebar is not toggled");
        command.Menu!.Update();
        Require(command.Enabled && command.Title == "Hide Sidebar",
            $"the command validates against the main window's open sidebar (actual '{command.Title}', enabled {command.Enabled})");

        // Without an eligible key, owner or main window the command is disabled, even before the menu is rebuilt.
        otherShell.FlyoutBehavior = FlyoutBehavior.Locked;
        command.Menu!.Update();
        Require(!command.Enabled, "the command is disabled when the main window's Shell is Locked");
        panel.Close();
        application.CloseWindow(other);
        _window.MakeKeyAndOrderFront(null);
        await Settle();
        _context.Pass("key-window-target");
    }

    // Rebinding the handler to another Shell applies that Shell's behavior and follows it natively.
    async Task VerifyRebind(NSSplitViewController split)
    {
        var handler = (Microsoft.Maui.Platforms.MacOS.Handlers.ShellHandler)_shell.Handler!;
        var disabled = CreateShell(FlyoutBehavior.Disabled);
        var locked = CreateShell(FlyoutBehavior.Locked);
        var flyout = CreateShell(FlyoutBehavior.Flyout);
        // The window's Shell is closed, so an open sidebar after rebinding can only come from the bound Shell,
        // and a native toggle that leaked into the window's Shell would set it to true.
        _shell.FlyoutIsPresented = false;
        Require(await WaitFor(IsClosed), "the window's Shell sidebar is collapsed before rebinding");
        handler.SetVirtualView(disabled);
        await Settle();
        Record("rebind-disabled");
        Require(IsClosed() && !_sidebar.CanCollapse && !disabled.FlyoutIsPresented,
            "rebinding to a Disabled Shell hides the sidebar");
        handler.SetVirtualView(locked);
        await Settle();
        Record("rebind-locked");
        Require(IsOpen() && !_sidebar.CanCollapse && locked.FlyoutIsPresented,
            "rebinding from Disabled to a Locked Shell opens the sidebar and presents that Shell");
        handler.SetVirtualView(flyout);
        await Settle();
        Record("rebind-flyout");
        Require(IsClosed() && _sidebar.CanCollapse, "rebinding from Locked to an unpresented Flyout Shell collapses it");
        split.ToggleSidebar(split);
        Require(await WaitFor(IsOpen) && flyout.FlyoutIsPresented, "a native toggle after rebinding opens the bound Shell");
        Require(!_shell.FlyoutIsPresented && locked.FlyoutIsPresented && !disabled.FlyoutIsPresented,
            "the native toggle leaves the previously bound Shells unchanged");
        handler.SetVirtualView(_shell);
        await Settle();
        Require(IsClosed() && !_shell.FlyoutIsPresented, "rebinding back shows the window's Shell collapsed again");
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen), "the rebound window's Shell follows FlyoutIsPresented again");
        _context.Pass("rebind");
    }

    // A rebound Shell gets its own width settings, not a width held for the previous one or its resizability.
    async Task VerifyRebindWidth(NSSplitViewController split)
    {
        var handler = (Microsoft.Maui.Platforms.MacOS.Handlers.ShellHandler)_shell.Handler!;
        var fixedShell = CreateShell(FlyoutBehavior.Flyout);
        MacOSShell.SetIsSidebarResizable(fixedShell, false);
        fixedShell.FlyoutWidth = 260;
        handler.SetVirtualView(fixedShell);
        await Settle();
        Require(IsClosed(), "rebinding to an unpresented fixed-width Shell collapses the sidebar");
        fixedShell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen) && Math.Abs(SidebarWidth() - 260) < 1,
            $"the rebound fixed-width Shell opens at its FlyoutWidth (actual {SidebarWidth()})");
        split.SplitView.SetPositionOfDivider(200, 0);
        await Settle();
        Require(Math.Abs(SidebarWidth() - 260) < 1,
            $"the rebound Shell's IsSidebarResizable=false applies (actual {SidebarWidth()} after a drag to 200)");
        fixedShell.FlyoutIsPresented = false;
        Require(await WaitFor(IsClosed), "the fixed-width sidebar collapses");
        fixedShell.FlyoutWidth = 270;
        await Settle();

        var plain = CreateShell(FlyoutBehavior.Flyout);
        handler.SetVirtualView(plain);
        await Settle();
        Record("rebind-plain");
        split.ToggleSidebar(split);
        Require(await WaitFor(IsOpen) && Math.Abs(SidebarWidth() - 300) < 1,
            $"rebinding to a Shell with the default FlyoutWidth opens at 300, not the width held for the previous Shell (actual {SidebarWidth()})");
        split.SplitView.SetPositionOfDivider(220, 0);
        await Settle();
        Require(Math.Abs(SidebarWidth() - 220) < 1,
            $"the rebound default Shell's sidebar is resizable again (actual {SidebarWidth()} after a drag to 220)");
        handler.SetVirtualView(_shell);
        await Settle();
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen), "rebinding back shows the window's Shell");
        _context.Pass("rebind-width");
    }

    // A page override that is already in effect when the handler binds still only borrows the sidebar.
    async Task VerifyBindTimeOverride()
    {
        var handler = (Microsoft.Maui.Platforms.MacOS.Handlers.ShellHandler)_shell.Handler!;
        foreach (var (pageBehavior, presented) in new[] { (FlyoutBehavior.Locked, false), (FlyoutBehavior.Disabled, true) })
        {
            var page = new ContentPage { Title = "Overridden", Content = new Label { Text = "Overridden page" } };
            Shell.SetFlyoutBehavior(page, pageBehavior);
            var shell = new Shell { FlyoutBehavior = FlyoutBehavior.Flyout, FlyoutIsPresented = presented };
            MacOSShell.SetUseNativeSidebar(shell, true);
            shell.Items.Add(new ShellContent { Title = "Overridden", Content = page });
            handler.SetVirtualView(shell);
            await Settle();
            Record($"bind-{pageBehavior}");
            Require(pageBehavior == FlyoutBehavior.Locked ? IsOpen() && shell.FlyoutIsPresented : IsClosed() && !shell.FlyoutIsPresented,
                $"binding a Shell whose page is {pageBehavior} applies the override");
            page.ClearValue(Shell.FlyoutBehaviorProperty);
            await Settle();
            Record($"bind-{pageBehavior}-cleared");
            Require(await WaitFor(() => presented ? IsOpen() : IsClosed()) && shell.FlyoutIsPresented == presented,
                $"when a {pageBehavior} page override present at binding ends, the Shell's own FlyoutIsPresented={presented} returns");
        }
        handler.SetVirtualView(_shell);
        await Settle();
        _shell.FlyoutIsPresented = true;
        Require(await WaitFor(IsOpen), "rebinding back shows the window's Shell");
        _context.Pass("bind-time-override");
    }

    // MacOSShell.IsSidebarResizable=false pins the sidebar to FlyoutWidth, including runtime changes.
    async Task VerifyFixedWidthSidebar(Application application)
    {
        var shell = CreateShell(FlyoutBehavior.Flyout);
        MacOSShell.SetIsSidebarResizable(shell, false);
        shell.FlyoutWidth = 260;
        shell.FlyoutIsPresented = true;
        var (window, sidebar, content) = await OpenShellWindowAsync(application, shell, "Fixed-width sidebar");
        double Width() => (double)sidebar.ViewController.View.Frame.Width;
        bool Open() => !sidebar.Collapsed && Leading(content) >= 150;
        Require(await WaitFor(Open) && Math.Abs(Width() - 260) < 1, $"a fixed-width sidebar opens at FlyoutWidth (actual {Width()})");
        shell.FlyoutWidth = 320;
        await Settle();
        Require(Math.Abs(Width() - 320) < 1 && Math.Abs(Leading(content) - 320) < 1,
            $"a runtime FlyoutWidth resizes an open fixed-width sidebar (actual {Width()})");
        var split = (NSSplitViewController)window.ContentViewController!;
        split.SplitView.SetPositionOfDivider(200, 0);
        await Settle();
        Require(Math.Abs(Width() - 320) < 1, $"the user cannot resize a fixed-width sidebar (actual {Width()})");
        shell.FlyoutIsPresented = false;
        Require(await WaitFor(() => sidebar.Collapsed && Leading(content) < 1), "the fixed-width sidebar collapses");
        shell.FlyoutWidth = 280;
        await Settle();
        shell.FlyoutIsPresented = true;
        Require(await WaitFor(Open) && Math.Abs(Width() - 280) < 1,
            $"a fixed-width sidebar reopens at a FlyoutWidth set while collapsed (actual {Width()})");
        _context.Capture(window, "fixed-width.png");
        application.CloseWindow(FindMauiWindow(application, window));
        await Settle();
        _context.Pass("fixed-width");
    }

    // The default custom (non-UseNativeSidebar) sidebar arranges its header and items at FlyoutWidth when it reopens.
    async Task VerifyCustomSidebar(Application application)
    {
        var shell = new Shell { FlyoutBehavior = FlyoutBehavior.Flyout, FlyoutWidth = 330 };
        var header = new Label { Text = "Custom header", HeightRequest = 44 };
        shell.FlyoutHeader = header;
        var group = new FlyoutItem { Title = "Group" };
        foreach (var title in new[] { "Alpha", "Beta" })
            group.Items.Add(new ShellContent
            {
                Title = title,
                Content = new ContentPage { Title = title, Content = new Label { Text = $"{title} page" } },
            });
        shell.Items.Add(group);
        var (window, sidebar, content) = await OpenShellWindowAsync(application, shell, "Custom sidebar");
        var sidebarView = sidebar.ViewController.View;
        Require(MacOSShell.GetUseNativeSidebar(shell) == false && !Descendants(sidebarView).OfType<NSOutlineView>().Any(),
            "the Shell uses the custom sidebar");
        Require(sidebar.Collapsed && Leading(content) < 1 && !shell.FlyoutIsPresented &&
            window.Toolbar?.Items.Any(item => item.Identifier == ToggleSidebarId) == true,
            "the custom Flyout sidebar starts collapsed with a toggle-sidebar item");
        shell.FlyoutIsPresented = true;
        bool Open() => !sidebar.Collapsed && Leading(content) >= 150;
        Require(await WaitFor(Open), "FlyoutIsPresented=true opens the custom sidebar");
        Require(CustomSidebarArranged(sidebarView, header, 330, out var opened), $"the reopened custom sidebar arranges its header and items at FlyoutWidth ({opened})");
        _context.Capture(window, "custom-sidebar.png");
        shell.FlyoutIsPresented = false;
        Require(await WaitFor(() => sidebar.Collapsed && Leading(content) < 1), "FlyoutIsPresented=false collapses the custom sidebar");
        var page = shell.CurrentPage;
        var pageWidth = page.Width;
        var pageWidths = new List<double>();
        void OnPageSizeChanged(object? sender, EventArgs e) => pageWidths.Add(page.Width);
        page.SizeChanged += OnPageSizeChanged;
        shell.FlyoutWidth = 290;
        await Task.Delay(300);
        await Settle();
        page.SizeChanged -= OnPageSizeChanged;
        Require(sidebar.Collapsed && Leading(content) < 1 && !shell.FlyoutIsPresented && pageWidths.Count == 0,
            $"a FlyoutWidth set on the collapsed custom sidebar keeps it collapsed and the page at its width (page {pageWidth}, SizeChanged widths [{string.Join(", ", pageWidths)}])");
        var split = (NSSplitViewController)window.ContentViewController!;
        split.ToggleSidebar(split);
        Require(await WaitFor(Open) && shell.FlyoutIsPresented, "the toggle reopens the custom sidebar");
        Require(CustomSidebarArranged(sidebarView, header, 290, out var narrowed),
            $"after a FlyoutWidth change while collapsed, the custom sidebar arranges its header and items at the new width ({narrowed})");
        _context.Capture(window, "custom-sidebar-narrowed.png");
        split.SplitView.SetPositionOfDivider(250, 0);
        await Settle();
        Require(CustomSidebarArranged(sidebarView, header, 250, out var dragged),
            $"dragging the divider re-arranges the custom sidebar's header and items ({dragged})");
        application.CloseWindow(FindMauiWindow(application, window));
        await Settle();
        _context.Pass("custom-sidebar");
    }

    static bool CustomSidebarArranged(NSView sidebarView, Label header, double width, out string detail)
    {
        var headerView = header.Handler?.PlatformView as NSView;
        var rows = new[] { "Alpha", "Beta" }
            .Select(title => Descendants(sidebarView).OfType<NSTextField>().FirstOrDefault(label => label.StringValue == title))
            .ToList();
        detail = $"sidebar {sidebarView.Frame.Width}, header {headerView?.Frame}, rows {string.Join("; ", rows.Select(row => row?.Superview?.Frame.ToString() ?? "missing"))}";
        return Math.Abs((double)sidebarView.Frame.Width - width) < 1 &&
            headerView is { Superview: not null } && Math.Abs((double)headerView.Frame.Width - width) < 1 &&
            Math.Abs((double)headerView.Frame.Height - 44) < 1 &&
            rows.All(row => row?.Superview is { } item && IsShown(row) &&
                Math.Abs((double)item.Frame.Width - width) < 1 && item.Frame.Height > 0) &&
            headerView.ConvertRectToView(headerView.Bounds, null).Y > rows[0]!.ConvertRectToView(rows[0]!.Bounds, null).Y;
    }

    async Task<(NSWindow Window, NSSplitViewItem Sidebar, NSView Content)> OpenShellWindowAsync(
        Application application, Shell shell, string title)
    {
        var mauiWindow = new Window(shell) { Width = 800, Height = 500, Title = title };
        _nextWindow = mauiWindow;
        application.OpenWindow(mauiWindow);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (mauiWindow.Handler?.PlatformView is not NSWindow && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            await RuntimeTestContext.FlushMainQueueAsync();
        }
        var window = (NSWindow)mauiWindow.Handler!.PlatformView!;
        await Settle();
        var split = (NSSplitViewController)window.ContentViewController!;
        return (window, split.SplitViewItems[0], split.SplitViewItems[1].ViewController.View);
    }

    static Window FindMauiWindow(Application application, NSWindow window) =>
        application.Windows.First(candidate => ReferenceEquals(candidate.Handler?.PlatformView, window));

    static double Leading(NSView view) => (double)view.ConvertRectToView(view.Bounds, null).X;

    static Shell CreateShell(FlyoutBehavior behavior)
    {
        var shell = new Shell { FlyoutBehavior = behavior };
        MacOSShell.SetUseNativeSidebar(shell, true);
        shell.Items.Add(new ShellContent
        {
            Title = behavior.ToString(),
            Content = new ContentPage { Title = behavior.ToString(), Content = new Label { Text = $"{behavior} Shell" } },
        });
        return shell;
    }

    // A CI runner launches the host in the background, where the cooperative NSApplication.Activate() is only a
    // request that is not granted. Bring the window forward as the backend's Application.ActivateWindow does
    // (window-reopen asserts that it leaves the window key on CI). If that is still not enough, hide the app first,
    // as window-reopen's activate-inactive step does, so the next activation brings it forward from hidden.
    async Task<bool> MakeKeyAsync(NSWindow window)
    {
        var app = NSApplication.SharedApplication;
        var hideAt = DateTime.UtcNow.AddSeconds(2);
        var deadline = DateTime.UtcNow.AddSeconds(8);
        var hidden = false;
        while (true)
        {
#pragma warning disable CA1422 // The only activation that is not a request on macOS 14 and later.
            app.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
            window.MakeKeyAndOrderFront(null);
            await Task.Delay(50);
            await RuntimeTestContext.FlushMainQueueAsync();
            if (window.IsKeyWindow || DateTime.UtcNow > deadline)
                break;
            if (!hidden && DateTime.UtcNow > hideAt)
            {
                hidden = true;
                app.Hide(app);
                await Task.Delay(200);
                await RuntimeTestContext.FlushMainQueueAsync();
            }
        }
        await Settle();
        _context.AppendJson("activation.jsonl", new { window = window.Title, hidden, state = KeyState() });
        return window.IsKeyWindow;
    }

    static string KeyState()
    {
        var app = NSApplication.SharedApplication;
        return $"active {app.Active}, key '{app.KeyWindow?.Title}', main '{app.MainWindow?.Title}'";
    }

    NSToolbarItem? FindToggle() =>
        _window.Toolbar?.Items.SingleOrDefault(item => item.Identifier == ToggleSidebarId);

    bool IsLeading(NSToolbarItem item) => ReferenceEquals(_window.Toolbar!.Items.FirstOrDefault(), item);

    bool Validate(NSToolbarItem item)
    {
        _window.Toolbar!.ValidateVisibleItems();
        return item.Enabled;
    }

    static List<NSMenuItem> SidebarCommands() =>
        NSApplication.SharedApplication.MainMenu!.Items
            .SelectMany(item => item.Submenu?.Items ?? [])
            .Where(item => item.Action?.Name == "toggleSidebar:").ToList();

    // The content area spans the window from its leading edge only while the sidebar is collapsed.
    bool IsClosed() => _sidebar.Collapsed && ContentLeading() < 1;

    bool IsOpen() => !_sidebar.Collapsed && ContentLeading() >= 150 && SidebarWidth() >= 150;

    double ContentLeading() => (double)_content.ConvertRectToView(_content.Bounds, null).X;

    double SidebarWidth()
    {
        var view = _sidebar.ViewController.View;
        return view.Window == null || view.Hidden ? 0 : (double)view.Frame.Width;
    }

    static bool IsShown(NSView view)
    {
        for (NSView? current = view; current != null; current = current.Superview)
            if (current.Hidden)
                return false;
        return view.Window != null && view.VisibleRect().Width > 0;
    }

    // A click sends the item's action up the window's responder chain; activation-independent, unlike SendAction.
    async Task Click(NSToolbarItem item)
    {
        var responder = _window.FirstResponder ?? _window;
#if NET11_0_OR_GREATER
        var handled = responder.TryToPerformWith(item.Action!, item);
#else
        var handled = responder.TryToPerformwith(item.Action!, item);
#endif
        Require(handled, $"the window's responder chain handles {item.Action?.Name}");
        await Settle();
    }

    async Task<bool> WaitFor(Func<bool> condition, int milliseconds = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                return false;
            await Task.Delay(20);
            await RuntimeTestContext.FlushMainQueueAsync();
        }
        // Let an animated collapse or expansion finish before measuring the sidebar.
        await Task.Delay(400);
        await Settle();
        return condition();
    }

    async Task Settle()
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        _window.ContentView?.LayoutSubtreeIfNeeded();
        await RuntimeTestContext.FlushMainQueueAsync();
    }

    void Record(string step) => _context.AppendJson("states.jsonl", new
    {
        step,
        behavior = _shell.FlyoutBehavior.ToString(),
        presented = _shell.FlyoutIsPresented,
        collapsed = _sidebar.Collapsed,
        canCollapse = _sidebar.CanCollapse,
        contentLeading = ContentLeading(),
        sidebarWidth = SidebarWidth(),
        toolbar = _window.Toolbar?.Items.Select(item => item.Identifier).ToArray(),
        sidebarCommands = SidebarCommands().Select(item => item.Title).ToArray(),
    });

    void Require(bool condition, string message) => _context.Assert(condition, message);

    static IEnumerable<NSView> Descendants(NSView view)
    {
        yield return view;
        foreach (var child in view.Subviews)
            foreach (var descendant in Descendants(child))
                yield return descendant;
    }
}
