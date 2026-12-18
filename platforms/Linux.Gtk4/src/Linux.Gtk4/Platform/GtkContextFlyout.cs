using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

internal sealed class GtkContextFlyout : IDisposable
{
	const string ActionGroup = "maui-context";
	readonly Gtk.Widget _widget;
	readonly MenuFlyout _flyout;
	readonly Gtk.GestureClick _gesture;
	readonly List<Action> _releaseActions = [];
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
		popover.OnUnmap += OnPopoverUnmap;
		popover.SetParent(_widget);
		using var rect = new Gdk.Rectangle { X = (int)args.X, Y = (int)args.Y, Width = 1, Height = 1 };
		popover.SetPointingTo(rect);
		popover.Popup();
		// The innermost view with a context flyout handles the click, as on Windows and macOS.
		sender.SetState(Gtk.EventSequenceState.Claimed);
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
					section.Append(item.Text ?? "", AddAction(group, item, activate: true));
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
