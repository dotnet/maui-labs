using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Shell;
using WBrush = System.Windows.Media.Brush;
using WSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WWindow = System.Windows.Window;
using WButton = System.Windows.Controls.Button;
using WGrid = System.Windows.Controls.Grid;
using WThickness = System.Windows.Thickness;
using Border = System.Windows.Controls.Border;
using ContentControl = System.Windows.Controls.ContentControl;
using Control = System.Windows.Controls.Control;
using DockPanel = System.Windows.Controls.DockPanel;
using Dock = System.Windows.Controls.Dock;
using StackPanel = System.Windows.Controls.StackPanel;
using Orientation = System.Windows.Controls.Orientation;
using ControlTemplate = System.Windows.Controls.ControlTemplate;
using Panel = System.Windows.Controls.Panel;
using WGridLength = System.Windows.GridLength;
using WGridUnitType = System.Windows.GridUnitType;
using WCornerRadius = System.Windows.CornerRadius;
using WResizeMode = System.Windows.ResizeMode;
using WVisibility = System.Windows.Visibility;
using WVerticalAlignment = System.Windows.VerticalAlignment;
using ColumnDefinition = System.Windows.Controls.ColumnDefinition;

namespace Microsoft.Maui.Platforms.Windows.WPF
{
	/// <summary>
	/// Hosts <see cref="ITitleBar"/> in the window's caption, as WinUI does with
	/// ExtendsContentIntoTitleBar: the bar replaces the system title row and is a drag
	/// area except for its passthrough elements. The caption buttons are drawn here, over
	/// the trailing end of the bar, which spans the full width; their ZIndex keeps them on top
	/// for input (child order alone is not relied on), and the bar's template keeps its
	/// content clear of them.
	/// </summary>
	internal sealed class WindowTitleBarHost : DockPanel
	{
		internal const double CaptionButtonWidth = 46;
		internal const double CaptionButtonHeight = 32;

		static ControlTemplate? s_captionButtonTemplate;

		readonly WWindow _window;
		readonly WGrid _titleRow = new();
		readonly ContentControl _bar = new() { Focusable = false, IsTabStop = false };
		readonly StackPanel _captionButtons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = WVerticalAlignment.Top };
		readonly WButton _minimize;
		readonly WButton _maximize;
		readonly WButton _close;
		readonly Border _body = new();
		WindowChrome? _previousChrome;
		WindowChrome? _chrome;
		System.Windows.Threading.DispatcherOperation? _pendingStateUpdate;
		bool _detached;
		System.Windows.Interop.HwndSource? _hwndSource;
		bool _maximizePressed;

		WindowTitleBarHost(WWindow window, UIElement content)
		{
			_window = window;
			LastChildFill = true;

			_titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new WGridLength(1, WGridUnitType.Star) });
			_titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = WGridLength.Auto });
			// Like WinUI's ExtendsContentIntoTitleBar, the bar spans the full width and the caption
			// buttons sit on top of it; the TitleBar template's trailing margin keeps its content
			// clear of them, so a separate caption column would reserve that space twice.
			WGrid.SetColumn(_bar, 0);
			WGrid.SetColumnSpan(_bar, 2);
			WGrid.SetColumn(_captionButtons, 1);
			Panel.SetZIndex(_captionButtons, 1);
			_titleRow.Children.Add(_bar);
			_titleRow.Children.Add(_captionButtons);

			_minimize = CreateCaptionButton("\uE921", "Minimize", false, () => SystemCommands.MinimizeWindow(_window));
			_maximize = CreateCaptionButton("\uE922", "Maximize", false, ToggleMaximize);
			_close = CreateCaptionButton("\uE8BB", "Close", true, () => SystemCommands.CloseWindow(_window));
			_captionButtons.Children.Add(_minimize);
			_captionButtons.Children.Add(_maximize);
			_captionButtons.Children.Add(_close);

			DockPanel.SetDock(_titleRow, Dock.Top);
			Children.Add(_titleRow);
			_body.Child = content;
			Children.Add(_body);
			_titleRow.SizeChanged += (_, _) => UpdateCaptionHeight();
		}

		internal ContentControl Bar => _bar;

		internal UIElement? Body => _body.Child;

		// The area below the title row, where the window's MAUI content is laid out.
		internal FrameworkElement BodyHost => _body;

		internal FrameworkElement TitleRow => _titleRow;

		internal Panel CaptionButtons => _captionButtons;

		internal static WindowTitleBarHost Attach(WWindow window)
		{
			if (window.Content is WindowTitleBarHost existing)
				return existing;

			var content = (UIElement)window.Content;
			window.Content = null;
			var host = new WindowTitleBarHost(window, content);
			window.Content = host;
			host._previousChrome = WindowChrome.GetWindowChrome(window);
			host._chrome = new WindowChrome
			{
				CaptionHeight = CaptionButtonHeight,
				// A one-pixel frame keeps the DWM shadow; nothing system-drawn is visible.
				GlassFrameThickness = new WThickness(0, 0, 0, 1),
				ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
				CornerRadius = new WCornerRadius(0),
				UseAeroCaptionButtons = false,
			};
			WindowChrome.SetWindowChrome(window, host._chrome);
			window.StateChanged += host.OnWindowStateChanged;
			System.ComponentModel.DependencyPropertyDescriptor
				.FromProperty(Control.BackgroundProperty, typeof(WWindow))
				.AddValueChanged(window, host.OnWindowBackgroundChanged);
			System.ComponentModel.DependencyPropertyDescriptor
				.FromProperty(WWindow.ResizeModeProperty, typeof(WWindow))
				.AddValueChanged(window, host.OnWindowResizeModeChanged);
			if (System.Windows.Interop.HwndSource.FromVisual(window) is System.Windows.Interop.HwndSource source)
				host.HookWindow(source);
			else
				window.SourceInitialized += host.OnSourceInitialized;
			host.UpdateWindowState();
			host.UpdateCaptionForeground();
			return host;
		}

		void OnWindowBackgroundChanged(object? sender, System.EventArgs e) => UpdateCaptionForeground();

		void OnWindowResizeModeChanged(object? sender, System.EventArgs e) => UpdateWindowState();

		void OnSourceInitialized(object? sender, System.EventArgs e)
		{
			_window.SourceInitialized -= OnSourceInitialized;
			if (System.Windows.Interop.HwndSource.FromVisual(_window) is System.Windows.Interop.HwndSource source)
				HookWindow(source);
		}

		// WindowChrome hooks the window when its chrome is applied; hooks added later run
		// first, so this one sees WM_NCHITTEST before WindowChrome reports client area.
		void HookWindow(System.Windows.Interop.HwndSource source)
		{
			_hwndSource = source;
			source.AddHook(WndProc);
			UpdateWindowState();
		}

		internal static void Detach(WWindow window)
		{
			if (window.Content is not WindowTitleBarHost host)
				return;

			host._detached = true;
			host._pendingStateUpdate?.Abort();
			host._pendingStateUpdate = null;
			window.StateChanged -= host.OnWindowStateChanged;
			window.SourceInitialized -= host.OnSourceInitialized;
			host._hwndSource?.RemoveHook(host.WndProc);
			host._hwndSource = null;
			System.ComponentModel.DependencyPropertyDescriptor
				.FromProperty(Control.BackgroundProperty, typeof(WWindow))
				.RemoveValueChanged(window, host.OnWindowBackgroundChanged);
			System.ComponentModel.DependencyPropertyDescriptor
				.FromProperty(WWindow.ResizeModeProperty, typeof(WWindow))
				.RemoveValueChanged(window, host.OnWindowResizeModeChanged);
			var content = host._body.Child;
			host._body.Child = null;
			host._bar.Content = null;
			window.Content = content;
			WindowChrome.SetWindowChrome(window, host._previousChrome);
		}

		/// <summary>The caption buttons sit on the title bar's own background, as in WinUI.</summary>
		internal void SetCaptionBackground(WBrush? background)
		{
			_titleRow.Background = background;
			UpdateCaptionForeground();
		}

		void OnWindowStateChanged(object? sender, System.EventArgs e) => UpdateWindowState();

		void UpdateWindowState()
		{
			_pendingStateUpdate = null;
			if (_detached)
				return;
			var maximized = _window.WindowState == WindowState.Maximized;
			Margin = maximized ? GetMaximizedOverhang() : new WThickness(0);
			_maximize.Content = maximized ? "\uE923" : "\uE922";
			AutomationNameFor(_maximize, maximized ? "Restore" : "Maximize");
			var canResize = _window.ResizeMode is WResizeMode.CanResize or WResizeMode.CanResizeWithGrip;
			_maximize.Visibility = canResize ? WVisibility.Visible : WVisibility.Collapsed;
			_minimize.Visibility = _window.ResizeMode == WResizeMode.NoResize ? WVisibility.Collapsed : WVisibility.Visible;
			UpdateCaptionHeight();
		}

		// A maximized WindowChrome window overhangs its monitor's work area by the resize
		// frame plus the padded border; measure it rather than assume either metric.
		internal WThickness GetMaximizedOverhang()
		{
			if (_hwndSource is not { } source || source.Handle == System.IntPtr.Zero || !NativeMethods.GetWindowRect(source.Handle, out var bounds))
				return SystemParameters.WindowResizeBorderThickness;
			var monitor = NativeMethods.MonitorFromWindow(source.Handle, NativeMethods.MONITOR_DEFAULTTONEAREST);
			var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
			if (monitor == System.IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
				return SystemParameters.WindowResizeBorderThickness;
			var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(_window);
			var work = info.rcWork;
			return new WThickness(
				System.Math.Max(0, work.Left - bounds.Left) / dpi.DpiScaleX,
				System.Math.Max(0, work.Top - bounds.Top) / dpi.DpiScaleY,
				System.Math.Max(0, bounds.Right - work.Right) / dpi.DpiScaleX,
				System.Math.Max(0, bounds.Bottom - work.Bottom) / dpi.DpiScaleY);
		}

		const int WM_NCHITTEST = 0x0084;
		const int WM_NCMOUSEMOVE = 0x00A0;
		const int WM_NCLBUTTONDOWN = 0x00A1;
		const int WM_NCLBUTTONUP = 0x00A2;
		const int WM_NCLBUTTONDBLCLK = 0x00A3;
		const int WM_NCRBUTTONDOWN = 0x00A4;
		const int WM_NCRBUTTONUP = 0x00A5;
		const int WM_MOUSEMOVE = 0x0200;
		const int WM_NCMOUSELEAVE = 0x02A2;
		const int WM_WINDOWPOSCHANGED = 0x0047;
		const int WM_DPICHANGED = 0x02E0;
		const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
		internal const int HTMAXBUTTON = 9;

		// The caption buttons are opted into chrome hit testing, so WindowChrome would report
		// them as client area even inside the resize frame. A restored window keeps its top
		// edge and corners resizable over them, like the system caption buttons.
		int GetResizeBorderHit(System.IntPtr hwnd, System.IntPtr lParam)
		{
			if (_window.WindowState != WindowState.Normal ||
				_window.ResizeMode is not (WResizeMode.CanResize or WResizeMode.CanResizeWithGrip) ||
				WindowChrome.GetWindowChrome(_window) is not WindowChrome chrome ||
				!NativeMethods.GetWindowRect(hwnd, out var bounds))
				return 0;

			var value = lParam.ToInt64();
			int x = (short)(value & 0xFFFF), y = (short)((value >> 16) & 0xFFFF);
			var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(_window);
			var band = chrome.ResizeBorderThickness;
			var rowBottom = bounds.Top + System.Math.Max(_titleRow.ActualHeight, CaptionButtonHeight) * dpi.DpiScaleY;
			if (y < bounds.Top || y >= rowBottom || x < bounds.Left || x >= bounds.Right)
				return 0;

			var left = x < bounds.Left + band.Left * dpi.DpiScaleX;
			var right = x >= bounds.Right - band.Right * dpi.DpiScaleX;
			if (y < bounds.Top + band.Top * dpi.DpiScaleY)
				return left ? HTTOPLEFT : right ? HTTOPRIGHT : HTTOP;
			return left ? HTLEFT : right ? HTRIGHT : 0;
		}

		// Reporting HTMAXBUTTON over our Maximize button is what lets Windows 11 show its
		// Snap Layouts flyout. Windows then sends non-client mouse messages for it, so
		// hover, press and click are driven from those rather than from WPF input. Every
		// HTMAXBUTTON button message is consumed so DefWindowProc never draws the classic
		// button or toggles the window on its own.
		System.IntPtr WndProc(System.IntPtr hwnd, int msg, System.IntPtr wParam, System.IntPtr lParam, ref bool handled)
		{
			var overMaximize = wParam.ToInt64() == HTMAXBUTTON;
			switch (msg)
			{
				case WM_NCHITTEST:
					if (GetResizeBorderHit(hwnd, lParam) is int border and > 0)
					{
						handled = true;
						return new System.IntPtr(border);
					}
					if (IsOverMaximize(lParam))
					{
						handled = true;
						return new System.IntPtr(HTMAXBUTTON);
					}
					break;
				case WM_WINDOWPOSCHANGED:
				case WM_DPICHANGED:
					// A maximized window can move to another monitor (Win+Shift+Arrow) or DPI
					// without a state change, so its overhang has to be measured again.
					if (_window.WindowState == WindowState.Maximized && _pendingStateUpdate == null)
						_pendingStateUpdate = _window.Dispatcher.BeginInvoke(UpdateWindowState);
					break;
				case WM_NCMOUSEMOVE:
					if (overMaximize)
						TrackNonClientLeave(hwnd);
					else
						_maximizePressed = false;
					SetMaximizeVisual(overMaximize ? (_maximizePressed ? "Pressed" : "Hover") : null);
					break;
				case WM_MOUSEMOVE:
				case WM_NCMOUSELEAVE:
					ResetMaximizeVisual();
					break;
				case WM_NCLBUTTONDOWN when overMaximize:
				case WM_NCLBUTTONDBLCLK when overMaximize:
					_maximizePressed = true;
					SetMaximizeVisual("Pressed");
					TrackNonClientLeave(hwnd);
					handled = true;
					break;
				case WM_NCLBUTTONUP when overMaximize:
					var click = _maximizePressed;
					_maximizePressed = false;
					SetMaximizeVisual("Hover");
					if (click)
						ToggleMaximize();
					handled = true;
					break;
				case WM_NCRBUTTONDOWN when overMaximize:
				case WM_NCRBUTTONUP when overMaximize:
					handled = true;
					break;
			}
			return System.IntPtr.Zero;
		}

		internal void ResetMaximizeVisual()
		{
			_maximizePressed = false;
			SetMaximizeVisual(null);
		}

		// Ask for WM_NCMOUSELEAVE ourselves rather than rely on DefWindowProc doing it for a
		// custom frame, so hover and press never stick after the pointer leaves the button.
		static void TrackNonClientLeave(System.IntPtr hwnd)
		{
			var track = new NativeMethods.TRACKMOUSEEVENT
			{
				cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.TRACKMOUSEEVENT>(),
				dwFlags = NativeMethods.TME_LEAVE | NativeMethods.TME_NONCLIENT,
				hwndTrack = hwnd,
			};
			NativeMethods.TrackMouseEvent(ref track);
		}

		bool IsOverMaximize(System.IntPtr lParam)
		{
			if (!_maximize.IsVisible || PresentationSource.FromVisual(_maximize) is null)
				return false;
			var value = lParam.ToInt64();
			var screen = new System.Windows.Point((short)(value & 0xFFFF), (short)((value >> 16) & 0xFFFF));
			var point = _maximize.PointFromScreen(screen);
			return point.X >= 0 && point.Y >= 0 && point.X < _maximize.ActualWidth && point.Y < _maximize.ActualHeight;
		}

		void SetMaximizeVisual(string? state)
		{
			if (!Equals(_maximize.Tag, state))
				_maximize.Tag = state;
		}

		void ToggleMaximize()
		{
			if (_window.WindowState == WindowState.Maximized)
				SystemCommands.RestoreWindow(_window);
			else
				SystemCommands.MaximizeWindow(_window);
		}

		internal void UpdateCaptionHeight()
		{
			// Only the chrome this host installed; never one restored or set by someone else.
			if (_detached || _chrome is not WindowChrome chrome || !ReferenceEquals(WindowChrome.GetWindowChrome(_window), chrome))
				return;
			// WindowChrome's caption runs from the window's top edge through the top resize band
			// plus CaptionHeight, so subtract that band to end exactly at the row's bottom. The
			// window's top edge is above the screen by the top margin when maximized.
			var rowBottom = Margin.Top + System.Math.Max(_titleRow.ActualHeight, CaptionButtonHeight);
			chrome.CaptionHeight = System.Math.Max(0, rowBottom - chrome.ResizeBorderThickness.Top);
		}

		// The glyphs follow what is actually behind them: the bar background composited over
		// the window's, so a translucent bar is judged by the colour that shows through it.
		// Without a window background the client area under the caption renders black.
		internal void UpdateCaptionForeground()
		{
			var windowColor = (_window.Background as WSolidColorBrush)?.Color;
			var surface = windowColor is { A: > 0 } ? System.Windows.Media.Colors.White : System.Windows.Media.Colors.Black;
			surface = Composite(windowColor, surface);
			surface = Composite((_titleRow.Background as WSolidColorBrush)?.Color, surface);
			// WCAG contrast: white wins when (1.05) / (L + 0.05) > (L + 0.05) / 0.05.
			var luminance = RelativeLuminance(surface);
			var useWhite = 1.05 / (luminance + 0.05) > (luminance + 0.05) / 0.05;
			var foreground = useWhite ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Black;
			foreach (WButton button in _captionButtons.Children)
				button.Foreground = foreground;
		}

		static double RelativeLuminance(System.Windows.Media.Color color)
		{
			static double Channel(byte value)
			{
				var c = value / 255.0;
				return c <= 0.03928 ? c / 12.92 : System.Math.Pow((c + 0.055) / 1.055, 2.4);
			}
			return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
		}

		static System.Windows.Media.Color Composite(System.Windows.Media.Color? top, System.Windows.Media.Color below)
		{
			if (top is not { } color)
				return below;
			var alpha = color.A / 255.0;
			byte Mix(byte over, byte under) => (byte)System.Math.Round(over * alpha + under * (1 - alpha));
			return System.Windows.Media.Color.FromRgb(Mix(color.R, below.R), Mix(color.G, below.G), Mix(color.B, below.B));
		}

		WButton CreateCaptionButton(string glyph, string name, bool isClose, System.Action action)
		{
			var button = new WButton
			{
				Content = glyph,
				Width = CaptionButtonWidth,
				Height = CaptionButtonHeight,
				Focusable = false,
				IsTabStop = false,
				Template = s_captionButtonTemplate ??= CreateCaptionButtonTemplate(),
				Tag = isClose ? "Close" : null,
			};
			AutomationNameFor(button, name);
			WindowChrome.SetIsHitTestVisibleInChrome(button, true);
			button.Click += (_, _) => action();
			return button;
		}

		static void AutomationNameFor(WButton button, string name)
		{
			System.Windows.Automation.AutomationProperties.SetName(button, name);
			button.ToolTip = name;
		}

		static ControlTemplate CreateCaptionButtonTemplate()
		{
			const string xaml = """
				<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				                 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				                 TargetType="Button">
				  <Border x:Name="Bd" Background="Transparent">
				    <TextBlock x:Name="Glyph" Text="{TemplateBinding Content}" Foreground="{TemplateBinding Foreground}"
				               FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="10"
				               HorizontalAlignment="Center" VerticalAlignment="Center" />
				  </Border>
				  <ControlTemplate.Triggers>
				    <Trigger Property="IsMouseOver" Value="True">
				      <Setter TargetName="Bd" Property="Background" Value="#1A808080" />
				    </Trigger>
				    <Trigger Property="IsPressed" Value="True">
				      <Setter TargetName="Bd" Property="Background" Value="#33808080" />
				    </Trigger>
				    <Trigger Property="Tag" Value="Hover">
				      <Setter TargetName="Bd" Property="Background" Value="#1A808080" />
				    </Trigger>
				    <Trigger Property="Tag" Value="Pressed">
				      <Setter TargetName="Bd" Property="Background" Value="#33808080" />
				    </Trigger>
				    <MultiTrigger>
				      <MultiTrigger.Conditions>
				        <Condition Property="Tag" Value="Close" />
				        <Condition Property="IsMouseOver" Value="True" />
				      </MultiTrigger.Conditions>
				      <Setter TargetName="Bd" Property="Background" Value="#C42B1C" />
				      <Setter TargetName="Glyph" Property="Foreground" Value="White" />
				    </MultiTrigger>
				    <MultiTrigger>
				      <MultiTrigger.Conditions>
				        <Condition Property="Tag" Value="Close" />
				        <Condition Property="IsPressed" Value="True" />
				      </MultiTrigger.Conditions>
				      <Setter TargetName="Bd" Property="Background" Value="#C83C30" />
				      <Setter TargetName="Glyph" Property="Foreground" Value="White" />
				    </MultiTrigger>
				  </ControlTemplate.Triggers>
				</ControlTemplate>
				""";
			var template = (ControlTemplate)XamlReader.Parse(xaml);
			template.Seal();
			return template;
		}

		static class NativeMethods
		{
			internal const int MONITOR_DEFAULTTONEAREST = 2;

			[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
			internal struct RECT { public int Left, Top, Right, Bottom; }

			[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
			internal struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public int dwFlags; }

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
			internal static extern bool GetWindowRect(System.IntPtr hWnd, out RECT rect);

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			internal static extern System.IntPtr MonitorFromWindow(System.IntPtr hwnd, int flags);

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
			internal static extern bool GetMonitorInfo(System.IntPtr monitor, ref MONITORINFO info);

			internal const int TME_LEAVE = 0x2, TME_NONCLIENT = 0x10;

			[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
			internal struct TRACKMOUSEEVENT { public int cbSize; public int dwFlags; public System.IntPtr hwndTrack; public int dwHoverTime; }

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
			internal static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT eventTrack);
		}
	}
}
