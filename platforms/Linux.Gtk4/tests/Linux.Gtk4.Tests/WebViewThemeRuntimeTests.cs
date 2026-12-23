using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public sealed class WebViewThemeRuntimeTests
{
	[GtkRuntimeFact]
	public void AppTheme_SwitchesPrefersColorScheme_InWebViewAndBlazorWebView()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var application = (Application)app.Services.GetRequiredService<IApplication>();
		var applicationHandler = new ApplicationHandler();
		applicationHandler.SetMauiContext(new GtkMauiContext(app.Services));
		applicationHandler.SetVirtualView(application);

		var web = new Microsoft.Maui.Controls.WebView
		{
			Source = new HtmlWebViewSource { Html = "<html><body>MAUI WebView</body></html>" },
		};
		using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var blazor = new GtkBlazorWebView(app.Services);
		var nativeBlazor = (WebKit.WebView)blazor.Widget;
		using var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
		using var window = Gtk.Window.New();
		box.Append(native);
		box.Append(nativeBlazor);
		window.SetChild(box);
		window.Present();
		try
		{
			nativeBlazor.LoadHtml("<html><body>Blazor WebView</body></html>", "about:blank");
			WaitUntil(() => !native.IsLoading && !nativeBlazor.IsLoading &&
				native.GetUri() != null && nativeBlazor.GetUri() != null);
			var systemDark = EvaluateDark(native);
			var systemPreferDark = Gtk.Settings.GetDefault()!.GtkApplicationPreferDarkTheme;

			foreach (var (theme, dark) in new[]
			{
				(AppTheme.Light, false),
				(AppTheme.Dark, true),
				(AppTheme.Light, false),
			})
			{
				application.UserAppTheme = theme;
				WaitUntil(() => Gtk.Settings.GetDefault()?.GtkApplicationPreferDarkTheme == dark);
				Assert.Equal(dark, EvaluateDark(native));
				Assert.Equal(dark, EvaluateDark(nativeBlazor));
			}

			application.UserAppTheme = AppTheme.Unspecified;
			WaitUntil(() => Gtk.Settings.GetDefault()?.GtkApplicationPreferDarkTheme == systemPreferDark);
			Assert.Equal(systemDark, EvaluateDark(native));
			Assert.Equal(systemDark, EvaluateDark(nativeBlazor));
		}
		finally
		{
			application.UserAppTheme = AppTheme.Unspecified;
			window.SetChild(null);
			box.Remove(native);
			box.Remove(nativeBlazor);
			web.Handler?.DisconnectHandler();
			application.Handler?.DisconnectHandler();
			window.Destroy();
		}
	}

	static bool EvaluateDark(WebKit.WebView webView)
	{
		var result = webView.EvaluateJavaScriptToStringAsync(
			"matchMedia('(prefers-color-scheme: dark)').matches.toString()");
		WaitUntil(() => result.IsCompleted);
		return bool.Parse(result.GetAwaiter().GetResult()!);
	}

	static void WaitUntil(Func<bool> done)
	{
		var timeout = Stopwatch.StartNew();
		while (!done() && timeout.Elapsed < TimeSpan.FromSeconds(15))
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
		}
		Assert.True(done(), "WebKit did not become ready within 15 seconds.");
	}
}
