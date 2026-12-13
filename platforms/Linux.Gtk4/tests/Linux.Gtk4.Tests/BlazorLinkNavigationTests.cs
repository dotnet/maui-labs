using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class BlazorLinkNavigationTests
{
	[GtkRuntimeFact]
	public void ExternalLinks_KeepAppContent_AndHonorUrlLoading()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		using var view = new GtkBlazorWebView(app.Services);
		var webView = Assert.IsType<WebKit.WebView>(view.Widget);
		using var window = Gtk.Window.New();
		window.SetChild(webView);
		window.Present();
		try
		{
			foreach (var (uri, strategy, newWindow, launchSucceeds) in new[]
			{
				("https://example.com/", (UrlLoadingStrategy?)null, false, true),
				("mailto:test@example.com", null, false, true),
				("tel:12345", null, false, true),
				("https://example.com/", UrlLoadingStrategy.CancelLoad, false, true),
				("https://example.com/", null, true, true),
				("mailto:test@example.com", null, false, false),
			})
			{
				var launched = new List<Uri>();
				var events = new List<UrlLoadingEventArgs>();
				view.UrlLoading = null;
				webView.GetSettings().JavascriptCanOpenWindowsAutomatically = true;
				LoadPage(webView, $"<a id='link' href='{uri}' {(newWindow ? "target='_blank'" : "")}>link</a>");
				view.UrlLoading = args =>
				{
					events.Add(args);
					if (strategy is { } value)
						args.UrlLoadingStrategy = value;
				};
				view.OpenExternalUri = url =>
				{
					Assert.Equal(GtkBlazorWebView.AppOriginUri.ToString(), webView.GetUri());
					launched.Add(url);
					return launchSucceeds;
				};
				Evaluate(webView, "document.getElementById('link').click(); 'clicked'");
				Until(() => newWindow ? launched.Count > 0 : events.Count > 0);
				Assert.Equal(GtkBlazorWebView.AppOriginUri.ToString(), webView.GetUri());
				Assert.Equal("true", Evaluate(webView, "!!document.getElementById('app')"));
				if (strategy == UrlLoadingStrategy.CancelLoad)
					Assert.Empty(launched);
				else
					Assert.Equal(new Uri(uri), Assert.Single(launched));
				if (newWindow)
					Assert.Empty(events);
				else
					Assert.Equal(new Uri(uri), Assert.Single(events).Url);
			}
			CheckEmbeddedContent(view, webView);
			CheckScriptedNewWindows(view, webView);
			CheckCallbackFailure(view, webView);
			CheckInWebViewNavigation(view, webView);
		}
		finally
		{
			window.SetChild(null);
			window.Destroy();
		}
	}

	static void CheckEmbeddedContent(GtkBlazorWebView view, WebKit.WebView webView)
	{
		view.UrlLoading = null;
		var launched = new List<Uri>();
		view.OpenExternalUri = uri => { launched.Add(uri); return true; };
		LoadPage(webView, "<iframe src='data:text/html,embedded' id='frame'></iframe>");
		Assert.Empty(launched);
		Assert.Equal(GtkBlazorWebView.AppOriginUri.ToString(), webView.GetUri());
		Assert.Equal("true", Evaluate(webView, "!!document.getElementById('frame').contentWindow"));
	}

	static void CheckScriptedNewWindows(GtkBlazorWebView view, WebKit.WebView webView)
	{
		var launched = new List<Uri>();
		var events = new List<UrlLoadingEventArgs>();
		var deferred = 0;
		view.UrlLoading = events.Add;
		view.OpenExternalUri = uri => { launched.Add(uri); return true; };
		webView.GetSettings().JavascriptCanOpenWindowsAutomatically = true;
		// decide-policy is RUN_LAST, so this runs only when GtkBlazorWebView returns false.
		bool Observe(WebKit.WebView sender, GtkWebViewSignals.DecidePolicyArgs args)
		{
			using var signalArgs = args;
			if (args.DecisionType == WebKit.PolicyDecisionType.NewWindowAction)
				deferred++;
			return false;
		}
		var created = new List<string?>();
		Gtk.Widget Create(WebKit.WebView sender, WebKit.WebView.CreateSignalArgs args)
		{
			created.Add(args.NavigationAction.GetRequest().GetUri());
			// Returning no view keeps WebKit's default: the popup is not created.
			return null!;
		}
		GtkWebViewSignals.DecidePolicy.Connect(webView, Observe, after: false);
		webView.OnCreate += Create;
		try
		{
			// Scripted window.open, checked alone so no other navigation can satisfy the wait.
			foreach (var uri in new[] { "https://example.com/open", "mailto:open@example.com" })
			{
				LoadPage(webView, "");
				created.Clear();
				deferred = 0;
				Evaluate(webView, $"window.open('{uri}'); 'opened'");
				Until(() => created.Count > 0 || launched.Count > 0);
				Assert.Equal(uri, Assert.Single(created));
				Assert.Empty(launched);
				Assert.Empty(events);
				Assert.Equal(GtkBlazorWebView.AppOriginUri.ToString(), webView.GetUri());
				Assert.Equal("true", Evaluate(webView, "!!document.getElementById('app')"));
			}

			// Scripted targeted form: a FormSubmitted new-window decision that must not launch either.
			LoadPage(webView, "<form id='form' action='https://example.com/' target='_blank' method='get'></form>");
			created.Clear();
			deferred = 0;
			Evaluate(webView, "document.getElementById('form').submit(); 'submitted'");
			Until(() => deferred > 0 || launched.Count > 0);
			Assert.True(deferred > 0);
			Assert.Empty(launched);
			Assert.Empty(events);
			Assert.Equal(GtkBlazorWebView.AppOriginUri.ToString(), webView.GetUri());
			Assert.Equal("true", Evaluate(webView, "!!document.getElementById('app')"));
		}
		finally
		{
			webView.OnCreate -= Create;
			GtkWebViewSignals.DecidePolicy.Disconnect(webView, Observe);
		}
	}

	static void CheckCallbackFailure(GtkBlazorWebView view, WebKit.WebView webView)
	{
		view.UrlLoading = null;
		LoadPage(webView, "<a id='link' href='https://example.com/'>external</a>");
		var called = false;
		var launched = false;
		view.UrlLoading = args =>
		{
			called = true;
			throw new InvalidOperationException("Application UrlLoading failure");
		};
		view.OpenExternalUri = uri => { launched = true; return true; };
		Evaluate(webView, "document.getElementById('link').click(); 'clicked'");
		Until(() => called);
		Assert.False(launched);
		Assert.Equal(GtkBlazorWebView.AppOriginUri.ToString(), webView.GetUri());
		Assert.Equal("true", Evaluate(webView, "!!document.getElementById('app')"));
	}

	static void CheckInWebViewNavigation(GtkBlazorWebView view, WebKit.WebView webView)
	{
		var launched = new List<Uri>();
		view.UrlLoading = null;
		view.OpenExternalUri = uri => { launched.Add(uri); return true; };
		LoadPage(webView, "<a id='link' href='#route'>route</a>");
		Evaluate(webView, "document.getElementById('link').click(); 'clicked'");
		Until(() => webView.GetUri()?.EndsWith("#route", StringComparison.Ordinal) == true);
		Assert.Empty(launched);
		Assert.Equal("true", Evaluate(webView, "!!document.getElementById('app')"));

		LoadPage(webView, "<a id='link' href='about:blank'>override</a>");
		view.UrlLoading = args => args.UrlLoadingStrategy = UrlLoadingStrategy.OpenInWebView;
		Evaluate(webView, "document.getElementById('link').click(); 'clicked'");
		Until(() => webView.GetUri() == "about:blank");
		Assert.Empty(launched);

		foreach (var cancel in new[] { false, true })
		{
			view.UrlLoading = null;
			LoadPage(webView, "<a id='link'>blob</a>");
			Evaluate(webView, "document.getElementById('link').href = URL.createObjectURL(new Blob(['blob content'], {type:'text/html'}))");
			UrlLoadingStrategy? defaultStrategy = null;
			view.UrlLoading = args =>
			{
				defaultStrategy = args.UrlLoadingStrategy;
				if (cancel)
					args.UrlLoadingStrategy = UrlLoadingStrategy.CancelLoad;
			};
			Evaluate(webView, "document.getElementById('link').click(); 'clicked'");
			Until(() => defaultStrategy != null);
			Assert.Equal(UrlLoadingStrategy.OpenInWebView, defaultStrategy);
			if (cancel)
				Assert.Equal(GtkBlazorWebView.AppOriginUri.ToString(), webView.GetUri());
			else
				Until(() => webView.GetUri()?.StartsWith("blob:", StringComparison.Ordinal) == true);
			Assert.Empty(launched);
		}

		view.UrlLoading = null;
		Evaluate(webView, "location.href = 'about:blank'; 'scripted navigation'");
		Until(() => webView.GetUri() == "about:blank");
		Assert.Empty(launched);
	}

	static void LoadPage(WebKit.WebView webView, string content)
	{
		var finished = false;
		void Loaded(WebKit.WebView sender, GtkWebViewSignals.LoadChangedArgs args)
		{
			using var signalArgs = args;
			if (args.LoadEvent == WebKit.LoadEvent.Finished)
				finished = true;
		}
		GtkWebViewSignals.LoadChanged.Connect(webView, Loaded);
		try
		{
			webView.LoadHtml($"<html><body><div id='app'>Blazor app content</div>{content}</body></html>",
				GtkBlazorWebView.AppOriginUri.ToString());
			Until(() => finished);
		}
		finally
		{
			GtkWebViewSignals.LoadChanged.Disconnect(webView, Loaded);
		}
		// A previous navigation's late Finished event can satisfy the wait above, so confirm the new document is live.
		// Evaluating while that navigation commits can fail transiently, so treat errors as not ready.
		Until(() =>
		{
			try
			{
				return Evaluate(webView,
					$"document.readyState === 'complete' && !!document.getElementById('app') && location.href === '{GtkBlazorWebView.AppOriginUri}'") == "true";
			}
			catch (InvalidOperationException)
			{
				return false;
			}
		});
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
		Assert.True(condition(), "WebKit did not reach the expected navigation state.");
	}

	[DllImport("libglib-2.0.so.0")]
	static extern bool g_main_context_iteration(IntPtr context, bool mayBlock);
}
