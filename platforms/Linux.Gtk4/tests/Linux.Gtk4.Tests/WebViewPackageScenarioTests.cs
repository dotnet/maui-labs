using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

// Each browser scenario runs in its own CI testhost; WebKitGTK processes can outlive a disposed view.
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
	public void RepeatedPackagedViews_LoadWithOneMauiApp()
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
