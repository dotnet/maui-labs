using System.Collections.Specialized;
using CoreGraphics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using AppKit;
using Foundation;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// Shell handler for macOS. Renders Shell as a split view with:
/// - Left sidebar (flyout) showing Shell items
/// - Right content area showing section tabs and the current page
/// </summary>
public partial class ShellHandler : ViewHandler<Shell, NSView>
{
	public static readonly IPropertyMapper<Shell, ShellHandler> Mapper =
		new PropertyMapper<Shell, ShellHandler>(ViewMapper)
		{
			[nameof(Shell.CurrentItem)] = MapCurrentItem,
			[nameof(Shell.FlyoutBackgroundColor)] = MapFlyoutBackground,
			[nameof(Shell.FlyoutBackground)] = MapFlyoutBackground,
			[nameof(Shell.FlyoutHeaderTemplate)] = MapFlyoutHeader,
			[nameof(Shell.FlyoutHeader)] = MapFlyoutHeader,
			[nameof(Shell.FlyoutFooter)] = MapFlyoutHeader,
			[nameof(Shell.FlyoutFooterTemplate)] = MapFlyoutHeader,
			[nameof(Shell.FlyoutContent)] = MapFlyoutHeader,
			[nameof(Shell.FlyoutContentTemplate)] = MapFlyoutHeader,
			[nameof(Shell.Items)] = MapItems,
			[nameof(Shell.FlyoutItems)] = MapFlyoutItems,
			[nameof(IFlyoutView.FlyoutBehavior)] = MapFlyoutBehavior,
			[nameof(IFlyoutView.IsPresented)] = MapIsPresented,
			[nameof(IFlyoutView.FlyoutWidth)] = MapFlyoutWidth,
		};

	public static readonly CommandMapper<Shell, ShellHandler> CommandMapper =
		new(ViewCommandMapper);

	NSSplitViewController? _splitViewController;
	NSSplitViewItem? _sidebarSplitItem;
	NSView? _sidebarView;
	NSView? _sidebarBackground;
	Brush? _flyoutBrush;
	NSView? _contentView;
	NSObject? _contentFrameChangedObserver;
	NSObject? _sidebarFrameChangedObserver;
	IDisposable? _sidebarCollapsedObserver;
	bool _updatingSidebarCollapse;
	FlyoutBehavior? _flyoutBehavior;
	FlyoutBehavior? _shellFlyoutBehavior;
	// FlyoutIsPresented from before a page-level FlyoutBehavior override, restored when it ends.
	bool? _presentedBeforeOverride;
	View? _flyoutContent;
	View? _flyoutHeader;
	View? _flyoutFooter;
	NSView? _nativeFlyoutContent;
	NSView? _nativeFlyoutHeader;
	NSView? _nativeFlyoutFooter;
	NSView? _currentPageView;
	Page? _currentPage;
	int _pageRenderGeneration;
	Shell? _shell;
	nfloat _flyoutWidth = DefaultSidebarWidth;
	bool _sidebarResizable = true;
	// A FlyoutWidth set while the sidebar is collapsed (see SetSidebarWidth).
	nfloat? _pendingSidebarWidth;
	NSTimer? _sidebarWidthReleaseTimer;
	// The width an animated reopening is heading for, until it settles (see TrackSidebarReopening).
	nfloat? _reopeningSidebarWidth;
	NSTimer? _sidebarReopenTimer;
	static readonly nfloat DefaultSidebarWidth = 300;
	static readonly nfloat MinimumSidebarWidth = 150;
	static readonly nfloat MaximumSidebarWidth = 400;

	// Custom sidebar mode
	NSScrollView? _sidebarScrollView;
	FlippedDocumentView? _sidebarContent;

	// Native sidebar mode (NSOutlineView source list)
	bool _useNativeSidebar;
	NSScrollView? _nativeSidebarScrollView;
	NSOutlineView? _outlineView;
	SidebarOutlineViewDataSource? _outlineDataSource;
	SidebarOutlineViewDelegate? _outlineDelegate;
	// Maps leaf MacOSSidebarItem → (ShellItem, ShellSection, ShellContent)
	Dictionary<MacOSSidebarItem, (ShellItem, ShellSection, ShellContent)>? _itemNavMap;
	readonly HashSet<NSObject> _registeredNativeElements = new();
	bool _isUpdatingSelection;

	public ShellHandler() : base(Mapper, CommandMapper)
	{
	}

	public override void SetVirtualView(IView view)
	{
		if (!ReferenceEquals(_shell, view))
		{
			if (_shell != null)
				ShellSidebarChromeRefresh.Unregister(_shell, this);
			DisconnectShellEvents();
			_flyoutBehavior = null;
			_shellFlyoutBehavior = null;
			_presentedBeforeOverride = null;
			ResetSidebarWidth(view as Shell);
		}
		base.SetVirtualView(view);
		ConnectShellEvents();
		if (_shell != null)
			ShellSidebarChromeRefresh.Register(_shell, RefreshSidebarChrome);
		EnsureShellItemHandlers();
		BuildSidebar();
		ShowCurrentPage();
	}

	/// <summary>
	/// Exposes the NSSplitViewController so WindowHandler can set it as the
	/// window's contentViewController for proper sidebar titlebar integration.
	/// </summary>
	internal NSSplitViewController? SplitViewController => _splitViewController;

	protected override NSView CreatePlatformView()
	{
		_useNativeSidebar = VirtualView is Shell shell && MacOSShell.GetUseNativeSidebar(shell);

		// Sidebar — use NSVisualEffectView for behind-window vibrancy
		// (translucent background that blends with content behind the window)
		_sidebarView = new NSVisualEffectView
		{
			BlendingMode = NSVisualEffectBlendingMode.BehindWindow,
			Material = NSVisualEffectMaterial.Sidebar,
			State = NSVisualEffectState.FollowsWindowActiveState,
		};
		_sidebarView.PostsFrameChangedNotifications = true;
		_sidebarFrameChangedObserver = NSNotificationCenter.DefaultCenter.AddObserver(
			NSView.FrameChangedNotification, _ => OnSidebarFrameChanged(), _sidebarView);

		if (_useNativeSidebar)
		{
			// Native NSOutlineView source list sidebar
			_outlineView = new NSOutlineView
			{
				Style = NSTableViewStyle.SourceList,
				FloatsGroupRows = false,
				RowSizeStyle = NSTableViewRowSizeStyle.Default,
				HeaderView = null,
			};

			var column = new NSTableColumn("SidebarColumn")
			{
				Editable = false,
			};
			_outlineView.AddColumn(column);
			_outlineView.OutlineTableColumn = column;

			_nativeSidebarScrollView = new NSScrollView
			{
				HasVerticalScroller = true,
				HasHorizontalScroller = false,
				AutohidesScrollers = true,
				DrawsBackground = false,
				DocumentView = _outlineView,
				AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable,
			};
			_sidebarView.AddSubview(_nativeSidebarScrollView);
		}
		else
		{
			// Custom sidebar with MAUI-drawn items
			_sidebarScrollView = new NSScrollView
			{
				HasVerticalScroller = true,
				HasHorizontalScroller = false,
				AutohidesScrollers = true,
				DrawsBackground = false,
				AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable,
			};

			_sidebarContent = new FlippedDocumentView();
			_sidebarScrollView.DocumentView = _sidebarContent;
			_sidebarView.AddSubview(_sidebarScrollView);
		}

		// Content area — observe frame changes to re-layout MAUI content
		_contentView = new FlippedDocumentView();
		_contentView.WantsLayer = true;
		_contentView.Layer!.MasksToBounds = false;
		_contentView.PostsFrameChangedNotifications = true;
		_contentFrameChangedObserver = NSNotificationCenter.DefaultCenter.AddObserver(
			NSView.FrameChangedNotification, OnContentFrameChanged, _contentView);

		// Use NSSplitViewController for native inset sidebar appearance
		_splitViewController = new ShellSplitViewController(this);

		var sidebarVC = new NSViewController();
		sidebarVC.View = _sidebarView;

		var contentVC = new NSViewController();
		_contentContainer = new ShellContentContainer(_contentView);
		contentVC.View = _contentContainer;

		_sidebarSplitItem = NSSplitViewItem.CreateSidebar(sidebarVC);
		_sidebarSplitItem.MinimumThickness = MinimumSidebarWidth;
		_sidebarSplitItem.MaximumThickness = MaximumSidebarWidth;
		_sidebarSplitItem.PreferredThicknessFraction = 0;
		_sidebarSplitItem.CanCollapse = false;
		_sidebarSplitItem.AllowsFullHeightLayout = true;
		_sidebarSplitItem.TitlebarSeparatorStyle = NSTitlebarSeparatorStyle.None;

		// Set initial sidebar width via a width constraint on the sidebar view. A Flyout sidebar collapses
		// before it is first laid out, and later reopens at this width.
		if (VirtualView is Shell { FlyoutWidth: > 0 } initialShell)
			_flyoutWidth = (nfloat)initialShell.FlyoutWidth;
		_sidebarView.SetFrameSize(new CoreGraphics.CGSize(_flyoutWidth, _sidebarView.Frame.Height));
		var widthConstraint = _sidebarView.WidthAnchor.ConstraintEqualTo(_flyoutWidth);
		widthConstraint.Priority = 200; // low priority so user can still resize
		widthConstraint.Active = true;

		var contentItem = NSSplitViewItem.CreateContentList(contentVC);
		contentItem.AllowsFullHeightLayout = true;
		contentItem.TitlebarSeparatorStyle = NSTitlebarSeparatorStyle.Line;

		_splitViewController.AddSplitViewItem(_sidebarSplitItem);
		_splitViewController.AddSplitViewItem(contentItem);

		// Apply resize constraint
		_sidebarResizable = VirtualView is not Shell s || MacOSShell.GetIsSidebarResizable(s);
		ApplySidebarThicknessLimits();

		return _splitViewController.View;
	}

	protected override void ConnectHandler(NSView platformView)
	{
		base.ConnectHandler(platformView);
		ConnectShellEvents();
		EnsureShellItemHandlers();

		// Set initial sidebar width
		_splitViewController?.SplitView?.SetPositionOfDivider(_flyoutWidth, 0);

		// The toggle-sidebar command, its menu item and dragging the divider closed collapse the item natively.
		_sidebarCollapsedObserver ??= _sidebarSplitItem?.AddObserver(
			"collapsed", NSKeyValueObservingOptions.New, _ => OnSidebarCollapsedChanged());

		BuildSidebar();
	}

	protected override void DisconnectHandler(NSView platformView)
	{
		UnregisterNativeElements();
		if (_shell != null)
			ShellSidebarChromeRefresh.Unregister(_shell, this);
		DisconnectShellEvents();
		_sidebarCollapsedObserver?.Dispose();
		_sidebarCollapsedObserver = null;
		StopSidebarWidthRelease();
		StopSidebarReopenTracking();
		if (_contentFrameChangedObserver != null)
		{
			NSNotificationCenter.DefaultCenter.RemoveObserver(_contentFrameChangedObserver);
			_contentFrameChangedObserver = null;
		}
		if (_sidebarFrameChangedObserver != null)
		{
			NSNotificationCenter.DefaultCenter.RemoveObserver(_sidebarFrameChangedObserver);
			_sidebarFrameChangedObserver = null;
		}
		AttachFlyoutPart(ref _flyoutContent, ref _nativeFlyoutContent, null);
		AttachFlyoutPart(ref _flyoutHeader, ref _nativeFlyoutHeader, null);
		AttachFlyoutPart(ref _flyoutFooter, ref _nativeFlyoutFooter, null);
		// A reconnected handler creates a new sidebar, so the background view must be created again in it.
		ObserveFlyoutBrush(null);
		_sidebarBackground?.RemoveFromSuperview();
		_sidebarBackground = null;
		_sidebarView = null;
		base.DisconnectHandler(platformView);
	}

	void OnShellItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		EnsureShellItemHandlers();
		BuildSidebar();
	}

	void EnsureShellItemHandlers()
	{
		if (_shell == null || MauiContext == null)
			return;

		foreach (var shellItem in _shell.Items)
		{
			if (shellItem is ShellItem item)
			{
				// Create handler for ShellItem if not already created
				item.Handler ??= ((IElement)item).ToHandler(MauiContext);

				foreach (var section in item.Items)
				{
					if (section is ShellSection shellSection)
					{
						// Create handler for ShellSection if not already created
						shellSection.Handler ??= ((IElement)shellSection).ToHandler(MauiContext);

						foreach (var content in shellSection.Items)
						{
							// Create handler for ShellContent if not already created
							content.Handler ??= ((IElement)content).ToHandler(MauiContext);
						}
					}
				}
			}
		}
	}

	void OnShellNavigating(object? sender, ShellNavigatingEventArgs e)
	{
	}

	void OnShellNavigated(object? sender, ShellNavigatedEventArgs e)
	{
		ShowCurrentPage();
	}

	void OnShellPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(Shell.CurrentItem))
		{
			ShowCurrentPage();
		}
	}

	public override void PlatformArrange(Rect rect)
	{
		base.PlatformArrange(rect);

		if (_contentView == null)
			return;

		if (!_useNativeSidebar)
			LayoutSidebarContent();
		LayoutSidebarChrome();

		if (_currentPageView != null)
		{
			var contentBounds = _contentView.Bounds;
			_currentPageView.SetLayoutFrame(contentBounds);
			LayoutCurrentPage(rect);
		}
	}

	void LayoutSidebarContent()
	{
		if (_sidebarContent == null || _sidebarView == null)
			return;

		var subviews = _sidebarContent.Subviews;
		if (subviews.Length == 0)
			return;

		var width = _sidebarView.Bounds.Width;
		nfloat y = 0;

		foreach (var subview in subviews)
		{
			var height = subview.IntrinsicContentSize.Height;
			if (height <= 0 || height > 10000)
				height = 36;
			subview.Frame = new CGRect(0, y, width, height);
			y += height;
		}

		_sidebarContent.Frame = new CGRect(0, 0, width, y);
	}

	void LayoutCurrentPage(Rect rect)
	{
		if (_currentPage == null || _contentView == null)
			return;

		var contentBounds = _contentView.Bounds;
		_currentPage.Measure((double)contentBounds.Width, (double)contentBounds.Height);
		_currentPage.Arrange(new Rect(0, 0, (double)contentBounds.Width, (double)contentBounds.Height));
	}

	void OnContentFrameChanged(NSNotification notification)
	{
		if (_contentView == null || _currentPageView == null || _currentPage == null)
			return;

		var bounds = _contentView.Bounds;
		if (bounds.Width <= 0 || bounds.Height <= 0)
			return;

		_currentPageView.SetLayoutFrame(bounds);
		_currentPage.Measure((double)bounds.Width, (double)bounds.Height);
		_currentPage.Arrange(new Rect(0, 0, (double)bounds.Width, (double)bounds.Height));
	}

	void BuildSidebar()
	{
		if (_shell == null || MauiContext == null)
			return;

		UnregisterNativeElements();
		if (_useNativeSidebar)
			BuildNativeSidebar();
		else
			BuildCustomSidebar();
		UpdateFlyoutChrome();
	}

	void UpdateFlyoutChrome()
	{
		if (_shell == null || _sidebarView == null || MauiContext == null)
			return;

		var controller = (IShellController)_shell;
		AttachFlyoutPart(ref _flyoutContent, ref _nativeFlyoutContent, controller.FlyoutContent as View);
		AttachFlyoutPart(ref _flyoutHeader, ref _nativeFlyoutHeader, controller.FlyoutHeader as View);
		AttachFlyoutPart(ref _flyoutFooter, ref _nativeFlyoutFooter, controller.FlyoutFooter as View);
		if (_nativeSidebarScrollView != null)
			_nativeSidebarScrollView.Hidden = _flyoutContent != null;
		if (_sidebarScrollView != null)
			_sidebarScrollView.Hidden = _flyoutContent != null;
		LayoutSidebarChrome();
	}

	void AttachFlyoutPart(ref View? previous, ref NSView? native, View? next)
	{
		var contextChanged = next != null && !ReferenceEquals(next.Handler?.MauiContext, MauiContext);
		if (!ReferenceEquals(previous, next) || next != null && (native == null || contextChanged))
		{
			native?.RemoveFromSuperview();
			if (previous != null)
				previous.MeasureInvalidated -= OnFlyoutPartMeasureInvalidated;
			if (previous != null && (!ReferenceEquals(previous, next) || contextChanged))
				previous.Handler?.DisconnectHandler();
			previous = next;
			native = next?.ToMacOSPlatform(MauiContext!);
			if (next != null)
				next.MeasureInvalidated += OnFlyoutPartMeasureInvalidated;
		}
		if (native != null && native.Superview != _sidebarView)
			_sidebarView!.AddSubview(native);
	}

	void OnFlyoutPartMeasureInvalidated(object? sender, EventArgs e) => LayoutSidebarChrome();

	internal void RefreshSidebarChrome() => LayoutSidebarChrome();

	bool _layingOutSidebarChrome;
	bool _sidebarChromeLayoutPending;

	void LayoutSidebarChrome()
	{
		// Arranging a part can invalidate another part's measure; rerun instead of re-entering.
		if (_layingOutSidebarChrome)
		{
			_sidebarChromeLayoutPending = true;
			return;
		}
		_layingOutSidebarChrome = true;
		try
		{
			var passes = 0;
			do
			{
				_sidebarChromeLayoutPending = false;
				LayoutSidebarChromeCore();
			} while (_sidebarChromeLayoutPending && ++passes < 4);
		}
		finally
		{
			_layingOutSidebarChrome = false;
		}
	}

	void LayoutSidebarChromeCore()
	{
		if (_sidebarView == null)
			return;
		var bounds = _sidebarView.Bounds;
		if (bounds.Width <= 0 || bounds.Height <= 0)
			return;
		var width = (double)bounds.Width;
		var height = (double)bounds.Height;
		var titlebarInset = 0d;
		if ((_flyoutContent != null || _flyoutHeader != null) && _sidebarView.Window is { } window)
		{
			var contentBounds = _sidebarView.ConvertRectFromView(window.ContentLayoutRect, null);
			titlebarInset = Math.Clamp((double)(
				bounds.Y + bounds.Height - contentBounds.Y - contentBounds.Height), 0, height);
		}
		var budget = Math.Max(0, height - titlebarInset);
		var top = _flyoutHeader?.Measure(width, budget).Height ?? 0;
		top = Math.Min(budget, Math.Max(0, top));
		var bottom = LayoutFlyoutPart(_flyoutFooter, _nativeFlyoutFooter, width, 0, budget - top);
		LayoutFlyoutPart(_flyoutHeader, _nativeFlyoutHeader, width, height - titlebarInset - top, top);
		var available = Math.Max(0, budget - top - bottom);
		if (_flyoutContent != null && _nativeFlyoutContent != null)
		{
			_flyoutContent.Measure(width, available);
			_flyoutContent.Arrange(new Rect(0, bottom, width, available));
			_nativeFlyoutContent.SetLayoutFrame(new CGRect(0, bottom, width, available));
		}
		else
		{
			var scroll = _nativeSidebarScrollView ?? _sidebarScrollView;
			if (scroll != null)
				scroll.Frame = new CGRect(0, bottom, width, available);
		}
	}

	static double LayoutFlyoutPart(View? source, NSView? native, double width, double y, double height)
	{
		if (source == null || native == null)
			return 0;
		var desired = source.Measure(width, height);
		var partHeight = Math.Min(height, Math.Max(0, desired.Height));
		source.Arrange(new Rect(0, y, width, partHeight));
		native.SetLayoutFrame(new CGRect(0, y, width, partHeight));
		return partHeight;
	}

	void BuildNativeSidebar()
	{
		if (_outlineView == null || _shell == null)
			return;

		// Convert Shell.Items → MacOSSidebarItem hierarchy
		var sidebarItems = new List<MacOSSidebarItem>();
		_itemNavMap = new Dictionary<MacOSSidebarItem, (ShellItem, ShellSection, ShellContent)>();

		foreach (var shellItem in _shell.Items)
		{
			if (shellItem is not ShellItem item)
				continue;

			var sections = item.Items.ToList();
			var allContents = sections.SelectMany(s => s.Items).ToList();

			if (allContents.Count > 1 && !string.IsNullOrEmpty(item.Title))
			{
				// Group with children
				var group = new MacOSSidebarItem
				{
					Title = item.Title,
					Children = new List<MacOSSidebarItem>(),
				};

				foreach (var section in sections)
				{
					if (section is ShellSection shellSection)
					{
						foreach (var content in shellSection.Items)
						{
							var child = new MacOSSidebarItem
							{
								Title = content.Title ?? shellSection.Title ?? item.Title ?? "Page",
								SystemImage = GetSystemImageForContent(content, shellSection, item),
							};
							group.Children.Add(child);
							_itemNavMap[child] = (item, shellSection, content);
						}
					}
				}

				sidebarItems.Add(group);
			}
			else
			{
				// Single item (no group header)
				foreach (var section in sections)
				{
					if (section is ShellSection shellSection)
					{
						foreach (var content in shellSection.Items)
						{
							var leaf = new MacOSSidebarItem
							{
								Title = content.Title ?? shellSection.Title ?? item.Title ?? "Page",
								SystemImage = GetSystemImageForContent(content, shellSection, item),
							};
							sidebarItems.Add(leaf);
							_itemNavMap[leaf] = (item, shellSection, content);
						}
					}
				}
			}
		}

		_outlineDataSource = new SidebarOutlineViewDataSource(sidebarItems);
		_outlineDelegate = new SidebarOutlineViewDelegate(
			_outlineDataSource,
			OnNativeSidebarItemSelected,
			OnNativeSidebarItemRealized);

		_outlineView.DataSource = _outlineDataSource;
		_outlineView.Delegate = _outlineDelegate;
		_outlineView.ReloadData();

		// Expand all groups and select current item
		foreach (var item in sidebarItems)
		{
			if (item.IsGroup)
			{
				var wrapper = _outlineDataSource.GetWrapper(item);
				_outlineView.ExpandItem(wrapper);
			}
		}

		SelectCurrentItemInOutlineView();
	}

	void SelectCurrentItemInOutlineView()
	{
		if (_outlineView == null || _shell == null || _itemNavMap == null || _outlineDataSource == null)
			return;

		_isUpdatingSelection = true;
		try
		{
			var currentItem = _shell.CurrentItem;
			var currentSection = currentItem?.CurrentItem;
			var currentContent = currentSection?.CurrentItem;

			foreach (var kvp in _itemNavMap)
			{
				if (kvp.Value.Item1 == currentItem &&
					kvp.Value.Item2 == currentSection &&
					kvp.Value.Item3 == currentContent)
				{
					var wrapper = _outlineDataSource.GetWrapper(kvp.Key);
					var row = _outlineView.RowForItem(wrapper);
					if (row >= 0)
					{
						_outlineView.SelectRow(row, false);
					}
					break;
				}
			}
		}
		finally
		{
			_isUpdatingSelection = false;
		}
	}

	void OnNativeSidebarItemSelected(MacOSSidebarItem sidebarItem)
	{
		if (_shell == null || _itemNavMap == null || _isUpdatingSelection)
			return;

		if (_itemNavMap.TryGetValue(sidebarItem, out var nav))
		{
			_shell.CurrentItem = nav.Item1;
			nav.Item1.CurrentItem = nav.Item2;
			nav.Item2.CurrentItem = nav.Item3;

			// ShowCurrentPage must be called explicitly because Shell.CurrentItem
			// PropertyChanged won't fire when navigating within the same FlyoutItem
			ShowCurrentPage();
		}
	}

	/// <summary>
	/// Gets the SF Symbol name for a Shell content item, checking attached properties
	/// on content → section → item in priority order.
	/// </summary>
	static string? GetSystemImageForContent(ShellContent content, ShellSection section, ShellItem item)
	{
		// Check MacOSShell.SystemImage attached property (content → section → item)
		var image = MacOSShell.GetSystemImage(content);
		if (!string.IsNullOrEmpty(image)) return image;

		image = MacOSShell.GetSystemImage(section);
		if (!string.IsNullOrEmpty(image)) return image;

		image = MacOSShell.GetSystemImage(item);
		if (!string.IsNullOrEmpty(image)) return image;

		return null;
	}

	void BuildCustomSidebar()
	{
		if (_sidebarContent == null || _shell == null || MauiContext == null)
			return;

		UnregisterNativeElements();
		// Clear existing sidebar items
		foreach (var subview in _sidebarContent.Subviews)
			subview.RemoveFromSuperview();

		// Add items from Shell.Items (ShellItem collection)
		foreach (var shellItem in _shell.Items)
		{
			if (shellItem is not ShellItem item)
				continue;

			var sections = item.Items.ToList();
			var allContents = sections.SelectMany(s => s.Items).ToList();
			var hasMultipleContents = allContents.Count > 1;

			// Show group header if FlyoutItem has multiple children
			if (hasMultipleContents && !string.IsNullOrEmpty(item.Title))
			{
				_sidebarContent.AddSubview(new SidebarGroupHeaderView(item.Title));
			}

			foreach (var section in sections)
			{
				if (section is ShellSection shellSection)
				{
					foreach (var content in shellSection.Items)
					{
						AddSidebarItem(content.Title ?? shellSection.Title ?? item.Title ?? "Page",
							content.Icon ?? shellSection.Icon ?? item.Icon,
							shellItem, shellSection, content, hasMultipleContents);
					}
				}
			}
		}

		LayoutSidebarContent();
	}

	void AddSidebarItem(string title, ImageSource? icon, ShellItem shellItem, ShellSection section, ShellContent content, bool indented)
	{
		var itemView = new SidebarItemView(title, indented, () =>
		{
			if (_shell == null)
				return;

			// Navigate to the selected item
			_shell.CurrentItem = shellItem;
			shellItem.CurrentItem = section;
			section.CurrentItem = content;
		});

		// Highlight if this is the current item
		if (_shell?.CurrentItem == shellItem &&
			shellItem.CurrentItem == section &&
			section.CurrentItem == content)
		{
			itemView.SetSelected(true);
		}

		RegisterNativeElement(content, itemView, "ShellFlyout");
		_sidebarContent!.AddSubview(itemView);
	}

	void OnNativeSidebarItemRealized(MacOSSidebarItem sidebarItem, NSView nativeView)
	{
		if (_itemNavMap != null &&
			_itemNavMap.TryGetValue(sidebarItem, out var navigation))
		{
			RegisterNativeElement(navigation.Item3, nativeView, "ShellFlyout");
		}
	}

	void RegisterNativeElement(object owner, NSObject nativeElement, string role)
	{
		NativeElementDiagnosticsBridge.Register(owner, nativeElement, role);
		_registeredNativeElements.Add(nativeElement);
	}

	void UnregisterNativeElements()
	{
		foreach (var nativeElement in _registeredNativeElements)
			NativeElementDiagnosticsBridge.Unregister(nativeElement);
		_registeredNativeElements.Clear();
	}

	internal void ShowCurrentPage()
	{
		// Must run on main thread — AppKit view creation/manipulation
		// crashes with SIGSEGV when called from background threads
		// (e.g., when Shell.GoToAsync is called from a non-UI thread).
		if (!NSThread.IsMain)
		{
			NSApplication.SharedApplication.InvokeOnMainThread(ShowCurrentPage);
			return;
		}

		var contentView = _contentView;
		var shell = _shell;
		var context = MauiContext;
		if (contentView == null || shell == null || context == null)
			return;

		var renderGeneration = ++_pageRenderGeneration;
		Page? page = null;

		// Check if there are pushed pages on the ShellSection navigation stack
		var currentItem = shell.CurrentItem;
		if (currentItem?.CurrentItem is ShellSection section)
		{
			var navStack = section.Navigation?.NavigationStack;
			if (navStack != null && navStack.Count > 1)
			{
				// Show the topmost pushed page
				page = navStack[^1];
			}
		}

		// Fall back to root content from ShellContent
		if (page == null &&
			currentItem?.CurrentItem?.CurrentItem is ShellContent shellContent &&
			shellContent is IShellContentController controller)
		{
			page = controller.GetOrCreateContent();
		}

		// Lazy content and native lifecycle callbacks can render a newer destination.
		if (!IsCurrentRender())
			return;

		if (page != null)
		{
			try
			{
				var platformView = ReferenceEquals(page.Handler?.MauiContext, context) &&
					page.Handler?.PlatformView is NSView existingView && existingView.Handle != IntPtr.Zero
					? existingView
					: ((IView)page).ToMacOSPlatform(context);
				if (!IsCurrentRender())
					return;

				platformView.SetLayoutFrame(contentView.Bounds);
				platformView.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
				if (!IsCurrentRender())
					return;

				if (!ReferenceEquals(page, _currentPage) || !ReferenceEquals(platformView, _currentPageView) ||
					!ReferenceEquals(platformView.Superview, contentView))
				{
					ClearCurrentPageView();
					if (!IsCurrentRender())
						return;

					_currentPage = page;
					_currentPageView = platformView;
					contentView.AddSubview(platformView);
					if (!IsCurrentRender())
						return;
				}

				// Measure and arrange
				var bounds = contentView.Bounds;
				if (bounds.Width > 0 && bounds.Height > 0)
				{
					page.Measure((double)bounds.Width, (double)bounds.Height);
					page.Arrange(new Rect(0, 0, (double)bounds.Width, (double)bounds.Height));
				}
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine($"[ShellHandler.ShowCurrentPage] Failed to create page view: {ex.Message}");
			}
		}
		else
		{
			ClearCurrentPageView();
		}

		if (!IsCurrentRender())
			return;

		// Update sidebar selection
		if (_useNativeSidebar)
			SelectCurrentItemInOutlineView();
		else
			BuildCustomSidebar();

		// Notify WindowHandler to refresh toolbar (back button, title, toolbar items)
		_tabCoordinator?.SetPage(_currentPage);
		UpdateTabs();
		NotifyToolbarRefresh();

		bool IsCurrentRender() =>
			renderGeneration == _pageRenderGeneration &&
			ReferenceEquals(shell, _shell) && ReferenceEquals(contentView, _contentView) &&
			ReferenceEquals(context, MauiContext);
	}

	void ClearCurrentPageView()
	{
		var previousView = _currentPageView;
		_currentPageView = null;
		_currentPage = null;
		if (previousView != null && previousView.Handle != IntPtr.Zero)
			previousView.RemoveFromSuperview();
	}

	void NotifyToolbarRefresh()
	{
		if (_shell?.Window?.Handler is WindowHandler windowHandler)
		{
			windowHandler.RefreshToolbar();
		}
	}

	// Property mappers

	public static void MapCurrentItem(ShellHandler handler, Shell shell)
	{
		handler.ShowCurrentPage();
	}

	public static void MapFlyoutBackground(ShellHandler handler, Shell shell)
	{
		handler.UpdateFlyoutBackground(shell);
	}

	// As on .NET MAUI's other platforms, a FlyoutBackground brush wins over FlyoutBackgroundColor. The sidebar
	// material draws over the effect view's own layer, so the background is painted by a view beneath the sidebar's
	// content that fills the whole column, including the strip under the title bar. Without one the material shows.
	void UpdateFlyoutBackground(Shell shell)
	{
		ObserveFlyoutBrush(shell.FlyoutBackground);
		if (_sidebarView == null)
			return;

		Paint? background = !Brush.IsNullOrEmpty(shell.FlyoutBackground)
			? shell.FlyoutBackground
			: shell.FlyoutBackgroundColor is { } color && !IsDefaultFlyoutBackgroundColor(color) ? new SolidPaint(color) : null;
		if (background == null)
		{
			if (_sidebarBackground != null)
				_sidebarBackground.Hidden = true;
			return;
		}

		if (_sidebarBackground == null)
		{
			_sidebarBackground = new SidebarBackgroundView
			{
				Frame = _sidebarView.Bounds,
				AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable,
			};
			_sidebarView.AddSubview(_sidebarBackground, NSWindowOrderingMode.Below, null);
		}
		_sidebarBackground.Hidden = false;
		MacOSViewHandler<IView, NSView>.UpdateBackground(_sidebarBackground, background);
	}

	// A Shell binds FlyoutBackgroundColor to white, or black in the dark theme, when it is created, as the default
	// other platforms paint. That default keeps the AppKit sidebar material; a FlyoutBackground brush paints any color.
	static bool IsDefaultFlyoutBackgroundColor(Color color) =>
		color.Equals(Application.Current?.RequestedTheme == ApplicationModel.AppTheme.Dark ? Colors.Black : Colors.White);

	// Shell doesn't raise FlyoutBackground when the assigned brush itself changes (a SolidColorBrush's Color, or a
	// gradient's stops or points), unlike VisualElement.Background, so the handler follows the brush it shows.
	void ObserveFlyoutBrush(Brush? brush)
	{
		if (ReferenceEquals(brush, Brush.Default))
			brush = null;
		if (ReferenceEquals(_flyoutBrush, brush))
			return;
		if (_flyoutBrush != null)
		{
			_flyoutBrush.PropertyChanged -= OnFlyoutBrushChanged;
			if (_flyoutBrush is GradientBrush oldGradient)
				oldGradient.InvalidateGradientBrushRequested -= OnFlyoutBrushChanged;
		}
		_flyoutBrush = brush;
		if (brush != null)
		{
			brush.PropertyChanged += OnFlyoutBrushChanged;
			if (brush is GradientBrush gradient)
				gradient.InvalidateGradientBrushRequested += OnFlyoutBrushChanged;
		}
	}

	// A brush can be changed on any thread, so the sidebar is repainted on the main thread, by a handler that is
	// still connected and still showing that brush. Shell keeps an equal brush assigned in its place without raising
	// FlyoutBackground (as for VisualElement.Background), so a change to the previous instance repaints from, and
	// follows, the brush the Shell now holds.
	void OnFlyoutBrushChanged(object? sender, EventArgs e)
	{
		if (NSThread.IsMain)
			RepaintFlyoutBrush(sender);
		else
			NSApplication.SharedApplication.BeginInvokeOnMainThread(() => RepaintFlyoutBrush(sender));
	}

	void RepaintFlyoutBrush(object? sender)
	{
		if (_shell is { } shell && _sidebarView != null && ReferenceEquals(sender, _flyoutBrush))
			UpdateFlyoutBackground(shell);
	}

	public static void MapFlyoutHeader(ShellHandler handler, Shell shell)
	{
		handler.UpdateFlyoutChrome();
	}

	public static void MapItems(ShellHandler handler, Shell shell)
	{
		handler.BuildSidebar();
		handler.UpdateValue(nameof(Shell.CurrentItem));
	}

	public static void MapFlyoutItems(ShellHandler handler, Shell shell)
	{
		handler.BuildSidebar();
	}

	// The mappers run while the handler rebinds, before _shell follows VirtualView, so they use their Shell.
	// Shell also maps FlyoutBehavior on navigation and on page-level overrides; act only when the effective
	// behavior changes.
	public static void MapFlyoutBehavior(ShellHandler handler, Shell shell)
	{
		var behavior = ((IFlyoutView)shell).FlyoutBehavior;
		var previous = handler._flyoutBehavior;
		var changed = behavior != previous;
		handler._flyoutBehavior = behavior;
		// Shell maps FlyoutBehavior when its own value changes even if a page override keeps the effective one.
		// Once the Shell itself forces Locked or Disabled, ShellFlyoutRenderer's write-back applies instead of the
		// page override's restore.
		var shellBehavior = shell.FlyoutBehavior;
		if (shellBehavior != handler._shellFlyoutBehavior && shellBehavior != FlyoutBehavior.Flyout)
			handler._presentedBeforeOverride = null;
		handler._shellFlyoutBehavior = shellBehavior;
		if (changed)
			handler.UpdatePresentedForBehavior(shell, previous, behavior);
		handler.UpdateSidebarPresentation(shell);
		if (!changed)
			return;
		if (shell.Window?.Handler is WindowHandler windowHandler)
			windowHandler.RefreshToolbar();
		MenuBarRefresh.Request();
	}

	// Like iOS/Mac Catalyst's ShellFlyoutRenderer, Locked presents the flyout and Disabled dismisses it, so after a
	// change to the Shell's own behavior a later switch back to Flyout keeps that state. A page (or item) that
	// overrides the behavior only borrows the sidebar, though: whether it was open is a lasting choice on the Mac,
	// so the state from before the override comes back when the effective behavior returns to Flyout.
	void UpdatePresentedForBehavior(Shell shell, FlyoutBehavior? previous, FlyoutBehavior behavior)
	{
		if (behavior == FlyoutBehavior.Flyout)
		{
			if (_presentedBeforeOverride is { } presented && shell.FlyoutIsPresented != presented)
				shell.SetValueFromRenderer(Shell.FlyoutIsPresentedProperty, presented);
			_presentedBeforeOverride = null;
			return;
		}

		// A page override starts when the effective behavior leaves Flyout, or is already in effect when the
		// handler binds (or rebinds) to the Shell.
		if (behavior == shell.FlyoutBehavior)
			_presentedBeforeOverride = null;
		else if (previous is null or FlyoutBehavior.Flyout)
			_presentedBeforeOverride = shell.FlyoutIsPresented;

		var forced = behavior == FlyoutBehavior.Locked;
		if (shell.FlyoutIsPresented != forced)
			shell.SetValueFromRenderer(Shell.FlyoutIsPresentedProperty, forced);
	}


	public static void MapIsPresented(ShellHandler handler, Shell shell)
	{
		// A Locked sidebar stays open and a Disabled one hidden, so a FlyoutIsPresented set from code is written
		// back to match the screen rather than left to drift (e.g. in a two-way binding). While a page override
		// borrows the sidebar, a value the app sets is still its request for when the override ends. The property
		// otherwise always holds the forced value then (MAUI applies the write-back after the app's change, so its
		// echo can't be told apart by timing), so any other value is the app's.
		var behavior = ((IFlyoutView)shell).FlyoutBehavior;
		var forced = behavior == FlyoutBehavior.Locked;
		if (behavior != FlyoutBehavior.Flyout && shell.FlyoutIsPresented != forced)
		{
			if (handler._presentedBeforeOverride != null)
				handler._presentedBeforeOverride = shell.FlyoutIsPresented;
			shell.SetValueFromRenderer(Shell.FlyoutIsPresentedProperty, forced);
			return;
		}
		handler.UpdateSidebarPresentation(shell);
	}

	public static void MapFlyoutWidth(ShellHandler handler, Shell shell)
	{
		if (shell.FlyoutWidth > 0)
		{
			handler._flyoutWidth = (nfloat)shell.FlyoutWidth;
			handler.SetSidebarWidth(handler._flyoutWidth);
		}
	}

	/// <summary>
	/// Locked keeps the sidebar open and Disabled keeps it closed; only Flyout lets the user collapse it,
	/// and then FlyoutIsPresented decides whether it is open.
	/// </summary>
	void UpdateSidebarPresentation(Shell shell)
	{
		if (_sidebarSplitItem == null)
			return;

		// IFlyoutView.FlyoutBehavior is the effective value, including a Shell.FlyoutBehavior set on the page.
		var behavior = ((IFlyoutView)shell).FlyoutBehavior;
		var collapsed = behavior switch
		{
			FlyoutBehavior.Disabled => true,
			FlyoutBehavior.Locked => false,
			_ => !shell.FlyoutIsPresented,
		};

		_updatingSidebarCollapse = true;
		try
		{
			_sidebarSplitItem.CanCollapse = behavior == FlyoutBehavior.Flyout;
			if (_sidebarSplitItem.Collapsed != collapsed)
				_sidebarSplitItem.Collapsed = collapsed;
		}
		finally
		{
			_updatingSidebarCollapse = false;
		}
		ReleaseSidebarWidthAfterReopen();
	}

	// A rebound Shell starts from its own width settings: a width held for the previous Shell and its
	// IsSidebarResizable don't carry over, and a Shell without a FlyoutWidth gets the default width.
	void ResetSidebarWidth(Shell? shell)
	{
		StopSidebarWidthRelease();
		StopSidebarReopenTracking();
		_pendingSidebarWidth = null;
		_flyoutWidth = shell is { FlyoutWidth: > 0 } ? (nfloat)shell.FlyoutWidth : DefaultSidebarWidth;
		_sidebarResizable = shell == null || MacOSShell.GetIsSidebarResizable(shell);
		ApplySidebarThicknessLimits();
		SetSidebarWidth(_flyoutWidth);
	}

	// Repositioning the divider would reopen a collapsed sidebar. So a width set while collapsed is held as the
	// sidebar's minimum and maximum thickness, with no layout until it reopens: reopening without animation
	// (FlyoutIsPresented, or the toggle while a width is held) lands on that width, and the normal limits
	// return afterwards.
	void SetSidebarWidth(nfloat width)
	{
		if (_sidebarSplitItem == null)
			return;
		var target = AlignSidebarWidth(width);
		if (_sidebarSplitItem.Collapsed)
		{
			_pendingSidebarWidth = target;
			_sidebarSplitItem.MinimumThickness = target;
			_sidebarSplitItem.MaximumThickness = target;
			return;
		}

		_pendingSidebarWidth = null;
		// A width set while the sidebar is reopening is the one a collapse before it settles holds.
		if (_reopeningSidebarWidth != null)
			_reopeningSidebarWidth = target;
		ApplySidebarThicknessLimits();
		_splitViewController?.SplitView?.SetPositionOfDivider(target, 0);
	}

	// A resizable sidebar keeps to the range the user can drag it in, so a width outside it never shows first and
	// snaps later. The width is aligned to the display's pixels, where AppKit places the divider.
	nfloat AlignSidebarWidth(nfloat width)
	{
		var scale = (double)(_sidebarView?.Window?.BackingScaleFactor ?? NSScreen.MainScreen?.BackingScaleFactor ?? 1);
		var aligned = Math.Round((double)width * scale) / scale;
		return (nfloat)(_sidebarResizable
			? Math.Clamp(aligned, (double)MinimumSidebarWidth, (double)MaximumSidebarWidth)
			: aligned);
	}

	// A fixed-width (IsSidebarResizable=false) sidebar is pinned to FlyoutWidth; otherwise the user can drag it.
	void ApplySidebarThicknessLimits()
	{
		if (_sidebarSplitItem == null)
			return;
		var fixedWidth = AlignSidebarWidth(_flyoutWidth);
		_sidebarSplitItem.MinimumThickness = _sidebarResizable ? MinimumSidebarWidth : fixedWidth;
		_sidebarSplitItem.MaximumThickness = _sidebarResizable ? MaximumSidebarWidth : fixedWidth;
	}

	// Once the reopened sidebar has settled, the user can resize it again, whatever width AppKit settled on: the
	// window may be too narrow for the held width, or the divider rounded to another pixel. The toggle animates
	// the reopening, so the release waits until the width reaches the held width or stops changing; a sidebar
	// that settled elsewhere gets one layout pass with the limits still held first. No frame change need follow
	// the reopening when the hidden sidebar already has the width, so this runs when it reopens as well as when
	// its frame changes.
	void ReleaseSidebarWidthAfterReopen()
	{
		if (_pendingSidebarWidth == null || _sidebarSplitItem is not { Collapsed: false } || _sidebarWidthReleaseTimer != null)
			return;
		nfloat? previousWidth = null;
		var checks = 0;
		_sidebarWidthReleaseTimer = NSTimer.CreateRepeatingScheduledTimer(0.05, timer =>
		{
			var width = _sidebarView?.Frame.Width;
			var settled = _pendingSidebarWidth is { } target && width is { } current &&
				(Math.Abs(current - target) < 1 || current == previousWidth || ++checks >= 20);
			previousWidth = width;
			if (settled || _pendingSidebarWidth == null || _sidebarSplitItem is not { Collapsed: false })
			{
				StopSidebarWidthRelease();
				if (settled && _sidebarSplitItem is { Collapsed: false })
				{
					_splitViewController?.SplitView?.LayoutSubtreeIfNeeded();
					_pendingSidebarWidth = null;
					ApplySidebarThicknessLimits();
				}
			}
		});
	}

	// The toggle animates the sidebar back to the width it had when it collapsed. With a FlyoutWidth set since,
	// it reopens without the animation instead, as FlyoutIsPresented does, so it lands on that width directly.
	bool ReopenSidebarAtPendingWidth()
	{
		if (_pendingSidebarWidth == null || _sidebarSplitItem is not { Collapsed: true, CanCollapse: true })
			return false;
		_sidebarSplitItem.Collapsed = false;
		return true;
	}

	// Flipped like MAUI's own views, so gradient start and end points follow MAUI's top-left origin. It only paints:
	// clicks and title-bar drags reach the sidebar beneath it, as without a background.
	sealed class SidebarBackgroundView : NSView
	{
		public override bool IsFlipped => true;

		public override NSView? HitTest(CGPoint point) => null;
	}

	sealed class ShellSplitViewController(ShellHandler handler) : NSSplitViewController
	{
		readonly WeakReference<ShellHandler> _handler = new(handler);

		public override void ToggleSidebar(NSObject? sender)
		{
			if (!_handler.TryGetTarget(out var shellHandler) || !shellHandler.ReopenSidebarAtPendingWidth())
				base.ToggleSidebar(sender);
		}
	}

	void StopSidebarWidthRelease()
	{
		_sidebarWidthReleaseTimer?.Invalidate();
		_sidebarWidthReleaseTimer = null;
	}

	// The toggle reopens the sidebar with an animation. Collapsing it again before that settles (the toggle clicked
	// twice, or FlyoutIsPresented set back) leaves AppKit with the partly opened width, at least the minimum, as the
	// width to reopen to, so FlyoutWidth or the width the user chose would be lost from then on. Until the
	// reopening settles, a collapse holds the width it was heading for instead, as for a FlyoutWidth set while
	// collapsed. A held width reopens without the animation, so only an unheld reopening is tracked.
	void TrackSidebarReopening()
	{
		if (_sidebarSplitItem == null || _sidebarView == null)
			return;
		if (_sidebarSplitItem.Collapsed)
		{
			if (_reopeningSidebarWidth is { } width)
			{
				StopSidebarReopenTracking();
				SetSidebarWidth(width);
			}
			return;
		}
		if (_pendingSidebarWidth != null || _sidebarReopenTimer != null)
			return;

		// While collapsed the sidebar view keeps the width AppKit reopens it to; the content shows the animation. An
		// occluded window can stall the animation, so it is tracked until the content has made room for the sidebar,
		// or for a few seconds when the window is too narrow for it to.
		_reopeningSidebarWidth = _sidebarView.Frame.Width;
		var checks = 0;
		_sidebarReopenTimer = NSTimer.CreateRepeatingScheduledTimer(0.05, timer =>
		{
			var room = (_splitViewController?.SplitView?.Frame.Width ?? 0) - (_contentContainer?.Frame.Width ?? 0);
			if (room >= (_reopeningSidebarWidth ?? 0) - 1 || ++checks >= 100 || _sidebarSplitItem is not { Collapsed: false })
				StopSidebarReopenTracking();
		});
	}

	void StopSidebarReopenTracking()
	{
		_sidebarReopenTimer?.Invalidate();
		_sidebarReopenTimer = null;
		_reopeningSidebarWidth = null;
	}

	void OnSidebarFrameChanged()
	{
		ReleaseSidebarWidthAfterReopen();
		// The custom sidebar's rows have explicit frames, so they follow a reopened or dragged sidebar here.
		if (!_useNativeSidebar)
			LayoutSidebarContent();
		LayoutSidebarChrome();
	}

	void OnSidebarCollapsedChanged()
	{
		TrackSidebarReopening();
		ReleaseSidebarWidthAfterReopen();

		// AppKit only lets the user collapse a Flyout sidebar (CanCollapse), so other changes are our own.
		var shell = VirtualView;
		if (_updatingSidebarCollapse || _sidebarSplitItem == null || shell == null ||
			((IFlyoutView)shell).FlyoutBehavior != FlyoutBehavior.Flyout)
			return;

		var presented = !_sidebarSplitItem.Collapsed;
		if (shell.FlyoutIsPresented != presented)
			shell.SetValueFromRenderer(Shell.FlyoutIsPresentedProperty, presented);
	}

	/// <summary>
	/// A non-interactive group header label for the sidebar.
	/// </summary>
	class SidebarGroupHeaderView : NSView
	{
		readonly NSTextField _label;

		public SidebarGroupHeaderView(string title)
		{
			_label = new NSTextField
			{
				StringValue = title.ToUpperInvariant(),
				Editable = false,
				Bordered = false,
				DrawsBackground = false,
				Font = NSFont.BoldSystemFontOfSize(10)!,
				TextColor = NSColor.SecondaryLabel,
				LineBreakMode = NSLineBreakMode.TruncatingTail,
			};
			AddSubview(_label);
		}

		public override CGSize IntrinsicContentSize => new CGSize(NSView.NoIntrinsicMetric, 28);

		public override void Layout()
		{
			base.Layout();
			_label.Frame = new CGRect(16, 10, Bounds.Width - 32, 14);
		}
	}

	/// <summary>
	/// A simple sidebar item view using native NSTextField and NSView.
	/// </summary>
	class SidebarItemView : NSView
	{
		readonly NSTextField _label;
		readonly Action _onTap;
		readonly bool _indented;
		bool _isSelected;
		NSTrackingArea? _trackingArea;

		public SidebarItemView(string title, bool indented, Action onTap)
		{
			_onTap = onTap;
			_indented = indented;
			WantsLayer = true;
			Layer!.CornerRadius = 6;

			_label = new NSTextField
			{
				StringValue = title,
				Editable = false,
				Bordered = false,
				DrawsBackground = false,
				Font = NSFont.SystemFontOfSize(13)!,
				TextColor = NSColor.Label,
				LineBreakMode = NSLineBreakMode.TruncatingTail,
			};

			AddSubview(_label);
		}

		public override CGSize IntrinsicContentSize => new CGSize(NSView.NoIntrinsicMetric, 30);

		public override void Layout()
		{
			base.Layout();
			var leftPad = _indented ? (nfloat)28 : (nfloat)16;
			_label.Frame = new CGRect(leftPad, 5, Bounds.Width - leftPad - 12, 20);
		}

		public void SetSelected(bool selected)
		{
			_isSelected = selected;
			Layer!.BackgroundColor = selected
				? NSColor.SelectedContentBackground.CGColor
				: NSColor.Clear.CGColor;
			_label.TextColor = selected ? NSColor.White : NSColor.Label;
		}

		public override void MouseDown(NSEvent theEvent)
		{
			base.MouseDown(theEvent);
			_onTap();
		}

		public override void UpdateTrackingAreas()
		{
			base.UpdateTrackingAreas();

			if (_trackingArea != null)
				RemoveTrackingArea(_trackingArea);

			_trackingArea = new NSTrackingArea(
				Bounds,
				NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveInKeyWindow,
				this,
				null);
			AddTrackingArea(_trackingArea);
		}

		public override void MouseEntered(NSEvent theEvent)
		{
			base.MouseEntered(theEvent);
			if (!_isSelected)
				Layer!.BackgroundColor = NSColor.UnemphasizedSelectedContentBackground.CGColor;
		}

		public override void MouseExited(NSEvent theEvent)
		{
			base.MouseExited(theEvent);
			if (!_isSelected)
				Layer!.BackgroundColor = NSColor.Clear.CGColor;
		}
	}

}
