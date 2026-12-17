using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public sealed class WebViewPackageTests
{
	[GtkRuntimeFact]
	public void PackageStream_LargerThanTwoGigabytes_OpensWithoutBuffering()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var file = Path.Combine(AppContext.BaseDirectory, "web", $"sparse-{Guid.NewGuid():N}.css");
		var length = (long)int.MaxValue + 1024;
		try
		{
			using (var sparse = File.Create(file))
			{
				sparse.Write("#packaged { color: red }"u8);
				sparse.SetLength(length);
			}

			var (stream, openedLength, mime) = AppPackageWebScheme.OpenFile(file);
			using (stream)
			{
				Assert.IsType<Gio.FileInputStream>(stream);
				Assert.Equal(length, openedLength);
				Assert.Equal("text/css", mime);
			}
		}
		finally
		{
			File.Delete(file);
		}
	}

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
			var xhr = native.EvaluateJavaScriptToStringAsync(
				"(()=>{let x=new XMLHttpRequest();x.open('GET','appsettings.json',false);x.send();return x.responseText})()");
			WaitUntil(() => xhr.IsCompleted);
			Assert.Contains("synthetic-webview-test-marker", xhr.GetAwaiter().GetResult());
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
	public void ExplicitOutsideFileUrlAndHtmlBase_StillLoad()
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
		var outside = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!,
			$"webview-explicit-{Guid.NewGuid():N}");
		Directory.CreateDirectory(outside);
		try
		{
			File.WriteAllText(Path.Combine(outside, "user.html"),
				"<title>Explicit user file</title><p id='user'>App data</p>");
			File.WriteAllText(Path.Combine(outside, "user.css"), "#user { color: rgb(18, 52, 86) }");
			web.Source = new UrlWebViewSource { Url = "web/index.html" };
			WaitUntil(() => navigated.Count > 0);
			navigated.Clear();
			var fileUri = new Uri(Path.Combine(outside, "user.html")).AbsoluteUri;
			web.Source = new UrlWebViewSource { Url = fileUri };
			WaitUntil(() => navigated.Count > 0);
			Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
			Assert.Equal(fileUri, native.GetUri());
			var title = native.EvaluateJavaScriptToStringAsync("document.title");
			WaitUntil(() => title.IsCompleted);
			Assert.Equal("Explicit user file", title.GetAwaiter().GetResult());

			navigated.Clear();
			web.Source = new HtmlWebViewSource
			{
				BaseUrl = new Uri(outside + "/").AbsoluteUri,
				Html = "<link rel='stylesheet' href='user.css'><p id='user'>App data</p>",
			};
			WaitUntil(() => navigated.Count > 0);
			var style = native.EvaluateJavaScriptToStringAsync("getComputedStyle(document.getElementById('user')).color");
			WaitUntil(() => style.IsCompleted);
			Assert.Equal("rgb(18, 52, 86)", style.GetAwaiter().GetResult());
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			Directory.Delete(outside, true);
		}
	}

	[GtkRuntimeFact]
	public void RemoteOrigin_CannotLoadPackageScriptsDataImagesOrNavigateToPackage()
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
			web.Source = new HtmlWebViewSource
			{
				BaseUrl = "http://evil.example/",
				Html = """
					<title>Remote origin</title>
					<script src="maui-app://package/web/secret.js"></script>
					<img id="package-image" src="maui-app://package/red.png">
					""",
			};
			WaitUntil(() => navigated.Count > 0);
			var script = native.EvaluateJavaScriptToStringAsync(
				"typeof window.__packageSecret === 'undefined' ? 'blocked' : window.__packageSecret");
			WaitUntil(() => script.IsCompleted);
			var scriptResult = script.GetAwaiter().GetResult();
			var xhr = native.EvaluateJavaScriptToStringAsync(
				"(()=>{try{let x=new XMLHttpRequest();" +
				"x.open('GET','maui-app://package/web/appsettings.json',false);x.send();" +
				"return x.responseText}catch(e){return 'blocked'}})()");
			WaitUntil(() => xhr.IsCompleted);
			var xhrResult = xhr.GetAwaiter().GetResult();
			var image = native.EvaluateJavaScriptToStringAsync(
				"document.getElementById('package-image').naturalWidth.toString()");
			WaitUntil(() => image.IsCompleted);
			var imageWidth = image.GetAwaiter().GetResult();
			Assert.Equal("blocked", scriptResult);
			Assert.DoesNotContain("synthetic-webview-test-marker", xhrResult);
			Assert.Equal("0", imageWidth);

			var navigation = native.EvaluateJavaScriptToStringAsync(
				"location.href = 'maui-app://package/web/index.html'");
			WaitUntil(() => navigation.IsCompleted);
			PumpFor(TimeSpan.FromSeconds(1));
			Assert.Equal("http://evil.example/", native.GetUri());
			navigated.Clear();
			web.Source = new UrlWebViewSource { Url = "web/index.html" };
			WaitUntil(() => navigated.Count > 0);
			Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
			Assert.Equal("maui-app://package/web/index.html", native.GetUri());
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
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
			PumpFor(TimeSpan.FromMilliseconds(500));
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

	static void PumpFor(TimeSpan duration)
	{
		var elapsed = Stopwatch.StartNew();
		while (elapsed.Elapsed < duration)
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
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
