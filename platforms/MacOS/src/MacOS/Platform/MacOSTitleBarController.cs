using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

internal enum MacOSTitleBarPlacement
{
	/// <summary>No TitleBar, or a hidden one: the window looks and lays out exactly as without one.</summary>
	None,

	/// <summary>A band at the top of the plain root's content, under a transparent titlebar.</summary>
	Inline,

	/// <summary>A fixed-height bottom titlebar accessory, a row below the native titlebar and toolbar.</summary>
	Stacked,
}

/// <summary>
/// Places a window's <c>TitleBar</c> (design record: platforms/MacOS/docs/design/window-titlebar.md).
/// A plain root shows it inline while its toolbar is empty; otherwise, and always for a split (sidebar) root, it is
/// stacked, so it can never cover a toolbar item, the sidebar toggle or the traffic lights. While it is visible the
/// toolbar leaves out its default page-title item. Mode switches are immediate, not animated.
/// </summary>
internal sealed class MacOSTitleBarController : IDisposable
{
	internal const string ActiveState = "TitleBarTitleActive";
	internal const string InactiveState = "TitleBarTitleInactive";
	const double TrafficLightSpacing = 8;

	readonly WeakReference<WindowHandler> _handler;
	readonly NSWindow _window;
	readonly List<NSObject> _observers = new();
	readonly IDisposable _contentLayoutObserver;
	readonly MacOSTitleBarHost _host;
	IView? _titleBar;
	Window? _mauiWindow;
	NSTitlebarAccessoryViewController? _accessory;
	NSView? _inlineContainer;
	MacOSToolbarManager? _toolbar;
	TitleBarTemplateAdapter? _adapter;
	object? _templateRoot;
	nfloat _measuredWidth = -1;
	nfloat? _publishedEdge;
	nfloat _publishedChrome = -1;
	bool? _publishedFullSize;
	CGRect? _frameBeforeToolbarChange;
	bool _updating;
	bool _updateAgain;
	bool _updateQueued;
	bool _disposed;

	public MacOSTitleBarController(WindowHandler handler, NSWindow window)
	{
		_handler = new(handler);
		_window = window;
		_host = new MacOSTitleBarHost(this);
		MacOSTitleBarReservation.Register(window, this);

		var center = NSNotificationCenter.DefaultCenter;
		_observers.Add(center.AddObserver(NSWindow.DidEnterFullScreenNotification, OnFullScreenChanged, window));
		_observers.Add(center.AddObserver(NSWindow.DidExitFullScreenNotification, OnFullScreenChanged, window));
		_observers.Add(center.AddObserver(NSWindow.DidBecomeKeyNotification, _ => ApplyActiveState(), window));
		_observers.Add(center.AddObserver(NSWindow.DidResignKeyNotification, _ => ApplyActiveState(), window));
		// The native chrome also changes without a MAUI toolbar rebuild (View > Hide Toolbar, full screen).
		_contentLayoutObserver = window.AddObserver("contentLayoutRect", NSKeyValueObservingOptions.New, _ => ScheduleUpdate());
	}

	internal MacOSTitleBarPlacement Placement { get; private set; }

	/// <summary>The host height: inline, at least the native titlebar band; stacked, the measured height.</summary>
	internal nfloat Height { get; private set; }

	internal bool IsVisible => Placement != MacOSTitleBarPlacement.None;

	internal MacOSTitleBarHost Host => _host;

	internal NSTitlebarAccessoryViewController? Accessory => _accessory;

	internal IView? TitleBar => _titleBar;

	internal TitleBarTemplateAdapter? TemplateAdapter => _adapter;

	/// <summary>The TitleBar's bottom edge in window coordinates, or null while none is visible.</summary>
	internal nfloat? ReservationEdge => Placement switch
	{
		MacOSTitleBarPlacement.Inline when _host.Window == _window && _host.Superview != null =>
			_host.ConvertPointToView(new CGPoint(0, _host.Bounds.Height), null).Y,
		// The content layout rect excludes the titlebar, the toolbar and the accessory row. With
		// FullSizeContentView off the content view starts there, so containers reserve nothing.
		MacOSTitleBarPlacement.Stacked => _window.ContentLayoutRect.GetMaxY(),
		_ => null,
	};

	internal void SetTitleBar(IView? titleBar, Window? mauiWindow, IMauiContext mauiContext)
	{
		if (!ReferenceEquals(mauiWindow, _mauiWindow))
		{
			if (_mauiWindow != null)
			{
				_mauiWindow.PropertyChanged -= OnWindowPropertyChanged;
				_mauiWindow.Activated -= OnWindowActivationChanged;
				_mauiWindow.Deactivated -= OnWindowActivationChanged;
			}
			_mauiWindow = mauiWindow;
			if (_mauiWindow != null)
			{
				_mauiWindow.PropertyChanged += OnWindowPropertyChanged;
				// Window.Activated is raised app-wide on AppKit, so this window's key state wins afterwards.
				_mauiWindow.Activated += OnWindowActivationChanged;
				_mauiWindow.Deactivated += OnWindowActivationChanged;
			}
		}

		if (!ReferenceEquals(titleBar, _titleBar))
		{
			DetachTitleBar();
			if (titleBar != null)
				AttachTitleBar(titleBar, mauiContext);
		}

		Update();
	}

	void AttachTitleBar(IView titleBar, IMauiContext mauiContext)
	{
		_titleBar = titleBar;
		_host.Content = titleBar.ToMacOSPlatform(mauiContext);
		_measuredWidth = -1;

		if (titleBar is BindableObject bindable)
			bindable.PropertyChanged += OnTitleBarPropertyChanged;
		if (titleBar is VisualElement element)
			element.MeasureInvalidated += OnTitleBarMeasureInvalidated;

		// Removing a TitleBar from a window drops its own FlowDirection and activation listeners
		// (TitleBar.Cleanup), so a re-added instance is driven from here.
		_templateRoot = null;
		RefreshTemplateRoot();
	}

	/// <summary>
	/// Adapts a new template root and applies the flow-direction and key-window states to it. MAUI raises the
	/// ControlTemplate change before it installs the new root, so this runs again on the next update.
	/// </summary>
	void RefreshTemplateRoot()
	{
		if (_titleBar is not Microsoft.Maui.Controls.TitleBar titleBar)
			return;

		var root = ((IContentView)titleBar).PresentedContent;
		if (ReferenceEquals(root, _templateRoot))
			return;

		_templateRoot = root;
		CreateAdapter(titleBar);
		ApplySlotStates(titleBar);
		ApplyFlowDirectionState();
		ApplyActiveState();
	}

	static readonly string[] PassthroughPartNames =
	{
		Microsoft.Maui.Controls.TitleBar.TitleBarLeading,
		Microsoft.Maui.Controls.TitleBar.TitleBarContent,
		Microsoft.Maui.Controls.TitleBar.TitleBarTrailing,
	};

	// The presenters TitleBar.OnApplyTemplate adds to PassthroughElements for the current root.
	static List<IView> TemplateParts(Microsoft.Maui.Controls.TitleBar titleBar)
	{
		var parts = new List<IView>();
		if (((IContentView)titleBar).PresentedContent is not Element root)
			return parts;
		foreach (var name in PassthroughPartNames)
		{
			try
			{
				if (root.FindByName(name) is IView part)
					parts.Add(part);
			}
			catch (InvalidOperationException)
			{
				// A custom template root without a name scope has no named parts.
			}
		}
		return parts;
	}

	// A new template root starts with every slot collapsed, and TitleBar only updates a slot when its property
	// changes, so a re-templated TitleBar replays them from its current values.
	static void ApplySlotStates(Microsoft.Maui.Controls.TitleBar titleBar)
	{
		GoToState(titleBar, titleBar.LeadingContent is null
			? Microsoft.Maui.Controls.TitleBar.LeadingHiddenState : Microsoft.Maui.Controls.TitleBar.LeadingVisibleState);
		GoToState(titleBar, titleBar.Icon is null || titleBar.Icon.IsEmpty
			? Microsoft.Maui.Controls.TitleBar.IconHiddenState : Microsoft.Maui.Controls.TitleBar.IconVisibleState);
		GoToState(titleBar, titleBar.Title is null
			? Microsoft.Maui.Controls.TitleBar.TitleHiddenState : Microsoft.Maui.Controls.TitleBar.TitleVisibleState);
		GoToState(titleBar, titleBar.Subtitle is null
			? Microsoft.Maui.Controls.TitleBar.SubtitleHiddenState : Microsoft.Maui.Controls.TitleBar.SubtitleVisibleState);
		GoToState(titleBar, titleBar.Content is null
			? Microsoft.Maui.Controls.TitleBar.ContentHiddenState : Microsoft.Maui.Controls.TitleBar.ContentVisibleState);
		GoToState(titleBar, titleBar.TrailingContent is null
			? Microsoft.Maui.Controls.TitleBar.TrailingHiddenState : Microsoft.Maui.Controls.TitleBar.TrailingVisibleState);
	}

	void DetachTitleBar()
	{
		if (_titleBar is not { } titleBar)
			return;

		if (titleBar is BindableObject bindable)
			bindable.PropertyChanged -= OnTitleBarPropertyChanged;
		if (titleBar is VisualElement element)
			element.MeasureInvalidated -= OnTitleBarMeasureInvalidated;

		_adapter?.Restore();
		_adapter = null;
		_templateRoot = null;
		_host.Content = null;
		_titleBar = null;
		titleBar.DisconnectHandlers();
	}

	void CreateAdapter(Microsoft.Maui.Controls.TitleBar titleBar)
	{
		_adapter?.Restore();
		_adapter = TitleBarTemplateAdapter.TryCreate(titleBar, out var diagnostic);
		if (diagnostic != null)
			Console.Error.WriteLine($"[MacOS TitleBar] The default template keeps its Windows caption-button space: {diagnostic}.");
	}

	/// <summary>Re-evaluates the placement, height, chrome and reservation. Re-entrant calls run another pass.</summary>
	internal void Update()
	{
		if (_disposed)
			return;
		if (_updating)
		{
			_updateAgain = true;
			return;
		}

		_updating = true;
		try
		{
			var passes = 0;
			do
			{
				_updateAgain = false;
				UpdateCore();
			}
			while (_updateAgain && ++passes < 4);
		}
		finally
		{
			_updating = false;
		}
	}

	void ScheduleUpdate()
	{
		if (_updateQueued || _disposed)
			return;
		_updateQueued = true;
		NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
		{
			_updateQueued = false;
			Update();
		});
	}

	void UpdateCore()
	{
		if (!_handler.TryGetTarget(out var handler))
			return;

		SubscribeToolbar(handler.TitleBarToolbarManager);
		var visible = _titleBar is { Visibility: Visibility.Visible } && _host.Content != null;
		if (_toolbar != null)
			MacOSToolbarTitleBarHooks.SetOmitDefaultTitle(_toolbar, visible);

		var container = handler.TitleBarInlineContainer;
		var toolbarEmpty = _window.Toolbar is not { } toolbar || toolbar.Items.Length == 0;
		var placement = !visible
			? MacOSTitleBarPlacement.None
			: container != null && toolbarEmpty ? MacOSTitleBarPlacement.Inline : MacOSTitleBarPlacement.Stacked;

		var wasInline = Placement == MacOSTitleBarPlacement.Inline;
		var oldHeight = Height;
		var oldPlacement = Placement;
		Move(placement, container, handler);
		if (wasInline != (placement == MacOSTitleBarPlacement.Inline))
			handler.ApplyTitleBarChrome();

		// Without full-size content AppKit keeps the content size when the toolbar comes or goes, so a toolbar
		// change that switches the mode would move the window; the frame from before the toolbar change is kept.
		if (placement != oldPlacement && oldPlacement != MacOSTitleBarPlacement.None &&
			placement != MacOSTitleBarPlacement.None && _frameBeforeToolbarChange is { } frame &&
			_window.Frame != frame && !_window.StyleMask.HasFlag(NSWindowStyle.FullScreenWindow))
			_window.SetFrame(frame, true);
		_frameBeforeToolbarChange = null;

		if (placement == MacOSTitleBarPlacement.None)
		{
			Height = 0;
			_adapter?.Restore();
		}
		else
		{
			MeasureAndSize();
			UpdateTemplateMargin();
			_host.NeedsLayout = true;
			_host.LayoutSubtreeIfNeeded();
		}

		var edge = ReservationEdge;
		// The native chrome (toolbar) can change while the TitleBar is hidden; content that sizes itself to the
		// chrome (the BlazorWebView overlay and insets) follows it through the same notification.
		var chrome = _window.Frame.Height - _window.ContentLayoutRect.Height;
		var fullSize = _window.StyleMask.HasFlag(NSWindowStyle.FullSizeContentView);
		if (edge != _publishedEdge || oldHeight != Height)
		{
			_publishedEdge = edge;
			_publishedChrome = chrome;
			_publishedFullSize = fullSize;
			handler.OnTitleBarReservationChanged();
			MacOSTitleBarReservation.RaiseChanged(_window);
		}
		else if (chrome != _publishedChrome || fullSize != _publishedFullSize)
		{
			_publishedChrome = chrome;
			_publishedFullSize = fullSize;
			MacOSTitleBarReservation.RaiseChanged(_window);
		}
	}

	void Move(MacOSTitleBarPlacement placement, NSView? container, WindowHandler handler)
	{
		var unchanged = placement switch
		{
			MacOSTitleBarPlacement.Inline => Placement == placement && _inlineContainer == container && _host.Superview == container,
			MacOSTitleBarPlacement.Stacked => Placement == placement && _accessory != null && _host.Superview != null,
			_ => Placement == placement,
		};
		if (unchanged)
			return;

		RemoveHost();
		Placement = placement;
		var height = Height > 0 ? Height : 1;

		if (placement == MacOSTitleBarPlacement.Inline && container != null)
		{
			_inlineContainer = container;
			_host.AutoresizingMask = NSViewResizingMask.WidthSizable;
			_host.Frame = new CGRect(0, 0, container.Bounds.Width, height);
			// Above the page, below anything presented over it (overlay modals).
			if (handler.RootPageView is { } pageView && pageView.Superview == container)
				container.AddSubview(_host, NSWindowOrderingMode.Above, pageView);
			else
				container.AddSubview(_host);
		}
		else if (placement == MacOSTitleBarPlacement.Stacked)
		{
			_host.AutoresizingMask = NSViewResizingMask.WidthSizable;
			_host.Frame = new CGRect(0, 0, _window.Frame.Width, height);
			_accessory = new NSTitlebarAccessoryViewController
			{
				LayoutAttribute = NSLayoutAttribute.Bottom,
				AutomaticallyAdjustsSize = false,
			};
			_accessory.View = _host;
			_window.AddTitlebarAccessoryViewController(_accessory);
		}
	}

	void RemoveHost()
	{
		if (_accessory != null)
		{
			_accessory.RemoveFromParentViewController();
			_accessory = null;
		}
		_host.RemoveFromSuperview();
		_inlineContainer = null;
	}

	void MeasureAndSize()
	{
		if (_titleBar == null)
			return;

		var width = Placement == MacOSTitleBarPlacement.Inline && _inlineContainer != null
			? _inlineContainer.Bounds.Width
			: _host.Frame.Width > 0 ? _host.Frame.Width : _window.Frame.Width;
		var measured = (nfloat)Math.Ceiling(Math.Max(0, _titleBar.Measure((double)width, double.PositiveInfinity).Height));
		_measuredWidth = width;

		if (Placement == MacOSTitleBarPlacement.Inline && _inlineContainer != null)
		{
			// The band always covers the native titlebar, so the traffic lights never sit over the page.
			Height = (nfloat)Math.Max((double)measured, NativeBand());
			_host.Frame = new CGRect(0, 0, _inlineContainer.Bounds.Width, Height);
		}
		else if (_accessory != null)
		{
			Height = measured;
			// AppKit overrides a height set before insertion, and full screen clips the row unless its minimum
			// height matches, so both follow every measure.
			var frame = _host.Frame;
			if (frame.Height != Height)
			{
				frame.Height = Height;
				_host.Frame = frame;
			}
			if (_accessory.FullScreenMinHeight != Height)
				_accessory.FullScreenMinHeight = Height;
		}
	}

	double NativeBand() => Math.Max(0, (double)(_window.Frame.Height - _window.ContentLayoutRect.Height));

	/// <summary>Arranges the TitleBar in the host; called from the host's layout pass.</summary>
	internal void ArrangeContent(MacOSTitleBarHost host)
	{
		if (_titleBar == null || Placement == MacOSTitleBarPlacement.None)
			return;

		var bounds = host.Bounds;
		if (bounds.Width <= 0 || bounds.Height <= 0)
			return;

		if (Math.Abs((double)(bounds.Width - _measuredWidth)) > 0.5)
		{
			// AppKit sized the accessory (or the window was resized): the height may follow the width.
			var measured = Math.Ceiling(_titleBar.Measure((double)bounds.Width, double.PositiveInfinity).Height);
			_measuredWidth = bounds.Width;
			var height = Placement == MacOSTitleBarPlacement.Inline ? Math.Max(measured, NativeBand()) : measured;
			if (Math.Abs(height - (double)Height) > 0.5)
				ScheduleUpdate();
			UpdateTemplateMargin();
		}

		var rect = new Graphics.Rect(0, 0, (double)bounds.Width, (double)bounds.Height);
		_titleBar.Arrange(rect);

		// An explicit height below the native band keeps the TitleBar's frame short; the band it reserves is still
		// the TitleBar's, so its view (and background) is placed over the whole band through the handler, which
		// keeps its transforms.
		if (Placement == MacOSTitleBarPlacement.Inline && _titleBar.Frame.Height < rect.Height - 0.5)
			_titleBar.Handler?.PlatformArrange(rect);
	}

	internal bool IsPassthrough(NSView hit)
	{
		if (_titleBar is not ITitleBar titleBar)
			return false;

		foreach (var element in titleBar.PassthroughElements)
		{
			// Like Windows, a content view passes only its presented content through, so its empty part still drags.
			var target = element is IContentView { PresentedContent: IView presented } ? presented : element;
			if (target.Handler?.PlatformView is NSView view && !view.Hidden && (hit == view || hit.IsDescendantOf(view)))
				return true;
		}
		return false;
	}

	void UpdateTemplateMargin()
	{
		if (_titleBar is not Microsoft.Maui.Controls.TitleBar titleBar)
			return;

		RefreshTemplateRoot();
		if (_adapter == null)
			return;

		if (Placement == MacOSTitleBarPlacement.None)
		{
			_adapter.Restore();
			return;
		}

		_adapter.Apply(ComputeTemplateMargin(titleBar));
	}

	/// <summary>
	/// The default template's room for the traffic lights: their frames plus spacing while inline, nothing while
	/// stacked (the row below them is free) or in full screen (they move to the hidden full-screen titlebar).
	/// </summary>
	Thickness ComputeTemplateMargin(Microsoft.Maui.Controls.TitleBar titleBar)
	{
		if (Placement != MacOSTitleBarPlacement.Inline || _host.Superview == null)
			return Thickness.Zero;

		CGRect? lights = null;
		foreach (var kind in new[] { NSWindowButton.CloseButton, NSWindowButton.MiniaturizeButton, NSWindowButton.ZoomButton })
		{
			if (_window.StandardWindowButton(kind) is not { Hidden: false } button || button.Window != _window)
				continue;
			var frame = _host.ConvertRectFromView(button.Bounds, button);
			lights = lights is { } union ? union.UnionWith(frame) : frame;
		}

		if (lights is not { } rect || rect.Y >= _host.Bounds.Height || rect.GetMaxY() <= 0)
			return Thickness.Zero;

		var width = (double)_host.Bounds.Width;
		var physicalLeft = rect.GetMidX() < width / 2 ? (double)rect.GetMaxX() + TrafficLightSpacing : 0;
		var physicalRight = rect.GetMidX() >= width / 2 ? width - (double)rect.X + TrafficLightSpacing : 0;

		return TitleBarTemplateAdapter.MarginFor(physicalLeft, physicalRight,
			TitleBarTemplateAdapter.IsEffectivelyRightToLeft(titleBar));
	}

	void ApplyFlowDirectionState()
	{
		if (_titleBar is not Microsoft.Maui.Controls.TitleBar titleBar)
			return;

		var state = titleBar.FlowDirection == FlowDirection.RightToLeft
			? TitleBarTemplateAdapter.RightToLeftState
			: TitleBarTemplateAdapter.LeftToRightState;
		GoToState(titleBar, state);
	}

	void ApplyActiveState()
	{
		if (_titleBar is Microsoft.Maui.Controls.TitleBar titleBar)
			GoToState(titleBar, _window.IsKeyWindow ? ActiveState : InactiveState);
	}

	static void GoToState(Microsoft.Maui.Controls.TitleBar titleBar, string state)
	{
		VisualStateManager.GoToState(titleBar, state);
		if (((IContentView)titleBar).PresentedContent is VisualElement root)
			VisualStateManager.GoToState(root, state);
	}

	void OnTitleBarPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (!ReferenceEquals(sender, _titleBar))
			return;

		if (e.PropertyName == VisualElement.IsVisibleProperty.PropertyName)
			Update();
		else if (e.PropertyName == VisualElement.FlowDirectionProperty.PropertyName)
		{
			ApplyFlowDirectionState();
			UpdateTemplateMargin();
		}
		else if (e.PropertyName == TemplatedView.ControlTemplateProperty.PropertyName)
		{
			// The outgoing root is about to be replaced; restore it, then adapt the new one once it is installed.
			_adapter?.Restore();
			_adapter = null;
			// TitleBar.OnApplyTemplate appends the new root's presenters without removing the old root's, which is
			// still the presented content here; the app's own entries stay.
			if (_titleBar is Microsoft.Maui.Controls.TitleBar titleBar)
			{
				foreach (var part in TemplateParts(titleBar))
					titleBar.PassthroughElements.Remove(part);
			}
			ScheduleUpdate();
		}
	}

	void OnWindowPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		// An inherited flow direction mirrors the TitleBar without changing its own FlowDirection property.
		if (e.PropertyName == VisualElement.FlowDirectionProperty.PropertyName)
			UpdateTemplateMargin();
	}

	// A TitleBar's own Window.Activated handler (app-wide on AppKit) can run after this one, so this window's key
	// state is applied once the event has finished.
	void OnWindowActivationChanged(object? sender, EventArgs e) =>
		NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
		{
			if (!_disposed)
				ApplyActiveState();
		});

	void OnTitleBarMeasureInvalidated(object? sender, EventArgs e) => ScheduleUpdate();

	void OnFullScreenChanged(NSNotification notification)
	{
		Update();
		// AppKit settles the content layout rect after the notification.
		ScheduleUpdate();
	}

	void SubscribeToolbar(MacOSToolbarManager? toolbar)
	{
		if (ReferenceEquals(toolbar, _toolbar))
			return;
		if (_toolbar != null)
		{
			MacOSToolbarTitleBarHooks.Unsubscribe(_toolbar, OnToolbarRefreshing, OnToolbarRefreshed);
			MacOSToolbarTitleBarHooks.SetOmitDefaultTitle(_toolbar, false);
		}
		_toolbar = toolbar;
		if (_toolbar != null)
		{
			MacOSToolbarTitleBarHooks.Subscribe(_toolbar, OnToolbarRefreshing, OnToolbarRefreshed);
		}
	}

	void OnToolbarRefreshing()
	{
		if (IsVisible && !_updating)
			_frameBeforeToolbarChange = _window.Frame;
	}

	void OnToolbarRefreshed() => Update();

	public void Dispose()
	{
		if (_disposed)
			return;

		_disposed = true;
		foreach (var observer in _observers)
			NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
		_observers.Clear();
		_contentLayoutObserver.Dispose();

		if (_mauiWindow != null)
		{
			_mauiWindow.PropertyChanged -= OnWindowPropertyChanged;
			_mauiWindow.Activated -= OnWindowActivationChanged;
			_mauiWindow.Deactivated -= OnWindowActivationChanged;
			_mauiWindow = null;
		}

		SubscribeToolbar(null);
		DetachTitleBar();
		RemoveHost();
		Placement = MacOSTitleBarPlacement.None;
		Height = 0;
		MacOSTitleBarReservation.Unregister(_window, this);
	}
}
