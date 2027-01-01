using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platform;
using Windows.UI.Core;
using Windows.UI.Xaml.Controls;
using NativeWebView = global::Windows.UI.Xaml.Controls.WebView;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Hosts MAUI web content in the native UWP XAML WebView.</summary>
public sealed class WebViewHandler : UWPViewHandler<IWebView, NativeWebView>, IWebViewDelegate
{
    public static readonly IPropertyMapper<IWebView, WebViewHandler> Mapper =
        new PropertyMapper<IWebView, WebViewHandler>(UWPViewMappers.Properties)
        {
            [nameof(IWebView.Source)] = MapSource,
            [nameof(IWebView.UserAgent)] = MapUserAgent,
        };

    public static readonly CommandMapper<IWebView, WebViewHandler> CommandMapper =
        new(UWPViewMappers.Commands)
        {
            [nameof(IWebView.GoBack)] = MapGoBack,
            [nameof(IWebView.GoForward)] = MapGoForward,
            [nameof(IWebView.Reload)] = MapReload,
            [nameof(IWebView.Eval)] = MapEval,
            [nameof(IWebView.EvaluateJavaScriptAsync)] = MapEvaluateJavaScriptAsync,
        };

    IWebView? _webView;
    WebNavigationEvent _navigationEvent = WebNavigationEvent.NewPage;
    string? _htmlBaseUri;

    public WebViewHandler() : base(Mapper, CommandMapper)
    {
    }

    protected override NativeWebView CreatePlatformView()
    {
        var webView = new NativeWebView();
        webView.Settings.IsJavaScriptEnabled = true;
        return webView;
    }

    protected override void ConnectHandler(NativeWebView platformView)
    {
        platformView.NavigationStarting += OnNavigationStarting;
        platformView.NavigationCompleted += OnNavigationCompleted;
        base.ConnectHandler(platformView);
    }

    protected override void DisconnectHandler(NativeWebView platformView)
    {
        platformView.NavigationStarting -= OnNavigationStarting;
        platformView.NavigationCompleted -= OnNavigationCompleted;
        _webView = null;
        _htmlBaseUri = null;
        base.DisconnectHandler(platformView);
    }

    public override void SetVirtualView(IView view)
    {
        _webView = (IWebView)view;
        base.SetVirtualView(view);
    }

    public void LoadUrl(string? url)
    {
        _htmlBaseUri = null;
        _navigationEvent = WebNavigationEvent.NewPage;
        if (string.IsNullOrWhiteSpace(url))
        {
            LoadHtml(string.Empty, null);
            return;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            if (_webView is { } webView && !webView.Navigating(_navigationEvent, url))
                webView.Navigated(_navigationEvent, url, WebNavigationResult.Failure);
            return;
        }

        PlatformView.Navigate(uri);
    }

    public void LoadHtml(string? html, string? baseUrl)
    {
        _navigationEvent = WebNavigationEvent.NewPage;
        _htmlBaseUri = baseUrl;
        PlatformView.NavigateToString(WebViewHtml.ApplyBaseUri(html, baseUrl));
    }

    static void MapSource(WebViewHandler handler, IWebView webView)
    {
        if (webView.Source is null)
            handler.LoadHtml(string.Empty, null);
        else
            webView.Source.Load(handler);
    }

    static void MapUserAgent(WebViewHandler handler, IWebView webView)
    {
        if (!string.IsNullOrWhiteSpace(webView.UserAgent))
            throw new NotSupportedException("UWP WebView does not support setting a persistent user agent.");
    }

    static void MapGoBack(WebViewHandler handler, IWebView webView, object? args)
    {
        if (handler.PlatformView.CanGoBack)
        {
            handler._navigationEvent = WebNavigationEvent.Back;
            handler._htmlBaseUri = null;
            handler.PlatformView.GoBack();
        }
    }

    static void MapGoForward(WebViewHandler handler, IWebView webView, object? args)
    {
        if (handler.PlatformView.CanGoForward)
        {
            handler._navigationEvent = WebNavigationEvent.Forward;
            handler._htmlBaseUri = null;
            handler.PlatformView.GoForward();
        }
    }

    static void MapReload(WebViewHandler handler, IWebView webView, object? args)
    {
        handler._navigationEvent = WebNavigationEvent.Refresh;
        handler.PlatformView.Refresh();
    }

    static void MapEval(WebViewHandler handler, IWebView webView, object? args)
    {
        if (args is not string script || string.IsNullOrWhiteSpace(script))
            return;

        handler.DispatchScript(() => _ = handler.EvaluateAndDiscardAsync(script));
    }

    static void MapEvaluateJavaScriptAsync(WebViewHandler handler, IWebView webView, object? args)
    {
        if (args is not EvaluateJavaScriptAsyncRequest request)
            return;

        handler.DispatchScript(() => _ = handler.EvaluateAsync(request));
    }

    void OnNavigationStarting(NativeWebView sender, WebViewNavigationStartingEventArgs args)
    {
        if (_webView is not { } webView || args.Uri is not { } uri)
            return;

        if (webView.Navigating(_navigationEvent, uri.AbsoluteUri))
            args.Cancel = true;
    }

    void OnNavigationCompleted(NativeWebView sender, WebViewNavigationCompletedEventArgs args)
    {
        if (_webView is not { } webView)
            return;

        webView.CanGoBack = sender.CanGoBack;
        webView.CanGoForward = sender.CanGoForward;
        var uri = args.Uri?.AbsoluteUri;
        if (string.IsNullOrEmpty(uri) || uri == "about:blank" && _htmlBaseUri is not null)
            uri = _htmlBaseUri ?? "about:blank";
        _htmlBaseUri = null;

        webView.Navigated(_navigationEvent, uri, args.IsSuccess
            ? WebNavigationResult.Success
            : WebNavigationResult.Failure);
        _navigationEvent = WebNavigationEvent.NewPage;
    }

    void DispatchScript(Action action)
    {
        var platformView = PlatformView;
        if (platformView.Dispatcher.HasThreadAccess)
        {
            action();
            return;
        }

        _ = platformView.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
        {
            if (ReferenceEquals(PlatformView, platformView))
                action();
        });
    }

    async Task EvaluateAsync(EvaluateJavaScriptAsyncRequest request)
    {
        try
        {
            request.SetResult(await PlatformView.InvokeScriptAsync("eval", new[] { request.Script }));
        }
        catch (Exception exception)
        {
            request.SetException(exception);
        }
    }

    async Task EvaluateAndDiscardAsync(string script)
    {
        try
        {
            await PlatformView.InvokeScriptAsync("eval", new[] { script });
        }
        catch (Exception exception)
        {
            MauiContext?.Services.GetService<ILogger<WebViewHandler>>()?
                .LogError(exception, "UWP WebView JavaScript evaluation failed.");
        }
    }
}
