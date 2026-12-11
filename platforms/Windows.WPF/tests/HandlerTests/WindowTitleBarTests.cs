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

	// #991 merge review: SemanticScreenReader adds its live-region element to window.Content
	// when that is a Panel. With a title bar that element must neither take the body's space
	// nor be stranded in the discarded title-bar host once the title bar is removed.
	[Fact]
	public void TitleBar_WindowFree_ScreenReaderAnnouncementKeepsBodyLayoutAndSurvivesRemoval()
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
				var window = new Window(page) { TitleBar = new TitleBar { Title = "Announce", HeightRequest = 48 } };
				window.ToHandler(context);
				try
				{
					var reader = new Microsoft.Maui.Platforms.Windows.WPF.Essentials.WPFSemanticScreenReader();
					reader.Announce("first");
					var host = Assert.IsType<WindowTitleBarHost>(nativeWindow.Content);
					host.Measure(new System.Windows.Size(780, 400));
					host.Arrange(new System.Windows.Rect(0, 0, 780, 400));
					Assert.Equal(48, host.TitleRow.ActualHeight, 1);
					Assert.Equal(780, host.BodyHost.ActualWidth, 1);
					Assert.Equal(352, host.BodyHost.ActualHeight, 1);
					var first = FindAnnouncement(nativeWindow, "first");
					Assert.NotNull(first);

					window.TitleBar = null;
					DrainDispatcher();
					reader.Announce("second");
					var second = FindAnnouncement(nativeWindow, "second");
					Assert.NotNull(second);
					Assert.Null(first!.Parent);

					reader.Announce("third");
					Assert.Same(second, FindAnnouncement(nativeWindow, "third"));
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

	static System.Windows.Controls.TextBlock? FindAnnouncement(System.Windows.DependencyObject root, string text)
	{
		foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
		{
			if (child is System.Windows.Controls.TextBlock block && System.Windows.Automation.AutomationProperties.GetName(block) == text)
				return block;
			if (FindAnnouncement(child, text) is { } found)
				return found;
		}
		return null;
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

	// #991 review: a gradient title bar is judged by all its stops, so a light gradient gets
	// black glyphs (the old solid-brush-only check treated it as transparent over a dark window).
	[Fact]
	public void TitleBar_WindowFree_GradientBackground_PicksContrastingGlyphs()
	{
		StaHelper.RunOnSta(() =>
		{
			var dark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20));
			var light = new System.Windows.Media.LinearGradientBrush(
				System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF), System.Windows.Media.Color.FromRgb(0xE0, 0xE0, 0xE0), 0);
			Assert.Equal(System.Windows.Media.Colors.Black, WindowTitleBarHost.CaptionForeground(dark, light));

			var deep = new System.Windows.Media.LinearGradientBrush(
				System.Windows.Media.Color.FromRgb(0x10, 0x10, 0x40), System.Windows.Media.Color.FromRgb(0x30, 0x00, 0x30), 0);
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(System.Windows.Media.Brushes.White, deep));

			// Solid brushes keep the existing single-surface rule.
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, null));
			Assert.Equal(System.Windows.Media.Colors.Black, WindowTitleBarHost.CaptionForeground(System.Windows.Media.Brushes.White, null));

			// A full-width white-to-black bar is judged under the caption buttons at its right end.
			var fade = new System.Windows.Media.LinearGradientBrush(
				System.Windows.Media.Colors.White, System.Windows.Media.Colors.Black, 0);
			var bar = new WindowTitleBarHost.BrushArea(new System.Windows.Size(1000, 32), new System.Windows.Rect(862, 0, 138, 32));
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, fade, null, bar));
			var start = new WindowTitleBarHost.BrushArea(new System.Windows.Size(1000, 32), new System.Windows.Rect(0, 0, 138, 32));
			Assert.Equal(System.Windows.Media.Colors.Black, WindowTitleBarHost.CaptionForeground(dark, fade, null, start));

			// Interior colours count, not only the stops: red to green passes through a dark brown.
			var redGreen = new System.Windows.Media.LinearGradientBrush(
				System.Windows.Media.Color.FromRgb(0xFF, 0x00, 0x00), System.Windows.Media.Color.FromRgb(0x00, 0x96, 0x00), 0);
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, redGreen, null,
				new WindowTitleBarHost.BrushArea(new System.Windows.Size(1000, 32), new System.Windows.Rect(450, 0, 100, 32))));

			// A transparent brush paints nothing: a white window brush at Opacity 0 leaves the
			// unpainted (black) client area behind the glyphs.
			var invisible = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.White) { Opacity = 0 };
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(invisible, null));

			// A narrow white band under the first glyph decides it, even though mid-grey around it
			// alone would favour white glyphs.
			var grey = System.Windows.Media.Color.FromRgb(0x70, 0x70, 0x70);
			var band = new System.Windows.Media.LinearGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(grey, 0), new(grey, 0.880), new(System.Windows.Media.Colors.White, 0.880),
				new(System.Windows.Media.Colors.White, 0.890), new(grey, 0.890), new(grey, 1),
			}, 0);
			var caption = new WindowTitleBarHost.BrushArea(new System.Windows.Size(1000, 32), new System.Windows.Rect(862, 0, 138, 32));
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, new System.Windows.Media.SolidColorBrush(grey), null, caption));
			Assert.Equal(System.Windows.Media.Colors.Black, WindowTitleBarHost.CaptionForeground(dark, band, null, caption));

			// MAUI's converter moves Center but leaves GradientOrigin at (0.5, 0.5); WPF then paints
			// from the origin, so the right end is past the white core and is black, not white.
			var radial = new System.Windows.Media.RadialGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.White, 0), new(System.Windows.Media.Colors.White, 0.3),
				new(System.Windows.Media.Colors.Black, 0.35), new(System.Windows.Media.Colors.Black, 1),
			})
			{ Center = new System.Windows.Point(0.9, 0.5), RadiusX = 0.5, RadiusY = 5 };
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, radial, null, caption));

			// A relative diagonal is projected in DIPs: on a 1000x32 bar a (0,0)-(1,1) gradient runs
			// almost horizontally, so the caption (x >= 862) is entirely past the 0.8 stop.
			var hard = new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.White, 0), new(System.Windows.Media.Colors.White, 0.5),
				new(System.Windows.Media.Colors.Black, 0.5), new(System.Windows.Media.Colors.Black, 1),
			};
			var diagonal = new System.Windows.Media.LinearGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.White, 0), new(System.Windows.Media.Colors.White, 0.8),
				new(System.Windows.Media.Colors.Black, 0.8), new(System.Windows.Media.Colors.Black, 1),
			}, new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, diagonal, null, caption));

			// Coincident linear endpoints paint the end colour (black), not the start colour.
			var collapsed = new System.Windows.Media.LinearGradientBrush(hard, new System.Windows.Point(0.5, 0.5), new System.Windows.Point(0.5, 0.5));
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, collapsed, null, caption));

			// A focus outside the ellipse stays put (MIL never moves it): with MAUI's default origin
			// (0.5, 0.5) and Center (0.9, 0.5), every caption sample is at offset >= 0.6, so black.
			// Pulling the focus inside the ellipse would put offsets down to ~0.4 (white) there.
			var outside = new System.Windows.Media.RadialGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.White, 0), new(System.Windows.Media.Colors.White, 0.55),
				new(System.Windows.Media.Colors.Black, 0.55), new(System.Windows.Media.Colors.Black, 1),
			})
			{ Center = new System.Windows.Point(0.9, 0.5), RadiusX = 0.2, RadiusY = 0.5 };
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, outside, null, caption));

			// Rays from an outside focus that miss the ellipse, or meet it only behind the focus,
			// take the Pad end colour (black): the ellipse is left of the origin and the caption is to its right.
			var behind = new System.Windows.Media.RadialGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.White, 0), new(System.Windows.Media.Colors.White, 0.5),
				new(System.Windows.Media.Colors.Black, 0.5), new(System.Windows.Media.Colors.Black, 1),
			})
			{ Center = new System.Windows.Point(0.2, 0.5), RadiusX = 0.2, RadiusY = 0.5 };
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, behind, null, caption));

			// Under Reflect, MIL's last texel is the mirrored start, so those rays take the colour at 0 (black).
			var reflected = new System.Windows.Media.RadialGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.Black, 0), new(System.Windows.Media.Colors.White, 1),
			})
			{
				Center = new System.Windows.Point(0.2, 0.5), RadiusX = 0.2, RadiusY = 0.5,
				SpreadMethod = System.Windows.Media.GradientSpreadMethod.Reflect,
			};
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, reflected, null, caption));

			// A flat ellipse far left of the origin: most lines through the caption miss it, and the
			// rest meet it only behind the focus.
			var miss = new System.Windows.Media.RadialGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.White, 0), new(System.Windows.Media.Colors.White, 0.5),
				new(System.Windows.Media.Colors.Black, 0.5), new(System.Windows.Media.Colors.Black, 1),
			})
			{ Center = new System.Windows.Point(0.1, 0.5), RadiusX = 0.05, RadiusY = 0.05 };
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, miss, null, caption));

			// Pad past the end uses the later of two stops at offset 1 (black), as WPF does.
			var padded = new System.Windows.Media.LinearGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.White, 0), new(System.Windows.Media.Colors.White, 1),
				new(System.Windows.Media.Colors.Black, 1),
			}, new System.Windows.Point(0, 0.5), new System.Windows.Point(0.8, 0.5));
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, padded, null, caption));

			// A stop beyond 1 doesn't set the Pad colour: MIL pads with the last stop at 1 (black).
			var beyond = new System.Windows.Media.LinearGradientBrush(new System.Windows.Media.GradientStopCollection
			{
				new(System.Windows.Media.Colors.White, 0), new(System.Windows.Media.Colors.Black, 1),
				new(System.Windows.Media.Colors.White, 1.5),
			}, new System.Windows.Point(0, 0.5), new System.Windows.Point(0.8, 0.5));
			Assert.Equal(System.Windows.Media.Colors.White, WindowTitleBarHost.CaptionForeground(dark, beyond, null, caption));
		});
	}

	// #991 review: the area behind the glyphs moves when caption buttons are hidden, not only
	// when the title row resizes, so the glyph colour is re-judged then too.
	[Fact]
	public void TitleBar_WindowFree_GradientGlyphsFollowCaptionButtonWidth()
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

				var window = new Window(new ContentPage()) { TitleBar = new TitleBar { Title = "Glyphs", HeightRequest = 32 } };
				window.ToHandler(context);
				try
				{
					var host = Assert.IsType<WindowTitleBarHost>(nativeWindow.Content);
					// Black, then light grey over the last 7%: three buttons also cover black (white
					// glyphs); Close alone sits only on the grey (black glyphs).
					var light = System.Windows.Media.Color.FromRgb(0xC0, 0xC0, 0xC0);
					host.SetCaptionBackground(new System.Windows.Media.LinearGradientBrush(new System.Windows.Media.GradientStopCollection
					{
						new(System.Windows.Media.Colors.Black, 0), new(System.Windows.Media.Colors.Black, 0.93),
						new(light, 0.93), new(light, 1),
					}, 0));
					host.Measure(new System.Windows.Size(1000, 400));
					host.Arrange(new System.Windows.Rect(0, 0, 1000, 400));
					host.UpdateLayout();
					System.Windows.Media.Color Glyphs() => ((System.Windows.Media.SolidColorBrush)((System.Windows.Controls.Control)host.CaptionButtons.Children[^1]).Foreground).Color;
					Assert.Equal(System.Windows.Media.Colors.White, Glyphs());

					nativeWindow.ResizeMode = System.Windows.ResizeMode.NoResize;
					host.UpdateLayout();
					Assert.True(host.CaptionButtons.ActualWidth < 100, $"Caption buttons are {host.CaptionButtons.ActualWidth} wide.");
					Assert.Equal(System.Windows.Media.Colors.Black, Glyphs());
				}
				finally
				{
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
