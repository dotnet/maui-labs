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
		settings.SetAllowFileAccessFromFileUrls(false);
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

		handler.PlatformView.GoBack();
	}

	public static void MapGoForward(WebViewHandler handler, IWebView webView, object? arg)
	{
		if (handler.PlatformView == null || !handler.PlatformView.CanGoForward())
			return;

		handler._currentNavigationEvent = WebNavigationEvent.Forward;
		if (webView.Navigating(WebNavigationEvent.Forward, handler._lastUrl))
			return;

		handler.PlatformView.GoForward();
	}

	public static void MapReload(WebViewHandler handler, IWebView webView, object? arg)
	{
		if (handler.PlatformView == null)
			return;

		handler._currentNavigationEvent = WebNavigationEvent.Refresh;
		if (webView.Navigating(WebNavigationEvent.Refresh, handler._lastUrl))
			return;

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
			_loadFailed = false;

		if (args.LoadEvent == WebKit.LoadEvent.Finished)
		{
			if (!_loadFailed)
			{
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
		var failedUrl = string.IsNullOrWhiteSpace(args.FailingUri) ? _lastUrl : args.FailingUri;
		VirtualView?.Navigated(_currentNavigationEvent, failedUrl, WebNavigationResult.Failure);
		return false;
	}

	void UpdateNavigationState()
	{
		if (VirtualView == null || PlatformView == null)
			return;

		VirtualView.CanGoBack = PlatformView.CanGoBack();
		VirtualView.CanGoForward = PlatformView.CanGoForward();
	}

	public void LoadHtml(string? html, string? baseUrl)
	{
		if (PlatformView == null || VirtualView == null)
			return;

		_currentNavigationEvent = WebNavigationEvent.NewPage;
		_lastUrl = ResolveBaseUrl(baseUrl);

		if (VirtualView.Navigating(WebNavigationEvent.NewPage, _lastUrl))
			return;

		_loadFailed = false;
		PlatformView.LoadHtml(html ?? string.Empty, _lastUrl);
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
			return root != null ? AppPackageFiles.PackageUrl(root) : "about:blank";

		string? path;
		bool explicitFile;
		if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
		{
			if (!uri.IsFile)
				return baseUrl;
			explicitFile = true;
			path = AppPackageFiles.Canonical(uri.LocalPath);
		}
		else
		{
			var (relative, _) = AppPackageFiles.Split(baseUrl);
			explicitFile = Path.IsPathRooted(relative);
			path = explicitFile
				? AppPackageFiles.Canonical(relative)
				: AppPackageFiles.Find(Uri.UnescapeDataString(relative));
		}

		if (AppPackageFiles.IsInside(path, root))
			return AppPackageFiles.PackageUrl(path!);

		return explicitFile ? baseUrl : "about:blank";
	}

	static void EnsureWebKitInitialized()
	{
		if (_moduleInitialized)
			return;

		_moduleInitialized = true;
		WebKitSandboxHelper.ConfigureSandbox();
		WebKit.Module.Initialize();
	}
}
