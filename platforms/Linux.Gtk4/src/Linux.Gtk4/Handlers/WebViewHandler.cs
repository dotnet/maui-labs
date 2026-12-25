using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Microsoft.Maui;
using WebKit;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

public class WebViewHandler : GtkViewHandler<IWebView, WebKit.WebView>, IWebViewDelegate
{
	// WEBKIT_MEDIA_ERROR_WILL_HANDLE_LOAD, which the bindings don't have.
	const int WebKitMediaErrorWillHandleLoad = 204;

	static bool _moduleInitialized;
	WebNavigationEvent _currentNavigationEvent = WebNavigationEvent.NewPage;
	string _lastUrl = "about:blank";
	bool _loadFailed;
	bool _failedLoadFinishPending;
	bool _errorPageReplaced;
	ErrorPage? _errorPage;
	bool _connected;
	string? _htmlTransportUrl;
	string? _htmlRequestedUrl;
	int _navigationGeneration;

	public static IPropertyMapper<IWebView, WebViewHandler> Mapper =
		new PropertyMapper<IWebView, WebViewHandler>(ViewMapper)
		{
			[nameof(IWebView.Source)] = MapSource,
			[nameof(IWebView.UserAgent)] = MapUserAgent,
		};

	public static CommandMapper<IWebView, WebViewHandler> CommandMapper = new(ViewCommandMapper)
	{
		[nameof(IWebView.GoBack)] = MapGoBack,
		[nameof(IWebView.GoForward)] = MapGoForward,
		[nameof(IWebView.Reload)] = MapReload,
		[nameof(IWebView.Eval)] = MapEval,
		[nameof(IWebView.EvaluateJavaScriptAsync)] = MapEvaluateJavaScriptAsync,
	};

	public WebViewHandler() : base(Mapper, CommandMapper)
	{
	}

	protected override WebKit.WebView CreatePlatformView()
	{
		EnsureWebKitInitialized();
		var webView = WebKit.WebView.New();
		AppPackageWebScheme.Register(webView.GetContext());

		var settings = webView.GetSettings();
		settings.SetEnableJavascript(true);
		webView.SetSettings(settings);

		return webView;
	}

	protected override void ConnectHandler(WebKit.WebView platformView)
	{
		base.ConnectHandler(platformView);
		_connected = true;
		GtkWebViewSignals.LoadChanged.Connect(platformView, OnLoadChanged);
		GtkWebViewSignals.LoadFailed.Connect(platformView, OnLoadFailed);
		GtkWebViewSignals.WebProcessTerminated.Connect(platformView, OnWebProcessTerminated);
	}

	protected override void DisconnectHandler(WebKit.WebView platformView)
	{
		_connected = false;
		_errorPage = null;
		InvalidatePendingHtmlLoad();
		GtkWebViewSignals.LoadChanged.Disconnect(platformView, OnLoadChanged);
		GtkWebViewSignals.LoadFailed.Disconnect(platformView, OnLoadFailed);
		GtkWebViewSignals.WebProcessTerminated.Disconnect(platformView, OnWebProcessTerminated);
		base.DisconnectHandler(platformView);
	}

	public static void MapSource(WebViewHandler handler, IWebView webView)
	{
		if (webView.Source == null)
		{
			handler.LoadHtml(string.Empty, "about:blank");
			return;
		}

		webView.Source.Load(handler);
	}

	public static void MapUserAgent(WebViewHandler handler, IWebView webView)
	{
		if (handler.PlatformView == null)
			return;

		var settings = handler.PlatformView.GetSettings();
		if (settings == null)
			return;

		settings.SetUserAgent(webView.UserAgent ?? string.Empty);
		handler.PlatformView.SetSettings(settings);
	}

	public static void MapGoBack(WebViewHandler handler, IWebView webView, object? arg)
	{
		if (handler.PlatformView == null || !handler.PlatformView.CanGoBack())
			return;

		handler._currentNavigationEvent = WebNavigationEvent.Back;
		if (webView.Navigating(WebNavigationEvent.Back, handler._lastUrl))
			return;

		handler.InvalidatePendingHtmlLoad();
		handler.PlatformView.GoBack();
	}

	public static void MapGoForward(WebViewHandler handler, IWebView webView, object? arg)
	{
		if (handler.PlatformView == null || !handler.PlatformView.CanGoForward())
			return;

		handler._currentNavigationEvent = WebNavigationEvent.Forward;
		if (webView.Navigating(WebNavigationEvent.Forward, handler._lastUrl))
			return;

		handler.InvalidatePendingHtmlLoad();
		handler.PlatformView.GoForward();
	}

	public static void MapReload(WebViewHandler handler, IWebView webView, object? arg)
	{
		if (handler.PlatformView == null)
			return;

		if (webView.Source is Microsoft.Maui.Controls.HtmlWebViewSource html &&
			handler._lastUrl.StartsWith("maui-app://package/", StringComparison.Ordinal) &&
			handler._lastUrl == ResolveBaseUrl(html.BaseUrl) &&
			handler.PlatformView.GetUri() == handler._lastUrl)
		{
			handler.LoadHtmlCore(html.Html, html.BaseUrl, WebNavigationEvent.Refresh);
			return;
		}

		handler._currentNavigationEvent = WebNavigationEvent.Refresh;
		if (webView.Navigating(WebNavigationEvent.Refresh, handler._lastUrl))
			return;

		handler.InvalidatePendingHtmlLoad();
		handler.PlatformView.Reload();
	}

	public static void MapEval(WebViewHandler handler, IWebView webView, object? arg)
	{
		if (handler.PlatformView == null || arg is not string script || string.IsNullOrWhiteSpace(script))
			return;

		_ = handler.EvaluateAndDiscardAsync(script);
	}

	public static void MapEvaluateJavaScriptAsync(WebViewHandler handler, IWebView webView, object? arg)
	{
		if (handler.PlatformView == null || arg is not EvaluateJavaScriptAsyncRequest request)
			return;

		GLib.Functions.IdleAdd(0, () =>
		{
			_ = handler.EvaluateAsync(request);
			return false;
		});
	}

	async Task EvaluateAsync(EvaluateJavaScriptAsyncRequest request)
	{
		try
		{
			var result = await PlatformView.EvaluateJavaScriptToStringAsync(request.Script);
			request.SetResult(result ?? string.Empty);
		}
		catch (Exception ex)
		{
			request.SetException(ex);
		}
	}

	async Task EvaluateAndDiscardAsync(string script)
	{
		try
		{
			await PlatformView.RunJavaScriptAsync(script);
		}
		catch (Exception ex)
		{
			System.Diagnostics.Debug.WriteLine($"WebView Eval failed: {ex.Message}");
		}
	}

	// The page the handler loads in place of WebKit's own error page for a failed load. It is exactly one load of
	// its own, which finishes or is cancelled, and never a navigation of the app's: the failure is reported once,
	// when the page has finished or the app has navigated elsewhere.
	sealed class ErrorPage(string failedUrl, WebNavigationEvent navigationEvent)
	{
		public string FailedUrl { get; } = failedUrl;
		public WebNavigationEvent NavigationEvent { get; } = navigationEvent;
		public bool Reported { get; set; }
	}

	void OnLoadChanged(WebKit.WebView sender, GtkWebViewSignals.LoadChangedArgs args)
	{
		using var signalArgs = args;
		UpdateNavigationState();

		if (args.LoadEvent == WebKit.LoadEvent.Started)
			_loadFailed = false;

		if (args.LoadEvent == WebKit.LoadEvent.Finished)
		{
			// WebKit emits Finished for a failed load right after its load-failed signal, which reported the failure.
			if (_failedLoadFinishPending)
			{
				_failedLoadFinishPending = false;
				return;
			}

			if (_errorPage is { } page)
			{
				_errorPage = null;
				ReportFailure(page);
				return;
			}

			if (_htmlTransportUrl is { } transport && sender.GetUri() == transport)
			{
				var requested = _htmlRequestedUrl!;
				_htmlTransportUrl = null;
				_htmlRequestedUrl = null;
				_ = RestoreHtmlUrlAsync(sender, requested, transport,
					_currentNavigationEvent, _navigationGeneration);
				return;
			}

			_errorPageReplaced = false;
			_lastUrl = sender.GetUri() ?? _lastUrl;
			VirtualView?.Navigated(_currentNavigationEvent, _lastUrl, WebNavigationResult.Success);
		}
	}

	bool OnLoadFailed(WebKit.WebView sender, GtkWebViewSignals.LoadFailedArgs args)
	{
		using var signalArgs = args;
		UpdateNavigationState();
		var error = args.Error;
		var shownPage = ShowsErrorPage(error);
		_failedLoadFinishPending = true;
		if (_errorPage is { } outstanding && !shownPage)
		{
			// The error page was cancelled by a newer load.
			_errorPage = null;
			_errorPageReplaced = true;
			ReportFailure(outstanding);
			return false;
		}

		_loadFailed = true;
		var failingUri = args.FailingUri;
		var failedUrl = _htmlTransportUrl == failingUri ? _htmlRequestedUrl! :
			string.IsNullOrWhiteSpace(failingUri) ? _lastUrl : failingUri;
		_htmlTransportUrl = null;
		_htmlRequestedUrl = null;
		var page = new ErrorPage(failedUrl, _currentNavigationEvent);
		if (string.IsNullOrWhiteSpace(failingUri) || !shownPage)
		{
			ReportFailure(page);
			return false;
		}

		// WebKit ignores the error page of a failed load once an earlier error page was replaced, and nothing would
		// ever finish: report the failure without a page until a load has completed.
		if (_errorPageReplaced)
		{
			ReportFailure(page);
			return true;
		}

		// Take over from WebKit's handler of this signal, which would load an error page that the handler could not
		// tell from a load of the app's.
		_errorPage = page;
		PlatformView.LoadAlternateHtml(ErrorPageHtml(failingUri, error.Message ?? string.Empty), failingUri, failingUri);
		return true;
	}

	void OnWebProcessTerminated(WebKit.WebView sender, GtkWebViewSignals.WebProcessTerminatedArgs args)
	{
		using var signalArgs = args;
		ReportFailure(_errorPage);
		_errorPage = null;
		_errorPageReplaced = false;
		_failedLoadFinishPending = false;
	}

	// Like WebKit's own page, but with the failing URL as its title.
	static string ErrorPageHtml(string failingUri, string message) =>
		$"<html><head><meta charset=\"utf-8\"><title>{System.Net.WebUtility.HtmlEncode(failingUri)}</title></head>" +
		$"<body>{System.Net.WebUtility.HtmlEncode(message)}</body></html>";

	// The app may navigate from Navigated, which must not happen inside the signals of WebKit's own load handling.
	void ReportFailure(ErrorPage? page)
	{
		if (page == null || page.Reported)
			return;

		page.Reported = true;
		GLib.Functions.IdleAdd(0, () =>
		{
			if (_connected)
				VirtualView?.Navigated(page.NavigationEvent, page.FailedUrl, WebNavigationResult.Failure);
			return false;
		});
	}

	// WebKit's default handler of the load-failed signal loads an error page for every failure but a cancellation,
	// a load handled elsewhere (media), and a load interrupted by a policy change.
	static bool ShowsErrorPage(GLib.Error error) =>
		!error.Matches(WebKit.Functions.NetworkErrorQuark(), (int)WebKit.NetworkError.Cancelled) &&
		!error.Matches(WebKit.Functions.MediaErrorQuark(), WebKitMediaErrorWillHandleLoad) &&
		!error.Matches(WebKit.Functions.PolicyErrorQuark(), (int)WebKit.PolicyError.FrameLoadInterruptedByPolicyChange);

	async Task RestoreHtmlUrlAsync(WebKit.WebView view, string requested, string transport,
		WebNavigationEvent navigationEvent, int generation)
	{
		if (generation != _navigationGeneration || view.GetUri() != transport)
			return;

		var restored = false;
		try
		{
			// WebKit commits the unique transport URL; restore the app's base before raising Navigated.
			var encodedUrl = System.Text.Json.JsonEncodedText.Encode(requested).ToString();
			var script = $"history.replaceState(null, '', \"{encodedUrl}\")";
			await view.EvaluateJavaScriptToStringAsync(script);
			restored = true;
		}
		catch (Exception ex)
		{
			System.Diagnostics.Debug.WriteLine($"WebView HTML URL restore failed: {ex.Message}");
		}

		GLib.Functions.IdleAdd(0, () =>
		{
			if (generation != _navigationGeneration || _loadFailed || VirtualView == null || PlatformView == null)
				return false;

			var current = view.GetUri();
			if (current != requested && current != transport)
				return false;

			restored = restored && current == requested;
			_lastUrl = requested;
			UpdateNavigationState();
			VirtualView.Navigated(navigationEvent, requested,
				restored ? WebNavigationResult.Success : WebNavigationResult.Failure);
			return false;
		});
	}

	void InvalidatePendingHtmlLoad()
	{
		_navigationGeneration++;
		_htmlTransportUrl = null;
		_htmlRequestedUrl = null;
		// The app navigates while the error page is on its way: the failure is reported now, and the page still
		// finishes or is cancelled on its own.
		if (_errorPage != null)
			_errorPageReplaced = true;
		ReportFailure(_errorPage);
	}

	void UpdateNavigationState()
	{
		if (VirtualView == null || PlatformView == null)
			return;

		VirtualView.CanGoBack = PlatformView.CanGoBack();
		VirtualView.CanGoForward = PlatformView.CanGoForward();
	}

	public void LoadHtml(string? html, string? baseUrl)
		=> LoadHtmlCore(html, baseUrl, WebNavigationEvent.NewPage);

	void LoadHtmlCore(string? html, string? baseUrl, WebNavigationEvent navigationEvent)
	{
		if (PlatformView == null || VirtualView == null)
			return;

		_currentNavigationEvent = navigationEvent;
		_lastUrl = ResolveBaseUrl(baseUrl);

		if (VirtualView.Navigating(navigationEvent, _lastUrl))
			return;

		InvalidatePendingHtmlLoad();
		var transport = _lastUrl;
		if (transport.StartsWith("maui-app://package/", StringComparison.Ordinal) &&
			PlatformView.GetUri() == transport &&
			NeedsSameBaseHtmlWorkaround())
		{
			// WebKitGTK 2.52 never finishes a second HTML load with the same package base URI.
			var fragmentStart = transport.IndexOf('#');
			var address = fragmentStart < 0 ? transport : transport[..fragmentStart];
			var fragment = fragmentStart < 0 ? string.Empty : transport[fragmentStart..];
			transport = address + (address.Contains('?') ? "&" : "?") +
				"_maui_markup=" + Guid.NewGuid().ToString("N") + fragment;
			_htmlRequestedUrl = _lastUrl;
			_htmlTransportUrl = transport;
		}

		_loadFailed = false;
		PlatformView.LoadHtml(html ?? string.Empty, transport);
	}

	static bool NeedsSameBaseHtmlWorkaround()
	{
		// 2.52.6 hangs, but 2.54.2 finishes; the exact first fixed release is unverified.
		var major = WebKit.Functions.GetMajorVersion();
		return major < 2 || (major == 2 && WebKit.Functions.GetMinorVersion() < 54);
	}

	public void LoadUrl(string? url)
	{
		if (PlatformView == null || VirtualView == null || string.IsNullOrWhiteSpace(url))
			return;

		var resolved = ResolveUrl(url);
		var destination = resolved ?? url;

		if (VirtualView.Navigating(WebNavigationEvent.NewPage, destination))
			return;

		if (resolved == null)
		{
			VirtualView.Navigated(WebNavigationEvent.NewPage, url, WebNavigationResult.Failure);
			return;
		}

		_currentNavigationEvent = WebNavigationEvent.NewPage;
		InvalidatePendingHtmlLoad();
		_lastUrl = destination;
		_loadFailed = false;
		PlatformView.LoadUri(resolved);
	}

	static string? ResolveUrl(string url)
	{
		if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
		{
			if (!uri.IsFile)
				return url;

			var file = AppPackageFiles.Canonical(uri.LocalPath);
			return AppPackageFiles.IsInside(file, AppPackageFiles.Root) && File.Exists(file)
				? AppPackageFiles.PackageUrl(file!, uri.Query + uri.Fragment) : url;
		}

		var (path, suffix) = AppPackageFiles.Split(url);
		if (Path.IsPathRooted(path))
		{
			var absolute = AppPackageFiles.Canonical(path);
			return AppPackageFiles.IsInside(absolute, AppPackageFiles.Root) && File.Exists(absolute)
				? AppPackageFiles.PackageUrl(absolute!, suffix) : url;
		}

		var found = AppPackageFiles.Find(Uri.UnescapeDataString(path));
		return found != null && File.Exists(found) ? AppPackageFiles.PackageUrl(found, suffix) : null;
	}

	static string ResolveBaseUrl(string? baseUrl)
	{
		var root = AppPackageFiles.Root;
		if (string.IsNullOrEmpty(baseUrl))
			return "about:blank";

		string? path;
		string suffix;
		bool explicitFile;
		if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
		{
			if (!uri.IsFile)
				return baseUrl;
			explicitFile = true;
			path = AppPackageFiles.Canonical(uri.LocalPath);
			suffix = uri.Query + uri.Fragment;
		}
		else
		{
			var (relative, rest) = AppPackageFiles.Split(baseUrl);
			suffix = rest;
			explicitFile = Path.IsPathRooted(relative);
			path = explicitFile
				? AppPackageFiles.Canonical(relative)
				: AppPackageFiles.Find(Uri.UnescapeDataString(relative));
		}

		if (AppPackageFiles.IsInside(path, root))
			return AppPackageFiles.PackageUrl(path!, suffix);

		return explicitFile ? baseUrl : "about:blank";
	}

	internal static void EnsureWebKitInitialized()
	{
		if (_moduleInitialized)
			return;

		_moduleInitialized = true;
		WebKitSandboxHelper.ConfigureSandbox();
		WebKit.Module.Initialize();
	}
}
