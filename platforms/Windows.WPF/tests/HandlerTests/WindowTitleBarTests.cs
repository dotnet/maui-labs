using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;
using System.Windows.Shell;
using WWindow = System.Windows.Window;

namespace HandlerTests;

[Collection("Window title")]
public class WindowTitleBarTests
{
	// D31: Window.TitleBar was ignored; WinUI hosts it in the window caption.
	[Fact]
	public void TitleBar_IsHostedInCaption_AndCanBeRemoved()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			var nativeWindow = new WWindow();
			try
			{
				nativeApp.MainWindow = nativeWindow;
				var builder = MauiApp.CreateBuilder().UseMauiAppWPF<Application>();
				builder.Services.AddSingleton(nativeWindow);
				using var app = builder.Build();
				var context = new WPFMauiContext(app.Services);

				var page = new ContentPage { Content = new Label { Text = "Body" } };
				var search = new Button { Text = "Search" };
				var avatar = new Button { Text = "Me" };
				var titleBar = new TitleBar { Title = "Repro title bar", Content = search, TrailingContent = avatar, BackgroundColor = Microsoft.Maui.Graphics.Colors.Indigo };
				var window = new Window(page) { TitleBar = titleBar };
				window.ToHandler(context);
				try
				{
					nativeWindow.Width = 800;
					nativeWindow.Height = 400;
					nativeWindow.Show();
					DrainDispatcher();
					var host = Assert.IsType<WindowTitleBarHost>(nativeWindow.Content);
					Assert.Same(titleBar.Handler?.PlatformView, host.Bar.Content);
					var chrome = WindowChrome.GetWindowChrome(nativeWindow);
					Assert.NotNull(chrome);
					Assert.False(chrome.UseAeroCaptionButtons, "System caption buttons are hidden by an opaque bar; the host draws its own.");
					Assert.True(IsDescendant(host.Body, (System.Windows.DependencyObject)page.Handler!.PlatformView!),
						"The page must stay in the window body below the title bar.");
					var searchView = (System.Windows.IInputElement)search.Handler!.PlatformView!;
					Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(searchView),
						"Title bar content must take input instead of dragging the window.");

					// Caption buttons: present, clickable inside the caption, on the bar's
					// background, and never overlapped by trailing content.
					var buttons = host.CaptionButtons.Children.OfType<System.Windows.Controls.Button>().ToList();
					Assert.Equal(3, buttons.Count);
					Assert.All(buttons, b => Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(b)));
					var rowBackground = Assert.IsType<System.Windows.Media.SolidColorBrush>(((System.Windows.Controls.Panel)host.CaptionButtons.Parent).Background);
					Assert.Equal(System.Windows.Media.Color.FromRgb(0x4B, 0x00, 0x82), rowBackground.Color);
					Assert.Equal(System.Windows.Media.Colors.White, ((System.Windows.Media.SolidColorBrush)buttons[0].Foreground).Color);
					var avatarView = (System.Windows.FrameworkElement)avatar.Handler!.PlatformView!;
					var avatarRight = avatarView.TranslatePoint(new System.Windows.Point(avatarView.ActualWidth, 0), host).X;
					var buttonsLeft = host.CaptionButtons.TranslatePoint(new System.Windows.Point(0, 0), host).X;
					Assert.True(avatarRight <= buttonsLeft + 0.5, $"Trailing content ends at {avatarRight}, caption buttons start at {buttonsLeft}.");

					var replacement = new ContentPage { Content = new Label { Text = "Replaced" } };
					window.Page = replacement;
					Assert.True(IsDescendant(host.Body, (System.Windows.DependencyObject)replacement.Handler!.PlatformView!));

					window.TitleBar = null;
					Assert.Null(titleBar.Handler);
					Assert.False(WindowChrome.GetIsHitTestVisibleInChrome(searchView));
					Assert.IsNotType<WindowTitleBarHost>(nativeWindow.Content);
					Assert.Null(WindowChrome.GetWindowChrome(nativeWindow));
					Assert.True(IsDescendant((System.Windows.DependencyObject)nativeWindow.Content, (System.Windows.DependencyObject)replacement.Handler!.PlatformView!));
				}
				finally
				{
					DrainDispatcher();
					window.Page?.Handler?.DisconnectHandler();
					window.Handler?.DisconnectHandler();
				}
			}
			finally
			{
				nativeWindow.Close();
			}
		});
	}

	// #991 review: under a TitleBar the page gets the body below the title row, not the
	// whole window. Slot-only: the frame is computed from a shown window's ActualWidth/Height.
	[Fact]
	public void TitleBar_PageFrameExcludesTitleRow()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			var nativeWindow = new WWindow();
			try
			{
				nativeApp.MainWindow = nativeWindow;
				var builder = MauiApp.CreateBuilder().UseMauiAppWPF<Application>();
				builder.Services.AddSingleton(nativeWindow);
				using var app = builder.Build();
				var context = new WPFMauiContext(app.Services);

				var page = new ContentPage { Content = new Label { Text = "Body" } };
				var titleBar = new TitleBar { Title = "Frame", HeightRequest = 48 };
				var window = new Window(page) { TitleBar = titleBar };
				window.ToHandler(context);
				try
				{
					nativeWindow.Width = 800;
					nativeWindow.Height = 400;
					nativeWindow.Show();
					DrainDispatcher();

					var host = Assert.IsType<WindowTitleBarHost>(nativeWindow.Content);
					var titleRow = host.TitleRow;
					Assert.Equal(48, titleRow.ActualHeight, 1);
					Assert.Equal(host.BodyHost.ActualWidth, page.Frame.Width, 1);
					Assert.Equal(host.BodyHost.ActualHeight, page.Frame.Height, 1);
					Assert.Equal(host.ActualHeight - titleRow.ActualHeight, page.Frame.Height, 1);

					// A taller title row shrinks the page without the window changing size.
					titleBar.HeightRequest = 64;
					DrainDispatcher();
					Assert.Equal(64, titleRow.ActualHeight, 1);
					Assert.Equal(host.ActualHeight - 64, page.Frame.Height, 1);

					// A title row taller than the window leaves the page nothing, not everything.
					titleBar.HeightRequest = 1000;
					DrainDispatcher();
					Assert.Equal(0, page.Frame.Height, 1);
					titleBar.HeightRequest = 64;
					DrainDispatcher();
					Assert.Equal(host.ActualHeight - 64, page.Frame.Height, 1);

					var withTitleBar = page.Frame.Height;
					window.TitleBar = null;
					DrainDispatcher();
					Assert.True(page.Frame.Height > withTitleBar, $"Page should regain the title row: {withTitleBar} -> {page.Frame.Height}.");
				}
				finally
				{
					DrainDispatcher();
					window.Page?.Handler?.DisconnectHandler();
					window.Handler?.DisconnectHandler();
				}
			}
			finally
			{
				nativeWindow.Close();
			}
		});
	}

	// #991 review: window-free counterpart of TitleBar_PageFrameExcludesTitleRow. The title-bar
	// host is laid out by hand in an unshown window and the content is arranged for that size.
	[Fact]
	public void TitleBar_ContentArrangedToBodyBelowTitleRow_WindowFree()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			var nativeWindow = new WWindow();
			try
			{
				var builder = MauiApp.CreateBuilder().UseMauiAppWPF<Application>();
				builder.Services.AddSingleton(nativeWindow);
				using var app = builder.Build();
				var context = new WPFMauiContext(app.Services);

				var page = new ContentPage { Content = new Label { Text = "Body" } };
				var titleBar = new TitleBar { Title = "Frame", HeightRequest = 48 };
				var window = new Window(page) { TitleBar = titleBar };
				var handler = Assert.IsType<Microsoft.Maui.Handlers.WPF.WindowHandler>(window.ToHandler(context));
				try
				{
					var host = Assert.IsType<WindowTitleBarHost>(nativeWindow.Content);
					// Host narrower than the window size passed below, so both dimensions must come from the body.
					host.Measure(new System.Windows.Size(780, 400));
					host.Arrange(new System.Windows.Rect(0, 0, 780, 400));
					Assert.Equal(48, host.TitleRow.ActualHeight, 1);
					Assert.Equal(780, host.BodyHost.ActualWidth, 1);
					Assert.Equal(352, host.BodyHost.ActualHeight, 1);

					handler.ArrangeWindowContent(800, 400);

					Assert.Equal(780, page.Frame.Width, 1);
					Assert.Equal(352, page.Frame.Height, 1);
				}
				finally
				{
					window.Page?.Handler?.DisconnectHandler();
					window.Handler?.DisconnectHandler();
				}
			}
			finally
			{
				nativeWindow.Close();
			}
		});
	}

	// D31: as with WinUI's ExtendsContentIntoTitleBar, the bar spans the full window width
	// under the caption buttons; the default template's own trailing margin keeps its content
	// clear of them. Reserving a caption column as well squeezed Content at narrow widths.
	[Theory]
	[InlineData(FlowDirection.LeftToRight)]
	[InlineData(FlowDirection.RightToLeft)]
	public void TitleBar_SpansUnderCaptionButtons_WindowFree(FlowDirection flowDirection)
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			var nativeWindow = new WWindow();
			try
			{
				var builder = MauiApp.CreateBuilder().UseMauiAppWPF<Application>();
				builder.Services.AddSingleton(nativeWindow);
				using var app = builder.Build();
				var context = new WPFMauiContext(app.Services);

				var page = new ContentPage { Content = new Label { Text = "Body" } };
				var avatar = new Button { Text = "Me" };
				var search = new Button { Text = "Search" };
				var titleBar = new TitleBar { Title = "Span", Content = search, TrailingContent = avatar, HeightRequest = 48, FlowDirection = flowDirection };
				var window = new Window(page) { TitleBar = titleBar };
				window.ToHandler(context);
				try
				{
					var host = Assert.IsType<WindowTitleBarHost>(nativeWindow.Content);
					host.Measure(new System.Windows.Size(900, 400));
					host.Arrange(new System.Windows.Rect(0, 0, 900, 400));
					DrainDispatcher();
					host.UpdateLayout();

					var bar = (System.Windows.FrameworkElement)titleBar.Handler!.PlatformView!;
					Assert.Equal(900, host.Bar.ActualWidth, 1);
					Assert.Equal(900, bar.ActualWidth + bar.Margin.Left + bar.Margin.Right, 1);

					// Caption buttons stay on the physical right, whatever the bar's direction.
					var buttons = host.CaptionButtons.TransformToAncestor(host)
						.TransformBounds(new System.Windows.Rect(0, 0, host.CaptionButtons.ActualWidth, host.CaptionButtons.ActualHeight));
					Assert.Equal(900, buttons.Right, 1);
					foreach (var view in new IView[] { search, avatar })
					{
						var element = (System.Windows.FrameworkElement)view.Handler!.PlatformView!;
						var bounds = element.TransformToAncestor(host)
							.TransformBounds(new System.Windows.Rect(0, 0, element.ActualWidth, element.ActualHeight));
						Assert.True(bounds.Width > 0 && bounds.Right <= buttons.Left + 0.5,
							$"{flowDirection}: {((Button)view).Text} at {bounds} overlaps caption buttons at {buttons}.");
					}

					if (flowDirection == FlowDirection.LeftToRight)
					{
						// The reported symptom: trailing content sat a whole caption column further from the
						// buttons (about 300 DIPs). The template's 150 DIP inset is applied twice until #963 is
						// fixed (#969), which leaves about 162 here; afterwards it is 12, as on WinUI.
						var avatarView = (System.Windows.FrameworkElement)avatar.Handler!.PlatformView!;
						var avatarRight = avatarView.TranslatePoint(new System.Windows.Point(avatarView.ActualWidth, 0), host).X;
						Assert.True(buttons.Left - avatarRight < 200, $"Trailing content ends at {avatarRight}, {buttons.Left - avatarRight} DIPs before the caption buttons.");
					}

					// The bar now lies under the buttons, so they must stay on top for input even when
					// the bar paints (and so hit-tests) its full width.
					var paint = new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.Border));
					paint.SetValue(System.Windows.Controls.Border.BackgroundProperty, System.Windows.Media.Brushes.Red);
					host.Bar.Template = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.ContentControl)) { VisualTree = paint };
					host.UpdateLayout();
					var close = (System.Windows.FrameworkElement)host.CaptionButtons.Children[host.CaptionButtons.Children.Count - 1];
					var closeCentre = close.TranslatePoint(new System.Windows.Point(close.ActualWidth / 2, close.ActualHeight / 2), host);
					System.Windows.DependencyObject? hit = System.Windows.Media.VisualTreeHelper.HitTest(host, closeCentre)?.VisualHit;
					while (hit is not null && !ReferenceEquals(hit, close))
						hit = System.Windows.Media.VisualTreeHelper.GetParent(hit);
					Assert.Same(close, hit);
				}
				finally
				{
					window.Page?.Handler?.DisconnectHandler();
					window.Handler?.DisconnectHandler();
				}
			}
			finally
			{
				nativeWindow.Close();
			}
		});
	}

	// D31 review: glyph contrast is judged on what shows through a translucent bar, and a
	// geometry update still queued when the bar is removed must not touch the app's chrome.
	[Fact]
	public void TitleBar_TranslucentBar_AndRemovalWithQueuedUpdate()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			var nativeWindow = new WWindow();
			var appChrome = new WindowChrome { CaptionHeight = 5 };
			WindowChrome.SetWindowChrome(nativeWindow, appChrome);
			try
			{
				nativeApp.MainWindow = nativeWindow;
				var builder = MauiApp.CreateBuilder().UseMauiAppWPF<Application>();
				builder.Services.AddSingleton(nativeWindow);
				using var app = builder.Build();
				var context = new WPFMauiContext(app.Services);

				var titleBar = new TitleBar { Title = "Faint", BackgroundColor = Microsoft.Maui.Graphics.Color.FromRgba(0, 0, 0, 20) };
				var window = new Window(new ContentPage()) { TitleBar = titleBar };
				window.ToHandler(context);
				try
				{
					nativeWindow.Width = 800;
					nativeWindow.Height = 400;
					nativeWindow.Show();
					DrainDispatcher();
					var host = Assert.IsType<WindowTitleBarHost>(nativeWindow.Content);
					var glyphs = host.CaptionButtons.Children.OfType<System.Windows.Controls.Button>().ToList();
					void AssertGlyphs(System.Windows.Media.Color expected, string because) =>
						Assert.All(glyphs, b => Assert.True(expected == ((System.Windows.Media.SolidColorBrush)b.Foreground).Color, because));
					// Set after attach: the handler applies the app theme's window background.
					nativeWindow.Background = System.Windows.Media.Brushes.White;
					AssertGlyphs(System.Windows.Media.Colors.Black, "faint black over white");
					nativeWindow.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20));
					AssertGlyphs(System.Windows.Media.Colors.White, "faint black over dark");
					nativeWindow.Background = null;
					AssertGlyphs(System.Windows.Media.Colors.White, "no window background renders black");
					titleBar.BackgroundColor = Microsoft.Maui.Graphics.Color.FromRgb(0x00, 0xD6, 0x00);
					DrainDispatcher();
					AssertGlyphs(System.Windows.Media.Colors.Black, "black has the higher contrast on bright green");
					nativeWindow.Background = System.Windows.Media.Brushes.White;

					nativeWindow.WindowState = System.Windows.WindowState.Maximized;
					DrainDispatcher();
					var hwnd = new System.Windows.Interop.WindowInteropHelper(nativeWindow).Handle;
					// SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED
					Assert.True(SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020));
					window.TitleBar = null;
					Assert.Same(appChrome, WindowChrome.GetWindowChrome(nativeWindow));
					DrainDispatcher();
					Assert.Equal(5, appChrome.CaptionHeight);
				}
				finally
				{
					DrainDispatcher();
					window.Handler?.DisconnectHandler();
				}
			}
			finally
			{
				nativeWindow.Close();
			}
		});
	}

	// D31 review: Snap Layouts need HTMAXBUTTON over Maximize; ResizeMode changes must be
	// reflected live; the host alone paints the bar background; maximized content must
	// sit inside the monitor work area.
	[Fact]
	public void TitleBar_CaptionBehavesLikeSystemCaption()
	{
		WpfApplicationHost.Run(nativeApp =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			var nativeWindow = new WWindow();
			try
			{
				nativeApp.MainWindow = nativeWindow;
				var builder = MauiApp.CreateBuilder().UseMauiAppWPF<Application>();
				builder.Services.AddSingleton(nativeWindow);
				using var app = builder.Build();
				var context = new WPFMauiContext(app.Services);

				var titleBar = new TitleBar { Title = "Caption", BackgroundColor = Microsoft.Maui.Graphics.Color.FromRgba(255, 0, 0, 128) };
				var window = new Window(new ContentPage()) { TitleBar = titleBar };
				window.ToHandler(context);
				try
				{
					nativeWindow.Width = 800;
					nativeWindow.Height = 400;
					nativeWindow.Show();
					DrainDispatcher();
					var host = Assert.IsType<WindowTitleBarHost>(nativeWindow.Content);
					var barView = (System.Windows.FrameworkElement)titleBar.Handler!.PlatformView!;
					Assert.Null(BackgroundOf(barView));
					titleBar.BackgroundColor = Microsoft.Maui.Graphics.Color.FromRgba(0, 0, 255, 128);
					DrainDispatcher();
					Assert.Null(BackgroundOf(barView));
					titleBar.BackgroundColor = null;
					DrainDispatcher();
					Assert.Null(BackgroundOf(barView));
					Assert.Null(((System.Windows.Controls.Panel)host.CaptionButtons.Parent).Background);

					var buttons = host.CaptionButtons.Children.OfType<System.Windows.Controls.Button>().ToList();
					var maximize = buttons[1];
					var hwnd = new System.Windows.Interop.WindowInteropHelper(nativeWindow).Handle;
					Assert.Equal(WindowTitleBarHost.HTMAXBUTTON, HitTest(hwnd, maximize));
					Assert.NotEqual(WindowTitleBarHost.HTMAXBUTTON, HitTest(hwnd, buttons[2]));
					// The bar spans under the buttons, so they must stay client (clickable), not caption (drag).
					Assert.Equal(1, HitTest(hwnd, buttons[0]));
					Assert.Equal(1, HitTest(hwnd, buttons[2]));

					var row = (System.Windows.FrameworkElement)host.CaptionButtons.Parent;
					AssertCaptionEndsAtRow(hwnd, row);

					// The resize frame wins over the caption buttons, as it does for system ones.
					Assert.True(GetWindowRect(hwnd, out var frame));
					var maximizeCenter = maximize.PointToScreen(new System.Windows.Point(maximize.ActualWidth / 2, maximize.ActualHeight / 2));
					Assert.Equal(12, HitTestScreen(hwnd, (int)maximizeCenter.X, frame.Top + 1));
					Assert.Equal(14, HitTestScreen(hwnd, frame.Right - 2, frame.Top + 1));
					Assert.Equal(11, HitTestScreen(hwnd, frame.Right - 2, (int)maximizeCenter.Y));
					Assert.Equal(WindowTitleBarHost.HTMAXBUTTON, HitTest(hwnd, maximize));

					nativeWindow.ResizeMode = System.Windows.ResizeMode.NoResize;
					Assert.Equal(System.Windows.Visibility.Collapsed, maximize.Visibility);
					Assert.Equal(System.Windows.Visibility.Collapsed, buttons[0].Visibility);
					nativeWindow.ResizeMode = System.Windows.ResizeMode.CanResize;
					Assert.Equal(System.Windows.Visibility.Visible, maximize.Visibility);

					// A press cancelled by moving into the page must not stick or toggle later.
					SendMessage(hwnd, 0x00A1, WindowTitleBarHost.HTMAXBUTTON, 0);
					Assert.Equal("Pressed", maximize.Tag);
					SendMessage(hwnd, 0x0200, 0, 0);
					Assert.Null(maximize.Tag);
					SendMessage(hwnd, 0x00A2, WindowTitleBarHost.HTMAXBUTTON, 0);
					DrainDispatcher();
					Assert.Equal(System.Windows.WindowState.Normal, nativeWindow.WindowState);

					// A double-click's second press is a press too, not DefWindowProc's.
					SendMessage(hwnd, 0x00A3, WindowTitleBarHost.HTMAXBUTTON, 0);
					Assert.Equal("Pressed", maximize.Tag);
					SendMessage(hwnd, 0x00A2, WindowTitleBarHost.HTMAXBUTTON, 0);
					DrainDispatcher();
					Assert.Equal(System.Windows.WindowState.Maximized, nativeWindow.WindowState);
					nativeWindow.WindowState = System.Windows.WindowState.Normal;
					DrainDispatcher();
					host.ResetMaximizeVisual();

					nativeWindow.WindowState = System.Windows.WindowState.Maximized;
					DrainDispatcher();
					var hostTopLeft = host.PointToScreen(new System.Windows.Point(0, 0));
					var scale = Dpi(nativeWindow);
					var work = System.Windows.SystemParameters.WorkArea;
					Assert.True(hostTopLeft.Y >= work.Top * scale - 0.5, $"Maximized content starts at y={hostTopLeft.Y}, above the work area at {work.Top * scale}.");
					Assert.True(hostTopLeft.X >= work.Left * scale - 0.5, $"Maximized content starts at x={hostTopLeft.X}, left of the work area at {work.Left * scale}.");
					Assert.True(host.Margin.Top > System.Windows.SystemParameters.WindowResizeBorderThickness.Top - 0.01);
					AssertCaptionEndsAtRow(hwnd, row);
					nativeWindow.WindowState = System.Windows.WindowState.Normal;
				}
				finally
				{
					DrainDispatcher();
					window.Page?.Handler?.DisconnectHandler();
					window.Handler?.DisconnectHandler();
				}
			}
			finally
			{
				nativeWindow.Close();
			}
		});
	}

	static object? BackgroundOf(System.Windows.FrameworkElement element) => element switch
	{
		System.Windows.Controls.Control c => c.Background,
		System.Windows.Controls.Panel p => p.Background,
		_ => null,
	};

	static double Dpi(System.Windows.Media.Visual visual) => System.Windows.Media.VisualTreeHelper.GetDpi(visual).DpiScaleX;

	static int HitTest(nint hwnd, System.Windows.FrameworkElement element)
		=> HitTestAt(hwnd, element, new System.Windows.Point(element.ActualWidth / 2, element.ActualHeight / 2));

	static int HitTestAt(nint hwnd, System.Windows.FrameworkElement element, System.Windows.Point local)
	{
		var point = element.PointToScreen(local);
		var lParam = (nint)(((int)point.Y << 16) | ((int)point.X & 0xFFFF));
		return (int)SendMessage(hwnd, 0x0084, 0, lParam);
	}

	// The drag region must stop at the title row: the page directly below it gets clicks.
	static void AssertCaptionEndsAtRow(nint hwnd, System.Windows.FrameworkElement row)
	{
		const int HTCLIENT = 1, HTCAPTION = 2;
		Assert.Equal(HTCAPTION, HitTestAt(hwnd, row, new System.Windows.Point(row.ActualWidth / 2, row.ActualHeight - 3)));
		Assert.Equal(HTCLIENT, HitTestAt(hwnd, row, new System.Windows.Point(row.ActualWidth / 2, row.ActualHeight + 3)));
	}

	static int HitTestScreen(nint hwnd, int x, int y)
		=> (int)SendMessage(hwnd, 0x0084, 0, (nint)((y << 16) | (x & 0xFFFF)));

	[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
	struct RECT { public int Left, Top, Right, Bottom; }

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
	static extern bool GetWindowRect(nint hWnd, out RECT rect);

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
	static extern bool SetWindowPos(nint hWnd, nint insertAfter, int x, int y, int cx, int cy, int flags);

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	static extern nint SendMessage(nint hWnd, int msg, nint wParam, nint lParam);

	static bool IsDescendant(System.Windows.DependencyObject? root, System.Windows.DependencyObject target)
	{
		if (root == null) return false;
		if (ReferenceEquals(root, target)) return true;
		foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root))
			if (child is System.Windows.DependencyObject d && IsDescendant(d, target))
				return true;
		return false;
	}

	static void DrainDispatcher()
	{
		var frame = new System.Windows.Threading.DispatcherFrame();
		System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
			System.Windows.Threading.DispatcherPriority.ContextIdle,
			new Action(() => frame.Continue = false));
		System.Windows.Threading.Dispatcher.PushFrame(frame);
	}
}
