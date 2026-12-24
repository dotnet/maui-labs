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
    public static void Register() => ScenarioRegistry.Register(new("menus-toolbar", 11,
        context => new MenusToolbarScenario().CreateDelegate(context), ExpectedAssertions: 76));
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
    readonly ToolbarItem _secondary = new()
    {
        Text = "Secondary", Order = ToolbarItemOrder.Secondary,
        IconImageSource = new FontImageSource { Glyph = "☆" },
    };
    int _menuClicks;
    int _contextClicks;
    int _toolbarClicks;
    Window? _nextWindow;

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

    public override Window CreateWindow(IActivationState? activationState)
    {
        if (_nextWindow is { } next)
        {
            _nextWindow = null;
            return next;
        }
        return new(_shell);
    }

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
        var insertedAction = new MenuFlyoutItem { Text = "Inserted action" };
        _shellMenu.Add(insertedAction);
        await RuntimeTestContext.FlushMainQueueAsync();
        var insertedVisible = main.Items.First(item => item.Title == "Application").Submenu!.Items
            .Any(item => item.Title == "Inserted action");
        if (!insertedVisible && _shellMenu.Contains(insertedAction))
        {
            evidence.Capture(nativeWindow.ContentView!, "window.png");
            evidence.Assert(true, "The MAUI menu contains the new action but its native menu is stale.");
            evidence.BaselineFailure("menus-toolbar.child-add-missing",
                "BASELINE_MENU: adding a child to an active MenuBarItem did not refresh AppKit.");
            return;
        }
        evidence.Assert(insertedVisible,
            "Adding a child to an already visible MenuBarItem updates its native menu.");
        var nestedMenu = new MenuFlyoutSubItem { Text = "Dynamic submenu" };
        _shellMenu.Add(nestedMenu);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.First(item => item.Title == "Application").Submenu!.Items
            .Any(item => item.Title == "Dynamic submenu"),
            "Adding a submenu to an active top-level menu updates AppKit.");
        var nestedAction = new MenuFlyoutItem { Text = "Inserted nested action" };
        nestedMenu.Add(nestedAction);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.First(item => item.Title == "Application").Submenu!.Items
            .First(item => item.Title == "Dynamic submenu").Submenu!.Items
            .Any(item => item.Title == "Inserted nested action"),
            "Adding a child to an already visible submenu updates AppKit without navigation.");
        nestedMenu.Remove(nestedAction);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.First(item => item.Title == "Application").Submenu!.Items
            .First(item => item.Title == "Dynamic submenu").Submenu!.Items
            .All(item => item.Title != "Inserted nested action"),
            "Removing a submenu child updates its native menu.");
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

        NSMenu MenuNamed(string title) => main.Items.Single(item => item.Title == title).Submenu!;
        static IEnumerable<NSMenuItem> AllItems(NSMenu menu) => menu.Items.SelectMany(item =>
            item.Submenu is { } submenu ? new[] { item }.Concat(AllItems(submenu)) : new[] { item });
        var runAccelerator = action.KeyboardAccelerators[0];
        runAccelerator.Key = "T";
        runAccelerator.Modifiers = KeyboardAcceleratorModifiers.Cmd | KeyboardAcceleratorModifiers.Shift;
        await RuntimeTestContext.FlushMainQueueAsync();
        var retargeted = MenuNamed("Application").ItemAt(0)!;
        evidence.Assert(retargeted.KeyEquivalent == "t" && retargeted.KeyEquivalentModifierMask ==
            (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask),
            "Changing an existing accelerator's Key and Modifiers updates the native shortcut.");

        var customUndoClicks = 0;
        var customUndo = new MenuFlyoutItem
        {
            Text = "Custom Undo", Command = new Command(() => customUndoClicks++),
            KeyboardAccelerators = { new KeyboardAccelerator { Key = "z", Modifiers = KeyboardAcceleratorModifiers.Cmd } },
        };
        edit.Add(customUndo);
        await RuntimeTestContext.FlushMainQueueAsync();
        var commandZ = AllItems(main).Where(item => item.KeyEquivalent == "z" &&
            item.KeyEquivalentModifierMask == NSEventModifierMask.CommandKeyMask).ToList();
        evidence.WriteJson("edit-merge.json", MenuNamed("Edit").Items.Select(item => new
            { item.Title, item.KeyEquivalent, mask = (ulong)item.KeyEquivalentModifierMask, item.Enabled }));
        evidence.Assert(commandZ.Count == 1 && commandZ[0].Title == "Custom Undo" &&
            MenuNamed("Edit").Items.Any(item => item.Action?.Name == "undo:"),
            "A custom Edit ⌘Z owns the shortcut while the standard Undo stays in the merged menu.");
        // The menu bar only dispatches key equivalents for the active app, which a background test host
        // can't become, so dispatch the sole ⌘Z item the way AppKit does after matching it.
        NSApplication.SharedApplication.SendAction(commandZ[0].Action!, commandZ[0].Target, commandZ[0]);
        evidence.Assert(customUndoClicks == 1, $"The ⌘Z item runs the custom Edit command (invocations: {customUndoClicks}).");
        customUndo.IsEnabled = false;
        await RuntimeTestContext.FlushMainQueueAsync();
        MenuNamed("Edit").Update();
        evidence.Assert(MenuNamed("Edit").Items.Single(item => item.Title == "Custom Undo").Enabled == false,
            "AppKit menu validation keeps a disabled custom item disabled inside the merged Edit menu.");
        evidence.WriteJson("edit-disabled.json", MenuNamed("Edit").Items.Select(item => new
            { item.Title, item.KeyEquivalent, mask = (ulong)item.KeyEquivalentModifierMask, item.Enabled }));
        var disabledCommandZ = AllItems(main).Where(item => item.KeyEquivalent == "z" &&
            item.KeyEquivalentModifierMask == NSEventModifierMask.CommandKeyMask).ToList();
        evidence.Assert(disabledCommandZ.Count == 1 && disabledCommandZ[0].Action?.Name == "undo:",
            "A disabled custom ⌘Z gives the shortcut back to the standard Undo.");
        var pageUndo = new MenuFlyoutItem
        {
            Text = "Page undo", IsEnabled = false,
            KeyboardAccelerators = { new KeyboardAccelerator { Key = "z", Modifiers = KeyboardAcceleratorModifiers.Cmd } },
        };
        _pageMenu.Add(pageUndo);
        await RuntimeTestContext.FlushMainQueueAsync();
        var earlierCommandZ = AllItems(main).Where(item => item.KeyEquivalent == "z" &&
            item.KeyEquivalentModifierMask == NSEventModifierMask.CommandKeyMask).ToList();
        evidence.WriteJson("disabled-earlier-cmdz.json", new { top = main.Items.Select(item => item.Title),
            cmdz = earlierCommandZ.Select(item => new { item.Title, action = item.Action?.Name, item.Enabled }),
            page = MenuNamed("Page").Items.Select(item => new { item.Title, item.KeyEquivalent, item.Enabled }) });
        evidence.Assert(main.IndexOf(main.Items.Single(item => item.Title == "Page")) <
            main.IndexOf(main.Items.Single(item => item.Title == "Edit")) &&
            earlierCommandZ.Count == 1 && earlierCommandZ[0].Action?.Name == "undo:" &&
            MenuNamed("Page").Items.Single(item => item.Title == "Page undo").KeyEquivalent.Length == 0,
            "A disabled ⌘Z in a menu before Edit doesn't keep a shortcut that would swallow Undo.");
        _pageMenu.Remove(pageUndo);
        var shellEdit = new MenuBarItem { Text = "Edit", IsEnabled = false };
        var shellEditClicks = 0;
        shellEdit.Add(new MenuFlyoutItem { Text = "Shell edit action", Command = new Command(() => shellEditClicks++) });
        _shell.MenuBarItems.Add(shellEdit);
        await RuntimeTestContext.FlushMainQueueAsync();
        MenuNamed("Edit").Update();
        var shellEditAction = MenuNamed("Edit").Items.Single(item => item.Title == "Shell edit action");
        NSApplication.SharedApplication.SendAction(shellEditAction.Action!, shellEditAction.Target, shellEditAction);
        evidence.Assert(main.Items.Count(item => item.Title == "Edit") == 1 && !shellEditAction.Enabled &&
            shellEditClicks == 0 && MenuNamed("Edit").Items.Any(item => item.Title == "Custom Edit"),
            "Items from a disabled Edit source stay disabled and inert after merging with an enabled one.");
        _shell.MenuBarItems.Remove(shellEdit);
        edit.IsEnabled = false;
        await RuntimeTestContext.FlushMainQueueAsync();
        MenuNamed("Edit").Update();
        var disabledEditTop = main.Items.Single(item => item.Title == "Edit");
        evidence.Assert(disabledEditTop.Enabled &&
            MenuNamed("Edit").Items.Any(item => item.Action?.Name == "copy:") &&
            !MenuNamed("Edit").Items.Single(item => item.Title == "Custom Edit").Enabled,
            "A disabled page Edit menu disables its own items without disabling the native Edit commands.");
        edit.IsEnabled = true;
        var pageWindow = new MenuBarItem { Text = "Window" };
        pageWindow.Add(new MenuFlyoutItem { Text = "Custom window action" });
        _page.MenuBarItems.Add(pageWindow);
        await RuntimeTestContext.FlushMainQueueAsync();
        var windowMenu = MenuNamed("Window");
        windowMenu.Update();
        var windowItems = windowMenu.Items;
        evidence.WriteJson("window-merge.json", windowItems.Select(item => new { item.Title, item.IsSeparatorItem }));
        evidence.Assert(NSApplication.SharedApplication.WindowsMenu?.Handle == windowMenu.Handle &&
            windowItems.Any(item => item.Title == "Custom window action") &&
            !windowItems.Zip(windowItems.Skip(1)).Any(pair => pair.First.IsSeparatorItem && pair.Second.IsSeparatorItem),
            "A merged Window menu is registered after its custom items, without orphaned separators.");
        _page.MenuBarItems.Remove(pageWindow);

        ((IElementHandler)_page.Handler!).UpdateValue(nameof(ContentPage.MenuBarItems));
        evidence.Assert(main.Items.Any(item => item.Title == "Application") &&
            main.Items.Count(item => item.Title == "Edit") == 1,
            "Re-mapping a page's MenuBarItems never drops Shell menus, even before the queued refresh.");
        // The public replace API leaves state no observer reverts, so only the re-map can restore the merge.
        Handlers.MenuBarManager.UpdateMenuBar([new MenuBarItem { Text = "Replaced" }]);
        var replaced = main.Items.Any(item => item.Title == "Replaced") && main.Items.All(item => item.Title != "Page");
        ((IElementHandler)_page.Handler!).UpdateValue(nameof(ContentPage.MenuBarItems));
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(replaced && main.Items.All(item => item.Title != "Replaced") &&
            main.Items.Any(item => item.Title == "Page") &&
            main.Items.Any(item => item.Title == "Application") && main.Items.Count(item => item.Title == "Edit") == 1,
            "The page re-map path refreshes the merged menu bar from Shell and page menus.");

        var shellPageMenu = new MenuBarItem { Text = "Page" };
        shellPageMenu.Add(new MenuFlyoutItem { Text = "Shell page action" });
        _shell.MenuBarItems.Add(shellPageMenu);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(main.Items.Count(item => item.Title == "Page") == 1 &&
            MenuNamed("Page").Items.Any(item => item.Title == "Page action") &&
            MenuNamed("Page").Items.Any(item => item.Title == "Shell page action"),
            "Shell and page menus with the same title merge into one native menu.");
        _shell.MenuBarItems.Remove(shellPageMenu);

        var file = new MenuBarItem { Text = "File" };
        file.Add(new MenuFlyoutItem { Text = "Open" });
        _page.MenuBarItems.Add(file);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(MenuNamed("File").Items.Count(item => item.Action?.Name == "performClose:") == 1 &&
            MenuNamed("File").Items.Single(item => item.Action?.Name == "performClose:") is
            { Title: "Close", KeyEquivalent: "w" },
            "A custom File menu gains the standard Close ⌘W command.");
        file.Add(new MenuFlyoutItem
        {
            Text = "Close tab",
            KeyboardAccelerators = { new KeyboardAccelerator { Key = "w", Modifiers = KeyboardAcceleratorModifiers.Cmd } },
        });
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(MenuNamed("File").Items.All(item => item.Action?.Name != "performClose:") &&
            AllItems(main).Count(item => item.KeyEquivalent == "w" &&
                item.KeyEquivalentModifierMask == NSEventModifierMask.CommandKeyMask) == 1,
            "An app-defined ⌘W suppresses the generated Close command instead of duplicating it.");
        _page.MenuBarItems.Remove(file);
        _page.MenuBarItems.Remove(edit);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Pass("menu-merge-rules");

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
        var uncoloredIcon = nativeBorder.Menu.ItemAt(0)!.Image;
        ((MenuFlyoutItem)_contextMenu[0]).IconImageSource =
            new FontImageSource { Glyph = "★", Color = Microsoft.Maui.Graphics.Colors.Red };
        nativeBorder.Menu.Delegate!.NeedsUpdate(nativeBorder.Menu);
        evidence.Assert(uncoloredIcon is { Template: true } && nativeBorder.Menu.ItemAt(0)?.Image is { Template: false },
            "Font icons adapt to the menu appearance unless FontImageSource.Color is set.");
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
        evidence.Assert(more.Menu?.ItemAt(0)?.Image != null, "A secondary item's icon is shown in More.");
        // MacOSToolbar refreshes through a sentinel ToolbarItem removed on a later dispatch, and skips a
        // refresh while one is pending, so let each change settle before making the next.
        async Task ToolbarSettledAsync()
        {
            for (var attempt = 0; attempt < 80; attempt++)
            {
                await RuntimeTestContext.FlushMainQueueAsync();
                if (_page.ToolbarItems.All(item => item.AutomationId != "__MacOSToolbar_Sentinel__"))
                    return;
                await Task.Delay(25);
            }
            throw new TimeoutException("The MacOSToolbar refresh sentinel was never removed.");
        }
        await ToolbarSettledAsync();
        MacOSToolbar.SetContentLayout(_page, [MacOSToolbarLayoutItem.Item(_secondary)]);
        await ToolbarSettledAsync();
        var layoutMore = toolbar.Items.OfType<NSMenuToolbarItem>().FirstOrDefault(item => item.Label == "More");
        evidence.WriteJson("explicit-secondary.json", toolbar.Items.Select(item => new
            { item.Identifier, item.Label, more = (item as NSMenuToolbarItem)?.Menu?.Items.Select(child => child.Title) }));
        evidence.Assert(toolbar.Items.Count(item => item.Label == "Renamed") == 1 &&
            (layoutMore?.Menu?.Items.All(item => item.Title != "Renamed") ?? true),
            "A secondary item claimed by an explicit layout appears once, not also in More.");
        _page.ClearValue(MacOSToolbar.ContentLayoutProperty);
        await ToolbarSettledAsync();
        NSMenu? MoreMenu() => toolbar.Items.OfType<NSMenuToolbarItem>().FirstOrDefault(item => item.Label == "More")?.Menu;
        MacOSToolbarItem.SetIsVisible(_secondary, false);
        await ToolbarSettledAsync();
        var hiddenMore = MoreMenu()?.Items.Any(item => item.Title == "Renamed") ?? false;
        var moreButtonRemoved = toolbar.Items.All(item => item.Identifier != "MauiSecondaryMenu");
        MacOSToolbarItem.SetIsVisible(_secondary, true);
        await ToolbarSettledAsync();
        evidence.Assert(!hiddenMore && moreButtonRemoved && MoreMenu()?.Items.Count(item => item.Title == "Renamed") == 1,
            "Hiding the only secondary item removes More on every macOS version, and showing it restores both.");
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

        footer.HeightRequest = 5000;
        await RuntimeTestContext.FlushMainQueueAsync();
        nativeWindow.ContentView!.LayoutSubtreeIfNeeded();
        var tallFooter = ((NSView)footer.Handler!.PlatformView!).Frame;
        var budgetHeader = ((NSView)templatedHeader!.Handler!.PlatformView!).Frame;
        evidence.WriteJson("sidebar-oversized-footer.json", new { footer = tallFooter.ToString(),
            header = budgetHeader.ToString(), sidebar = sidebarSuperview.Bounds.ToString() });
        evidence.Assert(tallFooter.Y == 0 && tallFooter.Height > 32 && budgetHeader.Height > 0 &&
            tallFooter.Y + tallFooter.Height <= budgetHeader.Y + 0.5 &&
            budgetHeader.Y + budgetHeader.Height <= sidebarSuperview.Bounds.Height + 0.5,
            "An oversized footer only takes the height left below the header; they never overlap.");
        footer.HeightRequest = 32;
        templatedHeader.HeightRequest = 0;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(((NSView)templatedHeader.Handler!.PlatformView!).Frame.Height == 0,
            "A flyout header that shrinks to zero height releases its old frame.");
        templatedHeader.HeightRequest = 32;
        await RuntimeTestContext.FlushMainQueueAsync();

        var oldShellHandler = (IElementHandler)_shell.Handler!;
        var chrome = new View[] { templatedHeader!, templatedContent, footer };
        var oldChromeViews = chrome.Select(view => (NSView)view.Handler!.PlatformView!).ToArray();
        // MAUI's Window.OnPageChanged disconnects the outgoing page (after Unloaded when it was loaded).
        window.Page = new ContentPage { Title = "Placeholder", Content = new Label { Text = "Placeholder" } };
        for (var attempt = 0; attempt < 40 && _shell.Handler != null; attempt++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(25);
        }
        evidence.WriteJson("shell-chrome-disconnect.json", chrome.Select((view, index) => new
            { view = view.GetType().Name, handler = view.Handler?.GetType().Name,
              superview = oldChromeViews[index].Superview?.GetType().Name }));
        evidence.Assert(_shell.Handler == null && chrome.All(view => view.Handler == null) &&
            oldChromeViews.All(view => view.Superview == null),
            "Swapping Window.Page disconnects the old Shell and its flyout header, content and footer.");
        window.Page = _shell;
        await RuntimeTestContext.FlushMainQueueAsync();
        nativeWindow.ContentView!.LayoutSubtreeIfNeeded();
        evidence.Assert(!ReferenceEquals(_shell.Handler, oldShellHandler) && chrome.All(view =>
            view.Handler?.PlatformView is NSView { Superview: not null } native && native.Frame.Height > 0),
            "Reconnecting Shell re-creates and lays out its flyout header, content and footer.");
        evidence.CaptureWindowBitmap(nativeWindow, "sidebar-reconnected.png");

        var closingHeader = new Label { Text = "Closing header", HeightRequest = 32 };
        var closingShell = new Shell { FlyoutBehavior = FlyoutBehavior.Locked, FlyoutHeader = closingHeader };
        MacOSShell.SetUseNativeSidebar(closingShell, true);
        closingShell.Items.Add(new ShellContent { Content = new ContentPage { Content = new Label { Text = "Closing" } } });
        var closingWindow = new Window(closingShell) { Width = 480, Height = 320 };
        _nextWindow = closingWindow;
        ((Application)window.Parent!).OpenWindow(closingWindow);
        await WaitForWindowAsync(closingWindow);
        await RuntimeTestContext.FlushMainQueueAsync();
        var closingHeaderView = closingHeader.Handler?.PlatformView as NSView;
        var headerWasAttached = closingHeaderView?.Superview != null;
        ((NSWindow)closingWindow.Handler!.PlatformView!).Close();
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(headerWasAttached && closingShell.Handler == null && closingHeader.Handler == null &&
            closingHeaderView!.Superview == null,
            "Closing a Shell window disconnects the Shell and its flyout chrome.");
        evidence.Pass("shell-flyout-reconnect");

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

        var sharedItem = new ToolbarItem { Text = "Shared secondary", Order = ToolbarItemOrder.Secondary };
        var activations = 0;
        sharedItem.Clicked += (_, _) => activations++;
        var application = (Application)window.Parent!;
        var (oldWindow, oldManager, reusedWindow, oldToolbarDetached) =
            await CloseAndReuseSecondaryItemAsync(application, sharedItem);
        evidence.Assert(oldToolbarDetached,
            "The closed native window loses its toolbar before the secondary item is moved.");
        evidence.WriteJson("window-reuse-state.json", new
        {
            windows = application.Windows.Count,
            containsNew = application.Windows.Contains(reusedWindow),
            newHandler = reusedWindow.Handler?.GetType().Name,
            newNative = reusedWindow.Handler?.PlatformView?.GetType().Name,
            itemParent = sharedItem.Parent?.GetType().Name,
            managerAlive = oldManager.TryGetTarget(out _)
        });
        evidence.Assert(application.Windows.Contains(reusedWindow) &&
            reusedWindow.Handler?.PlatformView is NSWindow,
            "A new native window opens with the same secondary ToolbarItem.");
        var reusedNative = (NSWindow)reusedWindow.Handler!.PlatformView!;
        var reusedMenu = reusedNative.Toolbar!.Items.OfType<NSMenuToolbarItem>()
            .Single(item => item.Label == "More");
        evidence.Assert(reusedMenu.Menu?.ItemAt(0)?.Title == "Shared secondary",
            "The reused secondary item appears in the new window's More menu.");
        sharedItem.Text = "Shared renamed";
        evidence.Assert(reusedMenu.Menu?.ItemAt(0)?.Title == "Shared renamed",
            "Only the new toolbar reacts to changes on the reused secondary item.");
        var reusedAction = reusedMenu.Menu!.ItemAt(0)!;
        NSApplication.SharedApplication.SendAction(reusedAction.Action!, reusedAction.Target, reusedAction);
        evidence.Assert(activations == 1, "The reused item activates exactly once in its new window.");
        var deadline = DateTime.UtcNow.AddSeconds(5);
        bool managerAlive, windowAlive;
        do
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            managerAlive = oldManager.TryGetTarget(out _);
            windowAlive = oldWindow.TryGetTarget(out _);
            if (!managerAlive && !windowAlive)
                break;
            await Task.Delay(50);
        } while (DateTime.UtcNow < deadline);
        evidence.WriteJson("closed-toolbar-lifetime.json", new { managerAlive, windowAlive,
            newWindowToolbar = reusedNative.Toolbar?.Items.Select(item => item.Label),
            itemParentIsReusedPage = ReferenceEquals(sharedItem.Parent, reusedWindow.Page),
        });
        evidence.Assert(!managerAlive && !windowAlive,
            "Neither the closed Window nor its toolbar manager survives the app-retained reused item.");
        reusedNative.Close();
        evidence.Pass("secondary-toolbar-close-and-reopen");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    async Task<(WeakReference<Window> Window, WeakReference<Handlers.MacOSToolbarManager> Manager,
        Window ReusedWindow, bool OldToolbarDetached)> CloseAndReuseSecondaryItemAsync(
            Application application, ToolbarItem item)
    {
        var oldPage = new ContentPage { Title = "Old toolbar", Content = new Label { Text = "Old" } };
        oldPage.ToolbarItems.Add(item);
        var oldWindow = new Window(oldPage) { Width = 480, Height = 320 };
        _nextWindow = oldWindow;
        application.OpenWindow(oldWindow);
        await WaitForWindowAsync(oldWindow);
        var nativeWindow = (NSWindow)oldWindow.Handler!.PlatformView!;
        var oldManager = (Handlers.MacOSToolbarManager)nativeWindow.Toolbar!.Delegate!;
        var windowReference = new WeakReference<Window>(oldWindow);
        var managerReference = new WeakReference<Handlers.MacOSToolbarManager>(oldManager);
        nativeWindow.Close();
        await RuntimeTestContext.FlushMainQueueAsync();
        var oldToolbarDetached = nativeWindow.Toolbar is null;
        oldPage.ToolbarItems.Remove(item);
        oldPage = null!;
        oldWindow = null!;
        nativeWindow = null!;
        oldManager = null!;

        var newPage = new ContentPage { Title = "New toolbar", Content = new Label { Text = "New" } };
        newPage.ToolbarItems.Add(item);
        var reusedWindow = new Window(newPage) { Width = 480, Height = 320 };
        _nextWindow = reusedWindow;
        application.OpenWindow(reusedWindow);
        await WaitForWindowAsync(reusedWindow);
        return (windowReference, managerReference, reusedWindow, oldToolbarDetached);
    }

    static async Task WaitForWindowAsync(Window window)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (window.Handler?.PlatformView is not NSWindow && DateTime.UtcNow < deadline)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(50);
        }
        if (window.Handler?.PlatformView is not NSWindow)
            throw new InvalidOperationException("The secondary-toolbar test window did not open.");
    }

    static IEnumerable<NSView> Descendants(NSView view)
    {
        yield return view;
        foreach (var child in view.Subviews)
            foreach (var descendant in Descendants(child))
                yield return descendant;
    }

}
