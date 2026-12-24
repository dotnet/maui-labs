using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class GtkBlazorWebViewSchemeTests
{
	[GtkRuntimeFact]
	public void SeveralViews_EachServeTheirOwnHostPage_EvenAfterAnotherIsDisposed()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var root = Path.Combine(AppContext.BaseDirectory, "blazor-scheme-" + Guid.NewGuid().ToString("N"));
		foreach (var name in new[] { "one", "two", "three" })
		{
			Directory.CreateDirectory(Path.Combine(root, name));
			File.WriteAllText(Path.Combine(root, name, "index.html"), $"<html><body>page {name}</body></html>");
		}
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		using var window = Gtk.Window.New();
		var box = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		window.SetChild(box);
		window.Present();
		try
		{
			var first = Show(app, box, root, "one");
			using var second = Show(app, box, root, "two");

			// A view whose scheme registration was refused is served by the first view's page.
			Assert.Equal("page one", Text(first));
			Assert.Equal("page two", Text(second));

			// A view created after the first one is gone must not be served by its disposed state.
			first.Dispose();
			using var third = Show(app, box, root, "three");
			Assert.Equal("page three", Text(third));
			Assert.Equal("page two", Text(second));
		}
		finally
		{
			window.SetChild(null);
			window.Destroy();
			Directory.Delete(root, recursive: true);
		}
	}

	static GtkBlazorWebView Show(MauiApp app, Gtk.Box box, string root, string name)
	{
		var view = new GtkBlazorWebView(app.Services);
		view.Widget.SetSizeRequest(300, 200);
		box.Append(view.Widget);
		view.HostPage = Path.GetRelativePath(AppContext.BaseDirectory, Path.Combine(root, name, "index.html"));
		return view;
	}

	static string Text(GtkBlazorWebView view)
	{
		var webView = (WebKit.WebView)view.Widget;
		string? text = null;
		Until(() =>
		{
			try
			{
				text = Evaluate(webView, "document.body ? document.body.innerText.trim() : ''");
			}
			catch (InvalidOperationException)
			{
				text = null;
			}
			return text is { Length: > 0 };
		});
		return text!;
	}

	static string? Evaluate(WebKit.WebView webView, string script)
	{
		var evaluation = webView.EvaluateJavaScriptToStringAsync(script);
		Until(() => evaluation.IsCompleted);
		return evaluation.GetAwaiter().GetResult();
	}

	static void Until(Func<bool> condition)
	{
		var timer = Stopwatch.StartNew();
		while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(20))
		{
			g_main_context_iteration(IntPtr.Zero, false);
			Thread.Sleep(1);
		}
		Assert.True(condition(), "WebKit did not load the host page.");
	}

	[DllImport("libglib-2.0.so.0")]
	static extern bool g_main_context_iteration(IntPtr context, bool mayBlock);
}
