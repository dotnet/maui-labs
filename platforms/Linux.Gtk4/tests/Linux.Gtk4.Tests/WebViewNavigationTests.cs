using System.Net;
using System.Net.Sockets;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

// Separate CI testhosts avoid native aborts after multiple MauiApp/WebView teardown cycles.
[Collection("GTK runtime")]
public sealed class WebViewCancelledReloadTests
{
	[GtkRuntimeFact]
	public void CancelledReload_DoesNotHideTheSuccessOfTheReloadThatReplacedIt()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var server = new HeldPageServer();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView { Source = server.Url };
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var load = NativeLoadEvents.Watch(native);
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		try
		{
			WebViewPackageTests.WaitUntil(() => navigated.Count == 1);
			Assert.Equal(WebNavigationResult.Success, navigated[0].Result);

			// The server holds the second request, so the second reload cancels a reload that is still in flight.
			web.Reload();
			WebViewPackageTests.WaitUntil(() => server.PageRequests >= 2);
			web.Reload();

			// Load, cancelled reload, replacing reload.
			WebViewPackageTests.WaitUntil(() => load.Finished >= 3);
			Assert.Equal(
				[WebNavigationResult.Success, WebNavigationResult.Failure, WebNavigationResult.Success],
				navigated.Select(e => e.Result));
			Assert.StartsWith(server.Url, navigated[^1].Url);
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			WebViewPackageTests.ReleaseNativeObjects();
		}
	}
}

[Collection("GTK runtime")]
public sealed class WebViewFailedNavigationRetryTests
{
	[GtkRuntimeFact]
	public void NavigationRequestedFromTheFailureCallback_ReportsOnlyItsOwnResult()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView { Source = "web/index.html" };
		var navigated = new List<WebNavigatedEventArgs>();
		var retry = false;
		web.Navigated += (_, e) =>
		{
			navigated.Add(e);
			if (retry && e.Result == WebNavigationResult.Failure)
			{
				retry = false;
				web.Source = "web/second.html";
			}
		};
		using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var load = NativeLoadEvents.Watch(native);
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		try
		{
			WebViewPackageTests.WaitUntil(() => navigated.Count == 1);
			Assert.Equal(WebNavigationResult.Success, navigated[0].Result);

			var finished = load.Finished;
			retry = true;
			var missing = native.EvaluateJavaScriptToStringAsync("location.href = 'missing.html'");
			WebViewPackageTests.WaitUntil(() => missing.IsCompleted);

			// The failed load, its error page and the retry finish, and the error page must not take over from the retry.
			WebViewPackageTests.WaitUntil(() => load.Finished >= finished + 3);
			Assert.Equal(
				[WebNavigationResult.Success, WebNavigationResult.Failure, WebNavigationResult.Success],
				navigated.Select(e => e.Result));
			Assert.EndsWith("/web/missing.html", navigated[1].Url);
			Assert.EndsWith("/web/second.html", navigated[2].Url);

			var path = native.EvaluateJavaScriptToStringAsync("location.pathname");
			WebViewPackageTests.WaitUntil(() => path.IsCompleted);
			Assert.Equal("/web/second.html", path.GetAwaiter().GetResult());
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			WebViewPackageTests.ReleaseNativeObjects();
		}
	}
}

[Collection("GTK runtime")]
public sealed class WebViewLateErrorPageTests
{
	[GtkRuntimeFact]
	public void ErrorPageThatArrivesLate_IsNotANavigation()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView { Source = "web/index.html" };
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var load = NativeLoadEvents.Watch(native);
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		try
		{
			WebViewPackageTests.WaitUntil(() => navigated.Count == 1);

			// Block the main loop when the failed load finishes, which holds back the events of the error page for
			// longer than any timeout of the handler's.
			var stalled = false;
			load.Observe = (loadEvent, _) =>
			{
				if (loadEvent == WebKit.LoadEvent.Finished && !stalled)
				{
					stalled = true;
					Thread.Sleep(2000);
				}
			};
			var finished = load.Finished;
			var missing = native.EvaluateJavaScriptToStringAsync("location.href = 'missing.html'");
			WebViewPackageTests.WaitUntil(() => missing.IsCompleted);
			WebViewPackageTests.WaitUntil(() => load.Finished >= finished + 2);
			WebViewPackageTests.WaitUntil(() => navigated.Count > 1);

			Assert.Equal([WebNavigationResult.Success, WebNavigationResult.Failure], navigated.Select(e => e.Result));
			Assert.EndsWith("/web/missing.html", navigated[1].Url);
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			WebViewPackageTests.ReleaseNativeObjects();
		}
	}
}

[Collection("GTK runtime")]
public sealed class WebViewNavigationDuringErrorPageTests
{
	[GtkRuntimeFact]
	public void NavigationWhileTheErrorPageLoads_ReportsTheFailureAndWins()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView { Source = "web/index.html" };
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var load = NativeLoadEvents.Watch(native);
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		try
		{
			WebViewPackageTests.WaitUntil(() => navigated.Count == 1);

			// The app navigates as soon as the failed load has finished, while the error page is still on its way.
			var navigatedAway = false;
			load.Observe = (loadEvent, _) =>
			{
				if (loadEvent == WebKit.LoadEvent.Finished && !navigatedAway)
				{
					navigatedAway = true;
					web.Source = "web/second.html";
				}
			};
			var missing = native.EvaluateJavaScriptToStringAsync("location.href = 'missing.html'");
			WebViewPackageTests.WaitUntil(() => missing.IsCompleted);
			WebViewPackageTests.WaitUntil(() => navigated.Count == 3);
			WebViewPackageTests.PumpFor(TimeSpan.FromMilliseconds(500));

			Assert.Equal(
				[WebNavigationResult.Success, WebNavigationResult.Failure, WebNavigationResult.Success],
				navigated.Select(e => e.Result));
			Assert.EndsWith("/web/missing.html", navigated[1].Url);
			Assert.EndsWith("/web/second.html", navigated[2].Url);
			var path = native.EvaluateJavaScriptToStringAsync("location.pathname");
			WebViewPackageTests.WaitUntil(() => path.IsCompleted);
			Assert.Equal("/web/second.html", path.GetAwaiter().GetResult());
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			WebViewPackageTests.ReleaseNativeObjects();
		}
	}
}

[Collection("GTK runtime")]
public sealed class WebViewFailureReplacingErrorPageTests
{
	[GtkRuntimeFact]
	public void FailedNavigationThatReplacesAnErrorPage_ReportsItsFailure()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView { Source = "web/index.html" };
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var load = NativeLoadEvents.Watch(native);
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		try
		{
			WebViewPackageTests.WaitUntil(() => navigated.Count == 1);

			// The app navigates to another missing page as soon as the first failed load has finished, which replaces
			// the error page of the first one. The second load fails too.
			var finished = load.Finished;
			var navigatedAway = false;
			load.Observe = (loadEvent, _) =>
			{
				if (loadEvent == WebKit.LoadEvent.Finished && !navigatedAway)
				{
					navigatedAway = true;
					web.Source = "maui-app://package/web/also-missing.html";
				}
			};
			var missing = native.EvaluateJavaScriptToStringAsync("location.href = 'missing.html'");
			WebViewPackageTests.WaitUntil(() => missing.IsCompleted);
			WebViewPackageTests.WaitUntil(() => navigated.Count == 3);
			WebViewPackageTests.PumpFor(TimeSpan.FromMilliseconds(500));

			Assert.Equal(
				[WebNavigationResult.Success, WebNavigationResult.Failure, WebNavigationResult.Failure],
				navigated.Select(e => e.Result));
			Assert.EndsWith("/web/missing.html", navigated[1].Url);
			Assert.EndsWith("/web/also-missing.html", navigated[2].Url);

			// Finished: the first failed load, the replaced error page, the second failed load. WebKit may ignore the
			// error page of the second one, so none is waited for or loaded.
			Assert.Equal(finished + 3, load.Finished);
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			WebViewPackageTests.ReleaseNativeObjects();
		}
	}
}

[Collection("GTK runtime")]
public sealed class WebViewTerminatedErrorPageTests
{
	[GtkRuntimeFact]
	public void RendererTerminatingDuringTheErrorPage_ReportsTheFailureOnce()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var web = new WebView { Source = "web/index.html" };
		var navigated = new List<WebNavigatedEventArgs>();
		web.Navigated += (_, e) => navigated.Add(e);
		using var native = (WebKit.WebView)web.ToPlatform(new GtkMauiContext(app.Services));
		using var load = NativeLoadEvents.Watch(native);
		using var window = Gtk.Window.New();
		window.SetDefaultSize(400, 300);
		window.SetChild(native);
		window.Present();
		try
		{
			WebViewPackageTests.WaitUntil(() => navigated.Count == 1);

			var terminated = false;
			load.Observe = (loadEvent, uri) =>
			{
				if (loadEvent == WebKit.LoadEvent.Started && uri != null && uri.EndsWith("/web/missing.html") && !terminated)
				{
					terminated = true;
					native.TerminateWebProcess();
				}
			};
			var missing = native.EvaluateJavaScriptToStringAsync("location.href = 'missing.html'");
			WebViewPackageTests.WaitUntil(() => missing.IsCompleted);
			WebViewPackageTests.WaitUntil(() => load.Terminated >= 1);
			WebViewPackageTests.WaitUntil(() => navigated.Count > 1);
			// Anything else the termination causes has been delivered by now.
			WebViewPackageTests.PumpFor(TimeSpan.FromMilliseconds(500));

			Assert.Equal([WebNavigationResult.Success, WebNavigationResult.Failure], navigated.Select(e => e.Result));
			Assert.EndsWith("/web/missing.html", navigated[1].Url);
		}
		finally
		{
			window.SetChild(null);
			web.Handler?.DisconnectHandler();
			window.Destroy();
			WebViewPackageTests.ReleaseNativeObjects();
		}
	}
}

// Counts the native load events of a WebKit view, in addition to what the handler raises.
sealed class NativeLoadEvents : IDisposable
{
	readonly WebKit.WebView _view;
	int _started;
	int _finished;
	int _terminated;

	NativeLoadEvents(WebKit.WebView view) => _view = view;

	public int Started => _started;
	public int Finished => _finished;
	public int Terminated => _terminated;
	public Action<WebKit.LoadEvent, string?>? Observe { get; set; }

	public static NativeLoadEvents Watch(WebKit.WebView view)
	{
		var events = new NativeLoadEvents(view);
		GtkWebViewSignals.LoadChanged.Connect(view, events.OnLoadChanged);
		GtkWebViewSignals.WebProcessTerminated.Connect(view, events.OnWebProcessTerminated);
		return events;
	}

	public void Dispose()
	{
		GtkWebViewSignals.LoadChanged.Disconnect(_view, OnLoadChanged);
		GtkWebViewSignals.WebProcessTerminated.Disconnect(_view, OnWebProcessTerminated);
	}

	void OnWebProcessTerminated(WebKit.WebView sender, GtkWebViewSignals.WebProcessTerminatedArgs args)
	{
		using var signalArgs = args;
		_terminated++;
	}

	void OnLoadChanged(WebKit.WebView sender, GtkWebViewSignals.LoadChangedArgs args)
	{
		using var signalArgs = args;
		if (args.LoadEvent == WebKit.LoadEvent.Started)
			_started++;
		else if (args.LoadEvent == WebKit.LoadEvent.Finished)
			_finished++;
		Observe?.Invoke(args.LoadEvent, sender.GetUri());
	}
}

// Serves one page over loopback and holds the second request to it until the server is disposed.
sealed class HeldPageServer : IDisposable
{
	readonly HttpListener _listener = new();
	readonly ManualResetEventSlim _release = new();
	int _pageRequests;

	public HeldPageServer()
	{
		using var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		var port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();
		Url = $"http://127.0.0.1:{port}/page.html";
		_listener.Prefixes.Add($"http://127.0.0.1:{port}/");
		_listener.Start();
		_ = Task.Run(Accept);
	}

	public string Url { get; }

	public int PageRequests => Volatile.Read(ref _pageRequests);

	async Task Accept()
	{
		while (_listener.IsListening)
		{
			HttpListenerContext context;
			try
			{
				context = await _listener.GetContextAsync();
			}
			catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
			{
				return;
			}

			_ = Task.Run(() => Respond(context));
		}
	}

	void Respond(HttpListenerContext context)
	{
		try
		{
			if (context.Request.Url?.AbsolutePath != "/page.html")
			{
				context.Response.StatusCode = 404;
				return;
			}

			if (Interlocked.Increment(ref _pageRequests) == 2)
				_release.Wait(TimeSpan.FromSeconds(30));

			var body = "<html><body>held page</body></html>"u8.ToArray();
			context.Response.ContentType = "text/html";
			context.Response.OutputStream.Write(body);
		}
		catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or IOException)
		{
			// The view navigated away from a request that was still held.
		}
		finally
		{
			context.Response.Close();
		}
	}

	public void Dispose()
	{
		_release.Set();
		_listener.Close();
	}
}
