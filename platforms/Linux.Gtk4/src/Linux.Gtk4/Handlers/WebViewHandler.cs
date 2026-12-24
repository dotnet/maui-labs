using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Microsoft.Maui;
using WebKit;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

public class WebViewHandler : GtkViewHandler<IWebView, WebKit.WebView>, IWebViewDelegate
{
	static bool _moduleInitialized;
	WebNavigationEvent _currentNavigationEvent = WebNavigationEvent.NewPage;
	string _lastUrl = "about:blank";
	bool _loadFailed;
	string? _errorPageUri;
	bool _loadingErrorPage;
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
		GtkWebViewSignals.LoadChanged.Connect(platformView, OnLoadChanged);
		GtkWebViewSignals.LoadFailed.Connect(platformView, OnLoadFailed);
	}

	protected override void DisconnectHandler(WebKit.WebView platformView)
	{
		InvalidatePendingHtmlLoad();
		GtkWebViewSignals.LoadChanged.Disconnect(platformView, OnLoadChanged);
		GtkWebViewSignals.LoadFailed.Disconnect(platformView, OnLoadFailed);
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

	void OnLoadChanged(WebKit.WebView sender, GtkWebViewSignals.LoadChangedArgs args)
	{
		using var signalArgs = args;
		UpdateNavigationState();

		if (args.LoadEvent == WebKit.LoadEvent.Started)
		{
			// WebKit shows its error page as one more load of the failing URL, which is not a navigation of its own.
			_loadingErrorPage = _loadFailed && _errorPageUri != null && sender.GetUri() == _errorPageUri;
			if (!_loadingErrorPage)
			{
				_loadFailed = false;
				_errorPageUri = null;
			}
		}

		if (args.LoadEvent == WebKit.LoadEvent.Finished)
		{
			if (_loadingErrorPage)
			{
				_loadingErrorPage = false;
				_errorPageUri = null;
			}

			if (!_loadFailed)
			{
				if (_htmlTransportUrl is { } transport && sender.GetUri() == transport)
				{
					var requested = _htmlRequestedUrl!;
					_htmlTransportUrl = null;
					_htmlRequestedUrl = null;
					_ = RestoreHtmlUrlAsync(sender, requested, transport,
						_currentNavigationEvent, _navigationGeneration);
					return;
				}

				_lastUrl = sender.GetUri() ?? _lastUrl;
				VirtualView?.Navigated(_currentNavigationEvent, _lastUrl, WebNavigationResult.Success);
			}
		}
	}

	bool OnLoadFailed(WebKit.WebView sender, GtkWebViewSignals.LoadFailedArgs args)
	{
		using var signalArgs = args;
		UpdateNavigationState();
		_loadFailed = true;
		_errorPageUri = string.IsNullOrWhiteSpace(args.FailingUri) ? null : args.FailingUri;
		var failedUrl = _htmlTransportUrl == args.FailingUri ? _htmlRequestedUrl! :
			string.IsNullOrWhiteSpace(args.FailingUri) ? _lastUrl : args.FailingUri;
		_htmlTransportUrl = null;
		_htmlRequestedUrl = null;
		VirtualView?.Navigated(_currentNavigationEvent, failedUrl, WebNavigationResult.Failure);
		return false;
	}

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
