using System.Runtime.ExceptionServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;
using WpfHandlers = Microsoft.Maui.Handlers.WPF;
using WSize = System.Windows.Size;

namespace HandlerTests;

[Collection("Text input rewrite")]
public class TextInputHeightTests
{
	// WinUI lays out an empty Entry, Editor and SearchBar 32px tall (TextControlThemeMinHeight);
	// WPF used to give Entry/SearchBar one text line (~21px) and Editor a hard-coded 80px.
	// A password Entry hosts its PasswordBox inside the TextBox's template, so measuring the
	// TextBox covers the laid-out height in password mode too.
	[Theory]
	[InlineData("entry")]
	[InlineData("password")]
	[InlineData("editor")]
	[InlineData("searchbar")]
	public void EmptyTextInput_MeasuresToWinUIMinimumHeight(string kind)
	{
		Exception? error = null;
		var thread = new Thread(() =>
		{
			try
			{
				_ = System.Windows.Threading.Dispatcher.CurrentDispatcher;
				DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
				using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
				var context = new WPFMauiContext(app.Services);

				System.Windows.FrameworkElement platform;
				switch (kind)
				{
					case "entry":
					case "password":
						var entryHandler = new WpfHandlers.EntryHandler();
						entryHandler.SetMauiContext(context);
						entryHandler.SetVirtualView(new Entry { IsPassword = kind == "password" });
						platform = entryHandler.PlatformView;
						break;
					case "editor":
						var editorHandler = new WpfHandlers.EditorHandler();
						editorHandler.SetMauiContext(context);
						editorHandler.SetVirtualView(new Editor());
						platform = editorHandler.PlatformView;
						break;
					default:
						var searchHandler = new WpfHandlers.SearchBarHandler();
						searchHandler.SetMauiContext(context);
						searchHandler.SetVirtualView(new SearchBar());
						platform = searchHandler.PlatformView;
						break;
				}

				platform.Measure(new WSize(400, double.PositiveInfinity));

				Assert.Equal(32, platform.DesiredSize.Height, 0.5);

				if (kind == "password")
				{
					// The hosted PasswordBox is what the user sees; it must fill the 32px host.
					platform.Arrange(new System.Windows.Rect(0, 0, 400, platform.DesiredSize.Height));
					var passwordBox = FindDescendant<System.Windows.Controls.PasswordBox>(platform);
					Assert.NotNull(passwordBox);
					Assert.Equal(32, passwordBox!.RenderSize.Height, 0.5);
				}
			}
			catch (Exception ex) { error = ex; }
		}) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "Test thread did not finish.");
		if (error != null)
			ExceptionDispatchInfo.Capture(error).Throw();
	}

	// A lower MinimumHeightRequest must still let a password Entry shrink below 32px.
	[Fact]
	public void PasswordEntry_LowerMinimumHeightRequest_HostedPasswordBoxFollowsRequestedHeight()
	{
		Exception? error = null;
		var thread = new Thread(() =>
		{
			try
			{
				_ = System.Windows.Threading.Dispatcher.CurrentDispatcher;
				DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
				using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
				var context = new WPFMauiContext(app.Services);

				var handler = new WpfHandlers.EntryHandler();
				handler.SetMauiContext(context);
				handler.SetVirtualView(new Entry { IsPassword = true, MinimumHeightRequest = 16, HeightRequest = 24 });
				var platform = handler.PlatformView;

				platform.Measure(new WSize(400, double.PositiveInfinity));
				Assert.Equal(16, platform.MinHeight, 0.5);
				Assert.Equal(24, platform.DesiredSize.Height, 0.5);

				platform.Arrange(new System.Windows.Rect(0, 0, 400, platform.DesiredSize.Height));
				var passwordBox = FindDescendant<System.Windows.Controls.PasswordBox>(platform);
				Assert.NotNull(passwordBox);
				Assert.Equal(24, passwordBox!.RenderSize.Height, 0.5);
			}
			catch (Exception ex) { error = ex; }
		}) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "Test thread did not finish.");
		if (error != null)
			ExceptionDispatchInfo.Capture(error).Throw();
	}

	static T? FindDescendant<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
	{
		for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
			if (child is T match)
				return match;
			if (FindDescendant<T>(child) is { } nested)
				return nested;
		}
		return null;
	}
}
