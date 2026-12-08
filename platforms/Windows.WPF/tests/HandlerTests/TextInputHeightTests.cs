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
	// "password" measures the PasswordBox on its own: it checks the control's own minimum,
	// not the layout height of a password Entry.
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
						platform = kind == "password"
							? (System.Windows.FrameworkElement)typeof(WpfHandlers.EntryHandler)
								.GetField("_passwordBox", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
								.GetValue(entryHandler)!
							: entryHandler.PlatformView;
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
			}
			catch (Exception ex) { error = ex; }
		}) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "Test thread did not finish.");
		if (error != null)
			ExceptionDispatchInfo.Capture(error).Throw();
	}
}
