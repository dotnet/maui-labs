using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.MacOS.Platform;
using Handlers = Microsoft.Maui.Platforms.MacOS.Handlers;

namespace MacOS.RuntimeTests.Scenarios.MenusToolbar;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(new("menus-toolbar", 8,
        context => new MenusToolbarScenario().CreateDelegate(context), ExpectedAssertions: 43));
}

sealed class MenusToolbarScenario : MauiRuntimeScenario
{
    readonly Shell _shell = new() { FlyoutBehavior = FlyoutBehavior.Disabled };
    readonly Tab _first = new() { Title = "First" };
    readonly Tab _second = new() { Title = "Second" };
    readonly ContentPage _page = new() { Title = "Menus" };
    readonly ContentPage _other = new() { Title = "Other", Content = new Label { Text = "Second page" } };
    readonly Border _border = new() { WidthRequest = 180, HeightRequest = 100 };
    readonly MenuFlyout _contextMenu = new();
    readonly MenuBarItem _pageMenu = new() { Text = "Page" };
    readonly MenuBarItem _shellMenu = new() { Text = "Application" };
    readonly ToolbarItem _primary = new() { Text = "Primary", IconImageSource = new FontImageSource { Glyph = "★" } };
    readonly ToolbarItem _secondary = new() { Text = "Secondary", Order = ToolbarItemOrder.Secondary };
    int _menuClicks;
    int _contextClicks;
    int _toolbarClicks;

    protected override void Prepare(RuntimeTestContext context)
    {
        MacOSShell.SetUseNativeSidebar(_shell, true);
        _shellMenu.Add(new MenuFlyoutItem
        {
            Text = "Run",
            Command = new Command(() => _menuClicks++),
            KeyboardAccelerators = { new KeyboardAccelerator { Key = "R", Modifiers = KeyboardAcceleratorModifiers.Ctrl } },
        });
        _shell.MenuBarItems.Add(_shellMenu);
        _pageMenu.Add(new MenuFlyoutItem { Text = "Page action" });
        _page.MenuBarItems.Add(_pageMenu);
        _contextMenu.Add(new MenuFlyoutItem
        {
            Text = "Context action", Command = new Command(() => _contextClicks++),
            IconImageSource = new FontImageSource { Glyph = "★" },
            KeyboardAccelerators = { new KeyboardAccelerator { Key = "C", Modifiers = KeyboardAcceleratorModifiers.Ctrl } },
        });
        _contextMenu.Add(new MenuFlyoutSeparator());
        var sub = new MenuFlyoutSubItem { Text = "Nested" };
        sub.Add(new MenuFlyoutItem { Text = "Child" });
        _contextMenu.Add(sub);
        FlyoutBase.SetContextFlyout(_border, _contextMenu);
        _page.Content = new Grid { Children = { _border } };
        _primary.Clicked += (_, _) => _toolbarClicks++;
        _secondary.Clicked += (_, _) => _toolbarClicks++;
        _page.ToolbarItems.Add(_primary);
        _page.ToolbarItems.Add(_secondary);
        _first.Items.Add(new ShellContent { Content = _page });
        _second.Items.Add(new ShellContent { Content = _other });
        Shell.SetTabBarIsVisible(_first, false);
        var item = new TabBar();
        item.Items.Add(_first);
        item.Items.Add(_second);
        _shell.Items.Add(item);
    }

    public override Window CreateWindow(IActivationState? activationState) => new(_shell);

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        var nativeWindow = (NSWindow)window.Handler!.PlatformView!;
        var main = NSApplication.SharedApplication.MainMenu!;
        evidence.WriteJson("initial-menu.json", main.Items.Select(item => new
        {
            item.Title,
            children = item.Submenu?.Items.Select(child => new { child.Title, child.Enabled, child.KeyEquivalent })
        }));
        var appMenu = main.Items.FirstOrDefault(item => item.Title == "Application")?.Submenu;
        if (appMenu == null && _shell.MenuBarItems.Count > 0)
        {
            evidence.Capture(nativeWindow.ContentView!, "window.png");
            evidence.Assert(true, "Unfixed backend has MAUI Shell menu but no AppKit menu.");
            evidence.BaselineFailure("menus-toolbar.shell-missing",
                "BASELINE_MENU: Shell.MenuBarItems are missing from the native menu bar.");
            return;
        }
        evidence.Assert(appMenu != null, "Shell menu is present in AppKit.");
        if (main.Items.All(item => item.Title != "Page") && appMenu != null)
        {
            evidence.Capture(nativeWindow.ContentView!, "window.png");
            evidence.Assert(true, "Shell's app menu remains, but its displayed page's menu is absent.");
            evidence.BaselineFailure("menus-toolbar.page-missing",
                "BASELINE_MENU: a root-only menu walk drops the displayed page's menu.");
            return;
        }
        evidence.Assert(main.Items.Any(item => item.Title == "Page"), "Current page's menu is present.");
        _pageMenu.IsEnabled = false;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(!main.Items.First(item => item.Title == "Page").Enabled,
            "Disabling a top-level MAUI menu disables the AppKit menu.");
        _pageMenu.IsEnabled = true;
        _pageMenu.Text = "Page renamed";
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.Any(item => item.Title == "Page renamed"),
            "Renaming a top-level MAUI menu updates the AppKit menu.");
        _pageMenu.Text = "Page";
        await RuntimeTestContext.FlushMainQueueAsync();
        var nativeAction = appMenu!.ItemAt(0)!;
        evidence.Assert(nativeAction.KeyEquivalent == "r" &&
            nativeAction.KeyEquivalentModifierMask == NSEventModifierMask.ControlKeyMask,
            "Control-R has no spurious Command modifier.");
        NSApplication.SharedApplication.SendAction(nativeAction.Action!, nativeAction.Target, nativeAction);
        evidence.Assert(_menuClicks == 1, "The MAUI command runs exactly once.");
        ((MenuFlyoutItem)_shellMenu.First()).IsEnabled = false;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(!main.Items.First(item => item.Title == "Application").Submenu!.ItemAt(0)!.Enabled,
            "IsEnabled changes reach AppKit.");
        var action = (MenuFlyoutItem)_shellMenu.First();
        action.Text = "Run again";
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.First(item => item.Title == "Application").Submenu!.ItemAt(0)!.Title == "Run again",
            "Changing a menu item's text updates the native menu.");
        _shell.MenuBarItems.Add(new MenuBarItem { Text = "Added later" });
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.Any(item => item.Title == "Added later"),
            "Adding a MenuBarItem updates the native menu.");
        var executable = new Command(() => _menuClicks++, () => false);
        action.Command = executable;
        action.IsEnabled = true;
        executable.ChangeCanExecute();
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(!main.Items.First(item => item.Title == "Application").Submenu!.ItemAt(0)!.Enabled,
            "CanExecute=false disables the native action.");
        var edit = new MenuBarItem { Text = "Edit" };
        edit.Add(new MenuFlyoutItem { Text = "Custom Edit" });
        _page.MenuBarItems.Add(edit);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.Count(item => item.Title == "Edit") == 1,
            "Current-page Edit joins, rather than duplicates, AppKit's Edit menu.");
        evidence.Assert(main.Items.Single(item => item.Title == "Edit").Submenu!.Items.Any(item => item.Title == "Undo") &&
            main.Items.Single(item => item.Title == "Edit").Submenu!.Items.Any(item => item.Title == "Custom Edit"),
            "Native responder actions and custom Edit actions both remain available.");
        evidence.Pass("menu-bar");

        var nativeBorder = (NSView)_border.Handler!.PlatformView!;
        evidence.Assert(nativeBorder.Menu?.Count == 3, "The context menu includes an item, separator and sub-menu.");
        evidence.Assert(nativeBorder.Menu!.ItemAt(2)!.Submenu?.ItemAt(0)?.Title == "Child",
            "Nested context-menu item is present.");
        evidence.Assert(nativeBorder.Menu.ItemAt(0) is { Image: not null } contextItem &&
            contextItem.KeyEquivalent == "c" &&
            contextItem.KeyEquivalentModifierMask == NSEventModifierMask.ControlKeyMask,
            "Context action has a font icon and Control-C shortcut without Command.");
        var contextAction = nativeBorder.Menu.ItemAt(0)!;
        NSApplication.SharedApplication.SendAction(contextAction.Action!, contextAction.Target, contextAction);
        evidence.Assert(_contextClicks == 1, "Context action runs its MAUI command once.");
        ((MenuFlyoutItem)_contextMenu[0]).Text = "Updated";
        nativeBorder.Menu.Delegate!.NeedsUpdate(nativeBorder.Menu);
        evidence.Assert(nativeBorder.Menu.ItemAt(0)?.Title == "Updated", "Context menu updates before opening.");
        evidence.Pass("context-flyout");

        var toolbar = nativeWindow.Toolbar!;
        var primary = toolbar.Items.Single(item => item.Label == "Primary");
        var more = toolbar.Items.OfType<NSMenuToolbarItem>().Single(item => item.Label == "More");
        evidence.Assert(primary.Image != null, "FontImageSource produces a native toolbar image.");
        evidence.Assert(more.Menu?.ItemAt(0)?.Title == "Secondary", "Secondary item is in More.");
        var secondaryAction = more.Menu!.ItemAt(0)!;
        NSApplication.SharedApplication.SendAction(secondaryAction.Action!, secondaryAction.Target, secondaryAction);
        evidence.Assert(_toolbarClicks == 1, "More invokes its MAUI ToolbarItem once.");
        _secondary.Text = "Renamed";
        evidence.Assert(more.Menu?.ItemAt(0)?.Title == "Renamed", "More tracks secondary item changes.");
        _secondary.IsEnabled = false;
        evidence.Assert(more.Menu?.ItemAt(0)?.Enabled == false, "More respects secondary item's enabled state.");
        evidence.Pass("toolbar-items");

        Shell.SetTabBarIsVisible(_first, true);
        _page.ClearValue(Shell.TabBarIsVisibleProperty);
        _first.CurrentItem.ClearValue(Shell.TabBarIsVisibleProperty);
        await RuntimeTestContext.FlushMainQueueAsync();
        nativeWindow.ContentView!.LayoutSubtreeIfNeeded();
        nativeWindow.Display();
        var tabs = Descendants(nativeWindow.ContentView!).OfType<NSSegmentedControl>().FirstOrDefault();
        evidence.Assert(tabs is { SegmentCount: 2, Hidden: false } && tabs.VisibleRect().Height > 0,
            "The two-section native tab strip exists before testing its hidden state.");
        Shell.SetTabBarIsVisible(_first, false);
        _page.ClearValue(Shell.TabBarIsVisibleProperty);
        _first.CurrentItem.ClearValue(Shell.TabBarIsVisibleProperty);
        await RuntimeTestContext.FlushMainQueueAsync();
        nativeWindow.ContentView!.LayoutSubtreeIfNeeded();
        var hiddenTabs = Descendants(nativeWindow.ContentView!).OfType<NSSegmentedControl>().FirstOrDefault();
        evidence.Assert(hiddenTabs == null || hiddenTabs.Hidden || hiddenTabs.VisibleRect().Height <= 0,
            "Changing TabBarIsVisible on the Tab hides an established native strip, not just an unmounted tab.");
        Shell.SetTabBarIsVisible(_first, true);
        _page.ClearValue(Shell.TabBarIsVisibleProperty);
        _first.CurrentItem.ClearValue(Shell.TabBarIsVisibleProperty);
        await RuntimeTestContext.FlushMainQueueAsync();
        nativeWindow.ContentView!.LayoutSubtreeIfNeeded();
        tabs = Descendants(nativeWindow.ContentView!).OfType<NSSegmentedControl>().FirstOrDefault();
        evidence.WriteJson("tab-state.json", new
        {
            tab = Shell.GetTabBarIsVisible(_first),
            contentSet = _first.CurrentItem.IsSet(Shell.TabBarIsVisibleProperty),
            contentValue = Shell.GetTabBarIsVisible(_first.CurrentItem),
            pageSet = _page.IsSet(Shell.TabBarIsVisibleProperty),
            pageValue = Shell.GetTabBarIsVisible(_page),
            tabVisible = tabs is { Hidden: false },
            nativeTabs = tabs?.VisibleRect().ToString()
        });
        evidence.Assert(tabs is { SegmentCount: 2, Hidden: false } && tabs.VisibleRect().Height > 0,
            "Tab's TabBarIsVisible=true restores the strip.");
        _shell.CurrentItem.CurrentItem = _second;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.All(item => item.Title != "Page"), "Page menu leaves on navigation.");
        evidence.Assert(main.Items.Any(item => item.Title == "Application"), "Shell menu stays on navigation.");
        evidence.Capture(nativeWindow.ContentView!, "window.png");
        evidence.Pass("tab-and-navigation");

        var header = new Label { Text = "Sidebar header", HeightRequest = 32 };
        var footer = new Label { Text = "Sidebar footer", HeightRequest = 32 };
        var sidebar = new Label { Text = "Custom sidebar" };
        _shell.FlyoutHeader = header;
        _shell.FlyoutFooter = footer;
        _shell.FlyoutContent = sidebar;
        _shell.FlyoutBehavior = FlyoutBehavior.Locked;
        await RuntimeTestContext.FlushMainQueueAsync();
        nativeWindow.ContentView!.LayoutSubtreeIfNeeded();
        evidence.Assert(header.Handler?.PlatformView is NSView { Superview: not null },
            "Shell flyout header is attached to AppKit.");
        evidence.Assert(footer.Handler?.PlatformView is NSView { Superview: not null },
            "Shell flyout footer is attached to AppKit.");
        var nativeSidebar = sidebar.Handler?.PlatformView as NSView;
        evidence.Assert(nativeSidebar?.Superview != null &&
            nativeSidebar.Frame.Width > 0 && nativeSidebar.Frame.Height > 0,
            "Shell custom flyout content is laid out in the native sidebar.");
        var headerFrame = ((NSView)header.Handler!.PlatformView!).Frame;
        var footerFrame = ((NSView)footer.Handler!.PlatformView!).Frame;
        evidence.WriteJson("sidebar-frames.json", new { headerFrame = headerFrame.ToString(),
            footerFrame = footerFrame.ToString(), contentFrame = nativeSidebar!.Frame.ToString(),
            sidebarBounds = nativeSidebar.Superview?.Bounds.ToString() });
        evidence.Assert(headerFrame.Y > footerFrame.Y && headerFrame.Y >= nativeSidebar!.Frame.Y + nativeSidebar.Frame.Height,
            "Flyout header appears above custom content in AppKit's unflipped sidebar.");
        evidence.Assert(footerFrame.Y == 0 && footerFrame.Height > 0,
            "Flyout footer remains pinned below custom content.");
        evidence.Capture(nativeWindow.ContentView!, "sidebar.png");
        evidence.CaptureWindowBitmap(nativeWindow, "sidebar-window.png");
        evidence.Pass("shell-flyout-content");

        var shellHandler = (Handlers.ShellHandler)_shell.Handler!;
        var originalHeaderHandler = header.Handler;
        var originalContentHandler = sidebar.Handler;
        Handlers.ShellHandler.MapFlyoutHeader(shellHandler, _shell);
        Handlers.ShellHandler.MapFlyoutHeader(shellHandler, _shell);
        evidence.Assert(ReferenceEquals(header.Handler, originalHeaderHandler) &&
            ReferenceEquals(sidebar.Handler, originalContentHandler),
            "Repeated mappings retain direct flyout views' handlers and state.");
        var model = new { Name = "Templated" };
        _shell.FlyoutContentTemplate = new DataTemplate(() =>
            new Label { Text = "Templated content", HeightRequest = 120 });
        _shell.FlyoutContent = model;
        await RuntimeTestContext.FlushMainQueueAsync();
        var controller = (IShellController)_shell;
        var templatedContent = controller.FlyoutContent as View;
        evidence.Assert(templatedContent?.Parent != null &&
            templatedContent.Handler?.PlatformView is NSView { Superview: not null },
            "A data-object FlyoutContent uses MAUI's parented FlyoutContentTemplate view.");
        var cachedContentHandler = templatedContent!.Handler;
        Handlers.ShellHandler.MapFlyoutHeader(shellHandler, _shell);
        evidence.Assert(ReferenceEquals(controller.FlyoutContent, templatedContent) &&
            ReferenceEquals(templatedContent.Handler, cachedContentHandler),
            "Refreshing the Shell reuses its cached templated content and handler.");
        _shell.FlyoutHeaderTemplate = new DataTemplate(() =>
            new Label { Text = "Templated header", HeightRequest = 32 });
        _shell.FlyoutHeader = model;
        await RuntimeTestContext.FlushMainQueueAsync();
        var templatedHeader = controller.FlyoutHeader as View;
        evidence.Assert(templatedHeader?.Parent != null &&
            templatedHeader.Handler?.PlatformView is NSView { Superview: not null },
            "A data-object FlyoutHeader uses MAUI's parented, cached template.");
        evidence.Pass("cached-shell-flyout-views");

        var shellSidebar = (NSView)templatedContent.Handler!.PlatformView!;
        var sidebarSuperview = shellSidebar.Superview!;
        double ExpectedHeaderY()
        {
            var bounds = sidebarSuperview.Bounds;
            var converted = sidebarSuperview.ConvertRectFromView(nativeWindow.ContentLayoutRect, null);
            var inset = Math.Clamp((double)(bounds.Y + bounds.Height - converted.Y - converted.Height),
                0, (double)bounds.Height);
            return (double)(bounds.Height - inset - ((NSView)templatedHeader!.Handler!.PlatformView!).Frame.Height);
        }
        double ActualHeaderY() => (double)((NSView)templatedHeader!.Handler!.PlatformView!).Frame.Y;
        void RecordLayout(string stage) => evidence.AppendJson("sidebar-layout-modes.jsonl", new
        {
            stage, actualHeaderY = ActualHeaderY(), expectedHeaderY = ExpectedHeaderY(),
            sidebarBounds = sidebarSuperview.Bounds.ToString(),
            contentLayout = nativeWindow.ContentLayoutRect.ToString(),
            fullSize = nativeWindow.StyleMask.HasFlag(NSWindowStyle.FullSizeContentView),
            toolbarVisible = nativeWindow.Toolbar?.Visible,
        });
        RecordLayout("full-size");
        evidence.Assert(Math.Abs(ActualHeaderY() - ExpectedHeaderY()) < 2,
            "Full-size sidebar header starts immediately below the converted content-layout top edge.");
        MacOSWindow.SetFullSizeContentView(window, false);
        await RuntimeTestContext.FlushMainQueueAsync();
        nativeWindow.ContentView!.LayoutSubtreeIfNeeded();
        RecordLayout("without-full-size");
        evidence.Assert(Math.Abs(ActualHeaderY() - ExpectedHeaderY()) < 2,
            "Without FullSizeContentView, the header has no duplicate titlebar inset.");
        toolbar.Visible = false;
        var refresh = new ToolbarItem { Text = "Refresh chrome" };
        _other.ToolbarItems.Add(refresh);
        await RuntimeTestContext.FlushMainQueueAsync();
        RecordLayout("toolbar-hidden");
        evidence.Assert(Math.Abs(ActualHeaderY() - ExpectedHeaderY()) < 2,
            "Hiding the toolbar recomputes the native sidebar's content-layout top edge.");
        toolbar.Visible = true;
        _other.ToolbarItems.Remove(refresh);
        MacOSWindow.SetFullSizeContentView(window, true);
        await RuntimeTestContext.FlushMainQueueAsync();
        RecordLayout("restored");
        evidence.WriteJson("sidebar-layout-modes.json", new
        {
            headerY = ActualHeaderY(),
            expectedY = ExpectedHeaderY(),
            contentLayout = nativeWindow.ContentLayoutRect.ToString(),
            sidebarBounds = sidebarSuperview.Bounds.ToString()
        });
        evidence.Pass("sidebar-titlebar-layout");

        static ContentPage MenuPage(string title)
        {
            var page = new ContentPage { Title = title, Content = new Label { Text = title } };
            page.MenuBarItems.Add(new MenuBarItem { Text = title });
            return page;
        }

        var firstFlyoutPage = MenuPage("Flyout first");
        var secondFlyoutPage = MenuPage("Flyout second");
        var flyout = new FlyoutPage
        {
            Flyout = new ContentPage { Title = "Flyout choices", Content = new Label { Text = "Choices" } },
            Detail = new NavigationPage(firstFlyoutPage),
        };
        flyout.MenuBarItems.Add(new MenuBarItem { Text = "Flyout root" });
        window.Page = flyout;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.Any(item => item.Title == "Flyout root") &&
            main.Items.Any(item => item.Title == "Flyout first") &&
            main.Items.All(item => item.Title != "Application"),
            "FlyoutPage root and recursively displayed NavigationPage detail supply menus.");
        flyout.Detail = new NavigationPage(secondFlyoutPage);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.Any(item => item.Title == "Flyout second") &&
            main.Items.All(item => item.Title != "Flyout first"),
            "Replacing FlyoutPage.Detail swaps the displayed page's native menus.");
        var firstTabPage = MenuPage("Tab first");
        var secondTabPage = MenuPage("Tab second");
        var tabbed = new TabbedPage();
        tabbed.Children.Add(firstTabPage);
        tabbed.Children.Add(secondTabPage);
        tabbed.MenuBarItems.Add(new MenuBarItem { Text = "Tabbed root" });
        window.Page = tabbed;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.Any(item => item.Title == "Tabbed root") &&
            main.Items.Any(item => item.Title == "Tab first") &&
            main.Items.All(item => item.Title != "Flyout root"),
            "TabbedPage root and initial displayed tab supply menus without stale Flyout menus.");
        tabbed.CurrentPage = secondTabPage;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.Any(item => item.Title == "Tab second") &&
            main.Items.All(item => item.Title != "Tab first"),
            "TabbedPage.CurrentPage changes remove stale page menus.");
        evidence.WriteJson("container-menus.json", main.Items.Select(item => item.Title));
        evidence.CaptureWindowBitmap(nativeWindow, "container-window.png");
        evidence.Pass("nested-page-menus");
    }

    static IEnumerable<NSView> Descendants(NSView view)
    {
        yield return view;
        foreach (var child in view.Subviews)
            foreach (var descendant in Descendants(child))
                yield return descendant;
    }
}
