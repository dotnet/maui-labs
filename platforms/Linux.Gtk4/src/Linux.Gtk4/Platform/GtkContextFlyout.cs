using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

internal sealed class GtkContextFlyout : IDisposable
{
	const string ActionGroup = "maui-context";
	readonly Gtk.Widget _widget;
	readonly MenuFlyout _flyout;
	readonly Gtk.GestureClick _gesture;
	readonly List<Action> _releaseActions = [];
	readonly List<(string Action, IReadOnlyList<GtkKeyboardAccelerators.Accelerator> Accelerators)> _accelerators = [];
	Gtk.PopoverMenu? _popover;

	public GtkContextFlyout(Gtk.Widget widget, MenuFlyout flyout)
	{
		_widget = widget;
		_flyout = flyout;
		_gesture = Gtk.GestureClick.New();
		_gesture.SetButton(3);
		_gesture.OnPressed += OnPressed;
		_widget.AddController(_gesture);
	}

	void OnPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
	{
		if (!_widget.GetMapped() || _flyout.Count == 0)
			return;

		RemovePopover();
		_accelerators.Clear();
		using var group = Gio.SimpleActionGroup.New();
		using var menu = Gio.Menu.New();
		AddSections(menu, _flyout, group);
		if (menu.GetNItems() == 0)
			return;

		// Content mappers can remove native children (e.g. Border.MapContent).
		// Parent only while open, after the target is mapped and has a native surface.
		var popover = Gtk.PopoverMenu.NewFromModelFull(menu, Gtk.PopoverMenuFlags.Nested);
		_popover = popover;
		popover.SetHasArrow(false);
		popover.InsertActionGroup(ActionGroup, group);
		// The shortcuts a menu shows work while it is open.
		AddShortcuts(popover);
		popover.OnUnmap += OnPopoverUnmap;
		popover.SetParent(_widget);
		using var rect = new Gdk.Rectangle { X = (int)args.X, Y = (int)args.Y, Width = 1, Height = 1 };
		popover.SetPointingTo(rect);
		popover.Popup();
		// The innermost view with a context flyout handles the click, as on Windows and macOS.
		sender.SetState(Gtk.EventSequenceState.Claimed);
	}

	// Each submenu is a separate native that only gets its own controller's shortcuts, so the menu and
	// every submenu popover carry the full set. A key goes to the innermost open menu, so an item runs once.
	void AddShortcuts(Gtk.Widget widget)
	{
		if (widget is Gtk.Popover)
		{
			var shortcuts = Gtk.ShortcutController.New();
			foreach (var (action, accelerators) in _accelerators)
				GtkKeyboardAccelerators.AddShortcuts(shortcuts, action, accelerators);
			widget.AddController(shortcuts);
		}
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
			AddShortcuts(child);
	}

	void AddSections(Gio.Menu menu, IEnumerable<IMenuElement> items, Gio.SimpleActionGroup group)
	{
		var section = Gio.Menu.New();
		foreach (var element in items)
		{
			switch (element)
			{
				case MenuFlyoutSeparator when section.GetNItems() > 0:
					menu.AppendSection(null, section);
					section.Dispose();
					section = Gio.Menu.New();
					break;
				case MenuFlyoutSeparator:
					break;
				case MenuFlyoutSubItem subItem:
					using (var submenu = Gio.Menu.New())
					{
						AddSections(submenu, subItem, group);
						using var entry = Gio.MenuItem.NewSubmenu(subItem.Text ?? "", submenu);
						entry.SetDetailedAction(AddAction(group, subItem, activate: false));
						section.AppendItem(entry);
					}
					break;
				case MenuFlyoutItem item:
					var accelerators = GtkKeyboardAccelerators.Resolve(item);
					var action = AddAction(group, item, activate: true);
					using (var entry = Gio.MenuItem.New(item.Text ?? "", action))
					{
						GtkKeyboardAccelerators.SetLabel(entry, accelerators);
						section.AppendItem(entry);
					}
					_accelerators.Add((action, accelerators));
					break;
			}
		}
		if (section.GetNItems() > 0)
			menu.AppendSection(null, section);
		section.Dispose();
	}

	string AddAction(Gio.SimpleActionGroup group, MenuFlyoutItem item, bool activate)
	{
		var name = $"item{_releaseActions.Count}";
		var action = Gio.SimpleAction.New(name, null);
		action.SetEnabled(item.IsEnabled);
		GObject.SignalHandler<Gio.SimpleAction, Gio.SimpleAction.ActivateSignalArgs>? activated = null;
		if (activate)
		{
			activated = (_, _) =>
			{
				if (item.IsEnabled)
					((IMenuItemController)item).Activate();
				// A shortcut leaves the menu open, unlike a click on a row.
				_popover?.Popdown();
			};
			action.OnActivate += activated;
		}

		// Keep the row's sensitivity in sync while the menu is open.
		void UpdateEnabled() => action.SetEnabled(item.IsEnabled);
		void OnItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == MenuItem.IsEnabledProperty.PropertyName)
				UpdateEnabled();
		}
		void OnCanExecuteChanged(object? sender, EventArgs e) => UpdateEnabled();
		var command = item.Command;
		item.PropertyChanged += OnItemPropertyChanged;
		if (command != null)
			command.CanExecuteChanged += OnCanExecuteChanged;

		group.AddAction(action);
		_releaseActions.Add(() =>
		{
			item.PropertyChanged -= OnItemPropertyChanged;
			if (command != null)
				command.CanExecuteChanged -= OnCanExecuteChanged;
			if (activated != null)
				action.OnActivate -= activated;
			action.Dispose();
		});
		return $"{ActionGroup}.{name}";
	}

	void OnPopoverUnmap(Gtk.Widget sender, EventArgs args)
	{
		// GTK can hide the popover before dispatching the clicked row's action.
		GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			if (ReferenceEquals(_popover, sender))
				RemovePopover();
			return false;
		});
	}

	void RemovePopover()
	{
		if (_popover is not { } popover)
			return;

		_popover = null;
		popover.OnUnmap -= OnPopoverUnmap;
		if (popover.GetParent() != null)
		{
			popover.Popdown();
			popover.Unparent();
		}
		popover.InsertActionGroup(ActionGroup, null);
		popover.Dispose();
		foreach (var release in _releaseActions)
			release();
		_releaseActions.Clear();
	}

	public void Dispose()
	{
		_gesture.OnPressed -= OnPressed;
		_widget.RemoveController(_gesture);
		RemovePopover();
	}
}
