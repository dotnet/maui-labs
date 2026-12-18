using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

// Separate CI testhosts avoid native aborts after multiple MauiApp/WebView teardown cycles.
[Collection("GTK runtime")]
public sealed class WebViewPackageNavigationTests
{
	[GtkRuntimeFact]
	public void RelativeMauiAsset_LoadsPageStylesheetAndFragment() =>
		WebViewPackageTests.RelativeMauiAsset_LoadsPageStylesheetAndFragment();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageHtmlBaseTests
{
	[GtkRuntimeFact]
	public void RelativeHtmlBase_LoadsPackagedStylesheetAndPreservesSuffix() =>
		WebViewPackageTests.RelativeHtmlBase_LoadsPackagedStylesheetAndPreservesSuffix();
}

[Collection("GTK runtime")]
public sealed class WebViewPackagePathTests
{
	[GtkRuntimeFact]
	public void RejectedPaths_NeverNavigateToFilesOutsidePackage() =>
		WebViewPackageTests.RejectedPaths_NeverNavigateToFilesOutsidePackage();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageExplicitFileTests
{
	[GtkRuntimeFact]
	public void ExplicitOutsideFileUrlAndHtmlBase_StillLoad() =>
		WebViewPackageTests.ExplicitOutsideFileUrlAndHtmlBase_StillLoad();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageAssemblyIsolationTests
{
	[GtkRuntimeFact]
	public void PackagedPage_CannotReadManagedAssemblyBesideAssets() =>
		WebViewPackageTests.PackagedPage_CannotReadManagedAssemblyBesideAssets();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageOpaqueHtmlTests
{
	[GtkRuntimeFact]
	public void HtmlWithoutBase_HasOpaqueOriginAndCannotReadPackage() =>
		WebViewPackageTests.HtmlWithoutBase_HasOpaqueOriginAndCannotReadPackage();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageRemoteOriginTests
{
	[GtkRuntimeFact]
	public void RemoteOrigin_CannotLoadPackageScriptsDataImagesOrNavigateToPackage() =>
		WebViewPackageTests.RemoteOrigin_CannotLoadPackageScriptsDataImagesOrNavigateToPackage();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageStylesheetIsolationTests
{
	[GtkRuntimeFact]
	public void PackagedPage_CannotReadOutsideStylesheets() =>
		WebViewPackageTests.PackagedPage_CannotReadOutsideStylesheets();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageLifetimeTests
{
	[GtkRuntimeFact]
	public void RepeatedPackageAndHtmlViews_LoadWithOneMauiApp()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		for (var i = 0; i < 10; i++)
		{
			var web = new WebView { Source = "web/index.html" };
			var navigated = new List<WebNavigatedEventArgs>();
			web.Navigated += (_, e) => navigated.Add(e);
			using var native = (WebKit.WebView)web.ToPlatform(context);
			using var window = Gtk.Window.New();
			window.SetDefaultSize(400, 300);
			window.SetChild(native);
			window.Present();
			try
			{
				var timeout = Stopwatch.StartNew();
				while (navigated.Count == 0 && timeout.Elapsed < TimeSpan.FromSeconds(15))
				{
					while (GLib.MainContext.Default().Pending())
						GLib.MainContext.Default().Iteration(false);
					Thread.Sleep(10);
				}
				Assert.NotEmpty(navigated);
				Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
				navigated.Clear();
				web.Source = new HtmlWebViewSource
				{
					BaseUrl = "web/?v=1#section",
					Html = "<link rel='stylesheet' href='style.css'><p id='packaged'>Styled</p>",
				};
				timeout.Restart();
				while (navigated.Count == 0 && timeout.Elapsed < TimeSpan.FromSeconds(15))
				{
					while (GLib.MainContext.Default().Pending())
						GLib.MainContext.Default().Iteration(false);
					Thread.Sleep(10);
				}
				Assert.NotEmpty(navigated);
				Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
				var color = native.EvaluateJavaScriptToStringAsync(
					"getComputedStyle(document.getElementById('packaged')).color");
				timeout.Restart();
				while (!color.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(15))
				{
					while (GLib.MainContext.Default().Pending())
						GLib.MainContext.Default().Iteration(false);
					Thread.Sleep(10);
				}
				Assert.True(color.IsCompleted);
				Assert.Equal("rgb(18, 52, 86)", color.GetAwaiter().GetResult());

				navigated.Clear();
				web.Source = new HtmlWebViewSource
				{
					BaseUrl = new Uri(Path.Combine(AppPackageFiles.AssetRootPath, "web") + "/").AbsoluteUri + "?v=1#section",
					Html = "<link rel='stylesheet' href='style.css'><p id='packaged'>Styled</p>",
				};
				timeout.Restart();
				while (navigated.Count == 0 && timeout.Elapsed < TimeSpan.FromSeconds(15))
				{
					while (GLib.MainContext.Default().Pending())
						GLib.MainContext.Default().Iteration(false);
					Thread.Sleep(10);
				}
				Assert.NotEmpty(navigated);
				Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
				Assert.Equal("maui-app://package/web/?v=1#section", native.GetUri());
			}
			finally
			{
				window.SetChild(null);
				web.Handler?.DisconnectHandler();
				window.Destroy();
			}
		}
	}
}

[Collection("GTK runtime")]
public sealed class WebViewPackageContextTests
{
	public WebViewPackageContextTests()
	{
		// This testhost creates extra WebContexts; Ubuntu CI's sandbox dbus-proxy cannot launch for them.
		Environment.SetEnvironmentVariable("WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS", "1");
	}

	[GtkRuntimeFact]
	public void DistinctWebContexts_EachRegisterPackageScheme()
	{
		Assert.Equal("1", Environment.GetEnvironmentVariable("WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS"));
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		WebKit.Module.Initialize();
		using var first = WebKit.WebContext.New();
		using var second = WebKit.WebContext.New();
		Assert.NotEqual(first.Handle.DangerousGetHandle(), second.Handle.DangerousGetHandle());
		AppPackageWebScheme.Register(first);
		AppPackageWebScheme.Register(second);

		using var value = new GObject.Value(second);
		using var view = WebKit.WebView.NewWithProperties([new GObject.ConstructArgument("web-context", value)]);
		Assert.Equal(second.Handle.DangerousGetHandle(), view.GetContext().Handle.DangerousGetHandle());
		var finished = 0;
		var failed = 0;
		void OnChanged(WebKit.WebView sender, GtkWebViewSignals.LoadChangedArgs args)
		{
			using var owned = args;
			if (args.LoadEvent == WebKit.LoadEvent.Finished)
				finished++;
		}
		bool OnFailed(WebKit.WebView sender, GtkWebViewSignals.LoadFailedArgs args)
		{
			using var owned = args;
			failed++;
			return false;
		}

		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(view);
		GtkWebViewSignals.LoadChanged.Connect(view, OnChanged);
		GtkWebViewSignals.LoadFailed.Connect(view, OnFailed);
		window.Present();
		try
		{
			view.LoadUri("maui-app://package/web/index.html");
			WaitUntil(() => finished + failed > 0);
			Assert.Equal(0, failed);
			var page = view.EvaluateJavaScriptToStringAsync(
				"document.getElementById('packaged')?.textContent ?? 'missing'");
			WaitUntil(() => page.IsCompleted);
			Assert.Equal("Packaged GTK page", page.GetAwaiter().GetResult());
		}
		finally
		{
			GtkWebViewSignals.LoadChanged.Disconnect(view, OnChanged);
			GtkWebViewSignals.LoadFailed.Disconnect(view, OnFailed);
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void SequentialMauiApps_LoadPackagePageAndHtmlBase()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var contexts = new List<IntPtr>();

		for (var i = 0; i < 3; i++)
		{
			using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
			var web = new WebView { Source = "web/index.html" };
			var navigated = new List<WebNavigatedEventArgs>();
			web.Navigated += (_, e) => navigated.Add(e);
			using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
			contexts.Add(native.GetContext().Handle.DangerousGetHandle());
			using var window = Gtk.Window.New();
			window.SetDefaultSize(400, 300);
			window.SetChild(native);
			window.Present();
			try
			{
				WaitUntil(() => navigated.Count > 0);
				Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);

				navigated.Clear();
				web.Source = new HtmlWebViewSource
				{
					BaseUrl = "web/?v=1#section",
					Html = "<link rel='stylesheet' href='style.css'><p id='packaged'>Styled</p>",
				};
				WaitUntil(() => navigated.Count > 0);
				Assert.Equal(WebNavigationResult.Success, navigated[^1].Result);
				var color = native.EvaluateJavaScriptToStringAsync(
					"getComputedStyle(document.getElementById('packaged')).color");
				WaitUntil(() => color.IsCompleted);
				Assert.Equal("rgb(18, 52, 86)", color.GetAwaiter().GetResult());
			}
			finally
			{
				window.SetChild(null);
				web.Handler?.DisconnectHandler();
				window.Destroy();
			}
		}

		Console.WriteLine($"WebContext handles: {string.Join(", ", contexts.Select(x => x.ToString("X")))}");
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
