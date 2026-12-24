using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

internal sealed class GtkContextFlyout : IDisposable
{
	const string ActionGroup = "maui-context";
	readonly Gtk.Widget _widget;
	readonly MenuFlyout _flyout;
	readonly Gtk.GestureClick _gesture;
	readonly IGtkFontManager? _fontManager;
	readonly List<Action> _releaseActions = [];
	readonly List<Gio.Menu> _ownedMenus = [];
	readonly List<Gtk.PopoverMenu> _popovers = [];
	readonly Dictionary<MenuFlyoutItem, RowSlot> _slots = [];
	int _customChildCounter;
	Gtk.PopoverMenu? _popover;

	public GtkContextFlyout(Gtk.Widget widget, MenuFlyout flyout, IGtkFontManager? fontManager)
	{
		_widget = widget;
		_flyout = flyout;
		_fontManager = fontManager;
		_gesture = Gtk.GestureClick.New();
		_gesture.SetButton(3);
		_gesture.OnPressed += OnPressed;
		_widget.AddController(_gesture);
	}

	// Where a row lives, so a later IconImageSource change (while this same popover instance
	// is open) can swap it between a plain action row and a custom icon row in place: a
	// GMenuItem's attributes are a snapshot taken when it's appended, so changing one means
	// removing and re-inserting the whole entry at the same spot in its own (section or
	// submenu) menu. Button/Image are non-null only while the row is currently a custom child.
	sealed class RowSlot
	{
		public required Gio.Menu Owner;
		public required int Index;
		public required string DetailedAction;
		public Gtk.Button? Button;
		public Gtk.Image? Image;
		public CancellationTokenSource? LoadCts;
	}

	void OnPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
	{
		if (!_widget.GetMapped() || _flyout.Count == 0)
			return;

		RemovePopover();
		// Claim the sequence immediately: an outer view's own ContextFlyout (or any other
		// gesture competing for the same click) must not win arbitration while this builds.
		sender.SetState(Gtk.EventSequenceState.Claimed);

		var group = Gio.SimpleActionGroup.New();
		using var menu = Gio.Menu.New();
		var pendingCustomChildren = new List<(string Id, Gtk.Widget Widget, MenuFlyoutItem Item)>();
		AddSections(menu, _flyout, group, pendingCustomChildren);
		if (menu.GetNItems() == 0)
		{
			group.Dispose();
			return;
		}

		// Content mappers can remove native children (e.g. Border.MapContent).
		// Parent only while open, after the target is mapped and has a native surface.
		var popover = Gtk.PopoverMenu.NewFromModelFull(menu, Gtk.PopoverMenuFlags.Nested);
		_popover = popover;
		_popovers.Add(popover);
		CollectPopovers(popover, _popovers);

		// A Nested popover creates one child GtkPopoverMenu per submenu level up front, each
		// only accepting the custom children whose "custom" attribute belongs to its own
		// model; AddChild on the wrong one (e.g. the root, for a child inside a submenu)
		// fails. Register each against whichever popover in the tree owns it, and fall back to
		// a plain action row - rather than a silently empty one - if none of them do.
		foreach (var (id, widget, item) in pendingCustomChildren)
		{
			if (!_popovers.Any(p => p.AddChild(widget, id)))
				DowngradeToPlainRow(item);
		}

		popover.SetHasArrow(false);
		popover.InsertActionGroup(ActionGroup, group);
		popover.OnUnmap += OnPopoverUnmap;
		popover.SetParent(_widget);
		using var rect = new Gdk.Rectangle { X = (int)args.X, Y = (int)args.Y, Width = 1, Height = 1 };
		popover.SetPointingTo(rect);
		popover.Popup();

		// Icons load independently of showing the menu and of each other: a slow (or failing)
		// file/URI icon must neither delay the popover nor hold up any other row's icon, and a
		// row inside a submenu the user hasn't opened yet shouldn't be waited on at all.
		foreach (var item in pendingCustomChildren.Select(c => c.Item))
			_ = LoadIconAsync(popover, item);
	}

	void AddSections(Gio.Menu menu, IEnumerable<IMenuElement> items, Gio.SimpleActionGroup group,
		List<(string Id, Gtk.Widget Widget, MenuFlyoutItem Item)> pendingCustomChildren)
	{
		var section = Gio.Menu.New();
		_ownedMenus.Add(section);
		foreach (var element in items)
		{
			switch (element)
			{
				case MenuFlyoutSeparator when section.GetNItems() > 0:
					menu.AppendSection(null, section);
					section = Gio.Menu.New();
					_ownedMenus.Add(section);
					break;
				case MenuFlyoutSeparator:
					break;
				case MenuFlyoutSubItem subItem:
				{
					// The submenu's own header row doesn't get the custom icon treatment below
					// (out of scope: GTK's "custom" attribute and a "submenu" link on the same
					// entry are untested together), but its children do.
					var submenu = Gio.Menu.New();
					_ownedMenus.Add(submenu);
					AddSections(submenu, subItem, group, pendingCustomChildren);
					var detailedAction = AddAction(group, subItem, activate: false);
					using var entry = Gio.MenuItem.NewSubmenu(subItem.Text ?? "", submenu);
					entry.SetDetailedAction(detailedAction);
					section.AppendItem(entry);
					break;
				}
				case MenuFlyoutItem item:
					AppendEntry(section, item, group, pendingCustomChildren);
					break;
			}
		}
		if (section.GetNItems() > 0)
			menu.AppendSection(null, section);
	}

	void AppendEntry(Gio.Menu section, MenuFlyoutItem item, Gio.SimpleActionGroup group,
		List<(string Id, Gtk.Widget Widget, MenuFlyoutItem Item)> pendingCustomChildren)
	{
		var detailedAction = AddAction(group, item, activate: true);
		var slot = new RowSlot { Owner = section, Index = section.GetNItems(), DetailedAction = detailedAction };
		_slots[item] = slot;

		if (item.IconImageSource is { IsEmpty: false })
		{
			var (id, button, image) = CreateCustomRow(item, detailedAction);
			slot.Button = button;
			slot.Image = image;
			using var entry = Gio.MenuItem.New(null, null);
			entry.SetAttributeValue("custom", GLib.Variant.NewString(id));
			entry.SetDetailedAction(detailedAction);
			section.AppendItem(entry);
			pendingCustomChildren.Add((id, button, item));
		}
		else
		{
			using var entry = Gio.MenuItem.New(item.Text ?? "", null);
			entry.SetDetailedAction(detailedAction);
			section.AppendItem(entry);
		}

		// Live-update the icon if it changes while this same popover instance is open:
		// promotes a plain row to a custom one, demotes it back, or just refreshes the image.
		void OnIconChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == MenuItem.IconImageSourceProperty.PropertyName)
				OnIconImageSourceChanged(item);
		}
		item.PropertyChanged += OnIconChanged;
		_releaseActions.Add(() => item.PropertyChanged -= OnIconChanged);
	}

	(string Id, Gtk.Button Button, Gtk.Image Image) CreateCustomRow(MenuFlyoutItem item, string detailedAction)
	{
		var id = $"maui-context-icon-{_customChildCounter++}";
		var image = Gtk.Image.New();
		image.SetPixelSize(20);

		var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
		box.Append(image);
		var label = Gtk.Label.New(item.Text ?? string.Empty);
		label.SetXalign(0);
		box.Append(label);

		// GTK's PopoverMenu theme hides a plain row's icon attribute entirely (its internal
		// GtkImage stays un-realized, following the GNOME HIG convention against icons in app
		// menus), so an icon-bearing row needs its own fully interactive widget rather than
		// relying on that attribute: a real, focusable, menu-styled button, action-routed the
		// same way a plain row is (so IsEnabled/CanExecute keep applying automatically and
		// pointer/keyboard activation both work), that closes the popover once activated.
		var button = Gtk.Button.New();
		button.AddCssClass("flat");
		button.SetHexpand(true);
		button.SetChild(box);
		button.SetDetailedActionName(detailedAction);
		button.AccessibleRole = Gtk.AccessibleRole.MenuItem;
		if (GtkAccessibilityExtensions.SupportsPropertyUpdates)
			button.SetAccessibleText(Gtk.AccessibleProperty.Label, item.Text);
		button.OnClicked += (_, _) => _popover?.Popdown();
		return (id, button, image);
	}

	void DowngradeToPlainRow(MenuFlyoutItem item)
	{
		if (!_slots.TryGetValue(item, out var slot) || slot.Button == null)
			return;
		slot.Image = null;
		slot.Button = null;
		slot.Owner.Remove(slot.Index);
		using var entry = Gio.MenuItem.New(item.Text ?? "", null);
		entry.SetDetailedAction(slot.DetailedAction);
		slot.Owner.InsertItem(slot.Index, entry);
	}

	void OnIconImageSourceChanged(MenuFlyoutItem item)
	{
		if (_popover is not { } popover || !_slots.TryGetValue(item, out var slot))
			return;

		var hasIcon = item.IconImageSource is { IsEmpty: false };
		if (slot.Image == null && hasIcon)
		{
			// No icon yet: promote this row to a custom one so there's somewhere to load into.
			var (id, button, image) = CreateCustomRow(item, slot.DetailedAction);
			if (!_popovers.Any(p => p.AddChild(button, id)))
				return;
			slot.Button = button;
			slot.Image = image;
			slot.Owner.Remove(slot.Index);
			using var entry = Gio.MenuItem.New(null, null);
			entry.SetAttributeValue("custom", GLib.Variant.NewString(id));
			entry.SetDetailedAction(slot.DetailedAction);
			slot.Owner.InsertItem(slot.Index, entry);
		}
		else if (slot.Image != null && !hasIcon)
		{
			// Had an icon, now cleared: fall back to the plain row.
			DowngradeToPlainRow(item);
			return;
		}

		_ = LoadIconAsync(popover, item);
	}

	async Task LoadIconAsync(Gtk.PopoverMenu popover, MenuFlyoutItem item)
	{
		if (!_slots.TryGetValue(item, out var slot) || slot.Image is not { } image)
			return;

		slot.LoadCts?.Cancel();
		slot.LoadCts?.Dispose();
		var cts = new CancellationTokenSource();
		slot.LoadCts = cts;

		Gdk.Texture? texture;
		try
		{
			texture = await GtkImageSourceLoader.LoadTextureAsync(item.IconImageSource, cts.Token, _fontManager);
		}
		catch (OperationCanceledException)
		{
			return;
		}
		catch
		{
			// A bad source (e.g. a 404 URI) shows the row without an icon rather than losing
			// the whole menu; the row stays fully usable (text, action, keyboard/pointer).
			texture = null;
		}

		if (cts.IsCancellationRequested || !ReferenceEquals(_popover, popover) || !ReferenceEquals(slot.LoadCts, cts))
			return;

		GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			if (!cts.IsCancellationRequested && ReferenceEquals(_popover, popover) && ReferenceEquals(slot.LoadCts, cts))
				image.SetFromPaintable(texture);
			return false;
		});
	}

	static void CollectPopovers(Gtk.Widget widget, List<Gtk.PopoverMenu> popovers)
	{
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (child is Gtk.PopoverMenu nested)
				popovers.Add(nested);
			CollectPopovers(child, popovers);
		}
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

		// Keep the row's sensitivity in sync while the menu is open. A row's own enabled state
		// is action-routed (both the native row and our custom button track it automatically),
		// so there's nothing extra to drive here for a custom row.
		void OnItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == MenuItem.IsEnabledProperty.PropertyName)
				action.SetEnabled(item.IsEnabled);
		}
		void OnCanExecuteChanged(object? sender, EventArgs e) => action.SetEnabled(item.IsEnabled);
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
		foreach (var slot in _slots.Values)
		{
			slot.LoadCts?.Cancel();
			slot.LoadCts?.Dispose();
		}
		_slots.Clear();
		_popovers.Clear();

		if (_popover is { } popover)
		{
			_popover = null;
			popover.OnUnmap -= OnPopoverUnmap;
			if (popover.GetParent() != null)
			{
				popover.Popdown();
				popover.Unparent();
			}
			popover.InsertActionGroup(ActionGroup, null);
			popover.Dispose();
		}

		foreach (var release in _releaseActions)
			release();
		_releaseActions.Clear();

		foreach (var owned in _ownedMenus)
			owned.Dispose();
		_ownedMenus.Clear();
	}

	public void Dispose()
	{
		_gesture.OnPressed -= OnPressed;
		_widget.RemoveController(_gesture);
		RemovePopover();
	}
}
