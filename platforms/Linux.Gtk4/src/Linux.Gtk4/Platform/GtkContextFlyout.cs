using System.Runtime.InteropServices;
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
	readonly List<(string Action, IReadOnlyList<GtkKeyboardAccelerators.Accelerator> Accelerators)> _accelerators = [];
	readonly List<Gio.Menu> _ownedMenus = [];
	readonly List<Gtk.PopoverMenu> _popovers = [];
	readonly Dictionary<MenuFlyoutItem, RowSlot> _slots = [];
	readonly HashSet<IntPtr> _instrumentedNativeRows = [];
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
	// RootOrdinal is this row's 0-based position among every row (plain or custom, counting a
	// submenu's own header but not its children) WITHIN ITS OWN MENU SCOPE (the root menu, or
	// one specific submenu's own menu - see MenuScope) - see FindRowByOrdinal. A nested
	// submenu's own rows are numbered independently from the root's, starting over at 0, so the
	// same ordinal number can legitimately occur in two different scopes at once; MenuScope is
	// what tells them apart.
	sealed class RowSlot
	{
		public required Gio.Menu Owner;
		public required int Index;
		public required string DetailedAction;
		public required int RootOrdinal;
		public required Gio.Menu MenuScope;
		public required IReadOnlyList<GtkKeyboardAccelerators.Accelerator> Accelerators;
		public Gtk.Button? Button;
		public Gtk.Image? Image;
		public CancellationTokenSource? LoadCts;
	}

	void OnPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
	{
		if (!_widget.GetMapped() || _flyout.Count == 0)
			return;

		RemovePopover();
		_accelerators.Clear();
		// Claim the sequence immediately: an outer view's own ContextFlyout (or any other
		// gesture competing for the same click) must not win arbitration while this builds.
		sender.SetState(Gtk.EventSequenceState.Claimed);

		var group = Gio.SimpleActionGroup.New();
		using var menu = Gio.Menu.New();
		var pendingCustomChildren = new List<(string Id, Gtk.Widget Widget, MenuFlyoutItem Item)>();
		var ordinal = 0;
		AddSections(menu, _flyout, group, pendingCustomChildren, ref ordinal);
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
		// showing only its own specific submenu's model - resolved via FindPopoverForScope,
		// the same lookup RowHadFocus/DowngradeToPlainRow/OnIconImageSourceChanged use, rather
		// than trying every popover's AddChild in turn (that happened to work because GTK only
		// accepts a "custom" id on the one popover whose model actually declares it, but doesn't
		// generalize to a plain row's own focus/ordinal lookups the way MenuScope does) -
		// falling back to a plain action row (rather than a silently empty one) if the popover
		// for a row's own scope somehow isn't found or still rejects it.
		var byOwner = new Dictionary<Gtk.PopoverMenu, List<MenuFlyoutItem>>();
		foreach (var (id, widget, item) in pendingCustomChildren)
		{
			var owner = _slots.TryGetValue(item, out var slot) ? FindPopoverForScope(slot.MenuScope) : null;
			if (owner == null || !owner.AddChild(widget, id))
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
		// The shortcuts a menu shows work while it is open.
		AddShortcuts(popover);
		popover.OnUnmap += OnPopoverUnmap;
		popover.SetParent(_widget);
		using var rect = new Gdk.Rectangle { X = (int)args.X, Y = (int)args.Y, Width = 1, Height = 1 };
		popover.SetPointingTo(rect);
		popover.Popup();

		// GTK builds a GtkModelButton per plain row from the model as soon as it's attached
		// (confirmed: present and focusable immediately, before this popover is even shown),
		// so every native row that exists right now can be instrumented up front; one created
		// later by a demotion is instrumented where that happens instead (see
		// DowngradeToPlainRow).
		InstrumentNativeRows(popover);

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

	// Each submenu is a separate native that only gets its own controller's shortcuts, so the menu and
	// every submenu popover carry the full set. A key goes to the innermost open menu, so an item runs once.
	// This walks the same widget tree CollectPopovers does, so a nested submenu popover discovered at popup
	// time (including one whose own custom icon children haven't been attached yet) still gets its controller.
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

	void AddSections(Gio.Menu menu, IEnumerable<IMenuElement> items, Gio.SimpleActionGroup group,
		List<(string Id, Gtk.Widget Widget, MenuFlyoutItem Item)> pendingCustomChildren, ref int ordinal)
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
					// entry are untested together), but its children do. Its own row order is a
					// separate, independent scope - a child's ordinal there isn't comparable to
					// the root's (the same ordinal NUMBER can occur in both at once); submenu
					// itself, passed down as the nested call's own "menu", is what tells those
					// two scopes apart - see MenuScope/FindPopoverForScope.
					var submenu = Gio.Menu.New();
					_ownedMenus.Add(submenu);
					var nestedOrdinal = 0;
					AddSections(submenu, subItem, group, pendingCustomChildren, ref nestedOrdinal);
					var detailedAction = AddAction(group, subItem, activate: false);
					using var entry = Gio.MenuItem.NewSubmenu(subItem.Text ?? "", submenu);
					entry.SetDetailedAction(detailedAction);
					section.AppendItem(entry);
					ordinal++; // the header itself still occupies one row position at this level
					break;
				}
				case MenuFlyoutItem item:
					AppendEntry(menu, section, item, group, pendingCustomChildren, ordinal++);
					break;
			}
		}
		if (section.GetNItems() > 0)
			menu.AppendSection(null, section);
	}

	void AppendEntry(Gio.Menu scope, Gio.Menu section, MenuFlyoutItem item, Gio.SimpleActionGroup group,
		List<(string Id, Gtk.Widget Widget, MenuFlyoutItem Item)> pendingCustomChildren, int ordinal)
	{
		var detailedAction = AddAction(group, item, activate: true);
		// A shortcut fires the action directly (by this detailed name, through the controllers
		// AddShortcuts attaches to the popover and every nested submenu popover), so it keeps
		// working across a later promotion/demotion: that only ever replaces the row's own
		// widget, never this action, and _accelerators is built once per OnPressed session.
		var accelerators = GtkKeyboardAccelerators.Resolve(item);
		_accelerators.Add((detailedAction, accelerators));
		var slot = new RowSlot
		{
			Owner = section,
			Index = section.GetNItems(),
			DetailedAction = detailedAction,
			RootOrdinal = ordinal,
			MenuScope = scope,
			Accelerators = accelerators,
		};
		_slots[item] = slot;

		if (item.IconImageSource is { IsEmpty: false })
		{
			var (id, button, image) = CreateCustomRow(item, detailedAction, accelerators);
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
			GtkKeyboardAccelerators.SetLabel(entry, accelerators);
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

	(string Id, Gtk.Button Button, Gtk.Image Image) CreateCustomRow(MenuFlyoutItem item, string detailedAction,
		IReadOnlyList<GtkKeyboardAccelerators.Accelerator> accelerators)
	{
		var id = $"maui-context-icon-{_customChildCounter++}";
		var image = Gtk.Image.New();
		image.SetPixelSize(20);

		var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
		box.Append(image);
		var label = Gtk.Label.New(item.Text ?? string.Empty);
		label.SetXalign(0);
		label.SetHexpand(true);
		label.SetHalign(Gtk.Align.Start);
		box.Append(label);

		// A native row's own accelerator shows as a dim, end-aligned Label with its own
		// "accelerator" CSS node name after the main text (confirmed on GTK 4.20.4: its resolved
		// foreground color has alpha 0.55, same RGB as the main label - GTK's own
		// "accelerator { color: alpha(currentColor, 0.55); }" rule, keyed to that element name).
		// GirCore has no public way to rename a plain Label's own CSS node to match that
		// selector, and the "custom" model attribute GtkKeyboardAccelerators.SetLabel uses for a
		// plain row doesn't apply to a "custom" row at all (GTK renders this row's own widget
		// verbatim) - so this reproduces the same look through widget Opacity instead, which
		// dims this Label's whole rendering by the same factor regardless of which CSS mechanism
		// produces it. AddCssClass is kept too, in case a theme also defines a ".accelerator"
		// class rule.
		if (accelerators.Count > 0)
		{
			// Accelerator.Name is the raw, parseable form ("<Control>r") the "accel" model
			// attribute and the shortcut itself use - GTK humanizes that into a display label
			// ("Ctrl+R") for a plain row internally when it renders the attribute; this needs
			// the same humanized form directly, since nothing does that conversion for it.
			var accelerator = accelerators[0];
			var accel = Gtk.Label.New(Gtk.Functions.AcceleratorGetLabel(accelerator.Keyval, accelerator.Modifiers));
			accel.AddCssClass("accelerator");
			accel.SetOpacity(0.55);
			accel.SetHexpand(true);
			accel.SetHalign(Gtk.Align.End);
			box.Append(accel);
		}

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

		// See OnRowFocused: keeps this row's own visual selection in sync with real focus the
		// same way every native row's own controller (added in InstrumentNativeRows) does.
		var focus = Gtk.EventControllerFocus.New();
		focus.OnEnter += (_, _) => OnRowFocused(button);
		button.AddController(focus);
		return (id, button, image);
	}

	// A row gaining real keyboard focus - whether a custom button grabbing it on hover above, a
	// native row regaining it after this class calls GrabFocus() directly (promotion/demotion
	// restoring focus, below), or GTK's own keynav moving it there - should be the only row shown
	// highlighted. GTK_STATE_FLAG_SELECTED is what actually drives a native GtkModelButton's
	// highlight, and GTK's internal popover keynav only ever sets or clears it itself when *it*
	// moves selection between rows it manages: a focus change this class drives directly (a
	// custom row's own hover-driven grab, or GrabFocus() called programmatically on a
	// newly-restored native row) doesn't go through that code path, so without this, a row could
	// regain real focus while still showing as unselected, or a previously-selected row could be
	// left selected after focus moves elsewhere. Clearing everyone and then (re)selecting just
	// this row keeps both directions - and custom-to-native and native-to-custom transitions -
	// consistent regardless of why focus moved.
	void OnRowFocused(Gtk.Widget row)
	{
		if (_popover is not { } popover)
			return;
		ClearSelectionStateFlags(popover);
		row.SetStateFlags(Gtk.StateFlags.Selected, false);
	}

	static void ClearSelectionStateFlags(Gtk.Widget widget)
	{
		widget.UnsetStateFlags(Gtk.StateFlags.Selected);
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
			ClearSelectionStateFlags(child);
	}

	// Attaches OnRowFocused to every native row (and this class's own custom rows, harmlessly -
	// they already have their own identical controller) not already instrumented this session,
	// so a native row regaining focus - including one this class just recreated and is about to
	// GrabFocus() itself, in DowngradeToPlainRow - re-selects correctly rather than just sitting
	// there focused-but-unselected. _instrumentedNativeRows is keyed by native handle rather than
	// re-walking to check for an existing controller, and is cleared with the rest of the
	// popover's state in RemovePopover so a later session's widgets (new allocations can reuse a
	// freed handle) are never mistaken for already-instrumented ones.
	void InstrumentNativeRows(Gtk.Widget root)
	{
		for (var child = root.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			// Capture this iteration's widget by value: `child` itself is the for-loop's one
			// shared variable, so a closure capturing it directly would see whatever it last
			// advanced to (null, once the loop ends) instead of this particular row.
			var row = child;
			if (IsRow(row) && _instrumentedNativeRows.Add(row.Handle.DangerousGetHandle()))
			{
				var focus = Gtk.EventControllerFocus.New();
				focus.OnEnter += (_, _) => OnRowFocused(row);
				row.AddController(focus);
			}
			InstrumentNativeRows(row);
		}
	}

	// Promoting or demoting a row replaces its widget outright (the model attribute change
	// means removing and re-inserting the whole entry), so if that row happened to hold
	// keyboard focus, focus would otherwise just drop. A custom row's widget is always
	// `slot.Button` - known directly - but a plain row is a native GtkModelButton this class
	// never keeps a reference to, so finding or re-finding one has to go by something other than
	// identity. Its Label text won't do - two rows can share it, matching the wrong one - and
	// neither does its action: a native row built straight from the Gio.MenuModel doesn't expose
	// one through the public GtkActionable action-name property at all (confirmed empirically:
	// GTK_IS_ACTIONABLE is true for it, but gtk_actionable_get_action_name still returns an empty
	// string - it's wired to its action some other, private way). What's left, and what's
	// actually stable, is `slot.RootOrdinal`: this row's 0-based position among every row in its
	// OWN menu scope (slot.MenuScope - the root menu, or one specific submenu's own menu), which
	// FindRowByOrdinal re-locates the same way regardless of what any row is labelled or
	// currently showing as. A root-level row and a row inside a submenu can validly share the
	// same ordinal NUMBER at once (each scope starts counting from 0 independently - see
	// AddSections), so this has to be searched within the one popover that actually shows
	// slot.MenuScope (FindPopoverForScope), not always the root: searching the root popover for
	// a submenu row's own ordinal would, at best, find nothing and, at worst, silently match an
	// unrelated root row that happens to share the same number.
	static Gtk.Widget? FindRowByOrdinal(Gtk.Widget root, int ordinal)
	{
		var index = 0;
		return FindRowByOrdinal(root, ordinal, ref index);
	}

	static Gtk.Widget? FindRowByOrdinal(Gtk.Widget root, int ordinal, ref int index)
	{
		for (var child = root.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			// A nested submenu's own rows have their own, separate ordinal scope (see
			// AddSections) - they're never part of this walk; look them up by starting from
			// their own popover (FindPopoverForScope) instead.
			if (child is Gtk.PopoverMenu)
				continue;
			if (IsRow(child))
			{
				if (index == ordinal)
					return child;
				index++;
			}
			var found = FindRowByOrdinal(child, ordinal, ref index);
			if (found != null)
				return found;
		}
		return null;
	}

	// A row is either this class's own custom child (a Gtk.Button GirCore recognizes directly)
	// or a native GtkModelButton, which has no GirCore-typed wrapper to pattern-match - its
	// native GType name is the only way to recognize one.
	static bool IsRow(Gtk.Widget widget) => widget is Gtk.Button || TypeName(widget) == "GtkModelButton";

	static string TypeName(Gtk.Widget widget) =>
		Marshal.PtrToStringUTF8(g_type_name_from_instance(widget.Handle.DangerousGetHandle())) ?? "";

	[DllImport("libgobject-2.0.so.0")]
	static extern IntPtr g_type_name_from_instance(IntPtr instance);

	// Resolves a row's own menu scope (the root menu, or one specific submenu's own menu - see
	// RowSlot.MenuScope) to whichever popover in this session is CURRENTLY showing it.
	// PopoverMenuFlags.Nested builds one child GtkPopoverMenu per submenu up front, and each
	// one's own GetMenuModel() reports back the exact same underlying GMenuModel it was built
	// from (confirmed on GTK 4.20.4), so this never has to guess from widget-tree order which
	// popover an auto-created nested one corresponds to. Comparing by native handle rather than
	// by C# reference: GirCore doesn't intern a wrapper by handle past that original wrapper's
	// own lifetime, and slot.MenuScope can outlive the "using var menu"/"using var submenu" that
	// first created it (OnPressed's own disposes when it returns, well before a later
	// IconImageSource change on an already-open popover calls this) - a later GetMenuModel() call
	// for the very same native model then returns a different managed wrapper instance, which
	// ReferenceEquals would wrongly treat as a non-match despite it being the same object GTK-side.
	Gtk.PopoverMenu? FindPopoverForScope(Gio.Menu scope)
	{
		var scopeHandle = scope.Handle.DangerousGetHandle();
		return _popovers.FirstOrDefault(p => p.GetMenuModel()?.Handle.DangerousGetHandle() == scopeHandle);
	}

	bool RowHadFocus(RowSlot slot) =>
		slot.Button?.GetHasFocus()
			?? (FindPopoverForScope(slot.MenuScope) is { } popover
				&& FindRowByOrdinal(popover, slot.RootOrdinal) is { } row
				&& row.GetHasFocus());

	void DowngradeToPlainRow(MenuFlyoutItem item, bool hadFocus = false)
	{
		if (!_slots.TryGetValue(item, out var slot))
			return;
		hadFocus |= RowHadFocus(slot);
		slot.Image = null;
		slot.Button = null;
		slot.Owner.Remove(slot.Index);
		using var entry = Gio.MenuItem.New(item.Text ?? "", null);
		entry.SetDetailedAction(slot.DetailedAction);
		GtkKeyboardAccelerators.SetLabel(entry, slot.Accelerators);
		slot.Owner.InsertItem(slot.Index, entry);

		if (_popover is not { } popover)
			return;
		// The newly (re)created native row needs its own OnRowFocused controller before
		// GrabFocus() below can rely on it to mark the row selected again.
		InstrumentNativeRows(popover);
		if (hadFocus && FindPopoverForScope(slot.MenuScope) is { } owningPopover)
			FindRowByOrdinal(owningPopover, slot.RootOrdinal)?.GrabFocus();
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
			var hadFocus = RowHadFocus(slot);
			var (id, button, image) = CreateCustomRow(item, slot.DetailedAction, slot.Accelerators);
			slot.Owner.Remove(slot.Index);
			using (var entry = Gio.MenuItem.New(null, null))
			{
				entry.SetAttributeValue("custom", GLib.Variant.NewString(id));
				entry.SetDetailedAction(slot.DetailedAction);
				slot.Owner.InsertItem(slot.Index, entry);
			}

			var owner = FindPopoverForScope(slot.MenuScope);
			if (owner == null || !owner.AddChild(button, id))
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

	// Keeps GtkImageSourceLoader itself untouched: a file or stream source (or a UriImageSource
	// pointing at a file: URI, which the loader resolves the exact same way as a file source
	// once it recognizes the scheme) still decodes synchronously inside it, so that work is
	// moved off the GTK thread here instead, via Task.Run, rather than changing the shared
	// loader. Gdk.Texture is immutable and safe to construct off the main thread - verified in
	// the container (no GLib/X11 cross-thread warnings or crashes across every test and gallery
	// run below) - so this is a real off-thread decode, not just a deferral: even if the idle in
	// OnPressed/ScheduleIconLoads ran before the popover's first frame, the actual blocking work
	// no longer runs on the same thread as that frame's own painting. A font glyph renders via
	// Cairo/Pango and stays on this thread; a non-file URI already awaits real network I/O
	// before its own (comparatively small, already-in-memory) decode.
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
			texture = DecodesSynchronously(source)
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

	// A UriImageSource whose Uri is a file: URI goes down GtkImageSourceLoader's own file-path
	// branch (Gdk.Texture.NewFromFilename, no network I/O) - the same synchronous decode as an
	// IFileImageSource, not the awaited HttpClient download a non-file URI gets. The concrete
	// Controls UriImageSource also happens to implement IStreamImageSource unconditionally (for
	// an unrelated reason), so IUriImageSource has to be checked - and its own Uri.IsFile
	// decided - before falling through to the generic File/Stream check, the same priority
	// order GtkImageSourceLoader's own type switch uses; otherwise every UriImageSource,
	// including a plain http(s) one that already awaits real network I/O, would match here too.
	static bool DecodesSynchronously(IImageSource? source) => source switch
	{
		IUriImageSource uriSource => uriSource.Uri is { IsFile: true },
		IFileImageSource or IStreamImageSource => true,
		_ => false,
	};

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
				// A shortcut leaves the menu open, unlike a click on a row.
				_popover?.Popdown();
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
		// Native widget handles can be reused by a later allocation; without clearing this, a
		// brand-new row in the next popover session could be mistaken for one already
		// instrumented and skip getting its own OnRowFocused controller.
		_instrumentedNativeRows.Clear();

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
