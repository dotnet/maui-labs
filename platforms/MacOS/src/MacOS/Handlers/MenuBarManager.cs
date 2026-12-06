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
    static readonly Lazy<NSBundle> _menuResources = new(() =>
    {
        var path = NSBundle.MainBundle.PathForResource("MauiMenuBar", "bundle")
            ?? throw new InvalidOperationException("The MauiMenuBar.bundle localization resources are missing.");
        return NSBundle.FromPath(path)
            ?? throw new InvalidOperationException($"Cannot load menu localization bundle '{path}'.");
    });

    static string Localize(string key) =>
        NSBundle.MainBundle.GetLocalizedString(key,
            _menuResources.Value.GetLocalizedString(key, key, "MenuBar"), "MauiMenuBar");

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
        UpdateMenuBar(items, mergeDefaults: true);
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
                Observe(item.KeyboardAccelerators);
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

    static void UpdateMenuBar(IList<MenuBarItem>? menuBarItems, bool mergeDefaults)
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

        // Add custom menus from the active Shell and page.
        var customTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (menuBarItems != null)
        {
            foreach (var menuBarItem in menuBarItems)
            {
                var nsMenuItem = new NSMenuItem(menuBarItem.Text ?? string.Empty)
                {
                    Enabled = menuBarItem.IsEnabled,
                };
                var submenu = MauiMenuBuilder.Create(menuBarItem.Text, menuBarItem);
                bool isEdit = IsNamed(menuBarItem.Text, "Edit", Localize("Edit"));
                bool isWindow = IsNamed(menuBarItem.Text, "Window", Localize("Window"));
                if (mergeDefaults && _options.IncludeDefaultMenus &&
                    (isEdit && _options.IncludeDefaultEditMenu || isWindow && _options.IncludeDefaultWindowMenu))
                {
                    if (isEdit) AddDefaultEditMenu(mainMenu);
                    else AddDefaultWindowMenu(mainMenu);
                    var standardItem = mainMenu.ItemAt((nint)mainMenu.Count - 1)!;
                    mainMenu.RemoveItem(standardItem);
                    var standard = standardItem.Submenu!;
                    if (submenu.Count > 0) standard.AddItem(NSMenuItem.SeparatorItem);
                    foreach (var child in submenu.Items.ToArray())
                    {
                        submenu.RemoveItem(child);
                        standard.AddItem(child);
                    }
                    submenu = standard;
                }

                nsMenuItem.Submenu = submenu;
                mainMenu.AddItem(nsMenuItem);
                if (isWindow)
                    NSApplication.SharedApplication.WindowsMenu = submenu;
                if (menuBarItem.Text != null)
                    customTitles.Add(menuBarItem.Text);
            }

        }

        // Re-append default Edit/Window menus unless overridden by custom items
        if (_options.IncludeDefaultMenus)
        {
            if (_options.IncludeDefaultEditMenu &&
                !customTitles.Contains("Edit") && !customTitles.Contains(Localize("Edit")))
                AddDefaultEditMenu(mainMenu);

            if (_options.IncludeDefaultWindowMenu &&
                !customTitles.Contains("Window") && !customTitles.Contains(Localize("Window")))
                AddDefaultWindowMenu(mainMenu);
        }
        if (mergeDefaults && menuBarItems != null)
        {
            var app = mainMenu.ItemAt(0)!;
            var custom = mainMenu.Items.Skip(1).ToList();
            var fileIndex = custom.FindIndex(item => IsNamed(item.Title, "File"));
            if (fileIndex >= 0 && custom[fileIndex].Submenu is { } fileMenu &&
                !fileMenu.Items.Any(item => item.Action?.Name == "performClose:"))
                fileMenu.AddItem(new NSMenuItem("Close", new ObjCRuntime.Selector("performClose:"), "w"));
            var edit = custom.FirstOrDefault(item => IsNamed(item.Title, "Edit", Localize("Edit")));
            var window = custom.FirstOrDefault(item => IsNamed(item.Title, "Window", Localize("Window")));
            if (edit != null && fileIndex >= 0)
            {
                custom.Remove(edit);
                custom.Insert(custom.FindIndex(item => IsNamed(item.Title, "File")) + 1, edit);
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

    static void AddDefaultWindowMenu(NSMenu mainMenu)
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
        NSApplication.SharedApplication.WindowsMenu = windowMenu;
    }

}
