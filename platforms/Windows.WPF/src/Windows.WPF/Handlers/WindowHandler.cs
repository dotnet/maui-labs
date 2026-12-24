using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.WPF;
using PlatformView = System.Windows.Window;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class WindowHandler : ElementHandler<IWindow, System.Windows.Window>
	{

		public static IPropertyMapper<IWindow, WindowHandler> Mapper = new PropertyMapper<IWindow, WindowHandler>(ElementHandler.ElementMapper)
		{
			[nameof(IWindow.Title)] = MapTitle,
			[nameof(IWindow.Content)] = MapContent,
			[nameof(IWindow.Width)] = MapWidth,
			[nameof(IWindow.Height)] = MapHeight,
			[nameof(IWindow.X)] = MapX,
			[nameof(IWindow.Y)] = MapY,
			[nameof(IWindow.MaximumWidth)] = MapMaximumWidth,
			[nameof(IWindow.MaximumHeight)] = MapMaximumHeight,
			[nameof(IWindow.MinimumWidth)] = MapMinimumWidth,
			[nameof(IWindow.MinimumHeight)] = MapMinimumHeight,
			["TitleBar"] = MapTitleBar,
		};

		public static CommandMapper<IWindow, IWindowHandler> CommandMapper = new(ElementCommandMapper)
		{
			//[nameof(IWindow.RequestDisplayDensity)] = MapRequestDisplayDensity,
		};

		public WindowHandler()
			: base(Mapper, CommandMapper)
		{
		}

		public WindowHandler(IPropertyMapper? mapper)
			: base(mapper ?? Mapper, CommandMapper)
		{
		}

		public WindowHandler(IPropertyMapper? mapper, CommandMapper? commandMapper)
			: base(mapper ?? Mapper, commandMapper ?? CommandMapper)
		{
		}

		protected override PlatformView CreatePlatformElement() =>
			MauiContext?.Services.GetService<PlatformView>() ?? throw new InvalidOperationException($"MauiContext did not have a valid window.");

		// Store delegate so we can unsubscribe
		Action<AppTheme>? _onThemeChanged;
		SizeChangedEventHandler? _onSizeChanged;
		EventHandler? _onLocationChanged;
		EventHandler? _onActivated;
		EventHandler? _onDeactivated;
		System.ComponentModel.CancelEventHandler? _onClosing;
		EventHandler? _onClosed;

		protected override void ConnectHandler(PlatformView platformView)
		{
			base.ConnectHandler(platformView);

			if (platformView.Content is null)
				platformView.Content = new WindowRootViewContainer();

			// Set up modal navigation overlay host
			Microsoft.Maui.Platforms.Windows.WPF.ModalNavigationManager.EnsureOverlayHost(platformView);
#if NET10_0
			SubscribeModalEvents(VirtualView as Microsoft.Maui.Controls.Window);
#endif

			// Wire up MenuBar if the window's page has one
			if (VirtualView?.Content is IMenuBarElement menuBarElement && menuBarElement.MenuBar?.Count > 0)
			{
				SetupMenuBar(platformView, menuBarElement);
			}

			// Apply theme-appropriate window background
			ApplyWindowTheme(platformView);
			_onThemeChanged = theme => PlatformView?.Dispatcher.InvokeAsync(() => ApplyWindowTheme(PlatformView));
			ThemeManager.ThemeChanged += _onThemeChanged;

			// Propagate platform size/position to the virtual view so MainPage and
			// descendants receive non-zero frames (required for layout, hit-testing,
			// and DevFlow inspection).
			_onSizeChanged = (s, e) => UpdateVirtualViewFrame(platformView);
			_onLocationChanged = (s, e) => UpdateVirtualViewFrame(platformView);
			platformView.SizeChanged += _onSizeChanged;
			platformView.LocationChanged += _onLocationChanged;

			// Forward window lifecycle to IWindow so cross-platform code receives
			// Activated / Deactivated / Stopped / Destroying as on every other backend.
			_onActivated = (s, e) => VirtualView?.Activated();
			_onDeactivated = (s, e) => VirtualView?.Deactivated();
			_onClosing = (s, e) =>
			{
				// IWindow.BackButtonClicked / Stopped semantics: notify Stopped before close.
				try { VirtualView?.Stopped(); } catch { }
			};
			_onClosed = (s, e) =>
			{
				try { VirtualView?.Destroying(); } catch { }
			};
			platformView.Activated += _onActivated;
			platformView.Deactivated += _onDeactivated;
			platformView.Closing += _onClosing;
			platformView.Closed += _onClosed;

			// Set an initial frame in case the window is already sized.
			platformView.Dispatcher.BeginInvoke(new Action(() => UpdateVirtualViewFrame(platformView)),
				System.Windows.Threading.DispatcherPriority.Loaded);
		}

		void UpdateVirtualViewFrame(PlatformView platformView)
		{
			// Can run from a queued dispatcher callback after disconnect, where the
			// strongly-typed VirtualView getter throws instead of returning null.
			if (((IElementHandler)this).VirtualView is not IWindow window) return;
			double w = platformView.ActualWidth;
			double h = platformView.ActualHeight;
			if (w <= 0 || h <= 0) return;
			double x = double.IsNaN(platformView.Left) ? 0 : platformView.Left;
			double y = double.IsNaN(platformView.Top) ? 0 : platformView.Top;
			window.FrameChanged(new Microsoft.Maui.Graphics.Rect(x, y, w, h));
			ArrangeWindowContent(platformView, window, w, h);
		}

		// w/h are the window size; they are only used when there is no laid-out title-bar host.
		internal void ArrangeWindowContent(double w, double h)
		{
			if (((IElementHandler)this).VirtualView is IWindow window && ((IElementHandler)this).PlatformView is PlatformView platformView)
				ArrangeWindowContent(platformView, window, w, h);
		}

		static void ArrangeWindowContent(PlatformView platformView, IWindow window, double w, double h)
		{
			// Under a Window.TitleBar the content only gets the body below the title row (which
			// can legitimately be zero high when the title row takes the whole window).
			if (platformView.Content is WindowTitleBarHost { ActualWidth: > 0, ActualHeight: > 0 } host)
			{
				w = host.BodyHost.ActualWidth;
				h = host.BodyHost.ActualHeight;
			}

			// MAUI's cross-platform layout isn't driven by WPF's layout pass on the root
			// Content, so pages (FlyoutPage / ContentPage / Shell) never receive a non-zero
			// Frame. Manually measure + arrange the root content whenever the window resizes
			// so VisualElement.Bounds are correct for layout, hit-testing, and inspection.
			if (window.Content is IView content)
			{
				var size = new Microsoft.Maui.Graphics.Size(w, h);
				var bounds = new Microsoft.Maui.Graphics.Rect(0, 0, w, h);
				// Measure must precede Arrange so cross-platform layout has a desired size to work with.
				content.Measure(w, h);
				content.Arrange(bounds);
			}
		}

		static void ApplyWindowTheme(PlatformView? window)
		{
			if (window == null) return;
			var app = Microsoft.Maui.Controls.Application.Current;
			bool dark = app?.RequestedTheme == AppTheme.Dark ||
				(app?.RequestedTheme == AppTheme.Unspecified && ThemeManager.GetCurrentTheme() == AppTheme.Dark);
			window.Background = dark
				? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(32, 32, 32))
				: new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(243, 243, 243));
		}

		protected override void DisconnectHandler(PlatformView platformView)
		{
			DisconnectTitleBar(platformView);

			if (_onThemeChanged != null)
				ThemeManager.ThemeChanged -= _onThemeChanged;
			if (_onSizeChanged != null)
				platformView.SizeChanged -= _onSizeChanged;
			if (_onLocationChanged != null)
				platformView.LocationChanged -= _onLocationChanged;
			if (_onActivated != null)
				platformView.Activated -= _onActivated;
			if (_onDeactivated != null)
				platformView.Deactivated -= _onDeactivated;
			if (_onClosing != null)
				platformView.Closing -= _onClosing;
			if (_onClosed != null)
				platformView.Closed -= _onClosed;
#if NET10_0
			UnsubscribeModalEvents();
			Microsoft.Maui.Platforms.Windows.WPF.ModalNavigationManager.ClearModals(platformView);
#endif

			base.DisconnectHandler(platformView);
		}

#if NET10_0
		// MAUI 10 has no IModalNavigationPlatformFactory, so modal pushes reach the
		// platform only through these window events (net11 uses WPFModalNavigationPlatform).
		Microsoft.Maui.Controls.Window? _modalEventsWindow;

		void SubscribeModalEvents(Microsoft.Maui.Controls.Window? window)
		{
			UnsubscribeModalEvents();
			if (window == null) return;
			_modalEventsWindow = window;
			window.ModalPushed += OnModalPushed;
			window.ModalPopped += OnModalPopped;

			// Modals pushed before this handler connected raised ModalPushed with nobody listening.
			if (PlatformView is { } platformWindow && MauiContext is { } context)
				foreach (var modal in window.Navigation.ModalStack)
					Microsoft.Maui.Platforms.Windows.WPF.ModalNavigationManager.PushModal(platformWindow, modal, context, animated: false);
		}

		void UnsubscribeModalEvents()
		{
			if (_modalEventsWindow == null) return;
			_modalEventsWindow.ModalPushed -= OnModalPushed;
			_modalEventsWindow.ModalPopped -= OnModalPopped;
			_modalEventsWindow = null;
		}

		// These events carry no animated flag, so transitions are immediate: MAUI 10 callers
		// asking for PopModalAsync(false) must not see the outgoing modal linger, and WinUI
		// swaps the window content without a transition anyway.
		void OnModalPushed(object? sender, Microsoft.Maui.Controls.ModalPushedEventArgs e)
		{
			if (PlatformView is { } window && MauiContext is { } context)
				Microsoft.Maui.Platforms.Windows.WPF.ModalNavigationManager.PushModal(window, e.Modal, context, animated: false);
		}

		void OnModalPopped(object? sender, Microsoft.Maui.Controls.ModalPoppedEventArgs e)
		{
			if (PlatformView is { } window)
				Microsoft.Maui.Platforms.Windows.WPF.ModalNavigationManager.PopModal(window, e.Modal, animated: false);
		}
#endif

		public static void MapTitle(WindowHandler handler, IWindow window)
		{
			if (handler.PlatformView != null)
				handler.PlatformView.Title = window.Title ?? string.Empty;
		}

		public static void MapContent(WindowHandler handler, IWindow window)
		{
			_ = handler.MauiContext ?? throw new InvalidOperationException($"{nameof(MauiContext)} should have been set by base class.");

			var container = FindRootViewContainer(handler.PlatformView);

			if (container != null && handler.VirtualView.Content is IView content)
			{
				var platformEl = (FrameworkElement)content.ToPlatform(handler.MauiContext);
				container.SetRootPage(platformEl);
			}

#if NET10_0
			// MAUI 10 empties the logical modal stack on a root-page change without raising
			// ModalPopped, so drop the overlays it no longer knows about. The page-change
			// notification may arrive after this mapper, hence the deferred second pass.
			handler.SyncModalOverlays();
			handler.PlatformView.Dispatcher.BeginInvoke(new Action(handler.SyncModalOverlays));
#endif
		}

#if NET10_0
		void SyncModalOverlays()
		{
			if (((IElementHandler)this).VirtualView is Microsoft.Maui.Controls.Window window && PlatformView is { } platformWindow)
				Microsoft.Maui.Platforms.Windows.WPF.ModalNavigationManager.RetainOnly(platformWindow, window.Navigation.ModalStack);
		}
#endif

		static WindowRootViewContainer? FindRootViewContainer(System.Windows.Window window)
		{
			var content = window.Content is WindowTitleBarHost titleBarHost ? titleBarHost.Body : window.Content;

			if (content is WindowRootViewContainer direct)
				return direct;

			// ModalNavigationManager may have wrapped it in a Grid, inside its own base layer
			if (content is System.Windows.Controls.Panel panel)
			{
				foreach (var child in panel.Children)
				{
					if (child is WindowRootViewContainer rvc)
						return rvc;
					if (child is System.Windows.Controls.Decorator { Child: WindowRootViewContainer layered })
						return layered;
				}
			}

			return null;
		}

		public static void MapX(WindowHandler handler, IWindow view)
		{
			if (handler.PlatformView != null && !double.IsNaN(view.X) && view.X >= 0)
				handler.PlatformView.Left = view.X;
		}

		public static void MapY(WindowHandler handler, IWindow view)
		{
			if (handler.PlatformView != null && !double.IsNaN(view.Y) && view.Y >= 0)
				handler.PlatformView.Top = view.Y;
		}

		public static void MapWidth(WindowHandler handler, IWindow view)
		{
			if (handler.PlatformView != null && !double.IsNaN(view.Width) && view.Width >= 0)
				handler.PlatformView.Width = view.Width;
		}

		public static void MapHeight(WindowHandler handler, IWindow view)
		{
			if (handler.PlatformView != null && !double.IsNaN(view.Height) && view.Height >= 0)
				handler.PlatformView.Height = view.Height;
		}

		public static void MapMaximumWidth(WindowHandler handler, IWindow view)
		{
			if (handler.PlatformView != null && !double.IsNaN(view.MaximumWidth) && !double.IsInfinity(view.MaximumWidth))
				handler.PlatformView.MaxWidth = view.MaximumWidth;
		}

		public static void MapMaximumHeight(WindowHandler handler, IWindow view)
		{
			if (handler.PlatformView != null && !double.IsNaN(view.MaximumHeight) && !double.IsInfinity(view.MaximumHeight))
				handler.PlatformView.MaxHeight = view.MaximumHeight;
		}

		public static void MapMinimumWidth(WindowHandler handler, IWindow view)
		{
			if (handler.PlatformView != null && !double.IsNaN(view.MinimumWidth) && view.MinimumWidth >= 0)
				handler.PlatformView.MinWidth = view.MinimumWidth;
		}

		public static void MapMinimumHeight(WindowHandler handler, IWindow view)
		{
			if (handler.PlatformView != null && !double.IsNaN(view.MinimumHeight) && view.MinimumHeight >= 0)
				handler.PlatformView.MinHeight = view.MinimumHeight;
		}

		static void SetupMenuBar(System.Windows.Window window, IMenuBarElement menuBarElement)
		{
			if (menuBarElement.MenuBar == null || menuBarElement.MenuBar.Count == 0) return;

			var wpfMenu = new System.Windows.Controls.Menu();

			foreach (var barItem in menuBarElement.MenuBar)
			{
				if (barItem is Microsoft.Maui.Controls.MenuBarItem mbi)
				{
					var topItem = new System.Windows.Controls.MenuItem { Header = mbi.Text ?? "Menu" };
					foreach (var child in mbi)
					{
						AddMenuFlyoutItem(topItem, child);
					}
					wpfMenu.Items.Add(topItem);
				}
			}

			// Insert menu at top of window content
			if (window.Content is System.Windows.Controls.Panel panel)
			{
				panel.Children.Insert(0, wpfMenu);
			}
			else if (window.Content is System.Windows.UIElement existing)
			{
				var dock = new System.Windows.Controls.DockPanel();
				window.Content = dock;
				System.Windows.Controls.DockPanel.SetDock(wpfMenu, System.Windows.Controls.Dock.Top);
				dock.Children.Add(wpfMenu);
				dock.Children.Add(existing);
			}
		}

		static void AddMenuFlyoutItem(System.Windows.Controls.MenuItem parent, Microsoft.Maui.IMenuElement element)
		{
			if (element is Microsoft.Maui.Controls.MenuFlyoutItem mfi)
			{
				var mi = new System.Windows.Controls.MenuItem { Header = mfi.Text };
				if (mfi.KeyboardAccelerators is { Count: > 0 } accelerators)
				{
					var accel = accelerators[0];
					mi.InputGestureText = accel?.Key?.ToString() ?? string.Empty;
				}
				mi.Click += (s, e) => mfi.Command?.Execute(mfi.CommandParameter);
				parent.Items.Add(mi);
			}
			else if (element is Microsoft.Maui.Controls.MenuFlyoutSubItem subItem)
			{
				var mi = new System.Windows.Controls.MenuItem { Header = subItem.Text };
				foreach (var child in subItem)
					AddMenuFlyoutItem(mi, child);
				parent.Items.Add(mi);
			}
			else if (element is Microsoft.Maui.Controls.MenuFlyoutSeparator)
			{
				parent.Items.Add(new System.Windows.Controls.Separator());
			}
		}

		//public static void MapToolbar(IWindowHandler handler, IWindow view)
		//{
		//	if (view is IToolbarElement tb)
		//		ViewHandler.MapToolbar(handler, tb);
		//}

		//public static void MapMenuBar(IWindowHandler handler, IWindow view)
		//{
		//	if (view is IMenuBarElement mb)
		//	{
		//		_ = handler.MauiContext ?? throw new InvalidOperationException($"{nameof(MauiContext)} should have been set by base class.");
		//		var windowManager = handler.MauiContext.GetNavigationRootManager();
		//		windowManager.SetMenuBar(mb.MenuBar?.ToPlatform(handler.MauiContext!) as MenuBar);
		//	}
		//}

		//public static void MapFlowDirection(IWindowHandler handler, IWindow view)
		//{
		//	var WindowHandle = handler.PlatformView.GetWindowHandle();

		//	// Retrieve current extended style
		//	var extended_style = PlatformMethods.GetWindowLongPtr(WindowHandle, PlatformMethods.WindowLongFlags.GWL_EXSTYLE);
		//	long updated_style;
		//	if (view.FlowDirection == FlowDirection.RightToLeft)
		//		updated_style = extended_style | (long)PlatformMethods.ExtendedWindowStyles.WS_EX_LAYOUTRTL;
		//	else
		//		updated_style = extended_style & ~((long)PlatformMethods.ExtendedWindowStyles.WS_EX_LAYOUTRTL);

		//	if (updated_style != extended_style)
		//		PlatformMethods.SetWindowLongPtr(WindowHandle, PlatformMethods.WindowLongFlags.GWL_EXSTYLE, updated_style);
		//}

		//public static void MapRequestDisplayDensity(IWindowHandler handler, IWindow window, object? args)
		//{
		//	if (args is DisplayDensityRequest request)
		//		request.SetResult(handler.PlatformView.GetDisplayDensity());
		//}

		//void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
		//{
		//	if (!args.DidSizeChange && !args.DidPositionChange)
		//		return;

		//	UpdateVirtualViewFrame(sender);
		//}

		//void UpdateVirtualViewFrame(AppWindow appWindow)
		//{
		//	var size = appWindow.Size;
		//	var pos = appWindow.Position;

		//	var density = PlatformView.GetDisplayDensity();

		//	VirtualView.FrameChanged(new Rect(
		//		pos.X / density, pos.Y / density,
		//		size.Width / density, size.Height / density));
		//}
	}
}
