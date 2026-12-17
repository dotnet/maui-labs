using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public sealed class WebViewPackageTests
{
	[GtkRuntimeFact]
	public void RelativeMauiAsset_LoadsPageStylesheetAndFragment()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView { Source = "web/index.html?ref=package#packaged" };
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		try
		{
			WaitUntil(() => navigated.Count > 0);
			Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
			Assert.StartsWith("maui-app://package/", native.GetUri());
			var script = native.EvaluateJavaScriptToStringAsync(
				"JSON.stringify({color:getComputedStyle(document.getElementById('packaged')).color, href:location.href})");
			WaitUntil(() => script.IsCompleted);
			var result = script.GetAwaiter().GetResult();
			Assert.Contains("rgb(18, 52, 86)", result);
			Assert.Contains("/web/index.html?ref=package#packaged", result);
			var follow = native.EvaluateJavaScriptToStringAsync("document.querySelector('a').click()");
			WaitUntil(() => follow.IsCompleted);
			WaitUntil(() => navigated.Count > 1);
			Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
			Assert.EndsWith("/web/second.html#next", native.GetUri());
			Assert.EndsWith("/web/second.html#next", navigated[^1].Url);
			var missing = native.EvaluateJavaScriptToStringAsync("location.href = 'missing.html'");
			WaitUntil(() => missing.IsCompleted);
			WaitUntil(() => navigated.Count > 2);
			Assert.Equal(WebNavigationResult.Failure, navigated[^1].Result);
			Assert.EndsWith("/web/missing.html", navigated[^1].Url);
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RelativeAndNullHtmlBases_LoadPackagedStylesheets()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView();
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		try
		{
			foreach (var (baseUrl, style) in new[] { ("web/", "style.css"), ((string?)null, "web/style.css") })
			{
				navigated.Clear();
				web.Source = new HtmlWebViewSource
				{
					BaseUrl = baseUrl,
					Html = $"<link rel='stylesheet' href='{style}'><p id='packaged'>Styled</p>",
				};
				WaitUntil(() => navigated.Count > 0);
				Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
				var script = native.EvaluateJavaScriptToStringAsync(
					"JSON.stringify({color:getComputedStyle(document.getElementById('packaged')).color, base:document.baseURI, link:document.querySelector('link').href})");
				WaitUntil(() => script.IsCompleted);
				Assert.Contains("rgb(18, 52, 86)", script.GetAwaiter().GetResult());
			}
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RejectedPaths_NeverNavigateToFilesOutsidePackage()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView { Source = "web/index.html" };
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		var root = AppContext.BaseDirectory;
		var outside = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root))!,
			$"webview-outside-{Guid.NewGuid():N}");
		var linked = Path.Combine(root, "web", $"outside-{Guid.NewGuid():N}.html");
		var oldCwd = Environment.CurrentDirectory;
		Directory.CreateDirectory(outside);
		try
		{
			File.WriteAllText(Path.Combine(outside, "secret.html"), "<title>outside secret</title>");
			File.CreateSymbolicLink(linked, Path.Combine(outside, "secret.html"));
			WaitUntil(() => navigated.Count > 0);
			Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
			var firstUri = native.GetUri();
			Environment.CurrentDirectory = outside;
			var sibling = Path.GetFileName(outside);
			foreach (var rejected in new[]
			{
				$"../{sibling}/secret.html",
				$"%2e%2e/{sibling}/secret.html",
				$"web/{Path.GetFileName(linked)}",
				new Uri(Path.Combine(outside, "secret.html")).AbsoluteUri,
				"secret.html",
			})
			{
				navigated.Clear();
				web.Source = new UrlWebViewSource { Url = rejected };
				WaitUntil(() => navigated.Count > 0);
				Assert.Equal(WebNavigationResult.Failure, navigated[^1].Result);
				Assert.Equal(firstUri, native.GetUri());
			}
		}
		finally
		{
			Environment.CurrentDirectory = oldCwd;
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			File.Delete(linked);
			Directory.Delete(outside, true);
		}
	}

	[GtkRuntimeFact]
	public void PackagedPage_CannotReadOutsideStylesheets()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView();
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		var root = AppContext.BaseDirectory;
		var outside = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root))!,
			$"webview-css-{Guid.NewGuid():N}.css");
		var linked = Path.Combine(root, "web", $"outside-{Guid.NewGuid():N}.css");
		try
		{
			File.WriteAllText(outside, "#packaged { color: rgb(255, 0, 0) }");
			File.CreateSymbolicLink(linked, outside);
			web.Source = new HtmlWebViewSource
			{
				BaseUrl = "web/",
				Html = $"<link rel='stylesheet' href='{Path.GetFileName(linked)}'>" +
					$"<link rel='stylesheet' href='{new Uri(outside).AbsoluteUri}'>" +
					"<p id='packaged'>Safe</p>",
			};
			WaitUntil(() => navigated.Count > 0);
			var script = native.EvaluateJavaScriptToStringAsync(
				"getComputedStyle(document.getElementById('packaged')).color");
			WaitUntil(() => script.IsCompleted);
			Assert.DoesNotContain("rgb(255, 0, 0)", script.GetAwaiter().GetResult());
			var navigation = native.EvaluateJavaScriptToStringAsync(
				$"location.href = '{new Uri(outside).AbsoluteUri}'");
			WaitUntil(() => navigation.IsCompleted);
			var settled = Stopwatch.StartNew();
			while (settled.Elapsed < TimeSpan.FromMilliseconds(500))
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);
				Thread.Sleep(10);
			}
			Assert.NotEqual(new Uri(outside).AbsoluteUri, native.GetUri());
			navigated.Clear();
			web.Source = new HtmlWebViewSource
			{
				BaseUrl = "../",
				Html = $"<link rel='stylesheet' href='{new Uri(outside).AbsoluteUri}'>" +
					"<p id='packaged'>No outside base</p>",
			};
			WaitUntil(() => navigated.Count > 0);
			Assert.Equal("about:blank", native.GetUri());
			var check = native.EvaluateJavaScriptToStringAsync(
				"getComputedStyle(document.getElementById('packaged')).color");
			WaitUntil(() => check.IsCompleted);
			Assert.DoesNotContain("rgb(255, 0, 0)", check.GetAwaiter().GetResult());
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			File.Delete(linked);
			File.Delete(outside);
		}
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
		Assert.True(done(), "WebKit did not finish loading within 15 seconds.");
	}
}
