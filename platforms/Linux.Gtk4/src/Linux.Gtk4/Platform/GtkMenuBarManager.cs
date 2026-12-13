using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

/// <summary>
/// Builds a GTK4 PopoverMenuBar from MAUI MenuBarItem/MenuFlyoutItem collections.
/// Wires Gio.SimpleAction objects on the window's action group so menu items are clickable.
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
		// Containers that declare their own menu keep it; otherwise use the visible page's menu.
		while (page is NavigationPage or FlyoutPage or TabbedPage && page.MenuBarItems.Count == 0)
		{
			page = page switch
			{
				NavigationPage navigation => navigation.CurrentPage,
				FlyoutPage flyout => flyout.Detail,
				TabbedPage tabbed => tabbed.CurrentPage,
				_ => page
			};
		}
		if (page != null && PageOwners.TryGetValue(page, out var previous))
			Disconnect(previous.Window);
		Disconnect(window);
		if (page != null && window.GetChild() is WindowRootViewContainer root)
		{
			var subscription = new MenuSubscription(window, root, page);
			Subscriptions.Add(window, subscription);
			PageOwners.Add(page, subscription);
			subscription.Rebuild();
		}
	}

	internal static void Disconnect(Gtk.Window window)
	{
		if (Subscriptions.TryGetValue(window, out var subscription))
		{
			Subscriptions.Remove(window);
			subscription.Dispose();
		}
	}

	sealed class MenuSubscription(Gtk.Window window, WindowRootViewContainer root, Page page) : IDisposable
	{
		readonly HashSet<INotifyPropertyChanged> _items = new();
		readonly HashSet<INotifyCollectionChanged> _collections = new();
		readonly List<(Gio.SimpleAction Action, MenuBarItem Menu, MenuFlyoutItem Item)> _actions = new();
		Gtk.PopoverMenuBar? _menuBar;
		bool _queued;
		bool _enabledQueued;
		bool _disposed;
		int _revision;
		public Gtk.Window Window => window;

		public void Rebuild()
		{
			Unsubscribe();
			_actions.Clear();
			ObserveCollection(page.MenuBarItems);
			var revision = ++_revision;
			var actionGroup = Gio.SimpleActionGroup.New();
			var menuModel = Gio.Menu.New();
			int actionIndex = 0;

			foreach (var menuBarItem in page.MenuBarItems)
			{
				ObserveItem(menuBarItem);
				var submenu = Gio.Menu.New();
				Gio.Menu? currentSection = null;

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
						var actionName = $"item{actionIndex++}";
						var action = Gio.SimpleAction.New(actionName, null);
						action.SetEnabled(menuBarItem.IsEnabled && flyoutItem.IsEnabled);

						action.OnActivate += (_, _) =>
						{
							if (!_disposed && revision == _revision && menuBarItem.IsEnabled && flyoutItem.IsEnabled)
								((IMenuItemController)flyoutItem).Activate();
						};

						actionGroup.AddAction(action);
						_actions.Add((action, menuBarItem, flyoutItem));
						var target = currentSection ?? submenu;
						target.Append(flyoutItem.Text, $"{ActionPrefix}.{actionName}");
					}
				}

				if (currentSection != null && currentSection.GetNItems() > 0)
					submenu.AppendSection(null, currentSection);

				menuModel.AppendSubmenu(menuBarItem.Text, submenu);
			}

			window.InsertActionGroup(ActionPrefix, actionGroup);
			if (page.MenuBarItems.Count == 0)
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
			if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(MenuFlyoutItem.Text))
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
				}
				return false;
			});
		}

		void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
		{
			// Old actions must not target removed items while the idle rebuild is pending.
			_revision++;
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
				if (item is MenuBarItem menu)
				{
					menu.ChildAdded -= OnChildrenChanged;
					menu.ChildRemoved -= OnChildrenChanged;
				}
			}
			foreach (var collection in _collections)
				collection.CollectionChanged -= OnCollectionChanged;
			_items.Clear();
			_collections.Clear();
		}

		public void Dispose()
		{
			_disposed = true;
			Unsubscribe();
			_actions.Clear();
			PageOwners.Remove(page);
			window.InsertActionGroup(ActionPrefix, null);
			root.ClearMenuBar();
			_menuBar = null;
		}
	}
}
