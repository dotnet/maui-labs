using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Shell;
using WBrush = System.Windows.Media.Brush;
using WPoint = System.Windows.Point;
using WSize = System.Windows.Size;
using WRect = System.Windows.Rect;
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
			_titleRow.SizeChanged += (_, _) =>
			{
				UpdateCaptionHeight();
				// A gradient bar is judged where the buttons are, which moves with the width.
				UpdateCaptionForeground();
			};
			// The window's gradient is mapped over the whole window, so its height matters too,
			// and hiding caption buttons (ResizeMode) moves the area under the remaining ones.
			SizeChanged += (_, _) => UpdateCaptionForeground();
			_captionButtons.SizeChanged += (_, _) => UpdateCaptionForeground();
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
			BrushArea? barArea = null;
			BrushArea? windowArea = null;
			if (_captionButtons.ActualWidth > 0 && _titleRow.ActualWidth > 0 && _captionButtons.IsDescendantOf(_titleRow))
			{
				var buttons = new WRect(_captionButtons.RenderSize);
				barArea = new BrushArea(_titleRow.RenderSize, _captionButtons.TransformToAncestor(_titleRow).TransformBounds(buttons));
				if (_window.ActualWidth > 0 && _captionButtons.IsDescendantOf(_window))
					windowArea = new BrushArea(new WSize(_window.ActualWidth, _window.ActualHeight), _captionButtons.TransformToAncestor(_window).TransformBounds(buttons));
			}
			var foreground = CaptionForeground(_window.Background, _titleRow.Background, windowArea, barArea) == System.Windows.Media.Colors.White
				? System.Windows.Media.Brushes.White
				: System.Windows.Media.Brushes.Black;
			foreach (WButton button in _captionButtons.Children)
				button.Foreground = foreground;
		}

		/// <summary>The part of a brush-painted element (of the given size) that sits behind the caption buttons.</summary>
		internal readonly record struct BrushArea(WSize Element, WRect Region);

		// The brushes are sampled across the area behind the caption buttons (the whole element
		// before layout), every couple of DIPs so a narrow band under a glyph isn't skipped, and
		// the glyph colour whose worst sampled contrast there is highest wins.
		internal static System.Windows.Media.Color CaptionForeground(WBrush? windowBackground, WBrush? barBackground, BrushArea? windowArea = null, BrushArea? barArea = null)
		{
			const double Step = 2;
			var window = new BrushSampler(windowBackground, windowArea);
			var bar = new BrushSampler(barBackground, barArea);
			var width = System.Math.Max(windowArea?.Region.Width ?? 0, barArea?.Region.Width ?? 0);
			var height = System.Math.Max(windowArea?.Region.Height ?? 0, barArea?.Region.Height ?? 0);
			var uniform = window.IsUniform && bar.IsUniform;
			var columns = uniform ? 1 : System.Math.Clamp((int)System.Math.Ceiling(width / Step) + 1, 9, 1024);
			var rows = uniform ? 1 : System.Math.Clamp((int)System.Math.Ceiling(height / Step) + 1, 3, 256);
			var worstWhite = double.MaxValue;
			var worstBlack = double.MaxValue;
			for (var column = 0; column < columns; column++)
			{
				for (var row = 0; row < rows; row++)
				{
					var u = columns == 1 ? 0.5 : column / (double)(columns - 1);
					var v = rows == 1 ? 0.5 : row / (double)(rows - 1);
					var windowColor = window.ColorAt(u, v);
					var surface = windowColor is { A: > 0 } ? System.Windows.Media.Colors.White : System.Windows.Media.Colors.Black;
					surface = Composite(windowColor, surface);
					// WCAG contrast ratios of white and black glyphs over this colour.
					var luminance = RelativeLuminance(Composite(bar.ColorAt(u, v), surface));
					worstWhite = System.Math.Min(worstWhite, 1.05 / (luminance + 0.05));
					worstBlack = System.Math.Min(worstBlack, (luminance + 0.05) / 0.05);
				}
			}
			return worstWhite > worstBlack ? System.Windows.Media.Colors.White : System.Windows.Media.Colors.Black;
		}

		// Samples one brush over one area; the gradient stops are sorted once per refresh.
		// Transforms and RelativeTransform aren't applied.
		sealed class BrushSampler
		{
			readonly WBrush? _brush;
			readonly WSize _element;
			readonly WRect _region;
			readonly System.Windows.Media.GradientStop[] _stops = [];
			readonly double _opacity;
			readonly System.Windows.Media.Color _endExtend;

			public BrushSampler(WBrush? brush, BrushArea? area)
			{
				_element = area?.Element ?? new WSize(1, 1);
				_region = area?.Region ?? new WRect(_element);
				_opacity = brush is null ? 0 : System.Math.Clamp(brush.Opacity, 0, 1);
				if (brush is System.Windows.Media.GradientBrush gradient)
				{
					_stops = gradient.GradientStops.OrderBy(static stop => stop.Offset).ToArray();
					_brush = _stops.Length > 0 ? brush : null;
					// MIL's Pad colour past the end (gradienttexture.cpp SetLastStop): the last stop
					// at 1, else the colour interpolated at 1 (stops beyond 1 only shape that), else
					// the last stop.
					if (_stops.Length > 0)
						_endExtend = System.Array.FindLast(_stops, static stop => stop.Offset == 1)?.Color ?? GradientColor(1);
				}
				else if (brush is WSolidColorBrush)
				{
					_brush = brush;
				}
			}

			public bool IsUniform => _brush is not System.Windows.Media.GradientBrush;

			// The brush's colour (with its opacity) at (u, v) of the area; null when nothing is
			// painted or the brush can't be sampled.
			public System.Windows.Media.Color? ColorAt(double u, double v)
			{
				System.Windows.Media.Color value;
				switch (_brush)
				{
					case WSolidColorBrush solid:
						value = solid.Color;
						break;
					case System.Windows.Media.GradientBrush gradient:
						var point = new WPoint(_region.X + u * _region.Width, _region.Y + v * _region.Height);
						// A null offset takes MIL's last texel: the end colour under Pad, the colour at 1
						// under Repeat, and the colour at 0 under Reflect (its texture ends mirrored).
						var offset = Offset(gradient, point);
						value = gradient.SpreadMethod switch
						{
							System.Windows.Media.GradientSpreadMethod.Pad =>
								offset is double inside && inside < 1 ? GradientColor(System.Math.Max(inside, 0)) : _endExtend,
							System.Windows.Media.GradientSpreadMethod.Reflect when offset is null => GradientColor(0),
							_ => GradientColor(offset is { } along ? Spread(gradient, along) : 1),
						};
						break;
					default:
						return null;
				}
				value.A = (byte)System.Math.Round(value.A * _opacity);
				return value;
			}

			bool IsRelative(System.Windows.Media.GradientBrush brush) =>
				brush.MappingMode == System.Windows.Media.BrushMappingMode.RelativeToBoundingBox && _element.Width > 0 && _element.Height > 0;

			// The unspread gradient offset at a DIP point; null when the point takes the terminal
			// colour (a collapsed gradient, or a radial ray that never reaches the ellipse).
			double? Offset(System.Windows.Media.GradientBrush brush, WPoint point)
			{
				switch (brush)
				{
					case System.Windows.Media.LinearGradientBrush linear:
						// Relative start/end points are mapped into DIPs before projecting, as WPF
						// does, so a diagonal gradient on a wide bar is measured in element space.
						var scale = IsRelative(brush) ? new WSize(_element.Width, _element.Height) : new WSize(1, 1);
						var start = new WPoint(linear.StartPoint.X * scale.Width, linear.StartPoint.Y * scale.Height);
						var end = new WPoint(linear.EndPoint.X * scale.Width, linear.EndPoint.Y * scale.Height);
						var direction = end - start;
						var length = direction.LengthSquared;
						// Coincident endpoints take the end colour. This approximates MIL's single-texel
						// texture for a degenerate gradient; which stop fills that texel isn't verified.
						return length == 0 ? null : ((point - start) * direction) / length;
					case System.Windows.Media.RadialGradientBrush radial:
						if (IsRelative(brush))
							point = new WPoint(point.X / _element.Width, point.Y / _element.Height);
						return RadialOffset(radial, point);
					default:
						return 0;
				}
			}

			static double Spread(System.Windows.Media.GradientBrush brush, double offset) => brush.SpreadMethod switch
			{
				System.Windows.Media.GradientSpreadMethod.Repeat => offset - System.Math.Floor(offset),
				System.Windows.Media.GradientSpreadMethod.Reflect => 1 - System.Math.Abs(offset - 2 * System.Math.Floor(offset / 2) - 1),
				_ => System.Math.Clamp(offset, 0, 1),
			};

			// WPF draws a radial gradient from GradientOrigin (offset 0) out to the ellipse around
			// Center (offset 1); the offset of a point is how far along that ray it lies, measured to
			// the farther forward intersection. As in MIL (swlib/brushspan.cpp and the hardware
			// shader), a ray that misses the ellipse or only meets it behind the focus (possible when
			// the focus is outside) takes the texture's last texel (null here).
			static double? RadialOffset(System.Windows.Media.RadialGradientBrush radial, WPoint point)
			{
				if (radial.RadiusX == 0 || radial.RadiusY == 0)
					return null;
				var qx = (point.X - radial.Center.X) / radial.RadiusX;
				var qy = (point.Y - radial.Center.Y) / radial.RadiusY;
				var ox = (radial.GradientOrigin.X - radial.Center.X) / radial.RadiusX;
				var oy = (radial.GradientOrigin.Y - radial.Center.Y) / radial.RadiusY;
				var c = ox * ox + oy * oy - 1;
				var dx = qx - ox;
				var dy = qy - oy;
				var a = dx * dx + dy * dy;
				if (a == 0)
					return 0;
				// The ray origin + s * d meets the unit circle at s = 1 / offset.
				var b = 2 * (ox * dx + oy * dy);
				var discriminant = b * b - 4 * a * c;
				if (discriminant < 0)
					return null;
				var s = (-b + System.Math.Sqrt(discriminant)) / (2 * a);
				return s > 0 ? 1 / s : null;
			}

			System.Windows.Media.Color GradientColor(double offset)
			{
				var stops = _stops;
				if (offset <= stops[0].Offset)
					return stops[0].Color;
				for (var i = 1; i < stops.Length; i++)
				{
					if (offset <= stops[i].Offset)
					{
						var span = stops[i].Offset - stops[i - 1].Offset;
						var t = span <= 0 ? 1 : (offset - stops[i - 1].Offset) / span;
						var a = stops[i - 1].Color;
						var b = stops[i].Color;
						byte Lerp(byte from, byte to) => (byte)System.Math.Round(from + (to - from) * t);
						return System.Windows.Media.Color.FromArgb(Lerp(a.A, b.A), Lerp(a.R, b.R), Lerp(a.G, b.G), Lerp(a.B, b.B));
					}
				}
				return stops[^1].Color;
			}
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
