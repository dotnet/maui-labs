using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using static Microsoft.Maui.Platforms.Linux.Gtk4.Tests.WebViewThemeRuntimeTests;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

// GTK 4.20+ only (Ubuntu 24.04 CI has 4.14). On Fedora:
// RUN_GTK_RUNTIME_TESTS=1 GDK_BACKEND=x11 GSK_RENDERER=cairo \
// dbus-run-session -- xvfb-run -a dotnet test platforms/Linux.Gtk4/tests/Linux.Gtk4.Tests \
// -f net11.0 --filter FullyQualifiedName~WebViewThemeGtk420RuntimeTests
[Collection("GTK runtime")]
public sealed class WebViewThemeGtk420RuntimeTests
{
	[GtkRuntimeFact(requiresGtk420: true)]
	public void UnspecifiedTheme_FollowsLaterDesktopSchemeChanges()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var application = (Application)app.Services.GetRequiredService<IApplication>();
		var handler = new ApplicationHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		handler.SetVirtualView(application);
		GtkThemeManager.StartMonitoring();
		GtkThemeManager.RevertToSystemTheme();
		var originalScheme = Gtk.Settings.GetDefault()!.GtkInterfaceColorScheme;
		var web = new Microsoft.Maui.Controls.WebView
		{
			Source = new HtmlWebViewSource { Html = "<html><body>System theme</body></html>" },
		};
		using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetChild(native);
		window.Present();
		try
		{
			WaitUntil(() => !native.IsLoading && native.GetUri() != null);
			GtkThemeManager.ApplyDesktopColorScheme(Gtk.InterfaceColorScheme.Dark);
			Assert.Equal(AppTheme.Dark, GtkThemeManager.GetCurrentTheme());
			Assert.True(EvaluateDark(native));
			GtkThemeManager.ApplyDesktopColorScheme(Gtk.InterfaceColorScheme.Light);
			Assert.False(EvaluateDark(native));

			application.UserAppTheme = AppTheme.Dark;
			application.UserAppTheme = AppTheme.Light;
			Assert.False(EvaluateDark(native));
			Assert.Equal(Gtk.InterfaceColorScheme.Light, Gtk.Settings.GetDefault()!.GtkInterfaceColorScheme);

			GtkThemeManager.ApplyDesktopColorScheme(Gtk.InterfaceColorScheme.Dark);
			Assert.Equal(AppTheme.Dark, GtkThemeManager.GetCurrentTheme());
			Assert.False(EvaluateDark(native));

			application.UserAppTheme = AppTheme.Unspecified;
			handler.UpdateValue(nameof(IApplication.UserAppTheme));
			GtkThemeManager.ApplyDesktopColorScheme(Gtk.InterfaceColorScheme.Dark);
			Assert.Equal(AppTheme.Dark, GtkThemeManager.GetCurrentTheme());
			Assert.Equal(Gtk.InterfaceColorScheme.Dark, Gtk.Settings.GetDefault()!.GtkInterfaceColorScheme);
			Assert.True(EvaluateDark(native));

			GtkThemeManager.ApplyDesktopColorScheme(Gtk.InterfaceColorScheme.Light);
			Assert.Equal(AppTheme.Light, GtkThemeManager.GetCurrentTheme());
			Assert.False(EvaluateDark(native));
		}
		finally
		{
			application.UserAppTheme = AppTheme.Unspecified;
			GtkThemeManager.RevertToSystemTheme();
			GtkThemeManager.ApplyDesktopColorScheme(originalScheme);
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			application.Handler?.DisconnectHandler();
			window.Destroy();
		}
	}
}
