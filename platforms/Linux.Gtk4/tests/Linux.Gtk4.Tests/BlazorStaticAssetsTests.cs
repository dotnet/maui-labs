using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

public sealed class BlazorStaticAssetsBuildTests
{
	[Fact]
	public void BlazorWebViewScript_IsCopiedNextToTheApp()
	{
		var script = Path.Combine(AppContext.BaseDirectory, "wwwroot", "_framework", "blazor.webview.js");
		Assert.True(File.Exists(script), "The build output must carry _framework/blazor.webview.js in wwwroot.");
		Assert.True(new FileInfo(script).Length > 10_000);
	}
}

[Collection("GTK runtime")]
public sealed class BlazorStaticAssetsRuntimeTests
{
	[GtkRuntimeFact]
	public void RelocatedWwwroot_ServesBlazorWebViewScript()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		// Only the copied wwwroot moves: no build manifest of absolute paths can point back at the build output.
		var root = Path.Combine(Path.GetTempPath(), "gtk-blazor-relocated-" + Guid.NewGuid().ToString("N"));
		var source = Path.Combine(AppContext.BaseDirectory, "wwwroot");
		Assert.True(Directory.Exists(source), "The build output must carry a wwwroot folder.");
		CopyDirectory(source, root);
		File.WriteAllText(Path.Combine(root, "index.html"),
			"<html><body><div id='app'>Loading...</div><script src='_framework/blazor.webview.js' autostart='false'></script></body></html>");
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		using var view = new GtkBlazorWebView(app.Services);
		using var window = Gtk.Window.New();
		var webView = Assert.IsType<WebKit.WebView>(view.Widget);
		view.Widget.SetSizeRequest(300, 200);
		window.SetChild(webView);
		window.Present();
		try
		{
			view.HostPage = Path.Combine(root, "index.html");
			Until(() => Evaluate(webView, "typeof Blazor") == "object");
		}
		finally
		{
			window.SetChild(null);
			window.Destroy();
			Directory.Delete(root, recursive: true);
		}
	}

	static void CopyDirectory(string source, string target)
	{
		Directory.CreateDirectory(target);
		foreach (var file in Directory.GetFiles(source))
			File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
		foreach (var directory in Directory.GetDirectories(source))
			CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
	}

	static string? Evaluate(WebKit.WebView webView, string script)
	{
		try
		{
			var evaluation = webView.EvaluateJavaScriptToStringAsync(script);
			Until(() => evaluation.IsCompleted);
			return evaluation.GetAwaiter().GetResult();
		}
		catch (InvalidOperationException)
		{
			return null;
		}
	}

	static void Until(Func<bool> condition)
	{
		var timer = Stopwatch.StartNew();
		while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(20))
		{
			g_main_context_iteration(IntPtr.Zero, false);
			Thread.Sleep(1);
		}
		Assert.True(condition(), "The relocated BlazorWebView did not load blazor.webview.js.");
	}

	[DllImport("libglib-2.0.so.0")]
	static extern bool g_main_context_iteration(IntPtr context, bool mayBlock);
}
