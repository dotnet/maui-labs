using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

/// <summary>
/// Builds a GTK4 PopoverMenuBar from MAUI MenuBarItem/MenuFlyoutItem collections.
/// Wires Gio.SimpleAction objects on the window's action group so menu items are clickable, and
/// KeyboardAccelerators as GTK shortcuts that activate the same actions.
/// </summary>
public static class GtkMenuBarManager
{
	private const string ActionPrefix = "menu";
	private static readonly ConditionalWeakTable<Gtk.Window, MenuSubscription> Subscriptions = new();
	private static readonly ConditionalWeakTable<Page, MenuSubscription> PageOwners = new();

	/// <summary>
	/// Applies menu bar and toolbar items from a page to a GTK window.
	/// Menu bar is added to the WindowRootViewContainer; toolbar buttons go into the nav bar.
	/// </summary>
	public static void ApplyToWindow(Gtk.Window window, Page? page)
	{
		var containers = new List<Page>();
		Attach(window, ResolveVisible(page, containers), page, containers);
	}

	/// <summary>
	/// Applies the menu after a NavigationPage's stack changed. Navigation inside the window's page tree
	/// re-resolves the visible page from the root, so a NavigationPage in a hidden tab or detail cannot
	/// replace the menu that is on screen.
	/// </summary>
	internal static void ApplyForNavigation(Gtk.Window window, NavigationPage navigation, Page? topPage)
	{
		var root = navigation.Window?.Page;
		if (root == null || !IsWithin(navigation, root))
		{
			ApplyToWindow(window, topPage);
			return;
		}
		var containers = new List<Page>();
		var page = ResolveVisible(root, containers, navigation, topPage);
		if (containers.Contains(navigation))
			Attach(window, page, root, containers);
	}

	static void Attach(Gtk.Window window, Page? page, Page? rootPage, List<Page> containers)
	{
		if (page != null && PageOwners.TryGetValue(page, out var previous))
			Disconnect(previous.Window);
		Disconnect(window);
		if (page != null && rootPage != null && window.GetChild() is WindowRootViewContainer root)
		{
			var subscription = new MenuSubscription(window, root, page, rootPage, containers);
			Subscriptions.Add(window, subscription);
			PageOwners.Add(page, subscription);
			subscription.Rebuild();
		}
	}

	// Containers that declare their own menu keep it; otherwise use the visible page's menu.
	// A Shell always contributes its own menu and the current page adds to it, as on Windows and Mac Catalyst.
	// The navigation override supplies the new top page while a push or pop is still in progress.
	static Page? ResolveVisible(Page? page, List<Page> containers, NavigationPage? navigation = null, Page? navigationTop = null)
	{
		while (IsContainer(page) && (page is Shell || page!.MenuBarItems.Count == 0))
		{
			containers.Add(page);
			if (page is Shell { CurrentPage: null })
				break;
			page = page switch
			{
				Shell shell => shell.CurrentPage,
				NavigationPage current when ReferenceEquals(current, navigation) => navigationTop,
				NavigationPage current => current.CurrentPage,
				FlyoutPage flyout => flyout.Detail,
				TabbedPage tabbed => tabbed.CurrentPage,
				_ => null
			};
		}
		return page;
	}

	static bool IsContainer(Page? page) => page is NavigationPage or FlyoutPage or TabbedPage or Shell;

	static bool IsWithin(Element element, Page root)
	{
		for (Element? current = element; current != null; current = current.Parent)
		{
			if (ReferenceEquals(current, root))
				return true;
		}
		return false;
	}

	internal static void Disconnect(Gtk.Window window)
	{
		if (Subscriptions.TryGetValue(window, out var subscription))
		{
			Subscriptions.Remove(window);
			subscription.Dispose();
		}
	}

	sealed class MenuSubscription(Gtk.Window window, WindowRootViewContainer root, Page page, Page rootPage, List<Page> containers) : IDisposable
	{
		readonly HashSet<INotifyPropertyChanged> _items = new();
		readonly HashSet<INotifyCollectionChanged> _collections = new();
		readonly HashSet<INotifyCollectionChanged> _containerCollections = new();
		readonly List<List<MenuBarItem>> _headings = new();
		readonly List<(Gio.SimpleAction Action, MenuBarItem Menu, MenuFlyoutItem Item)> _actions = new();
		readonly HashSet<Shell> _shells = new();
		readonly HashSet<ShellSection> _sections = new();
		Gtk.PopoverMenuBar? _menuBar;
		Gtk.ShortcutController? _shortcuts;
		bool _queued;
		bool _enabledQueued;
		bool _reapplyQueued;
		bool _disposed;
		int _revision;
		public Gtk.Window Window => window;

		public void Rebuild()
		{
			Unsubscribe();
			_actions.Clear();
			_headings.Clear();
			foreach (var container in containers)
				ObserveContainer(container);
			var menus = CollectMenus();
			var revision = ++_revision;
			var actionGroup = Gio.SimpleActionGroup.New();
			var menuModel = Gio.Menu.New();
			var shortcuts = Gtk.ShortcutController.New();
			// Open menus are separate natives; without this the controller ignores keys sent to them.
			shortcuts.SetPropagationLimit(Gtk.PropagationLimit.None);
			int actionIndex = 0;

			// GTK would show two top-level submenus with the same title, so Shell and page menus that share
			// a title (e.g. File) coalesce into one, like on macOS.
			foreach (var group in menus.GroupBy(menu => menu.Text ?? string.Empty, StringComparer.OrdinalIgnoreCase))
			{
				var sources = group.ToList();
				_headings.Add(sources);
				var submenu = Gio.Menu.New();
				Gio.Menu? currentSection = null;

				foreach (var menuBarItem in sources)
				{
					ObserveItem(menuBarItem);
					if (menuBarItem.Count > 0 && (submenu.GetNItems() > 0 || currentSection?.GetNItems() > 0))
					{
						if (currentSection != null && currentSection.GetNItems() > 0)
							submenu.AppendSection(null, currentSection);
						currentSection = Gio.Menu.New();
					}

					foreach (var element in menuBarItem)
					{
						if (element is MenuFlyoutSeparator)
						{
							if (currentSection != null && currentSection.GetNItems() > 0)
								submenu.AppendSection(null, currentSection);
							currentSection = Gio.Menu.New();
							continue;
						}

						if (element is MenuFlyoutItem flyoutItem)
						{
							ObserveItem(flyoutItem);
							var accelerators = GtkKeyboardAccelerators.Resolve(flyoutItem);
							foreach (var accelerator in flyoutItem.KeyboardAccelerators)
								ObserveItem(accelerator);
							var actionName = $"item{actionIndex++}";
							var action = Gio.SimpleAction.New(actionName, null);
							action.SetEnabled(menuBarItem.IsEnabled && flyoutItem.IsEnabled);

							action.OnActivate += (_, _) =>
							{
								if (!_disposed && revision == _revision && menuBarItem.IsEnabled && flyoutItem.IsEnabled)
								{
									((IMenuItemController)flyoutItem).Activate();
									// A shortcut runs the action without the row click that dismisses the open menu.
									ClosePopovers(_menuBar);
								}
							};

							actionGroup.AddAction(action);
							_actions.Add((action, menuBarItem, flyoutItem));
							var target = currentSection ?? submenu;
							using var entry = Gio.MenuItem.New(flyoutItem.Text, $"{ActionPrefix}.{actionName}");
							GtkKeyboardAccelerators.SetLabel(entry, accelerators);
							target.AppendItem(entry);
							GtkKeyboardAccelerators.AddShortcuts(shortcuts, $"{ActionPrefix}.{actionName}", accelerators);
						}
					}
				}

				if (currentSection != null && currentSection.GetNItems() > 0)
					submenu.AppendSection(null, currentSection);

				menuModel.AppendSubmenu(sources[0].Text, submenu);
			}

			window.InsertActionGroup(ActionPrefix, actionGroup);
			RemoveShortcuts();
			_shortcuts = shortcuts;
			window.AddController(shortcuts);
			if (menus.Count == 0)
			{
				root.ClearMenuBar();
				_menuBar = null;
			}
			else if (_menuBar == null)
			{
				_menuBar = Gtk.PopoverMenuBar.NewFromModel(menuModel);
				root.SetMenuBar(_menuBar);
			}
			else
			{
				_menuBar.SetMenuModel(menuModel);
			}
			UpdateHeadingSensitivity();
		}

		static void ClosePopovers(Gtk.Widget? widget)
		{
			for (var child = widget?.GetFirstChild(); child != null; child = child.GetNextSibling())
			{
				if (child is Gtk.Popover popover)
					popover.Popdown();
				ClosePopovers(child);
			}
		}

		// GTK binds only the heading label from the model, so a disabled MenuBarItem needs its
		// native heading widget made insensitive to stop it from opening on click or hover.
		void UpdateHeadingSensitivity()
		{
			var heading = _menuBar?.GetFirstChild();
			foreach (var sources in _headings)
			{
				if (heading == null)
					break;
				heading.SetSensitive(sources.Any(menuBarItem => menuBarItem.IsEnabled));
				heading = heading.GetNextSibling();
			}
		}

		// The visible page's menus, after the Shell's own, ordered by priority like the Windows and Mac Catalyst menu bars.
		List<MenuBarItem> CollectMenus()
		{
			var sources = new List<Page>();
			if (containers.OfType<Shell>().FirstOrDefault() is { } shell)
				sources.Add(shell);
			if (!sources.Contains(page))
				sources.Add(page);
			var menus = new List<MenuBarItem>();
			foreach (var source in sources)
			{
				ObserveCollection(source.MenuBarItems);
				menus.AddRange(source.MenuBarItems);
			}
			return menus.OrderBy(menu => menu.Priority).ToList();
		}

		void RemoveShortcuts()
		{
			if (_shortcuts != null)
			{
				window.RemoveController(_shortcuts);
				_shortcuts = null;
			}
		}

		void ObserveContainer(Page container)
		{
			if (container is Shell shell && _shells.Add(shell))
				shell.Navigated += OnShellNavigated;
			// Pushing and popping inside the current section doesn't raise Shell.Navigated.
			if ((container as Shell)?.CurrentItem?.CurrentItem is { } section && _sections.Add(section))
				((IShellSectionController)section).NavigationRequested += OnSectionNavigationRequested;
			if (_items.Add(container))
				container.PropertyChanged += OnContainerPropertyChanged;
			// A container that gains its own menu takes over from the visible page.
			if (container.MenuBarItems is INotifyCollectionChanged menus && _containerCollections.Add(menus))
				menus.CollectionChanged += OnContainerMenusChanged;
		}

		void OnContainerMenusChanged(object? sender, NotifyCollectionChangedEventArgs args) => QueueReapply();

		// Shell pages and tabs navigate without touching a property the container raises.
		void OnShellNavigated(object? sender, ShellNavigatedEventArgs args) => QueueReapply();

		void OnSectionNavigationRequested(object? sender, NavigationRequestedEventArgs args) => QueueReapply();

		// Tab switches and detail swaps change the visible page; NavigationPage stacks are handled by
		// NavigationPageHandler, which knows the new top page before CurrentPage is updated.
		void OnContainerPropertyChanged(object? sender, PropertyChangedEventArgs args)
		{
			if (sender is TabbedPage && args.PropertyName == nameof(TabbedPage.CurrentPage)
				|| sender is FlyoutPage && args.PropertyName == nameof(FlyoutPage.Detail))
				QueueReapply();
		}

		void QueueReapply()
		{
			if (_reapplyQueued || _disposed)
				return;
			_reapplyQueued = true;
			GLib.Functions.IdleAdd(0, () =>
			{
				_reapplyQueued = false;
				if (!_disposed)
					ApplyToWindow(window, rootPage);
				return false;
			});
		}

		void ObserveItem(INotifyPropertyChanged item)
		{
			if (_items.Add(item))
			{
				item.PropertyChanged += OnPropertyChanged;
				if (item is MenuBarItem menu)
				{
					menu.ChildAdded += OnChildrenChanged;
					menu.ChildRemoved += OnChildrenChanged;
				}
			}
		}

		void ObserveCollection(object collection)
		{
			if (collection is INotifyCollectionChanged observable && _collections.Add(observable))
				observable.CollectionChanged += OnCollectionChanged;
		}

		void OnPropertyChanged(object? sender, PropertyChangedEventArgs args)
		{
			if (string.IsNullOrEmpty(args.PropertyName)
				|| args.PropertyName is nameof(MenuFlyoutItem.Text) or nameof(MenuFlyoutItem.KeyboardAccelerators)
					or nameof(KeyboardAccelerator.Key) or nameof(KeyboardAccelerator.Modifiers) or nameof(MenuBarItem.Priority))
				QueueRebuild();
			else if (args.PropertyName == nameof(MenuFlyoutItem.IsEnabled))
				QueueEnabledUpdate();
		}

		// Updating actions in place keeps an open menu open; replacing the model would close it.
		void QueueEnabledUpdate()
		{
			if (_enabledQueued || _disposed)
				return;
			_enabledQueued = true;
			GLib.Functions.IdleAdd(0, () =>
			{
				_enabledQueued = false;
				if (!_disposed)
				{
					foreach (var (action, menu, item) in _actions)
						action.SetEnabled(menu.IsEnabled && item.IsEnabled);
					UpdateHeadingSensitivity();
				}
				return false;
			});
		}

		void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
		{
			// Old actions must not target removed items while the idle rebuild is pending.
			_revision++;
			// A container whose own menu is cleared falls back to its visible page's menu.
			if (IsContainer(page) && page.MenuBarItems.Count == 0)
				QueueReapply();
			else
				QueueRebuild();
		}

		void OnChildrenChanged(object? sender, ElementEventArgs args)
		{
			_revision++;
			QueueRebuild();
		}

		void QueueRebuild()
		{
			if (_queued || _disposed)
				return;
			_queued = true;
			// Activation can change several labels. Wait until GTK has finished that signal.
			GLib.Functions.IdleAdd(0, () =>
			{
				_queued = false;
				if (!_disposed)
					Rebuild();
				return false;
			});
		}

		void Unsubscribe()
		{
			foreach (var item in _items)
			{
				item.PropertyChanged -= OnPropertyChanged;
				if (item is Page container)
					container.PropertyChanged -= OnContainerPropertyChanged;
				if (item is MenuBarItem menu)
				{
					menu.ChildAdded -= OnChildrenChanged;
					menu.ChildRemoved -= OnChildrenChanged;
				}
			}
			foreach (var collection in _collections)
				collection.CollectionChanged -= OnCollectionChanged;
			foreach (var collection in _containerCollections)
				collection.CollectionChanged -= OnContainerMenusChanged;
			foreach (var shell in _shells)
				shell.Navigated -= OnShellNavigated;
			foreach (var section in _sections)
				((IShellSectionController)section).NavigationRequested -= OnSectionNavigationRequested;
			_shells.Clear();
			_sections.Clear();
			_containerCollections.Clear();
			_items.Clear();
			_collections.Clear();
		}

		public void Dispose()
		{
			_disposed = true;
			Unsubscribe();
			_actions.Clear();
			PageOwners.Remove(page);
			RemoveShortcuts();
			window.InsertActionGroup(ActionPrefix, null);
			root.ClearMenuBar();
			_menuBar = null;
		}
	}
}
