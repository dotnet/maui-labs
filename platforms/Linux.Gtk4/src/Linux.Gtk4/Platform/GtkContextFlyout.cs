using Microsoft.Maui;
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
		// fails. Register each against whichever popover in the tree owns it - and remember
		// which one, so its icon can wait for that specific popover rather than the whole menu
		// - falling back to a plain action row (rather than a silently empty one) if none do.
		var byOwner = new Dictionary<Gtk.PopoverMenu, List<MenuFlyoutItem>>();
		foreach (var (id, widget, item) in pendingCustomChildren)
		{
			var owner = _popovers.FirstOrDefault(p => p.AddChild(widget, id));
			if (owner == null)
			{
				DowngradeToPlainRow(item);
				continue;
			}
			if (!byOwner.TryGetValue(owner, out var items))
				byOwner[owner] = items = [];
			items.Add(item);
		}

		popover.SetHasArrow(false);
		popover.InsertActionGroup(ActionGroup, group);
		popover.OnUnmap += OnPopoverUnmap;
		popover.SetParent(_widget);
		using var rect = new Gdk.Rectangle { X = (int)args.X, Y = (int)args.Y, Width = 1, Height = 1 };
		popover.SetPointingTo(rect);
		popover.Popup();

		// Popup() doesn't itself yield, and the loader can decode a file-based icon
		// synchronously; starting a load inline here would run that decode before the main
		// loop gets a turn to show the popover's own first frame. Deferring to an idle lets
		// that frame draw first. A row inside a submenu the user hasn't opened yet isn't loaded
		// at all until that submenu actually maps, so a slow icon several levels deep can't
		// block anything the user can currently see either.
		if (byOwner.TryGetValue(popover, out var rootItems))
			ScheduleIconLoads(popover, rootItems);

		foreach (var nested in _popovers)
		{
			if (nested == popover || !byOwner.TryGetValue(nested, out var nestedItems))
				continue;
			var started = false;
			nested.OnMap += (_, _) =>
			{
				if (started)
					return;
				started = true;
				ScheduleIconLoads(nested, nestedItems);
			};
		}
	}

	void ScheduleIconLoads(Gtk.PopoverMenu popover, List<MenuFlyoutItem> items)
	{
		GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			foreach (var item in items)
				_ = LoadIconAsync(popover, item);
			return false;
		});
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

		// A native row's own GtkModelButton moves keyboard focus onto itself as soon as the
		// pointer enters it, so only one row is ever highlighted at a time whether the user is
		// hovering or arrow-navigating. This custom button sits outside that machinery, so
		// without this it could keep showing its own hover state while whatever row last had
		// real keyboard focus stays visibly focused too. Grabbing focus on enter reuses GTK's
		// own single-focus-widget-per-root mechanism to clear that other row instead of trying
		// to reach into widgets this class doesn't own.
		var hover = Gtk.EventControllerMotion.New();
		hover.OnEnter += (_, _) => button.GrabFocus();
		button.AddController(hover);

		// Grabbing focus above moves real keyboard focus off whatever row had it, but a native
		// GtkModelButton's highlight is driven by its own GTK_STATE_FLAG_SELECTED, which GTK's
		// internal popover keynav only clears when it moves selection between rows *it* manages
		// - it has no reason to touch that flag for a foreign widget gaining focus, so the old
		// row's SELECTED can otherwise survive invisibly alongside this one's real focus. This
		// button's own highlight stays exactly the native :focus/:hover CSS pair a flat button
		// already gets for free, so nothing extra is needed for it to lose that look in turn
		// once focus moves elsewhere.
		var focus = Gtk.EventControllerFocus.New();
		focus.OnEnter += (_, _) =>
		{
			if (_popover is { } popover)
				ClearSelectionStateFlags(popover);
		};
		button.AddController(focus);
		return (id, button, image);
	}

	static void ClearSelectionStateFlags(Gtk.Widget widget)
	{
		widget.UnsetStateFlags(Gtk.StateFlags.Selected);
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
			ClearSelectionStateFlags(child);
	}

	// Promoting or demoting a row replaces its widget outright (the model attribute change
	// means removing and re-inserting the whole entry), so if that row happened to hold
	// keyboard focus, focus would otherwise just drop. A custom row's widget is always
	// `slot.Button` - known directly - but a plain row is a native GtkModelButton this class
	// never keeps a reference to, so finding or re-finding one goes by matching its Label text
	// instead (assuming distinct row text, true of the gallery's own samples): walk down to a
	// Label with that text, then up to the nearest focusable ancestor, which is the row itself.
	static Gtk.Widget? FindFocusableAncestor(Gtk.Widget widget)
	{
		for (Gtk.Widget? w = widget; w != null; w = w.GetParent())
			if (w.GetFocusable())
				return w;
		return null;
	}

	static Gtk.Widget? FindRowByLabelText(Gtk.Widget root, string text)
	{
		for (var child = root.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (child is Gtk.Label label && label.GetLabel() == text)
				return FindFocusableAncestor(child);
			var found = FindRowByLabelText(child, text);
			if (found != null)
				return found;
		}
		return null;
	}

	bool RowHadFocus(RowSlot slot, MenuFlyoutItem item) =>
		slot.Button?.GetHasFocus()
			?? (_popover is { } popover && FindRowByLabelText(popover, item.Text ?? "") is { } row && row.GetHasFocus());

	void DowngradeToPlainRow(MenuFlyoutItem item, bool hadFocus = false)
	{
		if (!_slots.TryGetValue(item, out var slot))
			return;
		hadFocus |= RowHadFocus(slot, item);
		slot.Image = null;
		slot.Button = null;
		slot.Owner.Remove(slot.Index);
		using var entry = Gio.MenuItem.New(item.Text ?? "", null);
		entry.SetDetailedAction(slot.DetailedAction);
		slot.Owner.InsertItem(slot.Index, entry);

		if (hadFocus && _popover is { } popover)
			FindRowByLabelText(popover, item.Text ?? "")?.GrabFocus();
	}

	void OnIconImageSourceChanged(MenuFlyoutItem item)
	{
		if (_popover is not { } popover || !_slots.TryGetValue(item, out var slot))
			return;

		var hasIcon = item.IconImageSource is { IsEmpty: false };
		if (slot.Image == null && hasIcon)
		{
			// No icon yet: promote this row to a custom one so there's somewhere to load into.
			// GTK only accepts AddChild for an id once a "custom" entry referencing it already
			// exists in the model that popover is showing - it returns false if called before
			// that entry is inserted and true once it is (confirmed on GTK 4.20.4) - so the
			// model has to be updated first, and only then can the widget be attached. If
			// attaching still fails, put the plain row back rather than leaving an empty slot.
			var hadFocus = RowHadFocus(slot, item);
			var (id, button, image) = CreateCustomRow(item, slot.DetailedAction);
			slot.Owner.Remove(slot.Index);
			using (var entry = Gio.MenuItem.New(null, null))
			{
				entry.SetAttributeValue("custom", GLib.Variant.NewString(id));
				entry.SetDetailedAction(slot.DetailedAction);
				slot.Owner.InsertItem(slot.Index, entry);
			}

			if (!_popovers.Any(p => p.AddChild(button, id)))
			{
				DowngradeToPlainRow(item, hadFocus);
				return;
			}

			slot.Button = button;
			slot.Image = image;
			if (hadFocus)
				button.GrabFocus();
		}
		else if (slot.Image != null && !hasIcon)
		{
			// Had an icon, now cleared: fall back to the plain row.
			DowngradeToPlainRow(item);
			return;
		}

		_ = LoadIconAsync(popover, item);
	}

	// Keeps GtkImageSourceLoader itself untouched: a file or stream source still decodes
	// synchronously inside it, so that work is moved off the GTK thread here instead, via
	// Task.Run, rather than changing the shared loader. Gdk.Texture is immutable and safe to
	// construct off the main thread - verified in the container (no GLib/X11 cross-thread
	// warnings or crashes across every test and gallery run below) - so this is a real
	// off-thread decode, not just a deferral: even if the idle in OnPressed/ScheduleIconLoads
	// ran before the popover's first frame, the actual blocking work no longer runs on the
	// same thread as that frame's own painting. A font glyph renders via Cairo/Pango and stays
	// on this thread; a URI source already awaits real network I/O before its own decode.
	async Task LoadIconAsync(Gtk.PopoverMenu popover, MenuFlyoutItem item)
	{
		if (!_slots.TryGetValue(item, out var slot) || slot.Image is not { } image)
			return;

		slot.LoadCts?.Cancel();
		slot.LoadCts?.Dispose();
		var cts = new CancellationTokenSource();
		slot.LoadCts = cts;

		var source = item.IconImageSource;
		Gdk.Texture? texture;
		try
		{
			texture = source is IFileImageSource or IStreamImageSource
				? await Task.Run(() => GtkImageSourceLoader.LoadTextureAsync(source, cts.Token, _fontManager), cts.Token)
				: await GtkImageSourceLoader.LoadTextureAsync(source, cts.Token, _fontManager);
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

		// _popovers (not just the root _popover) stays current for exactly this session: it's
		// repopulated fresh in OnPressed and cleared in RemovePopover, so checking against it
		// still catches a load that outlived the whole context menu closing, but - unlike
		// comparing against the root alone - doesn't also reject every nested-submenu load.
		if (cts.IsCancellationRequested || !_popovers.Contains(popover) || !ReferenceEquals(slot.LoadCts, cts))
			return;

		GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			if (!cts.IsCancellationRequested && _popovers.Contains(popover) && ReferenceEquals(slot.LoadCts, cts))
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
