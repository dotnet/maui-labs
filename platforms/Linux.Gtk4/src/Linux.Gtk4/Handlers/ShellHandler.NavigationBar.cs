using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// Shell navigation bar: back button, title or TitleView, and toolbar items for the
/// presented page. State comes from Shell's own <see cref="Toolbar"/> (the cross-platform
/// ShellToolbar), supplemented with the effective <see cref="BackButtonBehavior"/>.
/// </summary>
public partial class ShellHandler
{
	const string BackIconName = "go-previous-symbolic";
	const string BackLabel = "Back";
	const string DrawerToggleIconName = "open-menu-symbolic";
	const string DrawerToggleLabel = "Open navigation";

	Gtk.Box? _navBar;
	Gtk.Separator? _navBarSeparator;
	Gtk.Button? _backButton;
	Gtk.Button? _drawerToggleButton;
	Gtk.Box? _titleHost;
	Gtk.Label? _titleLabel;
	Gtk.Box? _toolbarItemsBox;
	Gtk.MenuButton? _overflowButton;
	Gtk.Box? _overflowBox;
	Gtk.EventControllerKey? _backKeyController;
	Gtk.GestureClick? _backMouseGesture;

	Toolbar? _observedToolbar;
	Page? _observedPage;
	BackButtonBehavior? _observedBehavior;
	ICommand? _observedBackCommand;
	INotifyCollectionChanged? _observedPageToolbarItems;
	readonly List<ToolbarItem> _observedToolbarItems = new();
	readonly List<Gtk.Widget> _registeredNavBarElements = new();
	NavigationBarAppearanceObserver? _appearanceObserver;
	readonly List<(ToolbarItem Item, Gtk.Button Button)> _toolbarItemButtons = new();
	List<object?>? _toolbarItemsSignature;
	Shell? _appearanceShell;
	Element? _appearancePivot;

	bool _navBarConnected;
	bool _navBarRefreshQueued;
	int _navBarGeneration;
	Gtk.Widget? _titleViewWidget;
	(ImageSource? Icon, string? Text)? _backContentKey;
	CancellationTokenSource? _backIconCts;
	CancellationTokenSource? _drawerToggleIconCts;
	CancellationTokenSource? _toolbarIconsCts;
	ImageSource? _drawerToggleIconSource;
	bool _drawerToggleIconInitialized;

	Gtk.Box CreateNavigationBarArea(Gtk.Notebook notebook)
	{
		var content = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		content.SetVexpand(true);
		content.SetHexpand(true);

		_navBar = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
		_navBar.SetName("maui-shell-nav-bar");
		_navBar.AddCssClass("maui-shell-nav-bar");
		_navBar.SetVisible(false);
		// MAUI layout panels expand vertically; keep that from propagating so the bar keeps its own height.
		_navBar.SetVexpand(false);

		// Opens and closes the Flyout behavior's flyout, like the hamburger button on the other platforms.
		_drawerToggleButton = Gtk.Button.NewFromIconName(DrawerToggleIconName);
		_drawerToggleButton.AddCssClass("flat");
		_drawerToggleButton.SetVisible(false);
		_drawerToggleButton.SetValign(Gtk.Align.Center);
		_drawerToggleButton.SetTooltipText(DrawerToggleLabel);
		if (GtkAccessibilityExtensions.SupportsPropertyUpdates)
			_drawerToggleButton.SetAccessibleText(Gtk.AccessibleProperty.Label, DrawerToggleLabel);
		_navBar.Append(_drawerToggleButton);

		_backButton = Gtk.Button.New();
		_backButton.AddCssClass("flat");
		_backButton.SetVisible(false);
		_backButton.SetValign(Gtk.Align.Center);
		_backButton.SetTooltipText(BackLabel);
		_backButton.OnClicked += OnBackButtonClicked;
		SetBackButtonContent(null, null);
		_navBar.Append(_backButton);

		_titleHost = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
		_titleHost.SetHexpand(true);
		_titleHost.SetVexpand(false);
		_titleHost.SetValign(Gtk.Align.Fill);
		_titleLabel = Gtk.Label.New(string.Empty);
		_titleLabel.SetValign(Gtk.Align.Center);
		_titleLabel.SetXalign(0);
		_titleLabel.SetHexpand(true);
		_titleLabel.SetEllipsize(Pango.EllipsizeMode.End);
		_titleLabel.SetSingleLineMode(true);
		_titleHost.Append(_titleLabel);
		_navBar.Append(_titleHost);

		_toolbarItemsBox = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
		_toolbarItemsBox.SetValign(Gtk.Align.Center);
		_navBar.Append(_toolbarItemsBox);

		_overflowBox = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		var overflowPopover = Gtk.Popover.New();
		overflowPopover.SetChild(_overflowBox);
		_overflowButton = Gtk.MenuButton.New();
		_overflowButton.SetIconName("view-more-symbolic");
		_overflowButton.AddCssClass("flat");
		_overflowButton.SetValign(Gtk.Align.Center);
		_overflowButton.SetTooltipText("More options");
		_overflowButton.SetPopover(overflowPopover);
		_overflowButton.SetVisible(false);
		_navBar.Append(_overflowButton);

		content.Append(_navBar);

		_navBarSeparator = Gtk.Separator.New(Gtk.Orientation.Horizontal);
		_navBarSeparator.SetVisible(false);
		content.Append(_navBarSeparator);

		content.Append(notebook);
		return content;
	}

	void ConnectNavigationBar(Gtk.Box platformView)
	{
		_navBarConnected = true;
		_navBarGeneration++;
		UpdateCss(_navBar, "padding: 4px 8px; min-height: 38px;", "NavBarLayout");
		UpdateCss(_titleLabel, "font-weight: bold;", "NavBarTitleFont");
		if (_drawerToggleButton != null)
			_drawerToggleButton.OnClicked += OnDrawerToggleClicked;

		_backKeyController = Gtk.EventControllerKey.New();
		_backKeyController.OnKeyPressed += OnBackKeyPressed;
		platformView.AddController(_backKeyController);

		// Mouse "back" side button (X1 is button 8 on X11/Wayland).
		_backMouseGesture = Gtk.GestureClick.New();
		_backMouseGesture.SetButton(8);
		// Capture, so child gestures that accept any button cannot swallow it.
		_backMouseGesture.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		_backMouseGesture.OnPressed += OnBackMousePressed;
		platformView.AddController(_backMouseGesture);

		RefreshNavigationBar();
	}

	void DisconnectNavigationBar(Gtk.Box platformView)
	{
		_navBarConnected = false;
		_navBarGeneration++;
		_navBarRefreshQueued = false;
		ObserveNavigationState(null, null, null);
		if (_drawerToggleButton != null)
			_drawerToggleButton.OnClicked -= OnDrawerToggleClicked;

		CancelAndDispose(ref _drawerToggleIconCts);
		_drawerToggleIconSource = null;
		_drawerToggleIconInitialized = false;
		if (_backKeyController != null)
		{
			_backKeyController.OnKeyPressed -= OnBackKeyPressed;
			platformView.RemoveController(_backKeyController);
			_backKeyController = null;
		}
		if (_backMouseGesture != null)
		{
			_backMouseGesture.OnPressed -= OnBackMousePressed;
			platformView.RemoveController(_backMouseGesture);
			_backMouseGesture = null;
		}

		CancelAndDispose(ref _backIconCts);
		CancelAndDispose(ref _toolbarIconsCts);
		UnregisterNativeElements(_registeredNavBarElements);
		DetachTitleView();
		ClearToolbarItems();
		_backContentKey = null;
		SetBackButtonContent(null, null);
		_navBar?.SetVisible(false);
		_navBarSeparator?.SetVisible(false);
	}

	/// <summary>Coalesces navigation bar updates into one render on the next main-loop iteration.</summary>
	void ScheduleNavigationBarRefresh()
	{
		if (!_navBarConnected || _navBarRefreshQueued)
			return;

		_navBarRefreshQueued = true;
		var generation = _navBarGeneration;
		GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			if (generation != _navBarGeneration || !_navBarRefreshQueued)
				return false;
			_navBarRefreshQueued = false;
			RefreshNavigationBar();
			return false;
		});
	}

	void RefreshNavigationBar()
	{
		_navBarRefreshQueued = false;
		var shell = VirtualView;
		if (!_navBarConnected || shell == null || _navBar == null)
			return;

		var toolbar = ((IToolbarElement)shell).Toolbar as Toolbar;
		var page = shell.CurrentPage;
		ObserveNavigationState(toolbar, page, GetEffectiveBackButtonBehavior(shell, page));

		UnregisterNativeElements(_registeredNavBarElements);

		var isVisible = toolbar?.IsVisible == true;
		_navBar.SetVisible(isVisible);
		_navBarSeparator?.SetVisible(isVisible);
		RegisterNativeElement(shell, _navBar, "ShellNavBar", _registeredNavBarElements);

		UpdateBarColors(toolbar);
		UpdateBackButton(toolbar, page);
		UpdateDrawerToggle(toolbar);
		UpdateTitle(toolbar, page);
		UpdateToolbarItems(toolbar);
	}

	static BackButtonBehavior? GetEffectiveBackButtonBehavior(Shell shell, Page? page) =>
		(page == null ? null : Shell.GetBackButtonBehavior(page)) ?? Shell.GetBackButtonBehavior(shell);

	void ObserveNavigationState(Toolbar? toolbar, Page? page, BackButtonBehavior? behavior)
	{
		ObserveAppearance(_navBarConnected ? VirtualView : null, VirtualView?.CurrentItem?.CurrentItem);

		if (!ReferenceEquals(_observedToolbar, toolbar))
		{
			if (_observedToolbar != null)
				_observedToolbar.PropertyChanged -= OnNavigationStateChanged;
			_observedToolbar = toolbar;
			if (_observedToolbar != null)
				_observedToolbar.PropertyChanged += OnNavigationStateChanged;
		}

		if (!ReferenceEquals(_observedPage, page))
		{
			if (_observedPage != null)
				_observedPage.PropertyChanged -= OnObservedPagePropertyChanged;
			if (_observedPageToolbarItems != null)
				_observedPageToolbarItems.CollectionChanged -= OnToolbarItemsCollectionChanged;
			_observedPage = page;
			_observedPageToolbarItems = page?.ToolbarItems as INotifyCollectionChanged;
			if (_observedPage != null)
				_observedPage.PropertyChanged += OnObservedPagePropertyChanged;
			if (_observedPageToolbarItems != null)
				_observedPageToolbarItems.CollectionChanged += OnToolbarItemsCollectionChanged;
		}

		if (!ReferenceEquals(_observedBehavior, behavior))
		{
			if (_observedBehavior != null)
				_observedBehavior.PropertyChanged -= OnNavigationStateChanged;
			_observedBehavior = behavior;
			if (_observedBehavior != null)
				_observedBehavior.PropertyChanged += OnNavigationStateChanged;
		}

		var command = behavior?.Command;
		if (!ReferenceEquals(_observedBackCommand, command))
		{
			if (_observedBackCommand != null)
				_observedBackCommand.CanExecuteChanged -= OnBackCommandCanExecuteChanged;
			_observedBackCommand = command;
			if (_observedBackCommand != null)
				_observedBackCommand.CanExecuteChanged += OnBackCommandCanExecuteChanged;
		}

		var items = toolbar?.ToolbarItems?.ToList() ?? [];
		if (!items.SequenceEqual(_observedToolbarItems))
		{
			foreach (var item in _observedToolbarItems)
				item.PropertyChanged -= OnNavigationStateChanged;
			_observedToolbarItems.Clear();
			_observedToolbarItems.AddRange(items);
			foreach (var item in _observedToolbarItems)
				item.PropertyChanged += OnNavigationStateChanged;
		}
	}

	void OnNavigationStateChanged(object? sender, PropertyChangedEventArgs e) => ScheduleNavigationBarRefresh();

	/// <summary>
	/// Shell only copies Shell-level appearance (BackgroundColor, TitleColor, ...) onto its Toolbar
	/// for pivots that have a registered observer; the bar then picks it up from the Toolbar.
	/// </summary>
	void ObserveAppearance(Shell? shell, Element? pivot)
	{
		if (ReferenceEquals(_appearanceShell, shell) && ReferenceEquals(_appearancePivot, pivot))
			return;
		_appearanceObserver ??= new NavigationBarAppearanceObserver(this);
		if (_appearanceShell != null)
			((IShellController)_appearanceShell).RemoveAppearanceObserver(_appearanceObserver);
		_appearanceShell = shell;
		_appearancePivot = pivot;
		if (shell != null && pivot != null)
		{
			// Shell reports the pivot's current appearance as soon as the observer is added.
			((IShellController)shell).AddAppearanceObserver(_appearanceObserver, pivot);
		}
		else
		{
			_appearanceShell = null;
			UpdateTabBarAppearance(null);
			UpdateFlyoutBackdrop(null);
		}
	}

	void OnObservedShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		// Shell-level values apply to every page that does not set its own; ShellToolbar may not
		// raise a change for them (for example a new BackButtonBehavior with the same visibility).
		if (e.PropertyName == Shell.BackButtonBehaviorProperty.PropertyName
			|| e.PropertyName == Shell.TitleViewProperty.PropertyName
			|| e.PropertyName == Shell.NavBarIsVisibleProperty.PropertyName)
		{
			ScheduleNavigationBarRefresh();
		}
	}

	sealed class NavigationBarAppearanceObserver(ShellHandler handler) : IAppearanceObserver
	{
		// The navigation bar reads its colors from the Toolbar that Shell updates for observed
		// pivots; the tab bar (a Gtk.Notebook) and the flyout backdrop are styled from the appearance directly.
		public void OnAppearanceChanged(ShellAppearance? appearance)
		{
			handler.UpdateTabBarAppearance(appearance);
			handler.UpdateFlyoutBackdrop(appearance?.FlyoutBackdrop);
		}
	}

	void OnBackCommandCanExecuteChanged(object? sender, EventArgs e) => ScheduleNavigationBarRefresh();

	void OnToolbarItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleNavigationBarRefresh();

	void OnObservedPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		// ShellToolbar reacts to these too; observing them directly also catches a replaced
		// BackButtonBehavior whose effective visibility did not change.
		if (e.PropertyName == Shell.BackButtonBehaviorProperty.PropertyName
			|| e.PropertyName == Shell.TitleViewProperty.PropertyName
			|| e.PropertyName == Shell.NavBarIsVisibleProperty.PropertyName
			|| e.PropertyName == Page.TitleProperty.PropertyName)
		{
			ScheduleNavigationBarRefresh();
		}
	}

	void UpdateBarColors(Toolbar? toolbar)
	{
		var background = (toolbar?.BarBackground as SolidColorBrush)?.Color;
		UpdateCss(_navBar, background == null ? null : $"background-color: {ToGtkColor(background)};", "NavBarBackground");

		// Like Shell on other platforms: TitleColor (BarTextColor) colors the title,
		// ForegroundColor (IconColor) colors the back, overflow and toolbar item buttons.
		var textColor = toolbar?.BarTextColor;
		UpdateCss(_titleLabel, textColor == null ? null : $"color: {ToGtkColor(textColor)};", "NavBarTextColor");
		var iconCss = GetIconColorCss(toolbar);
		UpdateCss(_backButton, iconCss, "NavBarTextColor");
		UpdateCss(_overflowButton, iconCss, "NavBarTextColor");
		UpdateCss(_drawerToggleButton, iconCss, "NavBarTextColor");
	}

	static string? GetIconColorCss(Toolbar? toolbar)
	{
		var iconColor = toolbar?.IconColor;
		return iconColor == null ? null : $"color: {ToGtkColor(iconColor)};";
	}

	void UpdateBackButton(Toolbar? toolbar, Page? page)
	{
		if (_backButton == null || VirtualView == null)
			return;

		var behavior = _observedBehavior;
		var visible = toolbar?.BackButtonVisible == true;
		_backButton.SetVisible(visible);
		_backButton.SetSensitive(visible && CanNavigateBack(VirtualView));

		var key = (behavior?.IconOverride, behavior?.TextOverride);
		if (_backContentKey != key)
		{
			_backContentKey = key;
			SetBackButtonContent(key.IconOverride, key.TextOverride);
		}

		var accessibleLabel = string.IsNullOrWhiteSpace(key.TextOverride) ? BackLabel : key.TextOverride;
#if NET11_0_OR_GREATER
		if (!string.IsNullOrWhiteSpace(toolbar?.BackButtonAccessibilityLabel))
			accessibleLabel = toolbar.BackButtonAccessibilityLabel;
#endif
		_backButton.SetTooltipText(accessibleLabel);
		if (GtkAccessibilityExtensions.SupportsPropertyUpdates)
			_backButton.SetAccessibleText(Gtk.AccessibleProperty.Label, accessibleLabel);

		if (visible)
			RegisterNativeElement((object?)page ?? VirtualView, _backButton, "ShellBackButton", _registeredNavBarElements);
	}

	void UpdateDrawerToggle(Toolbar? toolbar)
	{
		if (_drawerToggleButton == null || VirtualView == null)
			return;

		// ShellToolbar shows the toggle for FlyoutBehavior.Flyout unless the back button takes its place.
		UpdateDrawerToggleIcon(VirtualView.FlyoutIcon);
		var visible = toolbar?.DrawerToggleVisible == true;
		_drawerToggleButton.SetVisible(visible);
		if (visible)
			RegisterNativeElement(VirtualView, _drawerToggleButton, "ShellFlyoutToggle", _registeredNavBarElements);
	}

	void UpdateDrawerToggleIcon(ImageSource? icon)
	{
		if (_drawerToggleButton == null)
			return;

		var source = icon is { IsEmpty: false } ? icon : null;
		if (_drawerToggleIconInitialized && Equals(_drawerToggleIconSource, source))
			return;

		_drawerToggleIconInitialized = true;
		_drawerToggleIconSource = source;
		CancelAndDispose(ref _drawerToggleIconCts);
		if (source == null)
		{
			_drawerToggleButton.SetChild(null);
			_drawerToggleButton.SetIconName(DrawerToggleIconName);
			return;
		}

		var image = Gtk.Image.New();
		image.SetPixelSize(20);
		_drawerToggleButton.SetChild(image);
		var cts = _drawerToggleIconCts = new CancellationTokenSource();
		_ = LoadNavBarIconAsync(source, image, cts.Token);
	}

	void OnDrawerToggleClicked(Gtk.Button sender, EventArgs args)
	{
		if (VirtualView != null)
			SetFlyoutIsPresented(VirtualView, !VirtualView.FlyoutIsPresented);
	}

	void SetBackButtonContent(ImageSource? icon, string? text)
	{
		if (_backButton == null)
			return;

		CancelAndDispose(ref _backIconCts);
		if (icon == null && !string.IsNullOrEmpty(text))
		{
			_backButton.SetChild(null);
			_backButton.SetLabel(text);
			return;
		}

		var image = Gtk.Image.NewFromIconName(BackIconName);
		image.SetPixelSize(16);
		_backButton.SetChild(image);
		if (icon == null)
			return;

		var cts = _backIconCts = new CancellationTokenSource();
		_ = LoadNavBarIconAsync(icon, image, cts.Token);
	}

	async Task LoadNavBarIconAsync(ImageSource source, Gtk.Image image, CancellationToken cancellationToken)
	{
		try
		{
			var fontManager = MauiContext?.Services.GetService(typeof(IGtkFontManager)) as IGtkFontManager;
			var texture = await GtkImageSourceLoader.LoadTextureAsync(source, cancellationToken, fontManager);
			if (texture == null || cancellationToken.IsCancellationRequested)
				return;
			GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
			{
				if (!cancellationToken.IsCancellationRequested)
				{
					image.SetFromPaintable(texture);
					image.SetPixelSize(20);
				}
				return false;
			});
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine($"[ShellHandler] Failed to load navigation bar icon: {ex.Message}");
		}
	}

	void UpdateTitle(Toolbar? toolbar, Page? page)
	{
		if (_titleHost == null || _titleLabel == null || MauiContext == null)
			return;

		var titleView = toolbar?.TitleView;
		var titleWidget = titleView == null ? null : (Gtk.Widget)titleView.ToPlatform(MauiContext);
		if (!ReferenceEquals(titleWidget, _titleViewWidget))
		{
			DetachTitleView();
			if (titleWidget != null)
			{
				if (titleWidget.GetParent() is Gtk.Box oldParent)
					oldParent.Remove(titleWidget);
				titleWidget.SetHexpand(true);
				// A layout panel's natural size comes from its last arrangement, so give it the bar height to lay out in.
				titleWidget.SetVexpand(false);
				titleWidget.SetValign(Gtk.Align.Fill);
				_titleHost.Append(titleWidget);
				_titleViewWidget = titleWidget;
			}
		}

		_titleLabel.SetVisible(titleWidget == null);
		_titleLabel.SetText(toolbar?.Title ?? string.Empty);
		if (page != null)
			RegisterNativeElement(page, _titleViewWidget ?? _titleLabel, "ShellTitle", _registeredNavBarElements);
	}

	void DetachTitleView()
	{
		if (_titleViewWidget == null)
			return;
		// The TitleView's handler belongs to the app's view; only take its widget out of the bar.
		if (_titleViewWidget.GetParent() == _titleHost)
			_titleHost!.Remove(_titleViewWidget);
		_titleViewWidget = null;
	}

	void UpdateToolbarItems(Toolbar? toolbar)
	{
		if (_toolbarItemsBox == null || _overflowBox == null || _overflowButton == null)
			return;

		// Rebuilding loses keyboard focus and an open overflow popover, so only rebuild when something shown changed.
		var signature = new List<object?> { _observedToolbar?.IconColor };
		foreach (var item in _observedToolbarItems)
			signature.AddRange([item, item.Text, item.IsEnabled, item.Order, item.IconImageSource, AutomationProperties.GetName(item)]);
		if (_toolbarItemsSignature != null && signature.SequenceEqual(_toolbarItemsSignature))
		{
			foreach (var (item, button) in _toolbarItemButtons)
				RegisterNativeElement(item, button, "ShellToolbarItem", _registeredNavBarElements);
			return;
		}
		ClearToolbarItems();
		_toolbarItemsSignature = signature;
		CancelAndDispose(ref _toolbarIconsCts);
		var cts = _toolbarIconsCts = new CancellationTokenSource();
		var hasSecondary = false;

		foreach (var item in _observedToolbarItems)
		{
			var secondary = item.Order == ToolbarItemOrder.Secondary;
			var button = CreateToolbarItemButton(item, secondary, cts.Token);
			if (secondary)
			{
				_overflowBox.Append(button);
				hasSecondary = true;
			}
			else
			{
				_toolbarItemsBox.Append(button);
			}
			_toolbarItemButtons.Add((item, button));
			RegisterNativeElement(item, button, "ShellToolbarItem", _registeredNavBarElements);
		}

		_overflowButton.SetVisible(hasSecondary);
	}

	Gtk.Button CreateToolbarItemButton(ToolbarItem item, bool secondary, CancellationToken cancellationToken)
	{
		var button = Gtk.Button.New();
		button.AddCssClass("flat");
		button.SetSensitive(item.IsEnabled);
		var text = item.Text ?? string.Empty;
		var name = AutomationProperties.GetName(item);
		var accessibleLabel = string.IsNullOrWhiteSpace(name) ? text : name;
		if (!string.IsNullOrWhiteSpace(accessibleLabel))
		{
			button.SetTooltipText(accessibleLabel);
			if (GtkAccessibilityExtensions.SupportsPropertyUpdates)
				button.SetAccessibleText(Gtk.AccessibleProperty.Label, accessibleLabel);
		}

		if (item.IconImageSource != null && !item.IconImageSource.IsEmpty && !secondary)
		{
			var image = Gtk.Image.New();
			image.SetPixelSize(20);
			button.SetChild(image);
			_ = LoadNavBarIconAsync(item.IconImageSource, image, cancellationToken);
		}
		else
		{
			button.SetLabel(text);
			if (secondary && button.GetChild() is Gtk.Label label)
				label.SetXalign(0);
		}

		if (!secondary)
			UpdateCss(button, GetIconColorCss(_observedToolbar), "NavBarTextColor");

		button.OnClicked += (_, _) =>
		{
			if (secondary)
				_overflowButton?.Popdown();
			if (item.IsEnabled)
				((IMenuItemController)item).Activate();
		};
		return button;
	}

	void ClearToolbarItems()
	{
		_toolbarItemButtons.Clear();
		_toolbarItemsSignature = null;
		if (_toolbarItemsBox != null)
		{
			while (_toolbarItemsBox.GetFirstChild() is Gtk.Widget child)
			{
				UpdateCss(child, null, "NavBarTextColor");
				_toolbarItemsBox.Remove(child);
			}
		}
		if (_overflowBox != null)
		{
			while (_overflowBox.GetFirstChild() is Gtk.Widget child)
				_overflowBox.Remove(child);
		}
		_overflowButton?.SetVisible(false);
	}

	void OnBackButtonClicked(Gtk.Button sender, EventArgs args) => TryNavigateBack();

	bool OnBackKeyPressed(Gtk.EventControllerKey sender, Gtk.EventControllerKey.KeyPressedSignalArgs args)
	{
		// The content behind the open flyout doesn't take keyboard input.
		if (_flyoutModal)
			return false;
		var alt = (args.State & Gdk.ModifierType.AltMask) != 0;
		var otherModifiers = (args.State & (Gdk.ModifierType.ControlMask | Gdk.ModifierType.ShiftMask | Gdk.ModifierType.SuperMask)) != 0;
		var isBackKey = (alt && !otherModifiers && (args.Keyval == Gdk.Constants.KEY_Left || args.Keyval == Gdk.Constants.KEY_KP_Left))
			|| args.Keyval == Gdk.Constants.KEY_Back;
		return isBackKey && TryNavigateBack();
	}

	void OnBackMousePressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
	{
		if (_flyoutModal)
		{
			if (VirtualView != null)
				VirtualView.FlyoutIsPresented = false;
			sender.SetState(Gtk.EventSequenceState.Claimed);
			return;
		}

		if (TryNavigateBack())
			sender.SetState(Gtk.EventSequenceState.Claimed);
	}

	/// <summary>
	/// Sends a back request through Shell so BackButtonBehavior.Command, page and Shell
	/// OnBackButtonPressed overrides, and navigation cancellation all apply. Also sent on a
	/// root page, so those overrides see keyboard and mouse back there too; the event is only
	/// claimed when Shell handled it.
	/// </summary>
	internal bool TryNavigateBack()
	{
		var shell = VirtualView;
		if (shell == null || !CanNavigateBack(shell))
			return false;

		var handled = shell.SendBackButtonPressed();
		ScheduleNavigationBarRefresh();
		return handled;
	}

	static bool CanNavigateBack(Shell shell)
	{
		// A modal page sits above Shell: its own window/back handling owns the request.
		if (shell.Navigation.ModalStack.Count > 0)
			return false;

		var behavior = GetEffectiveBackButtonBehavior(shell, shell.CurrentPage);
		if (behavior == null)
			return true;
		if (!behavior.IsEnabled)
			return false;
		return behavior.Command?.CanExecute(behavior.CommandParameter) ?? true;
	}

	static void CancelAndDispose(ref CancellationTokenSource? cts)
	{
		if (cts == null)
			return;
		cts.Cancel();
		cts.Dispose();
		cts = null;
	}
}
