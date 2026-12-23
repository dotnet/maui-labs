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
	readonly List<(string Id, Gtk.Widget Widget)> _customChildren = [];
	readonly Dictionary<MenuFlyoutItem, Gtk.Image> _iconImages = [];
	int _customChildCounter;
	Gtk.PopoverMenu? _popover;
	CancellationTokenSource? _openCts;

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

	async void OnPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
	{
		if (!_widget.GetMapped() || _flyout.Count == 0)
			return;

		RemovePopover();
		var cts = new CancellationTokenSource();
		_openCts = cts;

		// Load every item's icon before building the model: a GtkPopoverMenu row's custom
		// child is measured once, when the popover first shows, so an icon added to it later
		// (e.g. via a model mutation after Popup()) has no row space reserved for it.
		var icons = await LoadIconsAsync(_flyout, cts.Token);
		if (cts.IsCancellationRequested || !_widget.GetMapped())
			return;

		var group = Gio.SimpleActionGroup.New();
		using var menu = Gio.Menu.New();
		AddSections(menu, _flyout, group, icons);
		if (menu.GetNItems() == 0)
		{
			group.Dispose();
			return;
		}

		// Content mappers can remove native children (e.g. Border.MapContent).
		// Parent only while open, after the target is mapped and has a native surface.
		var popover = Gtk.PopoverMenu.NewFromModelFull(menu, Gtk.PopoverMenuFlags.Nested);
		_popover = popover;
		foreach (var (id, widget) in _customChildren)
			popover.AddChild(widget, id);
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

	async Task<Dictionary<MenuFlyoutItem, Gdk.Texture>> LoadIconsAsync(IEnumerable<IMenuElement> items, CancellationToken cancellationToken)
	{
		var pending = new List<(MenuFlyoutItem Item, Task<Gdk.Texture?> Load)>();
		void Collect(IEnumerable<IMenuElement> elements)
		{
			foreach (var element in elements)
			{
				if (element is not MenuFlyoutItem item)
					continue;
				if (item is not MenuFlyoutSubItem && item.IconImageSource is { IsEmpty: false })
					pending.Add((item, GtkImageSourceLoader.LoadTextureAsync(item.IconImageSource, cancellationToken, _fontManager)));
				if (item is MenuFlyoutSubItem subItem)
					Collect(subItem);
			}
		}
		Collect(items);

		var result = new Dictionary<MenuFlyoutItem, Gdk.Texture>();
		foreach (var (item, load) in pending)
		{
			if (await load is { } texture)
				result[item] = texture;
		}
		return result;
	}

	void AddSections(Gio.Menu menu, IEnumerable<IMenuElement> items, Gio.SimpleActionGroup group, Dictionary<MenuFlyoutItem, Gdk.Texture> icons)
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
					// Submenu rows don't get the custom icon treatment below (out of scope: GTK's
					// "custom" attribute and a "submenu" link on the same entry are untested together).
					using (var submenu = Gio.Menu.New())
					{
						AddSections(submenu, subItem, group, icons);
						using var entry = Gio.MenuItem.NewSubmenu(subItem.Text ?? "", submenu);
						entry.SetDetailedAction(AddAction(group, subItem, activate: false));
						section.AppendItem(entry);
					}
					break;
				}
				case MenuFlyoutItem item:
					AppendEntry(section, item, group, icons);
					break;
			}
		}
		if (section.GetNItems() > 0)
			menu.AppendSection(null, section);
	}

	void AppendEntry(Gio.Menu section, MenuFlyoutItem item, Gio.SimpleActionGroup group, Dictionary<MenuFlyoutItem, Gdk.Texture> icons)
	{
		// GTK's PopoverMenu theme hides a plain row icon attribute (it follows the GNOME HIG
		// "no icons in app menus" convention), so a row with one is rendered as a custom child:
		// a small Image + Label box, matching the IconImageSource the toolbar's own buttons show.
		if (item.IconImageSource is { IsEmpty: false })
		{
			var id = $"maui-context-icon-{_customChildCounter++}";
			var image = Gtk.Image.New();
			image.SetPixelSize(20);
			icons.TryGetValue(item, out var texture);
			if (texture != null)
				image.SetFromPaintable(texture);
			_iconImages[item] = image;

			var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
			box.Append(image);
			box.Append(Gtk.Label.New(item.Text ?? string.Empty));
			_customChildren.Add((id, box));

			var detailedAction = AddAction(group, item, activate: true, box);
			using var entry = Gio.MenuItem.New(null, null);
			entry.SetAttributeValue("custom", GLib.Variant.NewString(id));
			entry.SetDetailedAction(detailedAction);
			section.AppendItem(entry);
		}
		else
		{
			var detailedAction = AddAction(group, item, activate: true);
			using var entry = Gio.MenuItem.New(item.Text ?? "", null);
			entry.SetDetailedAction(detailedAction);
			section.AppendItem(entry);
		}

		// Live-update the icon if it changes while this same popover instance is open: the
		// row stays a custom child only when it already had one when the popover was built.
		void OnIconChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == MenuItem.IconImageSourceProperty.PropertyName)
				_ = ReplaceIconAsync(item);
		}
		item.PropertyChanged += OnIconChanged;
		_releaseActions.Add(() => item.PropertyChanged -= OnIconChanged);
	}

	async Task ReplaceIconAsync(MenuFlyoutItem item)
	{
		var cts = _openCts;
		if (cts == null || !_iconImages.TryGetValue(item, out var image))
			return;

		var texture = await GtkImageSourceLoader.LoadTextureAsync(item.IconImageSource, cts.Token, _fontManager);
		if (cts.IsCancellationRequested || !ReferenceEquals(_openCts, cts))
			return;

		GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			if (!cts.IsCancellationRequested && ReferenceEquals(_openCts, cts))
				image.SetFromPaintable(texture);
			return false;
		});
	}

	string AddAction(Gio.SimpleActionGroup group, MenuFlyoutItem item, bool activate, Gtk.Widget? customChild = null)
	{
		var name = $"item{_releaseActions.Count}";
		var action = Gio.SimpleAction.New(name, null);
		action.SetEnabled(item.IsEnabled);
		// GTK dims a plain row from its bound action's enabled state automatically, but can't
		// reach into a custom child's own content to do the same, so that child's sensitivity
		// is driven explicitly here too.
		customChild?.SetSensitive(item.IsEnabled);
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
		void UpdateEnabled()
		{
			action.SetEnabled(item.IsEnabled);
			customChild?.SetSensitive(item.IsEnabled);
		}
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
		_openCts?.Cancel();
		_openCts?.Dispose();
		_openCts = null;
		_iconImages.Clear();
		_customChildren.Clear();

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
