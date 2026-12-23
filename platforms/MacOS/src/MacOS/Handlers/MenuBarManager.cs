using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using Foundation;
using Microsoft.Maui.Controls;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// Manages the native macOS menu bar (NSApp.MainMenu) from MAUI Page.MenuBarItems.
/// macOS has a global menu bar, so this builds NSMenu/NSMenuItem hierarchy from
/// MenuBarItem, MenuFlyoutItem, and MenuFlyoutSeparator definitions.
/// </summary>
public static class MenuBarManager
{
    static MacOSMenuBarOptions _options = new();
    static readonly List<Action> _unobserve = new();
    static bool _pending;
    static bool _observingWindows;
    static string Localize(string key) => MenuStrings.Get(key);

    static void ClearWindowMenu()
    {
        // AppKit accepts nil here, but the .NET property setter rejects it.
        using var key = new NSString("windowsMenu");
        using var values = NSDictionary.FromObjectAndKey(NSNull.Null, key);
        NSApplication.SharedApplication.SetValuesForKeysWithDictionary(values);
    }

    /// <summary>
    /// Sets up the default macOS menu bar with standard App, Edit, and Window menus.
    /// Called automatically from MacOSMauiApplication.DidFinishLaunching().
    /// </summary>
    public static void SetupDefaultMenuBar(MacOSMenuBarOptions? options = null)
    {
        _options = options ?? new MacOSMenuBarOptions();
        MenuBarRefresh.Schedule = ScheduleRefresh;
        if (!_observingWindows)
        {
            _observingWindows = true;
            NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.DidBecomeKeyNotification, _ => ScheduleRefresh());
            NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => ScheduleRefresh());
        }
        ClearWindowMenu();

        var mainMenu = new NSMenu();
        NSApplication.SharedApplication.MainMenu = mainMenu;

        AddDefaultAppMenu(mainMenu);

        if (_options.IncludeDefaultMenus && _options.IncludeDefaultEditMenu)
            AddDefaultEditMenu(mainMenu);

        if (_options.IncludeDefaultMenus && _options.IncludeDefaultWindowMenu)
            AddDefaultWindowMenu(mainMenu);
    }

    public static void UpdateMenuBar(IList<MenuBarItem>? menuBarItems)
        => UpdateMenuBar(menuBarItems, mergeDefaults: false);

    internal static void ScheduleRefresh()
    {
        if (_pending)
            return;
        _pending = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _pending = false;
            RefreshCurrentWindow();
        });
    }

    static void RefreshCurrentWindow()
    {
        foreach (var unsubscribe in _unobserve)
            unsubscribe();
        _unobserve.Clear();

        var keyWindow = NSApplication.SharedApplication.KeyWindow;
        var windows = (Application.Current?.Windows ?? [])
            .Where(window => window.Handler?.PlatformView is NSWindow { IsVisible: true }).ToList();
        var current = windows.FirstOrDefault(window => ReferenceEquals(window.Handler?.PlatformView, keyWindow))
            ?? windows.FirstOrDefault();
        if (current?.Page is not Page root)
        {
            UpdateMenuBar(null);
            return;
        }

        var sources = new List<Page>();
        CollectPages(root, sources);

        foreach (var source in sources)
        {
            Observe(source.MenuBarItems);
            foreach (var menu in source.MenuBarItems)
            {
                Observe(menu);
                ObserveElements(menu);
            }
        }
        var items = sources.SelectMany(source => source.MenuBarItems)
            .OrderBy(item => item.Priority).ToList();
        UpdateMenuBar(items, mergeDefaults: true,
            sidebarCommand: _options.IncludeDefaultMenus && _options.IncludeDefaultViewMenu && SidebarCommand.Resolve() != null);
    }

    static void CollectPages(Page page, List<Page> sources)
    {
        sources.Add(page);
        switch (page)
        {
            case Shell shell:
                shell.Navigated += OnShellNavigated;
                _unobserve.Add(() => shell.Navigated -= OnShellNavigated);
                var section = shell.CurrentItem?.CurrentItem;
                var stack = section?.Navigation?.NavigationStack;
                var displayed = stack is { Count: > 1 } ? stack[^1] : shell.CurrentPage;
                if (displayed != null && !ReferenceEquals(displayed, page))
                    CollectPages(displayed, sources);
                break;
            case FlyoutPage flyout:
                flyout.PropertyChanged += OnFlyoutPropertyChanged;
                _unobserve.Add(() => flyout.PropertyChanged -= OnFlyoutPropertyChanged);
                if (flyout.Detail != null)
                    CollectPages(flyout.Detail, sources);
                break;
            case TabbedPage tabbed:
                tabbed.CurrentPageChanged += OnCurrentPageChanged;
                _unobserve.Add(() => tabbed.CurrentPageChanged -= OnCurrentPageChanged);
                if (tabbed.CurrentPage != null)
                    CollectPages(tabbed.CurrentPage, sources);
                break;
            case NavigationPage navigation:
                navigation.Pushed += OnNavigationChanged;
                navigation.Popped += OnNavigationChanged;
                _unobserve.Add(() =>
                {
                    navigation.Pushed -= OnNavigationChanged;
                    navigation.Popped -= OnNavigationChanged;
                });
                if (navigation.CurrentPage != null)
                    CollectPages(navigation.CurrentPage, sources);
                break;
        }
    }

    static void ObserveElements(IEnumerable<IMenuElement> elements)
    {
        foreach (var element in elements)
        {
            Observe(element);
            if (element is MenuFlyoutItem item)
            {
                Observe(item.KeyboardAccelerators);
                foreach (var accelerator in item.KeyboardAccelerators)
                    Observe(accelerator);
            }
            if (element is MenuFlyoutSubItem subItem)
                ObserveElements(subItem);
        }
    }

    static void Observe(object source)
    {
        if (source is Element container && source is MenuBarItem or MenuFlyoutSubItem)
        {
            container.ChildAdded += OnChildChanged;
            container.ChildRemoved += OnChildChanged;
            _unobserve.Add(() =>
            {
                container.ChildAdded -= OnChildChanged;
                container.ChildRemoved -= OnChildChanged;
            });
        }
        if (source is INotifyPropertyChanged properties)
        {
            properties.PropertyChanged += OnChanged;
            _unobserve.Add(() => properties.PropertyChanged -= OnChanged);
        }
        if (source is INotifyCollectionChanged collection)
        {
            collection.CollectionChanged += OnCollectionChanged;
            _unobserve.Add(() => collection.CollectionChanged -= OnCollectionChanged);
        }
    }

    static void OnChanged(object? sender, PropertyChangedEventArgs e) => ScheduleRefresh();
    static void OnChildChanged(object? sender, ElementEventArgs e) => ScheduleRefresh();
    static void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRefresh();
    static void OnShellNavigated(object? sender, ShellNavigatedEventArgs e) => ScheduleRefresh();
    static void OnCurrentPageChanged(object? sender, EventArgs e) => ScheduleRefresh();
    static void OnNavigationChanged(object? sender, NavigationEventArgs e) => ScheduleRefresh();
    static void OnFlyoutPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FlyoutPage.Detail))
            ScheduleRefresh();
    }

    static void UpdateMenuBar(IList<MenuBarItem>? menuBarItems, bool mergeDefaults,
        bool sidebarCommand = false)
    {
        var mainMenu = NSApplication.SharedApplication.MainMenu;
        if (mainMenu == null)
        {
            mainMenu = new NSMenu();
            NSApplication.SharedApplication.MainMenu = mainMenu;
        }

        // Keep the application menu (index 0) if it exists
        var appMenuItem = mainMenu.Count > 0 ? mainMenu.ItemAt(0) : null;
        ClearWindowMenu();
        mainMenu.RemoveAllItems();

        if (appMenuItem != null)
            mainMenu.AddItem(appMenuItem);
        else
            AddDefaultAppMenu(mainMenu);

        var editTitle = Localize("Edit");
        var windowTitle = Localize("Window");
        var fileTitle = Localize("File");
        var viewTitle = Localize("View");

        // AppKit can't show two top-level menus with the same title, so Shell and page menus coalesce.
        var menus = (menuBarItems ?? [])
            .GroupBy(item => IsNamed(item.Text, "Edit", editTitle) ? "\0Edit"
                : IsNamed(item.Text, "Window", windowTitle) ? "\0Window"
                : sidebarCommand && IsNamed(item.Text, "View", viewTitle) ? "\0View"
                : IsNamed(item.Text, "File", fileTitle) ? "\0File"
                : item.Text ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Title: group.First().Text, Submenu: CreateSubmenu(group.ToList()),
                Enabled: group.Any(item => item.IsEnabled)))
            .ToList();

        // Enabled app shortcuts win over the rebuilt standard Edit/Window items. Release them before
        // the custom items join those menus so AppKit never sees duplicate key equivalents. A disabled
        // item leaves the shortcut to the standard command; IsEnabled changes rebuild the menu.
        var claimed = menus.SelectMany(menu => AllItems(menu.Submenu))
            .Where(item => item.Enabled && item.KeyEquivalent.Length > 0)
            .Select(item => (item.KeyEquivalent, item.KeyEquivalentModifierMask))
            .ToHashSet();

        // A disabled MAUI item must not keep a shortcut that an enabled or standard command uses:
        // AppKit resolves duplicates as the menu bar is assembled, and a disabled match swallows the key.
        var reserved = new HashSet<(string, NSEventModifierMask)>(claimed);
        using (var defaults = new NSMenu())
        {
            AddDefaultEditMenu(defaults);
            AddDefaultWindowMenu(defaults, register: false);
            if (sidebarCommand)
                AddDefaultViewMenu(defaults);
            var appSubmenu = mainMenu.ItemAt(0)?.Submenu;
            foreach (var item in AllItems(defaults).Concat(appSubmenu is null ? [] : AllItems(appSubmenu)))
                if (item.KeyEquivalent.Length > 0)
                    reserved.Add((item.KeyEquivalent, item.KeyEquivalentModifierMask));
        }
        if (menus.Any(menu => IsNamed(menu.Title, "File", fileTitle)))
            reserved.Add(("w", NSEventModifierMask.CommandKeyMask));
        foreach (var item in menus.SelectMany(menu => AllItems(menu.Submenu)))
            if (!item.Enabled && MauiMenuBuilder.IsMauiItem(item) &&
                reserved.Contains((item.KeyEquivalent, item.KeyEquivalentModifierMask)))
                item.KeyEquivalent = string.Empty;

        NSMenu AddStandardMenu(bool edit, bool view = false)
        {
            if (view) AddDefaultViewMenu(mainMenu);
            else if (edit) AddDefaultEditMenu(mainMenu);
            else AddDefaultWindowMenu(mainMenu, register: false);
            var standard = mainMenu.ItemAt((nint)mainMenu.Count - 1)!.Submenu!;
            foreach (var item in standard.Items)
                if (claimed.Contains((item.KeyEquivalent, item.KeyEquivalentModifierMask)))
                    item.KeyEquivalent = string.Empty;
            return standard;
        }

        // Add custom menus from the active Shell and page.
        var customTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (title, custom, enabled) in menus)
        {
            var submenu = custom;
            bool isEdit = IsNamed(title, "Edit", editTitle);
            bool isWindow = IsNamed(title, "Window", windowTitle);
            bool isView = sidebarCommand && IsNamed(title, "View", viewTitle);
            if (mergeDefaults && _options.IncludeDefaultMenus &&
                (isEdit && _options.IncludeDefaultEditMenu || isWindow && _options.IncludeDefaultWindowMenu || isView))
            {
                var standard = AddStandardMenu(isEdit, isView);
                mainMenu.RemoveItem(mainMenu.ItemAt((nint)mainMenu.Count - 1)!);
                if (custom.Count > 0) standard.AddItem(NSMenuItem.SeparatorItem);
                foreach (var child in custom.Items.ToArray())
                {
                    custom.RemoveItem(child);
                    standard.AddItem(child);
                }
                submenu = standard;
            }

            // A merged standard menu stays usable; disabled MAUI sources disable only their own items.
            mainMenu.AddItem(new NSMenuItem(title ?? string.Empty)
                { Enabled = enabled || submenu != custom, Submenu = submenu });
            if (isWindow)
                NSApplication.SharedApplication.WindowsMenu = submenu;
            if (title != null)
                customTitles.Add(title);
        }

        var addedViewMenu = false;
        if (sidebarCommand && !customTitles.Contains("View") && !customTitles.Contains(viewTitle))
        {
            AddStandardMenu(edit: false, view: true);
            addedViewMenu = true;
        }

        // Re-append default Edit/Window menus unless overridden by custom items
        if (_options.IncludeDefaultMenus)
        {
            if (_options.IncludeDefaultEditMenu &&
                !customTitles.Contains("Edit") && !customTitles.Contains(editTitle))
                AddStandardMenu(edit: true);

            if (_options.IncludeDefaultWindowMenu &&
                !customTitles.Contains("Window") && !customTitles.Contains(windowTitle))
                NSApplication.SharedApplication.WindowsMenu = AddStandardMenu(edit: false);
        }
        if (mergeDefaults && menuBarItems != null)
        {
            var app = mainMenu.ItemAt(0)!;
            var custom = mainMenu.Items.Skip(1).ToList();
            var fileIndex = custom.FindIndex(item => IsNamed(item.Title, "File", fileTitle));
            var commandW = ("w", NSEventModifierMask.CommandKeyMask);
            if (fileIndex >= 0 && custom[fileIndex].Submenu is { } fileMenu &&
                !fileMenu.Items.Any(item => item.Action?.Name == "performClose:") &&
                !claimed.Contains(commandW))
                fileMenu.AddItem(new NSMenuItem(Localize("Close"), new ObjCRuntime.Selector("performClose:"), "w"));
            var edit = custom.FirstOrDefault(item => IsNamed(item.Title, "Edit", editTitle));
            var window = custom.FirstOrDefault(item => IsNamed(item.Title, "Window", windowTitle));
            if (edit != null && fileIndex >= 0)
            {
                custom.Remove(edit);
                custom.Insert(custom.FindIndex(item => IsNamed(item.Title, "File", fileTitle)) + 1, edit);
            }
            // The View menu follows Edit (or File), as in other Mac apps.
            if (addedViewMenu && custom.FirstOrDefault(item => IsNamed(item.Title, "View", viewTitle)) is { } view)
            {
                custom.Remove(view);
                var anchor = custom.FindIndex(item => ReferenceEquals(item, edit));
                if (anchor < 0)
                    anchor = custom.FindIndex(item => IsNamed(item.Title, "File", fileTitle));
                custom.Insert(anchor + 1, view);
            }
            if (window != null)
            {
                custom.Remove(window);
                var help = custom.FindIndex(item => IsNamed(item.Title, "Help"));
                custom.Insert(help >= 0 ? help : custom.Count, window);
            }
            mainMenu.RemoveAllItems();
            mainMenu.AddItem(app);
            foreach (var item in custom)
                mainMenu.AddItem(item);
        }
    }

    static NSMenu CreateSubmenu(IReadOnlyList<MenuBarItem> sources)
    {
        var menu = new NSMenu(sources[0].Text ?? string.Empty);
        foreach (var source in sources)
        {
            if (menu.Count > 0 && source.Count > 0)
                menu.AddItem(NSMenuItem.SeparatorItem);
            var start = menu.Count;
            MauiMenuBuilder.AddItems(menu, source);
            if (!source.IsEnabled)
                for (var index = start; index < menu.Count; index++)
                    menu.ItemAt(index)!.Enabled = false;
        }
        return menu;
    }

    static IEnumerable<NSMenuItem> AllItems(NSMenu menu) => menu.Items.SelectMany(item =>
        item.Submenu is { } submenu ? AllItems(submenu).Prepend(item) : [item]);

    static bool IsNamed(string? title, params string[] names)
        => names.Any(name => string.Equals(title, name, StringComparison.OrdinalIgnoreCase));

    static string GetAppName()
    {
        var bundle = NSBundle.MainBundle;
        if (bundle.ObjectForInfoDictionary("CFBundleDisplayName") is NSString displayName)
            return displayName.ToString();
        if (bundle.ObjectForInfoDictionary("CFBundleName") is NSString name)
            return name.ToString();
        return NSProcessInfo.ProcessInfo.ProcessName;
    }

    static void AddDefaultAppMenu(NSMenu mainMenu)
    {
        var appName = GetAppName();
        var appMenu = new NSMenuItem();
        var appSubmenu = new NSMenu();

        appSubmenu.AddItem(new NSMenuItem(
            Localize("AboutApp").Replace("{0}", appName, StringComparison.Ordinal),
            new ObjCRuntime.Selector("orderFrontStandardAboutPanel:"),
            string.Empty));

        appSubmenu.AddItem(NSMenuItem.SeparatorItem);

        var hideItem = new NSMenuItem(
            Localize("HideApp").Replace("{0}", appName, StringComparison.Ordinal),
            new ObjCRuntime.Selector("hide:"),
            "h");
        appSubmenu.AddItem(hideItem);

        var hideOthersItem = new NSMenuItem(
            Localize("HideOthers"),
            new ObjCRuntime.Selector("hideOtherApplications:"),
            "h");
        hideOthersItem.KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.AlternateKeyMask;
        appSubmenu.AddItem(hideOthersItem);

        appSubmenu.AddItem(new NSMenuItem(
            Localize("ShowAll"),
            new ObjCRuntime.Selector("unhideAllApplications:"),
            string.Empty));

        appSubmenu.AddItem(NSMenuItem.SeparatorItem);

        appSubmenu.AddItem(new NSMenuItem(
            Localize("QuitApp").Replace("{0}", appName, StringComparison.Ordinal),
            new ObjCRuntime.Selector("terminate:"),
            "q"));

        appMenu.Submenu = appSubmenu;
        mainMenu.AddItem(appMenu);
    }

    static void AddDefaultEditMenu(NSMenu mainMenu)
    {
        var editMenuItem = new NSMenuItem(Localize("Edit"));
        var editMenu = new NSMenu(Localize("Edit"));

        editMenu.AddItem(new NSMenuItem(Localize("Undo"), new ObjCRuntime.Selector("undo:"), "z"));

        var redoItem = new NSMenuItem(Localize("Redo"), new ObjCRuntime.Selector("redo:"), "z");
        redoItem.KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask;
        editMenu.AddItem(redoItem);

        editMenu.AddItem(NSMenuItem.SeparatorItem);

        editMenu.AddItem(new NSMenuItem(Localize("Cut"), new ObjCRuntime.Selector("cut:"), "x"));
        editMenu.AddItem(new NSMenuItem(Localize("Copy"), new ObjCRuntime.Selector("copy:"), "c"));
        editMenu.AddItem(new NSMenuItem(Localize("Paste"), new ObjCRuntime.Selector("paste:"), "v"));
        editMenu.AddItem(new NSMenuItem(Localize("Delete"), new ObjCRuntime.Selector("delete:"), string.Empty));
        editMenu.AddItem(new NSMenuItem(Localize("SelectAll"), new ObjCRuntime.Selector("selectAll:"), "a"));

        editMenuItem.Submenu = editMenu;
        mainMenu.AddItem(editMenuItem);
    }

    static void AddDefaultViewMenu(NSMenu mainMenu)
    {
        var viewMenuItem = new NSMenuItem(Localize("View"));
        var viewMenu = new NSMenu(Localize("View"));

        var toggle = new NSMenuItem(Localize("ShowSidebar"), new ObjCRuntime.Selector("toggleSidebar:"), "s")
        {
            KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask,
            Target = SidebarCommand.Instance,
        };
        SidebarCommand.Instance.ValidateMenuItem(toggle);
        viewMenu.AddItem(toggle);

        viewMenuItem.Submenu = viewMenu;
        mainMenu.AddItem(viewMenuItem);
    }

    /// <summary>
    /// View > Show Sidebar acts on the Flyout Shell sidebar of the key window, else of the window that owns it
    /// (a sheet's or child window's parent), else of the main window: a utility panel can be key while the
    /// document window stays main. The target is resolved when AppKit validates or sends the command.
    /// </summary>
    sealed class SidebarCommand : NSObject
    {
        internal static readonly SidebarCommand Instance = new();

        internal static NSSplitViewController? Resolve()
        {
            var app = NSApplication.SharedApplication;
            var key = app.KeyWindow;
            foreach (var window in new[] { key, key?.SheetParent, key?.ParentWindow, app.MainWindow })
            {
                if (window != null && GetCollapsibleSidebar(window) is { } sidebar)
                    return sidebar;
            }
            return null;
        }

        // Only a Flyout Shell's sidebar can be collapsed.
        static NSSplitViewController? GetCollapsibleSidebar(NSWindow window)
        {
            var mauiWindow = Application.Current?.Windows.FirstOrDefault(
                candidate => ReferenceEquals(candidate.Handler?.PlatformView, window));
            return mauiWindow?.Page is Shell and IFlyoutView { FlyoutBehavior: FlyoutBehavior.Flyout } &&
                window.ContentViewController is NSSplitViewController splitViewController
                ? splitViewController
                : null;
        }

        [Export("validateMenuItem:")]
        public bool ValidateMenuItem(NSMenuItem item)
        {
            var sidebar = Resolve();
            var collapsed = sidebar?.SplitViewItems.FirstOrDefault()?.Collapsed ?? true;
            item.Title = Localize(collapsed ? "ShowSidebar" : "HideSidebar");
            return sidebar != null;
        }

        [Export("toggleSidebar:")]
        public void ToggleSidebar(NSObject sender) => Resolve()?.ToggleSidebar(sender);
    }

    static void AddDefaultWindowMenu(NSMenu mainMenu, bool register = true)
    {
        var windowMenuItem = new NSMenuItem(Localize("Window"));
        var windowMenu = new NSMenu(Localize("Window"));

        windowMenu.AddItem(new NSMenuItem(Localize("Minimize"), new ObjCRuntime.Selector("performMiniaturize:"), "m"));
        windowMenu.AddItem(new NSMenuItem(Localize("Zoom"), new ObjCRuntime.Selector("performZoom:"), string.Empty));
        windowMenu.AddItem(NSMenuItem.SeparatorItem);
        var fullScreenItem = new NSMenuItem(Localize("EnterFullScreen"), new ObjCRuntime.Selector("toggleFullScreen:"), "f")
        {
            KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask
        };
        windowMenu.AddItem(fullScreenItem);

        windowMenuItem.Submenu = windowMenu;
        mainMenu.AddItem(windowMenuItem);

        // Register the native Window menu so AppKit can manage the window list and update commands.
        // Callers that still add items register it afterwards, or AppKit's window list lands mid-menu.
        if (register)
            NSApplication.SharedApplication.WindowsMenu = windowMenu;
    }

}
