using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platform;
using Microsoft.Web.WebView2.Core;
using Windows.UI.Core;
using Windows.UI.Xaml;
using NativeWebView = Microsoft.UI.Xaml.Controls.WebView2;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Hosts MAUI web content in the UWP WebView2 control.</summary>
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
    TaskCompletionSource _ready = NewReady();
    WebNavigationEvent _navigationEvent = WebNavigationEvent.NewPage;
    string? _htmlBaseUri;
    int _sourceVersion;

    public WebViewHandler() : base(Mapper, CommandMapper) { }

    static TaskCompletionSource NewReady() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override NativeWebView CreatePlatformView()
    {
        var view = new NativeWebView();
        view.Resources.MergedDictionaries.Add(new Microsoft.UI.Xaml.Controls.XamlControlsResources());
        return view;
    }

    protected override void ConnectHandler(NativeWebView platformView)
    {
        _ready = NewReady();
        platformView.Loaded += OnLoaded;
        platformView.NavigationStarting += OnNavigationStarting;
        platformView.NavigationCompleted += OnNavigationCompleted;
        base.ConnectHandler(platformView);
        if (platformView.IsLoaded)
            OnLoaded(platformView, null!);
    }

    async void OnLoaded(object sender, RoutedEventArgs args)
    {
        var view = (NativeWebView)sender;
        view.Loaded -= OnLoaded;
        var ready = _ready;
        try
        {
            await view.EnsureCoreWebView2Async();
            ready.TrySetResult();
        }
        catch (Exception exception)
        {
            ready.TrySetException(exception);
            MauiContext?.Services.GetService<ILogger<WebViewHandler>>()?
                .LogError(exception, "UWP WebView2 initialization failed.");
        }
    }

    protected override void DisconnectHandler(NativeWebView platformView)
    {
        platformView.Loaded -= OnLoaded;
        platformView.NavigationStarting -= OnNavigationStarting;
        platformView.NavigationCompleted -= OnNavigationCompleted;
        _ready.TrySetException(new ObjectDisposedException(nameof(WebViewHandler)));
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
        if (string.IsNullOrWhiteSpace(url))
        {
            LoadHtml(string.Empty, null);
            return;
        }

        var version = ++_sourceVersion;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            if (_webView is { } webView && !webView.Navigating(WebNavigationEvent.NewPage, url))
                webView.Navigated(WebNavigationEvent.NewPage, url, WebNavigationResult.Failure);
            return;
        }

        _ = RunAsync(view =>
        {
            if (version != _sourceVersion)
                return;
            _htmlBaseUri = null;
            _navigationEvent = WebNavigationEvent.NewPage;
            view.Source = uri;
        }, () => ReportSourceFailure(version, url));
    }

    public void LoadHtml(string? html, string? baseUrl)
    {
        var version = ++_sourceVersion;
        _ = RunAsync(view =>
        {
            if (version != _sourceVersion)
                return;
            _navigationEvent = WebNavigationEvent.NewPage;
            _htmlBaseUri = baseUrl;
            view.NavigateToString(WebViewHtml.ApplyBaseUri(html, baseUrl));
        }, () => ReportSourceFailure(version, baseUrl ?? "about:blank"));
    }

    void ReportSourceFailure(int version, string url)
    {
        if (version == _sourceVersion)
            _webView?.Navigated(WebNavigationEvent.NewPage, url, WebNavigationResult.Failure);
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

    static void MapGoBack(WebViewHandler handler, IWebView webView, object? args) =>
        _ = handler.RunAsync(view =>
        {
            if (view.CanGoBack)
            {
                handler._navigationEvent = WebNavigationEvent.Back;
                handler._htmlBaseUri = null;
                view.GoBack();
            }
        });

    static void MapGoForward(WebViewHandler handler, IWebView webView, object? args) =>
        _ = handler.RunAsync(view =>
        {
            if (view.CanGoForward)
            {
                handler._navigationEvent = WebNavigationEvent.Forward;
                handler._htmlBaseUri = null;
                view.GoForward();
            }
        });

    static void MapReload(WebViewHandler handler, IWebView webView, object? args) =>
        _ = handler.RunAsync(view =>
        {
            handler._navigationEvent = WebNavigationEvent.Refresh;
            view.Reload();
        });

    static void MapEval(WebViewHandler handler, IWebView webView, object? args)
    {
        if (args is string script && !string.IsNullOrWhiteSpace(script))
            _ = handler.EvaluateAndDiscardAsync(script);
    }

    static void MapEvaluateJavaScriptAsync(WebViewHandler handler, IWebView webView, object? args)
    {
        if (args is EvaluateJavaScriptAsyncRequest request)
            _ = handler.EvaluateAsync(request);
    }

    void OnNavigationStarting(NativeWebView sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (_webView is { } webView && webView.Navigating(_navigationEvent, args.Uri))
            args.Cancel = true;
    }

    void OnNavigationCompleted(NativeWebView sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (_webView is not { } webView)
            return;

        webView.CanGoBack = sender.CanGoBack;
        webView.CanGoForward = sender.CanGoForward;
        var uri = sender.Source?.AbsoluteUri;
        if (string.IsNullOrEmpty(uri) || uri == "about:blank" && _htmlBaseUri is not null)
            uri = _htmlBaseUri ?? "about:blank";
        _htmlBaseUri = null;
        webView.Navigated(_navigationEvent, uri, args.IsSuccess ? WebNavigationResult.Success : WebNavigationResult.Failure);
        _navigationEvent = WebNavigationEvent.NewPage;
    }

    async Task RunAsync(Action<NativeWebView> action, Action? onFailure = null)
    {
        var view = PlatformView;
        var ready = _ready;
        try
        {
            await ready.Task;
            await view.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (ReferenceEquals(PlatformView, view) && ReferenceEquals(_ready, ready))
                    action(view);
            });
        }
        catch (Exception exception)
        {
            MauiContext?.Services.GetService<ILogger<WebViewHandler>>()?
                .LogError(exception, "UWP WebView2 operation failed.");
            if (onFailure is not null)
            {
                await view.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (ReferenceEquals(PlatformView, view) && ReferenceEquals(_ready, ready))
                        onFailure();
                });
            }
        }
    }

    async Task EvaluateAsync(EvaluateJavaScriptAsyncRequest request)
    {
        try
        {
            var view = PlatformView;
            var ready = _ready;
            await ready.Task;
            Task<string>? scriptTask = null;
            await view.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!ReferenceEquals(PlatformView, view) || !ReferenceEquals(_ready, ready))
                    throw new ObjectDisposedException(nameof(WebViewHandler));
                scriptTask = view.ExecuteScriptAsync(request.Script).AsTask();
            });
            var json = await scriptTask!;
            using var document = JsonDocument.Parse(json);
            request.SetResult(document.RootElement.ValueKind switch
            {
                JsonValueKind.String => document.RootElement.GetString() ?? string.Empty,
                JsonValueKind.Null => string.Empty,
                _ => json,
            });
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
            var view = PlatformView;
            var ready = _ready;
            await ready.Task;
            Task<string>? scriptTask = null;
            await view.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!ReferenceEquals(PlatformView, view) || !ReferenceEquals(_ready, ready))
                    throw new ObjectDisposedException(nameof(WebViewHandler));
                scriptTask = view.ExecuteScriptAsync(script).AsTask();
            });
            await scriptTask!;
        }
        catch (Exception exception)
        {
            MauiContext?.Services.GetService<ILogger<WebViewHandler>>()?
                .LogError(exception, "UWP WebView2 JavaScript evaluation failed.");
        }
    }
}
