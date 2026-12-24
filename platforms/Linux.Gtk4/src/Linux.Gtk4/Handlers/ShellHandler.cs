using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Handlers;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// ShellHandler for GTK4. Implements Shell navigation using:
/// - Gtk.Paned for the docked (Locked) flyout sidebar | content split
/// - Gtk.Overlay for the Flyout behavior's flyout, shown over the content with a scrim
/// - Gtk.ListBox for flyout menu items, replaced by FlyoutContent when it is set
/// - Gtk.Notebook for section tabs
/// - A navigation bar (back button, title, toolbar items) above the tabs
/// - A stable Gtk.Box per section for its current navigation page
/// </summary>
public partial class ShellHandler : GtkViewHandler<Shell, Gtk.Box>
{
	Gtk.Overlay? _overlay;
	Gtk.Paned? _paned;
	Gtk.CssProvider? _displayCssProvider;
	Gtk.CssProvider? _flyoutDefaultsCssProvider;
	Gtk.ListBox? _flyoutListBox;
	Gtk.ScrolledWindow? _flyoutListScroller;
	Gtk.EventControllerScroll? _flyoutListScrollBlocker;
	bool _flyoutListScrollDisabled;
	Gtk.Box? _flyoutBox;
	Gtk.Box? _flyoutScrim;
	Gtk.GestureClick? _flyoutScrimClick;
	Gtk.EventControllerKey? _flyoutKeyController;
	bool _flyoutModal;
	Gtk.Widget? _focusBeforeFlyout;
	Gtk.Box? _flyoutHeaderHost;
	Gtk.Box? _flyoutContentHost;
	Gtk.Box? _flyoutFooterHost;
	View? _flyoutHeaderView;
	View? _flyoutContentView;
	View? _flyoutFooterView;
	readonly List<View> _measuredFlyoutParts = new();
	bool _flyoutPartsMeasureQueued;
	Gtk.Notebook? _notebook;
	Gtk.Label? _flyoutHeaderLabel;
	Gtk.Label? _flyoutFooterLabel;
	// Used while Shell.FlyoutWidth is unset (-1).
	internal const int DefaultFlyoutWidth = 250;

	int _flyoutWidth = DefaultFlyoutWidth;
	bool _updatingSelection;
	bool _switchingPage;
	bool _syncSectionPending;
	readonly List<Gtk.Widget> _registeredFlyoutElements = new();
	readonly List<Element> _flyoutRowElements = new();
	readonly List<BindableObject> _flyoutRowSources = new();
	const string CurrentFlyoutRowCssClass = "maui-shell-flyout-current";
	readonly List<Gtk.Widget> _registeredTabElements = new();
	readonly List<ShellSectionNavigationObserver> _sectionObservers = new();
	readonly List<Gtk.Box> _sectionContainers = new();
	Shell? _observedShell;
	int _sectionGeneration;

	public static IPropertyMapper<Shell, ShellHandler> Mapper =
		new PropertyMapper<Shell, ShellHandler>(ViewMapper)
		{
			[nameof(Shell.CurrentItem)] = MapCurrentItem,
			[nameof(Shell.Items)] = MapItems,
			[nameof(Shell.FlyoutItems)] = MapFlyoutItems,
			[nameof(Shell.FlyoutHeader)] = MapFlyoutHeader,
			[nameof(Shell.FlyoutHeaderTemplate)] = MapFlyoutHeader,
			[nameof(Shell.FlyoutFooter)] = MapFlyoutFooter,
			[nameof(Shell.FlyoutFooterTemplate)] = MapFlyoutFooter,
			[nameof(Shell.FlyoutContent)] = MapFlyoutContent,
			[nameof(Shell.FlyoutContentTemplate)] = MapFlyoutContent,
			[nameof(Shell.FlyoutBackground)] = MapFlyoutBackground,
			[nameof(Shell.FlyoutBackgroundColor)] = MapFlyoutBackground,
			[nameof(Shell.FlyoutBehavior)] = MapFlyoutBehavior,
			[nameof(Shell.FlyoutIsPresented)] = MapFlyoutIsPresented,
			[nameof(Shell.FlyoutWidth)] = MapFlyoutWidth,
			[nameof(Shell.FlyoutIcon)] = MapFlyoutIcon,
			[nameof(Shell.FlyoutVerticalScrollMode)] = MapFlyoutVerticalScrollMode,
			[nameof(IView.FlowDirection)] = MapFlowDirection,
		};

	public static CommandMapper<Shell, ShellHandler> CommandMapper =
		new(ViewCommandMapper);

	public ShellHandler() : base(Mapper, CommandMapper) { }

	public override void SetVirtualView(IView view)
	{
		base.SetVirtualView(view);
		ObserveShell(VirtualView);
		ScheduleNavigationBarRefresh();
	}

	void ObserveShell(Shell? shell)
	{
		if (_observedShell == shell)
			return;
		if (_observedShell != null)
		{
			_observedShell.Navigated -= OnShellNavigated;
			_observedShell.PropertyChanged -= OnObservedShellPropertyChanged;
		}
		_observedShell = shell;
		if (_observedShell != null)
		{
			_observedShell.Navigated += OnShellNavigated;
			_observedShell.PropertyChanged += OnObservedShellPropertyChanged;
		}
	}

	protected override Gtk.Box CreatePlatformView()
	{
		var root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		root.SetVexpand(true);
		root.SetHexpand(true);

		_paned = Gtk.Paned.New(Gtk.Orientation.Horizontal);
		_paned.SetVexpand(true);
		_paned.SetHexpand(true);
		_paned.SetPosition(_flyoutWidth);
		_paned.SetResizeStartChild(false);
		_paned.SetShrinkStartChild(false);
		_paned.SetResizeEndChild(true);
		_paned.SetShrinkEndChild(false);

		// Flyout sidebar: docked in the paned (Locked) or shown over the content (Flyout)
		_flyoutBox = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		_flyoutBox.SetVexpand(true);
		_flyoutBox.SetSizeRequest(_flyoutWidth, -1);
		_flyoutBox.AddCssClass("maui-shell-flyout");

		_flyoutHeaderHost = CreateFlyoutPartHost(expand: false);
		_flyoutBox.Append(_flyoutHeaderHost);

		_flyoutHeaderLabel = Gtk.Label.New("");
		_flyoutHeaderLabel.SetVisible(false);
		_flyoutHeaderLabel.SetMarginTop(12);
		_flyoutHeaderLabel.SetMarginBottom(8);
		_flyoutHeaderLabel.SetMarginStart(12);
		_flyoutHeaderLabel.SetXalign(0);
		_flyoutBox.Append(_flyoutHeaderLabel);

		_flyoutListBox = Gtk.ListBox.New();
		_flyoutListBox.SetVexpand(true);
		_flyoutListBox.SetSelectionMode(Gtk.SelectionMode.Single);
		_flyoutListBox.AddCssClass("navigation-sidebar");
		_flyoutListBox.OnRowActivated += OnFlyoutRowActivated;
		// A long list scrolls inside the flyout instead of raising the window's minimum height.
		_flyoutListScroller = Gtk.ScrolledWindow.New();
		_flyoutListScroller.SetVexpand(true);
		_flyoutListScroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
		_flyoutListScroller.SetChild(_flyoutListBox);
		_flyoutListScrollBlocker = Gtk.EventControllerScroll.New(Gtk.EventControllerScrollFlags.Vertical);
		_flyoutListScrollBlocker.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		_flyoutListScroller.AddController(_flyoutListScrollBlocker);
		_flyoutBox.Append(_flyoutListScroller);

		_flyoutContentHost = CreateFlyoutPartHost(expand: true);
		_flyoutBox.Append(_flyoutContentHost);

		_flyoutFooterHost = CreateFlyoutPartHost(expand: false);
		_flyoutBox.Append(_flyoutFooterHost);

		_flyoutFooterLabel = Gtk.Label.New("");
		_flyoutFooterLabel.SetVisible(false);
		_flyoutFooterLabel.SetMarginTop(8);
		_flyoutFooterLabel.SetMarginBottom(12);
		_flyoutFooterLabel.SetMarginStart(12);
		_flyoutFooterLabel.SetXalign(0);
		_flyoutFooterLabel.AddCssClass("dim-label");
		_flyoutBox.Append(_flyoutFooterLabel);

		_paned.SetStartChild(_flyoutBox);

		// Content area - notebook for tabs
		_notebook = Gtk.Notebook.New();
		_notebook.SetVexpand(true);
		_notebook.SetHexpand(true);
		_notebook.OnSwitchPage += OnNotebookPageSwitched;
		_paned.SetEndChild(CreateNavigationBarArea(_notebook));

		_overlay = Gtk.Overlay.New();
		_overlay.SetVexpand(true);
		_overlay.SetHexpand(true);
		_overlay.SetChild(_paned);

		// Covers the content while the Flyout behavior's flyout is open; a click closes it.
		_flyoutScrim = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		_flyoutScrim.AddCssClass("maui-shell-flyout-scrim");
		_flyoutScrim.SetVisible(false);
		_flyoutScrimClick = Gtk.GestureClick.New();
		_flyoutScrimClick.OnPressed += OnFlyoutScrimPressed;
		_flyoutScrim.AddController(_flyoutScrimClick);
		_overlay.AddOverlay(_flyoutScrim);

		root.Append(_overlay);
		return root;
	}

	static Gtk.Box CreateFlyoutPartHost(bool expand)
	{
		var host = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		// Set explicitly so an expanding child (MAUI layout panels expand) doesn't make the header or footer grow.
		host.SetVexpand(expand);
		host.SetVisible(false);
		return host;
	}

	protected override void ConnectHandler(Gtk.Box platformView)
	{
		base.ConnectHandler(platformView);

		// Add a CSS class to scope the paned background fix to Shell only
		if (_paned != null)
		{
			_paned.AddCssClass("maui-shell-paned");
			var display = Gdk.Display.GetDefault();
			if (display != null)
			{
				_displayCssProvider = Gtk.CssProvider.New();
				_displayCssProvider.LoadFromString(
					"paned.maui-shell-paned > *:not(.maui-shell-flyout) { background: none; background-image: none; }");
				Gtk.StyleContext.AddProviderForDisplay(display, _displayCssProvider,
					Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 1);

				// Like the other platforms, the flyout sits on the theme's surface unless FlyoutBackground(Color) is set;
				// over the content it would otherwise show the dimmed page. Below the per-widget providers, which win.
				_flyoutDefaultsCssProvider = Gtk.CssProvider.New();
				_flyoutDefaultsCssProvider.LoadFromString(
					".maui-shell-flyout { background-color: @theme_bg_color; }\n" +
					// The default FlyoutBackdrop.
					".maui-shell-flyout-scrim { background-color: alpha(black, 0.32); }\n" +
					// The current destination's row, apart from the selection that the keyboard moves: a bar on its start edge.
					$".maui-shell-flyout row.{CurrentFlyoutRowCssClass} {{ box-shadow: inset 3px 0 @theme_selected_bg_color; }}\n" +
					$".maui-shell-flyout row.{CurrentFlyoutRowCssClass}:dir(rtl) {{ box-shadow: inset -3px 0 @theme_selected_bg_color; }}\n" +
					$".maui-shell-flyout row.{CurrentFlyoutRowCssClass} label {{ font-weight: bold; }}");
				Gtk.StyleContext.AddProviderForDisplay(display, _flyoutDefaultsCssProvider,
					Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION - 1);
			}
		}

		if (_flyoutListScrollBlocker != null)
			_flyoutListScrollBlocker.OnScroll += OnFlyoutListScroll;

		// Capture phase: Escape closes the open flyout before the content's own key handling sees it.
		_flyoutKeyController = Gtk.EventControllerKey.New();
		_flyoutKeyController.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		_flyoutKeyController.OnKeyPressed += OnFlyoutKeyPressed;
		platformView.AddController(_flyoutKeyController);

		ConnectTabBarAppearance();

		if (VirtualView != null)
		{
			ObserveShell(VirtualView);
			RebuildFlyoutItems();
			RebuildTabs();
		}
		ConnectNavigationBar(platformView);
	}

	protected override void DisconnectHandler(Gtk.Box platformView)
	{
		DisconnectNavigationBar(platformView);
		ObserveShell(null);
		ClearSectionObservers();
		UnregisterNativeElements(_registeredFlyoutElements);
		UnregisterNativeElements(_registeredTabElements);
		ClearFlyoutRowSources();
		_flyoutPartsMeasureQueued = false;
		DetachFlyoutPart(ref _flyoutHeaderView, _flyoutHeaderHost);
		DetachFlyoutPart(ref _flyoutContentView, _flyoutContentHost);
		DetachFlyoutPart(ref _flyoutFooterView, _flyoutFooterHost);
		UpdateFlyoutPartSubscriptions();
		if (_flyoutScrimClick != null)
			_flyoutScrimClick.OnPressed -= OnFlyoutScrimPressed;
		if (_flyoutKeyController != null)
		{
			_flyoutKeyController.OnKeyPressed -= OnFlyoutKeyPressed;
			platformView.RemoveController(_flyoutKeyController);
			_flyoutKeyController = null;
		}
		SetFlyoutModal(false);
		if (_flyoutListBox != null)
			_flyoutListBox.OnRowActivated -= OnFlyoutRowActivated;
		if (_flyoutListScrollBlocker != null)
			_flyoutListScrollBlocker.OnScroll -= OnFlyoutListScroll;
		if (_notebook != null)
			_notebook.OnSwitchPage -= OnNotebookPageSwitched;
		if (_displayCssProvider != null)
		{
			var display = Gdk.Display.GetDefault();
			if (display != null)
				Gtk.StyleContext.RemoveProviderForDisplay(display, _displayCssProvider);
			_displayCssProvider = null;
		}
		if (_flyoutDefaultsCssProvider != null)
		{
			var display = Gdk.Display.GetDefault();
			if (display != null)
				Gtk.StyleContext.RemoveProviderForDisplay(display, _flyoutDefaultsCssProvider);
			_flyoutDefaultsCssProvider = null;
		}
		DisconnectTabBarAppearance();
		ObserveTabBarVisibilitySources([]);
		base.DisconnectHandler(platformView);
	}

	void OnFlyoutRowActivated(Gtk.ListBox sender, Gtk.ListBox.RowActivatedSignalArgs args)
	{
		if (((IElementHandler)this).VirtualView is not Shell shell)
			return;

		var index = args.Row.GetIndex();
		if (index < 0 || index >= _flyoutRowElements.Count)
			return;
		// An insensitive row can still be activated programmatically. A disabled MenuItem would still raise Clicked.
		var element = _flyoutRowElements[index];
		if (!IsFlyoutElementEnabled(element))
			return;

		// Shell navigates (or activates a menu item), and closes a non-locked flyout when it navigates.
		((IShellController)shell).OnFlyoutItemSelected(element);
		if (!IsCurrentShell(shell))
			return;
		if (element is IMenuItemController && ((IFlyoutView)shell).FlyoutBehavior == FlyoutBehavior.Flyout)
			SetFlyoutIsPresented(shell, false);
		UpdateFlyoutSelection();
	}

	void OnFlyoutScrimPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
	{
		sender.SetState(Gtk.EventSequenceState.Claimed);
		if (VirtualView != null && ((IFlyoutView)VirtualView).FlyoutBehavior == FlyoutBehavior.Flyout)
			SetFlyoutIsPresented(VirtualView, false);
	}

	/// <summary>
	/// Like Shell and the other platforms' renderers, sets FlyoutIsPresented from the platform side, so a OneWay binding on it
	/// keeps working after the flyout opens or closes itself.
	/// </summary>
	internal static void SetFlyoutIsPresented(Shell shell, bool presented) =>
		((IElementController)shell).SetValueFromRenderer(Shell.FlyoutIsPresentedProperty, presented);

	void OnNotebookPageSwitched(Gtk.Notebook sender, Gtk.Notebook.SwitchPageSignalArgs args)
	{
		if (_updatingSelection || VirtualView?.CurrentItem == null) return;

		var idx = (int)args.PageNum;
		var sections = VirtualView.CurrentItem.Items;
		if (idx >= 0 && idx < sections.Count)
		{
			_updatingSelection = true;
			_switchingPage = true;
			try
			{
				VirtualView.CurrentItem.CurrentItem = sections[idx];
			}
			finally
			{
				_updatingSelection = false;
				_switchingPage = false;
			}
		}
	}

	void RebuildFlyoutItems()
	{
		if (_flyoutListBox == null || VirtualView == null) return;

		// Removing the rows drops a focus on one of them; it's restored once the new selection exists.
		var focusWasInList = IsFocusInList();
		UnregisterNativeElements(_registeredFlyoutElements);
		// Clear existing rows
		while (_flyoutListBox.GetFirstChild() is Gtk.Widget child)
			_flyoutListBox.Remove(child);
		_flyoutRowElements.Clear();
		ClearFlyoutRowSources();

		// Shell's flyout grouping applies FlyoutDisplayOptions and FlyoutItemIsVisible and adds menu items.
		foreach (var group in ((IShellController)VirtualView).GenerateFlyoutGrouping())
		{
			foreach (var element in group)
			{
				var label = Gtk.Label.New(GetFlyoutRowTitle(element, _flyoutRowElements.Count));
				label.SetXalign(0);
				label.SetMarginStart(12);
				label.SetMarginEnd(12);
				label.SetMarginTop(8);
				label.SetMarginBottom(8);

				_flyoutListBox.Append(label);
				var row = _flyoutListBox.GetRowAtIndex(_flyoutRowElements.Count);
				_flyoutRowElements.Add(element);
				if (row != null)
					RegisterNativeElement(element, row, "ShellFlyout", _registeredFlyoutElements);

				// The row follows Title/Text and IsEnabled of its element, IsEnabled of the Shell items above it, and a
				// wrapped MenuItem.
				for (Element? source = element; source is BaseShellItem or MenuItem; source = source.Parent)
					ObserveFlyoutRowSource(source);
				if (GetWrappedMenuItem(element) is { } wrappedMenuItem)
					ObserveFlyoutRowSource(wrappedMenuItem);
			}
		}

		UpdateFlyoutRowSensitivity(restoreFocus: false);
		UpdateFlyoutSelection();
		RestoreFlyoutFocus(focusWasInList);
		UpdateFlyoutVisibility();
	}

	/// <summary>
	/// Shell wraps the MenuItems added to Shell.Items in an internal MenuShellItem. Its public IMenuItemController.IsEnabled
	/// reads the MenuItem's state (used for the rows and to ignore activation), but it raises no change and nothing public
	/// leads to the MenuItem, so its public MenuItem property is read by reflection, only to follow changes while the list is
	/// shown. Without it the rows still update when the list is rebuilt or the flyout opens.
	/// </summary>
	// The trimmer can't see this lookup on a non-public type; DynamicDependency keeps MenuShellItem's public properties.
	[DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties, "Microsoft.Maui.Controls.MenuShellItem", "Microsoft.Maui.Controls")]
	[UnconditionalSuppressMessage("Trimming", "IL2075",
		Justification = "MenuShellItem's public properties are preserved by the DynamicDependency above; a missing property returns null.")]
	static MenuItem? GetWrappedMenuItem(Element element) => element is MenuItem || element is not IMenuItemController ? null
		: element.GetType().GetProperty(nameof(MenuItem), typeof(MenuItem))?.GetValue(element) as MenuItem;

	/// <summary>
	/// A disabled menu item, or a disabled ShellItem/ShellSection/ShellContent (or one inside a disabled one), can't be
	/// activated from the flyout: Shell itself ignores items of a disabled ShellItem only.
	/// </summary>
	static bool IsFlyoutElementEnabled(Element element)
	{
		if (element is IMenuItemController menuItem)
			return menuItem.IsEnabled;
		for (Element? item = element; item is BaseShellItem shellItem; item = item.Parent)
		{
			if (!shellItem.IsEnabled)
				return false;
		}
		return true;
	}

	void UpdateFlyoutRowSensitivity(bool restoreFocus = true)
	{
		if (_flyoutListBox == null) return;

		var focusWasInList = IsFocusInList();
		for (var index = 0; index < _flyoutRowElements.Count; index++)
			_flyoutListBox.GetRowAtIndex(index)?.SetSensitive(IsFlyoutElementEnabled(_flyoutRowElements[index]));
		// A disabled selected row, or no selection because no row was enabled, gets a new selection.
		if (_flyoutListBox.GetSelectedRow() is not { } selected || !selected.GetSensitive())
			UpdateFlyoutSelection();
		if (restoreFocus)
			RestoreFlyoutFocus(focusWasInList);
	}

	bool IsFocusInList() => _flyoutListBox?.GetRoot()?.GetFocus()?.IsAncestor(_flyoutListBox) == true;

	/// <summary>
	/// GTK drops the focus from a row that is removed or made insensitive. In the open flyout it goes to the selected row
	/// when it was in the list (or back into the flyout), so the keyboard, Escape included, keeps working.
	/// </summary>
	/// <remarks>
	/// With no row to focus (all of them disabled), the focus falls back to the flyout's list containers or the flyout
	/// itself; once a row can take it, it moves to the selected row so Up/Down work again.
	/// </remarks>
	void RestoreFlyoutFocus(bool focusWasInList)
	{
		if (!_flyoutModal) return;
		var onFallback = IsFocusOnFlyoutFallback();
		if (IsFocusInFlyout() && !onFallback) return;
		if ((focusWasInList || onFallback) && _flyoutListBox?.GetSelectedRow() is { } selected && selected.GetSensitive() && selected.GrabFocus())
			return;
		if (!onFallback)
			FocusFlyout();
	}

	bool IsFocusInFlyout() =>
		_flyoutBox?.GetRoot()?.GetFocus() is { } focus && focus != _flyoutBox && focus.IsAncestor(_flyoutBox);

	bool IsFocusOnFlyoutFallback() => _flyoutBox?.GetRoot()?.GetFocus() is { } focus
		&& (focus == _flyoutBox || focus == _flyoutListScroller || focus == _flyoutListScroller?.GetChild() || focus == _flyoutListBox);

	void ObserveFlyoutRowSource(BindableObject source)
	{
		if (_flyoutRowSources.Contains(source))
			return;
		source.PropertyChanged += OnFlyoutRowSourcePropertyChanged;
		_flyoutRowSources.Add(source);
	}

	void OnFlyoutRowSourcePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == BaseShellItem.IsEnabledProperty.PropertyName || e.PropertyName == MenuItem.IsEnabledProperty.PropertyName)
			UpdateFlyoutRowSensitivity();
		else if (e.PropertyName == BaseShellItem.TitleProperty.PropertyName || e.PropertyName == MenuItem.TextProperty.PropertyName)
			UpdateFlyoutRowTitles();
	}

	static string GetFlyoutRowTitle(Element element, int index) => element switch
	{
		BaseShellItem item => item.Title,
		MenuItem menuItem => menuItem.Text,
		_ => null,
	} ?? $"Item {index + 1}";

	// Shell rebuilds the list only when its items change, not their titles, so the rows are updated in place.
	void UpdateFlyoutRowTitles()
	{
		for (var index = 0; index < _flyoutRowElements.Count; index++)
		{
			if (_flyoutListBox?.GetRowAtIndex(index)?.GetChild() is Gtk.Label label)
				label.SetText(GetFlyoutRowTitle(_flyoutRowElements[index], index));
		}
	}

	void ClearFlyoutRowSources()
	{
		foreach (var source in _flyoutRowSources)
			source.PropertyChanged -= OnFlyoutRowSourcePropertyChanged;
		_flyoutRowSources.Clear();
	}

	/// <summary>
	/// Marks the row of the current destination (its ShellContent, ShellSection or ShellItem) and moves the selection
	/// there. The selection then follows the keyboard (Up/Down) until a row is activated, so the current destination has
	/// its own mark.
	/// </summary>
	void UpdateFlyoutSelection()
	{
		if (_flyoutListBox == null || ((IElementHandler)this).VirtualView is not Shell shell) return;

		var item = shell.CurrentItem;
		var section = item?.CurrentItem;
		var content = section?.CurrentItem;
		var index = -1;
		foreach (var destination in new Element?[] { content, section, item })
		{
			if (destination != null && (index = _flyoutRowElements.IndexOf(destination)) >= 0)
				break;
		}
		for (var rowIndex = 0; rowIndex < _flyoutRowElements.Count; rowIndex++)
		{
			if (_flyoutListBox.GetRowAtIndex(rowIndex) is { } candidate)
			{
				if (rowIndex == index)
					candidate.AddCssClass(CurrentFlyoutRowCssClass);
				else
					candidate.RemoveCssClass(CurrentFlyoutRowCssClass);
			}
		}

		var wasUpdatingSelection = _updatingSelection;
		_updatingSelection = true;
		try
		{
			// GTK focuses the list through its selected row and doesn't fall back when that row is insensitive, so a
			// disabled current destination keeps only its mark and the selection starts at the first enabled row.
			var row = index >= 0 ? _flyoutListBox.GetRowAtIndex(index) : null;
			if (row != null && !row.GetSensitive())
				row = Enumerable.Range(0, _flyoutRowElements.Count).Select(i => _flyoutListBox.GetRowAtIndex(i)).FirstOrDefault(r => r?.GetSensitive() == true);
			if (row != null)
				_flyoutListBox.SelectRow(row);
			else
				_flyoutListBox.UnselectAll();
		}
		finally
		{
			_updatingSelection = wasUpdatingSelection;
		}
	}

	void RebuildTabs()
	{
		if (_notebook == null || MauiContext == null)
			return;

		var wasUpdatingSelection = _updatingSelection;
		_updatingSelection = true;
		try
		{
			ClearSectionObservers();
			var generation = _sectionGeneration;
			UnregisterNativeElements(_registeredTabElements);
			while (_notebook.GetNPages() > 0)
				_notebook.RemovePage(0);

			var shellItem = VirtualView?.CurrentItem;
			if (shellItem == null)
				return;

			foreach (var section in shellItem.Items)
			{
				var container = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
				container.SetVexpand(true);
				container.SetHexpand(true);
				_sectionContainers.Add(container);
				var tabLabel = Gtk.Label.New(section.Title ?? "Tab");
				_notebook.AppendPage(container, tabLabel);
				RegisterNativeElement(section, tabLabel, "ShellTab", _registeredTabElements);
				var displayVersion = 0;
				var observer = new ShellSectionNavigationObserver(section, page =>
				{
					var version = ++displayVersion;
					bool IsCurrent() => generation == _sectionGeneration && version == displayVersion;
					DisplaySectionPage(container, page, IsCurrent);
					if (IsCurrent())
						tabLabel.SetText(section.Title ?? page?.Title ?? "Tab");
				});
				_sectionObservers.Add(observer);
				observer.Refresh();
				if (generation != _sectionGeneration)
					return;
			}

			UpdateTabBarVisibility();

			if (shellItem.CurrentItem != null)
			{
				int sectionIdx = shellItem.Items.IndexOf(shellItem.CurrentItem);
				if (sectionIdx >= 0 && sectionIdx < _notebook.GetNPages())
					_notebook.SetCurrentPage(sectionIdx);
			}
		}
		finally
		{
			_updatingSelection = wasUpdatingSelection;
		}
	}

	void DisplaySectionPage(Gtk.Box container, Page? page, Func<bool> isCurrent)
	{
		if (!isCurrent())
			return;
		var platformPage = page == null ? null : (Gtk.Widget)page.ToPlatform(MauiContext!);
		// Handler creation can run application code which navigates or disconnects Shell.
		if (!isCurrent())
			return;
		if (container.GetFirstChild() == platformPage)
			return;

		while (container.GetFirstChild() is Gtk.Widget child)
			container.Remove(child);

		if (platformPage != null)
		{
			platformPage.SetVexpand(true);
			platformPage.SetHexpand(true);
			container.Append(platformPage);
		}
	}

	void OnShellNavigated(object? sender, ShellNavigatedEventArgs args)
	{
		foreach (var observer in _sectionObservers.ToArray())
			observer.Refresh();
		SyncCurrentSection();
		UpdateTabBarVisibility();
		UpdateFlyoutSelection();
		ScheduleNavigationBarRefresh();
	}

	// GoToAsync can switch sections inside the current ShellItem without changing
	// Shell.CurrentItem, so the notebook has to follow ShellItem.CurrentItem here.
	void SyncCurrentSection()
	{
		// GTK commits the page it is switching to after switch-page returns, so a redirect
		// raised from that signal has to wait until the switch is done.
		if (_switchingPage)
		{
			if (_syncSectionPending)
				return;
			_syncSectionPending = true;
			GLib.Functions.IdleAdd(0, () =>
			{
				_syncSectionPending = false;
				SyncCurrentSection();
				return false;
			});
			return;
		}

		var shellItem = VirtualView?.CurrentItem;
		if (_notebook == null || shellItem?.CurrentItem == null)
			return;

		var sectionIdx = shellItem.Items.IndexOf(shellItem.CurrentItem);
		if (sectionIdx < 0 || sectionIdx >= _notebook.GetNPages() || sectionIdx == _notebook.GetCurrentPage())
			return;

		var wasUpdatingSelection = _updatingSelection;
		_updatingSelection = true;
		try
		{
			_notebook.SetCurrentPage(sectionIdx);
		}
		finally
		{
			_updatingSelection = wasUpdatingSelection;
		}
	}

	void ClearSectionObservers()
	{
		_sectionGeneration++;
		foreach (var observer in _sectionObservers)
			observer.Dispose();
		_sectionObservers.Clear();
		foreach (var container in _sectionContainers)
		{
			while (container.GetFirstChild() is Gtk.Widget child)
				container.Remove(child);
		}
		_sectionContainers.Clear();
	}

	void RegisterNativeElement(
		object owner,
		Gtk.Widget nativeElement,
		string role,
		List<Gtk.Widget> registrations)
	{
		NativeElementDiagnosticsBridge.Register(owner, nativeElement, role);
		registrations.Add(nativeElement);
	}

	static void UnregisterNativeElements(List<Gtk.Widget> registrations)
	{
		foreach (var nativeElement in registrations)
			NativeElementDiagnosticsBridge.Unregister(nativeElement);
		registrations.Clear();
	}

	/// <summary>
	/// Shows the flyout like Shell on the other platforms: Disabled hides it, Locked docks it beside the content,
	/// and Flyout shows it over the content while <see cref="Shell.FlyoutIsPresented"/> is true.
	/// </summary>
	void UpdateFlyoutVisibility()
	{
		if (_flyoutBox == null || _paned == null || _overlay == null || VirtualView == null) return;

		var behavior = ((IFlyoutView)VirtualView).FlyoutBehavior;
		var overlaid = behavior == FlyoutBehavior.Flyout;
		var visible = behavior switch
		{
			FlyoutBehavior.Locked => true,
			FlyoutBehavior.Flyout => VirtualView.FlyoutIsPresented,
			_ => false,
		};
		// Focus goes back before the flyout is hidden or moved, and into it once it is shown.
		if (!(overlaid && visible))
			SetFlyoutModal(false);

		var parent = _flyoutBox.GetParent();
		if (overlaid && parent != _overlay)
		{
			_paned.SetStartChild(null);
			_flyoutBox.SetHalign(Gtk.Align.Start);
			_overlay.AddOverlay(_flyoutBox);
		}
		else if (!overlaid && parent != _paned)
		{
			if (parent == _overlay)
				_overlay.RemoveOverlay(_flyoutBox);
			_flyoutBox.SetHalign(Gtk.Align.Fill);
			_paned.SetStartChild(_flyoutBox);
		}

		if (visible && !_flyoutBox.GetVisible())
		{
			UpdateFlyoutRowSensitivity();
			UpdateFlyoutSelection();
		}
		_flyoutBox.SetVisible(visible);
		_flyoutScrim?.SetVisible(overlaid && visible);
		_paned.SetPosition(visible && !overlaid ? _flyoutWidth : 0);
		if (overlaid && visible)
			SetFlyoutModal(true);
	}

	/// <summary>
	/// Like a modal drawer on the other platforms, the open Flyout behavior's flyout takes the keyboard focus and keeps
	/// it from the content behind it (the scrim takes the pointer); closing it gives the focus back.
	/// </summary>
	void SetFlyoutModal(bool modal)
	{
		if (_flyoutModal == modal || _flyoutBox == null || _paned == null) return;

		_flyoutModal = modal;
		var root = _flyoutBox.GetRoot();
		if (modal)
		{
			_focusBeforeFlyout = root?.GetFocus();
			FocusFlyout();
			// No focus can enter the content (Tab included) while the flyout is open.
			_paned.SetCanFocus(false);
			return;
		}

		_paned.SetCanFocus(true);
		var focus = root?.GetFocus();
		var restore = _focusBeforeFlyout;
		_focusBeforeFlyout = null;
		if (restore != null && (focus == null || focus == _flyoutBox || focus.IsAncestor(_flyoutBox)))
			restore.GrabFocus();
		_flyoutBox.SetFocusable(false);
	}

	void FocusFlyout()
	{
		if (_flyoutBox == null) return;

		_flyoutBox.SetFocusable(false);
		if (!_flyoutBox.ChildFocus(Gtk.DirectionType.TabForward))
		{
			// Nothing focusable in the flyout: focus the flyout itself so keys (Escape) still reach the Shell.
			_flyoutBox.SetFocusable(true);
			_flyoutBox.GrabFocus();
		}
	}

	/// <summary>
	/// A replaced or removed flyout part can take the focus with it, and the content can't take it while the flyout is
	/// open, so the focus goes back into the flyout (from the flyout itself too, once something in it can take it).
	/// </summary>
	void KeepFocusInFlyout()
	{
		if (!_flyoutModal || _flyoutBox == null) return;

		if (IsFocusInFlyout()) return;
		FocusFlyout();
	}

	bool OnFlyoutKeyPressed(Gtk.EventControllerKey sender, Gtk.EventControllerKey.KeyPressedSignalArgs args)
	{
		if (!_flyoutModal || args.Keyval != Gdk.Constants.KEY_Escape || ((IElementHandler)this).VirtualView is not Shell shell)
			return false;

		SetFlyoutIsPresented(shell, false);
		return true;
	}

	/// <summary>
	/// Shows the views Shell creates for FlyoutHeader, FlyoutContent and FlyoutFooter (or their templates).
	/// FlyoutContent replaces the item list. Header or footer data that isn't a view, without a template, shows as text.
	/// </summary>
	void UpdateFlyoutParts()
	{
		if (VirtualView == null || MauiContext == null) return;

		var controller = (IShellController)VirtualView;
		AttachFlyoutPart(ref _flyoutHeaderView, _flyoutHeaderHost, controller, static c => c.FlyoutHeader);
		AttachFlyoutPart(ref _flyoutContentView, _flyoutContentHost, controller, static c => c.FlyoutContent);
		AttachFlyoutPart(ref _flyoutFooterView, _flyoutFooterHost, controller, static c => c.FlyoutFooter);
		if (!IsCurrentShell(controller)) return;
		KeepFlyoutPartsParented(VirtualView, controller);
		UpdateFlyoutPartSubscriptions();
		_flyoutListScroller?.SetVisible(_flyoutContentView == null);

		var headerText = _flyoutHeaderView == null ? VirtualView.FlyoutHeader?.ToString() : null;
		if (_flyoutHeaderLabel != null)
		{
			_flyoutHeaderLabel.SetText(headerText ?? string.Empty);
			_flyoutHeaderLabel.SetVisible(!string.IsNullOrEmpty(headerText));
			UpdateCss(_flyoutHeaderLabel, string.IsNullOrEmpty(headerText) ? null : "font-weight: bold; font-size: 16px;", nameof(MapFlyoutHeader));
		}

		var footerText = _flyoutFooterView == null ? VirtualView.FlyoutFooter?.ToString() : null;
		if (_flyoutFooterLabel != null)
		{
			_flyoutFooterLabel.SetText(footerText ?? string.Empty);
			_flyoutFooterLabel.SetVisible(!string.IsNullOrEmpty(footerText));
		}

		ScheduleFlyoutPartsMeasure();
		KeepFocusInFlyout();
	}

	bool IsFlyoutPart(IShellController controller, View view) =>
		ReferenceEquals(view, controller.FlyoutHeader) || ReferenceEquals(view, controller.FlyoutContent) || ReferenceEquals(view, controller.FlyoutFooter)
		|| ReferenceEquals(view, _flyoutHeaderView) || ReferenceEquals(view, _flyoutContentView) || ReferenceEquals(view, _flyoutFooterView);

	bool IsCurrentShell(IShellController controller) => ReferenceEquals(((IElementHandler)this).VirtualView, controller);

	void AttachFlyoutPart(ref View? current, Gtk.Box? host, IShellController controller, Func<IShellController, View?> part)
	{
		if (host == null || !IsCurrentShell(controller)) return;

		var next = part(controller);
		var hadHandler = next?.Handler != null;
		var native = next == null ? null : (Gtk.Widget)next.ToPlatform(MauiContext!);
		// Creating the handler runs app code, which can replace the part (and attach the new one) or
		// disconnect this handler; the superseded attach must not touch the host.
		if (!ReferenceEquals(part(controller), next))
		{
			// Released like a replaced part, but only the handler created here, while its view isn't shown: that code may
			// also have mounted the view as another part.
			if (next != null && !hadHandler && native != null && native.GetParent() == null && !IsFlyoutPart(controller, next)
				&& ReferenceEquals(((IElementHandler?)next.Handler)?.PlatformView, native))
			{
				next.Handler?.DisconnectHandler();
			}
			return;
		}
		if (!IsCurrentShell(controller))
			return;
		// While a view moves from one part to another, both parts briefly hold it: the part that still shows it keeps it,
		// and this one takes it once the other has let go.
		if (native?.GetParent() is Gtk.Box otherHost && otherHost != host && IsShownAsPart(controller, otherHost, next!))
		{
			next = null;
			native = null;
		}
		if (ReferenceEquals(current, next) && (native == null || native.GetParent() == host))
			return;

		var previous = current;
		DetachFlyoutPart(ref current, host);
		// Like the other platforms, a replaced part's native view is not reused, unless it moved to another part.
		if (previous != null && !ReferenceEquals(previous, next) && !IsFlyoutPart(controller, previous))
			previous.Handler?.DisconnectHandler();

		if (next == null || native == null)
			return;
		if (native.GetParent() is Gtk.Box oldParent)
			oldParent.Remove(native);
		native.SetHexpand(true);
		native.SetVexpand(true);
		host.Append(native);
		host.SetVisible(true);
		current = next;
	}

	/// <summary>
	/// Shell adds a part's view to its logical children for every part that takes it and removes one entry (and the view's
	/// Parent) when a part releases it, so a view that moved (e.g. from the footer to FlyoutContent) loses its Parent, and
	/// with it its inherited BindingContext, while a part still holds it and its other entry is still there. Its Parent is
	/// restored without adding another entry, so the last part's release removes the view from the logical children.
	/// </summary>
	static void KeepFlyoutPartsParented(Shell shell, IShellController controller)
	{
		foreach (var view in new[] { controller.FlyoutHeader, controller.FlyoutContent, controller.FlyoutFooter }.OfType<View>().Distinct())
		{
			if (view.Parent == null && ((IElementController)shell).LogicalChildren.Contains(view))
				view.Parent = shell;
			else if (view.Parent == null)
				shell.AddLogicalChild(view);
		}
	}

	bool IsShownAsPart(IShellController controller, Gtk.Box host, View view) =>
		(host == _flyoutHeaderHost && ReferenceEquals(_flyoutHeaderView, view) && ReferenceEquals(controller.FlyoutHeader, view))
		|| (host == _flyoutContentHost && ReferenceEquals(_flyoutContentView, view) && ReferenceEquals(controller.FlyoutContent, view))
		|| (host == _flyoutFooterHost && ReferenceEquals(_flyoutFooterView, view) && ReferenceEquals(controller.FlyoutFooter, view));

	/// <summary>
	/// The shown parts are re-measured when they invalidate. A view is subscribed once even when it moves between parts,
	/// and unsubscribed once no part holds it.
	/// </summary>
	void UpdateFlyoutPartSubscriptions()
	{
		var shown = new[] { _flyoutHeaderView, _flyoutContentView, _flyoutFooterView }.OfType<View>().Distinct().ToList();
		foreach (var view in _measuredFlyoutParts.Except(shown).ToList())
		{
			view.MeasureInvalidated -= OnFlyoutPartMeasureInvalidated;
			_measuredFlyoutParts.Remove(view);
		}
		foreach (var view in shown.Except(_measuredFlyoutParts).ToList())
		{
			view.MeasureInvalidated += OnFlyoutPartMeasureInvalidated;
			_measuredFlyoutParts.Add(view);
		}
	}

	void DetachFlyoutPart(ref View? current, Gtk.Box? host)
	{
		current = null;
		if (host == null) return;
		while (host.GetFirstChild() is Gtk.Widget child)
			host.Remove(child);
		host.SetVisible(false);
		host.SetSizeRequest(-1, -1);
	}

	void OnFlyoutPartMeasureInvalidated(object? sender, EventArgs e) => ScheduleFlyoutPartsMeasure();

	void ScheduleFlyoutPartsMeasure()
	{
		if (_flyoutPartsMeasureQueued) return;
		_flyoutPartsMeasureQueued = true;
		GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
		{
			if (_flyoutPartsMeasureQueued)
			{
				_flyoutPartsMeasureQueued = false;
				MeasureFlyoutParts();
			}
			return false;
		});
	}

	/// <summary>
	/// A layout panel's natural height comes from its last arrangement, so the header and footer
	/// hosts get the height the views measure at the flyout width.
	/// </summary>
	void MeasureFlyoutParts()
	{
		// The current width, not the allocation, which lags behind a FlyoutWidth change.
		MeasureFlyoutPart(_flyoutHeaderView, _flyoutHeaderHost, _flyoutWidth);
		MeasureFlyoutPart(_flyoutFooterView, _flyoutFooterHost, _flyoutWidth);
	}

	static void MeasureFlyoutPart(View? view, Gtk.Box? host, double width)
	{
		if (view == null || host == null) return;
		var height = ((IView)view).Measure(width, double.PositiveInfinity).Height;
		var request = double.IsFinite(height) ? (int)Math.Ceiling(Math.Max(0, height)) : -1;
		host.GetSizeRequest(out _, out var current);
		if (current != request)
			host.SetSizeRequest(-1, request);

		// A layout panel's natural height is the extent of its last arrangement. One arranged taller elsewhere (it was
		// FlyoutContent before it moved here) would keep the host at that height, so it's arranged at the measured size.
		if (request >= 0 && view.Handler?.PlatformView is Gtk.Widget native)
		{
			native.Measure(Gtk.Orientation.Vertical, (int)width, out _, out var natural, out _, out _);
			if (natural > request)
			{
				// Arranging outside a layout panel also sets the widget's size request; keep the one it had.
				native.GetSizeRequest(out var requestedWidth, out var requestedHeight);
				((IView)view).Arrange(new Rect(0, 0, width, request));
				native.SetSizeRequest(requestedWidth, requestedHeight);
			}
		}
	}

	// === Mapper Methods ===

	public static void MapCurrentItem(ShellHandler handler, Shell shell)
	{
		handler.RebuildTabs();
		handler.ScheduleNavigationBarRefresh();
		handler.UpdateFlyoutSelection();
	}

	public static void MapItems(ShellHandler handler, Shell shell)
	{
		handler.RebuildFlyoutItems();
		handler.RebuildTabs();
	}

	public static void MapFlyoutItems(ShellHandler handler, Shell shell)
	{
		handler.RebuildFlyoutItems();
	}

	public static void MapFlyoutHeader(ShellHandler handler, Shell shell)
	{
		handler.UpdateFlyoutParts();
	}

	public static void MapFlyoutFooter(ShellHandler handler, Shell shell)
	{
		handler.UpdateFlyoutParts();
	}

	public static void MapFlyoutContent(ShellHandler handler, Shell shell)
	{
		handler.UpdateFlyoutParts();
	}

	public static void MapFlyoutBackground(ShellHandler handler, Shell shell)
	{
		if (handler._flyoutBox == null) return;

		// Like the other platforms, a FlyoutBackground brush takes precedence over FlyoutBackgroundColor.
		var css = BuildBrushCss(shell.FlyoutBackground) ?? (shell.FlyoutBackgroundColor is { } color
			? $"background-color: {ToGtkColor(color)}; background-image: none;"
			: null);
		handler.UpdateCss(handler._flyoutBox, css);
		// The themed list is opaque; let the flyout background show through it. Its rows keep their hover and selection style.
		handler.UpdateCss(handler._flyoutListBox, css == null ? null : "background: none;", "FlyoutListBackground");
	}

	static string? BuildBrushCss(Brush? brush) => (Brush.IsNullOrEmpty(brush) ? null : (Paint)brush!) switch
	{
		SolidPaint { Color: { } color } => $"background-color: {ToGtkColor(color)}; background-image: none;",
		LinearGradientPaint linear => BuildLinearGradientCss(linear),
		RadialGradientPaint radial => BuildRadialGradientCss(radial),
		_ => null,
	};

	/// <summary>
	/// Like iOS and Android, the scrim behind the open flyout shows the effective FlyoutBackdrop of the displayed page (or
	/// the Shell): a brush paints it, Brush.Transparent turns the dim off, and an unset backdrop keeps the default dim.
	/// </summary>
	internal void UpdateFlyoutBackdrop(Brush? backdrop) =>
		UpdateCss(_flyoutScrim, BuildBrushCss(backdrop), nameof(Shell.FlyoutBackdrop));

	/// <summary>
	/// Like the other platforms: Auto and Enabled scroll the item list when it doesn't fit (with a scrollbar when needed),
	/// Disabled shows no scrollbar and ignores the wheel and touch drags. The list never raises the window's minimum height.
	/// </summary>
	public static void MapFlyoutVerticalScrollMode(ShellHandler handler, Shell shell)
	{
		handler._flyoutListScrollDisabled = shell.FlyoutVerticalScrollMode == ScrollMode.Disabled;
		handler._flyoutListScroller?.SetPolicy(Gtk.PolicyType.Never,
			handler._flyoutListScrollDisabled ? Gtk.PolicyType.External : Gtk.PolicyType.Automatic);
		// Kinetic scrolling owns the touchscreen drag and swipe gestures; turning it off detaches them.
		handler._flyoutListScroller?.SetKineticScrolling(!handler._flyoutListScrollDisabled);
	}

	bool OnFlyoutListScroll(Gtk.EventControllerScroll sender, Gtk.EventControllerScroll.ScrollSignalArgs args) => _flyoutListScrollDisabled;

	public static void MapFlyoutBehavior(ShellHandler handler, Shell shell)
	{
		handler.UpdateFlyoutVisibility();
		handler.ScheduleNavigationBarRefresh();
	}

	public static void MapFlyoutIsPresented(ShellHandler handler, Shell shell)
	{
		handler.UpdateFlyoutVisibility();
	}

	public static void MapFlyoutWidth(ShellHandler handler, Shell shell)
	{
		handler._flyoutWidth = shell.FlyoutWidth > 0 ? (int)shell.FlyoutWidth : DefaultFlyoutWidth;
		handler._flyoutBox?.SetSizeRequest(handler._flyoutWidth, -1);
		handler.UpdateFlyoutVisibility();
		handler.ScheduleFlyoutPartsMeasure();
	}

	// Also raised when the inherited (effective) direction changes.
	static void MapFlowDirection(ShellHandler handler, Shell shell)
	{
		ViewMapper.UpdateProperty(handler, shell, nameof(IView.FlowDirection));
		handler.UpdateFlyoutDirection();
	}

	/// <summary>
	/// GTK widgets don't inherit their parent's direction, so the paned (the side the docked flyout is on) and the flyout
	/// (the edge it's aligned to over the content) get the Shell's effective direction.
	/// </summary>
	void UpdateFlyoutDirection()
	{
		if (((IElementHandler)this).VirtualView is not Shell shell) return;

		var direction = ((IVisualElementController)shell).EffectiveFlowDirection.HasFlag(EffectiveFlowDirection.RightToLeft)
			? Gtk.TextDirection.Rtl
			: Gtk.TextDirection.Ltr;
		_paned?.SetDirection(direction);
		_flyoutBox?.SetDirection(direction);
	}

	public static void MapFlyoutIcon(ShellHandler handler, Shell shell)
	{
		handler.UpdateDrawerToggleIcon(shell.FlyoutIcon);
	}
}
