using System.Globalization;
using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.MacOS.Controls;
using WebKit;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class BlazorWebViewHandler : MacOSViewHandler<
#if NET11_0_OR_GREATER
    IBlazorWebView,
#else
    MacOSBlazorWebView,
#endif
    WKWebView>
#if NET11_0_OR_GREATER
    , IBlazorWebViewHandler
#endif
{
    public event Action<WKWebView>? PlatformViewDisconnected;

#if NET11_0_OR_GREATER
    public static readonly IPropertyMapper<IBlazorWebView, BlazorWebViewHandler> Mapper =
        new PropertyMapper<IBlazorWebView, BlazorWebViewHandler>(ViewMapper)
        {
            [nameof(IBlazorWebView.HostPage)] = MapHostPage,
            [nameof(IBlazorWebView.RootComponents)] = MapRootComponents,
            [nameof(MacOSBlazorWebView.ContentInsets)] = MapContentInsets,
            [nameof(MacOSBlazorWebView.HideScrollPocketOverlay)] = MapHideScrollPocketOverlay,
        };
#else
    public static readonly IPropertyMapper<MacOSBlazorWebView, BlazorWebViewHandler> Mapper =
        new PropertyMapper<MacOSBlazorWebView, BlazorWebViewHandler>(ViewMapper)
        {
            [nameof(MacOSBlazorWebView.ContentInsets)] = MapContentInsets,
            [nameof(MacOSBlazorWebView.HideScrollPocketOverlay)] = MapHideScrollPocketOverlay,
        };
#endif

    internal static string AppOrigin { get; } = "app://0.0.0.1/";
    internal static Uri AppOriginUri { get; } = new(AppOrigin);

    private const string BlazorInitScript = @"
        window.__receiveMessageCallbacks = [];
        window.__dispatchMessageCallback = function(message) {
            window.__receiveMessageCallbacks.forEach(function(callback) { callback(message); });
        };
        window.external = {
            sendMessage: function(message) {
                window.webkit.messageHandlers.webwindowinterop.postMessage(message);
            },
            receiveMessage: function(callback) {
                window.__receiveMessageCallbacks.push(callback);
            }
        };

        Blazor.start();

        (function () {
            window.onpageshow = function(event) {
                if (event.persisted) {
                    window.location.reload();
                }
            };
        })();
    ";

    static readonly NSString WindowKey = new("window");

    MacOSWebViewManager? _webviewManager;
    ContentInsetsWindowObserver? _contentInsetsWindowObserver;
    TitlebarWindowObserver? _titlebarWindowObserver;
#if NET11_0_OR_GREATER
    RootComponentsCollection? _rootComponents;
    Microsoft.Maui.Platforms.Shared.RootComponentReconciler<RootComponent> _rootComponentReconciler = new();
    RootComponent[] _desiredRootComponents = [];
#endif

    string? HostPage => VirtualView?.HostPage;
    new IServiceProvider? Services => MauiContext?.Services;

    public BlazorWebViewHandler() : base(Mapper)
    {
    }

#if NET11_0_OR_GREATER
    public static void MapHostPage(BlazorWebViewHandler handler, IBlazorWebView view)
        => handler.StartWebViewCoreIfPossible();

    public static void MapRootComponents(BlazorWebViewHandler handler, IBlazorWebView view)
    {
        handler.RootComponents = view.RootComponents;
        handler.StartWebViewCoreIfPossible();
    }

    RootComponentsCollection? RootComponents
    {
        get => _rootComponents;
        set
        {
            if (_rootComponents != null)
                _rootComponents.CollectionChanged -= OnRootComponentsCollectionChanged;

            _rootComponents = value;

            if (_rootComponents != null)
                _rootComponents.CollectionChanged += OnRootComponentsCollectionChanged;

            SynchronizeRootComponents();
        }
    }

    void OnRootComponentsCollectionChanged(
        object? sender,
        System.Collections.Specialized.NotifyCollectionChangedEventArgs eventArgs)
        => SynchronizeRootComponents();

    async void SynchronizeRootComponents(bool navigate = false)
    {
        var manager = _webviewManager;
        if (manager == null)
            return;

        var reconciler = _rootComponentReconciler;
        var startPath = VirtualView.StartPath;
        Volatile.Write(ref _desiredRootComponents, _rootComponents?.ToArray() ?? []);
        try
        {
            await manager.Dispatcher.InvokeAsync(async () =>
            {
                if (!ReferenceEquals(manager, _webviewManager))
                    return;
                await reconciler.SynchronizeAsync(
                    () => ReferenceEquals(manager, _webviewManager) ? Volatile.Read(ref _desiredRootComponents) : [],
                    item => item.AddToWebViewManagerAsync(manager),
                    item => item.RemoveFromWebViewManagerAsync(manager));
                if (navigate && ReferenceEquals(manager, _webviewManager))
                    manager.Navigate(startPath);
            });
        }
        catch (Exception ex)
        {
            Services?.GetService<ILogger<BlazorWebViewHandler>>()?
                .LogError(ex, "AppKit Blazor root component synchronization failed.");
            System.Diagnostics.Trace.TraceError($"AppKit Blazor root component synchronization failed: {ex}");
        }
    }

    public IFileProvider CreateFileProvider(string contentRootDir)
        => new MacOSMauiAssetFileProvider(contentRootDir);

    public Task<bool> TryDispatchAsync(Action<IServiceProvider> workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        return _webviewManager?.TryDispatchAsyncInternal(workItem) ?? Task.FromResult(false);
    }
#endif

    protected override WKWebView CreatePlatformView()
    {
#if NET11_0_OR_GREATER
        VirtualView?.BlazorWebViewInitializing(new BlazorWebViewInitializingEventArgs());
#endif
        var config = new WKWebViewConfiguration();

        config.UserContentController.AddScriptMessageHandler(
            new WebViewScriptMessageHandler(MessageReceived), "webwindowinterop");
        config.UserContentController.AddUserScript(new WKUserScript(
            new NSString(BlazorInitScript), WKUserScriptInjectionTime.AtDocumentEnd, true));

        config.SetUrlSchemeHandler(new SchemeHandler(this), urlScheme: "app");

        var webview = new WKWebView(CGRect.Empty, config);
        config.Preferences.SetValueForKey(NSObject.FromObject(true)!, new NSString("developerExtrasEnabled"));

        // Allow transparent backgrounds — the page CSS controls what's visible
        webview.SetValueForKey(NSObject.FromObject(false)!, new NSString("drawsBackground"));

#if NET11_0_OR_GREATER
        VirtualView?.BlazorWebViewInitialized(new BlazorWebViewInitializedEventArgs(webview));
#endif
        return webview;
    }

    protected override void ConnectHandler(WKWebView platformView)
    {
        base.ConnectHandler(platformView);
        StartWebViewCoreIfPossible();

        // Apply initial content insets
        if (VirtualView is MacOSBlazorWebView macView)
        {
            MapContentInsets(this, macView);
            MapHideScrollPocketOverlay(this, macView);
        }

        // Install titlebar drag overlay so the window is draggable
        // even when WKWebView covers the titlebar area (FullSizeContentView)
        InstallTitlebarDragOverlay(platformView);

        // A weak relay: the static event mustn't keep a handler alive that is never disconnected.
        var handler = new WeakReference<BlazorWebViewHandler>(this);
        Action<NSWindow>? relay = null;
        relay = window =>
        {
            if (handler.TryGetTarget(out var target))
                target.OnWindowTitleBarChanged(window);
            else
                Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation.Changed -= relay;
        };
        _windowTitleBarRelay = relay;
        Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation.Changed += relay;
    }

    Action<NSWindow>? _windowTitleBarRelay;
    WeakReference<NSWindow>? _lastWindow;

    // A window TitleBar owns the titlebar band while it is visible: the drag overlay is removed and automatic insets
    // cover only chrome that still overlaps the web view. Both are recomputed once its layout has settled.
    void OnWindowTitleBarChanged(NSWindow window)
    {
        if (PlatformView is not { } webView)
            return;

        if (webView.Window == null)
        {
            // Off screen (e.g. under a pushed page): both reconcile when the web view is back in the window it was in.
            if (_lastWindow is null || !_lastWindow.TryGetTarget(out var last) || last != window)
                return;
            InstallTitlebarDragOverlay(webView);
            if (VirtualView is MacOSBlazorWebView offscreen)
                MapContentInsets(this, offscreen);
            return;
        }

        if (webView.Window != window)
            return;
        _lastWindow = new WeakReference<NSWindow>(window);

        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            // A web view detached meanwhile (e.g. a tab switch in the same callback) reconciles when it returns.
            if (PlatformView != webView || (webView.Window != null && webView.Window != window))
                return;
            if (VirtualView is MacOSBlazorWebView macView)
                MapContentInsets(this, macView);
            InstallTitlebarDragOverlay(webView);
        });
    }

    protected override void DisconnectHandler(WKWebView platformView)
    {
        PlatformViewDisconnected?.Invoke(platformView);

        Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation.Changed -= _windowTitleBarRelay;
        _windowTitleBarRelay = null;
        RemoveContentInsetsWindowObserver(platformView);
        RemoveTitlebarWindowObserver(platformView);

        _titlebarDragOverlay?.RemoveFromSuperview();
        _titlebarDragOverlay = null;

        platformView.StopLoading();

        // Remove the script message handler to break the retain cycle between
        // WKUserContentController and the WebViewScriptMessageHandler.
        platformView.Configuration.UserContentController.RemoveScriptMessageHandler("webwindowinterop");

#if NET11_0_OR_GREATER
        if (_rootComponents != null)
        {
            _rootComponents.CollectionChanged -= OnRootComponentsCollectionChanged;
            _rootComponents = null;
        }
#endif
        var webviewManager = System.Threading.Interlocked.Exchange(ref _webviewManager, null);
#if NET11_0_OR_GREATER
        _rootComponentReconciler = new();
        Volatile.Write(ref _desiredRootComponents, []);
#endif
        if (webviewManager != null)
        {
            try
            {
                webviewManager.DisposeAsync().AsTask().ContinueWith(_ => { });
            }
            catch
            {
                // Best-effort cleanup
            }
        }

        base.DisconnectHandler(platformView);
    }

    void MessageReceived(Uri uri, string message)
    {
        System.Threading.Volatile.Read(ref _webviewManager)?.MessageReceivedInternal(uri, message);
    }

    void StartWebViewCoreIfPossible()
    {
        var hostPage = HostPage;
        var services = Services;
        if (hostPage == null || services == null || System.Threading.Volatile.Read(ref _webviewManager) != null)
            return;

        var contentRootDir = Path.GetDirectoryName(hostPage) ?? string.Empty;
        var hostPageRelativePath = Path.GetRelativePath(contentRootDir, hostPage);

#if NET11_0_OR_GREATER
        var fileProvider = CreateFileProvider(contentRootDir);
#else
        var fileProvider = new MacOSMauiAssetFileProvider(contentRootDir);
#endif

        var dispatcher = services.GetService<IDispatcher>()
            ?? new Microsoft.Maui.Platforms.MacOS.Platform.MacOSDispatcher();

#if NET11_0_OR_GREATER
        var jsComponents = VirtualView.JSComponents;
#else
        var jsComponents = new Microsoft.AspNetCore.Components.Web.JSComponentConfigurationStore();
#endif

        var webviewManager = new MacOSWebViewManager(
            PlatformView,
            services,
#if NET11_0_OR_GREATER
            new MauiDispatcher(dispatcher),
#else
            new MacOSBlazorDispatcher(dispatcher),
#endif
            fileProvider,
            jsComponents,
            contentRootDir,
            hostPageRelativePath);

#if !NET11_0_OR_GREATER
        var rootComponents = VirtualView.RootComponents;
        foreach (var rootComponent in rootComponents)
        {
            if (rootComponent.ComponentType != null && rootComponent.Selector != null)
            {
                var parameters = rootComponent.Parameters != null
                    ? ParameterView.FromDictionary(rootComponent.Parameters)
                    : ParameterView.Empty;
                _ = webviewManager.AddRootComponentAsync(rootComponent.ComponentType, rootComponent.Selector, parameters);
            }
        }
#endif

        System.Threading.Volatile.Write(ref _webviewManager, webviewManager);
#if NET11_0_OR_GREATER
        RootComponents = VirtualView.RootComponents;
        SynchronizeRootComponents(navigate: true);
#else
        webviewManager.Navigate(VirtualView.StartPath);
#endif
    }

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint) =>
        WebViewSizing.Measure(VirtualView, widthConstraint, heightConstraint);

    public static void MapContentInsets(
        BlazorWebViewHandler handler,
#if NET11_0_OR_GREATER
        IBlazorWebView view)
#else
        MacOSBlazorWebView view)
#endif
    {
        if (handler.PlatformView == null || view is not MacOSBlazorWebView macOSView)
            return;

        var insets = macOSView.ContentInsets;
        var wkWebView = handler.PlatformView;

        // If insets are all zero, auto-calculate from toolbar height when the window is available
        if (insets.Top == 0 && insets.Left == 0 && insets.Bottom == 0 && insets.Right == 0)
        {
            handler.ApplyAutoContentInsets(wkWebView);
        }
        else
        {
            handler.RemoveContentInsetsWindowObserver(wkWebView);
            ApplyContentInsets(wkWebView, insets);
        }

        // Setting content insets can cause WKWebView to recreate its scroll pocket
        // subviews, undoing any prior hiding. Re-apply if HideScrollPocketOverlay is on.
        if (macOSView.HideScrollPocketOverlay)
        {
            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
                ApplyScrollPocketVisibility(wkWebView, true));
        }
    }

    void ApplyAutoContentInsets(WKWebView wkWebView)
    {
        var window = wkWebView.Window;
        if (window == null)
        {
            // View isn't in a window yet — observe until it is
            if (_contentInsetsWindowObserver == null)
            {
                _contentInsetsWindowObserver = new ContentInsetsWindowObserver(this, wkWebView);
                wkWebView.AddObserver(_contentInsetsWindowObserver,
                    WindowKey, NSKeyValueObservingOptions.New, IntPtr.Zero);
            }
            return;
        }

        RemoveContentInsetsWindowObserver(wkWebView);

        if (!window.StyleMask.HasFlag(NSWindowStyle.FullSizeContentView))
        {
            // Nothing sits under the chrome; clear an inset from before, in a window that has had a TitleBar.
            if (Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation.GetController(window) != null)
                ApplyContentInsets(wkWebView, new Thickness(0));
            return;
        }

        if (Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation.IsTitleBarVisible(window))
        {
            // The page is laid out below a window TitleBar; inset only chrome that still overlaps the web view.
            var frame = wkWebView.ConvertRectToView(wkWebView.Bounds, null);
            var overlap = Math.Max(0, (double)(frame.GetMaxY() - window.ContentLayoutRect.GetMaxY()));
            ApplyContentInsets(wkWebView, new Thickness(0, overlap, 0, 0));
            return;
        }

        var toolbarHeight = window.Frame.Height - window.ContentLayoutRect.Height;
        if (toolbarHeight <= 0)
            return;

        ApplyContentInsets(wkWebView, new Thickness(0, toolbarHeight, 0, 0));

        // Re-hide scroll pocket after insets change (WKWebView may recreate them). In a window that has had a
        // TitleBar the insets are re-applied as it comes and goes, so the view's own setting is kept there.
        var hide = Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation.GetController(window) == null ||
            (VirtualView as MacOSBlazorWebView)?.HideScrollPocketOverlay == true;
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
            ApplyScrollPocketVisibility(wkWebView, hide));
    }

    void RemoveContentInsetsWindowObserver(WKWebView webView)
    {
        if (_contentInsetsWindowObserver == null)
            return;

        webView.RemoveObserver(_contentInsetsWindowObserver, WindowKey);
        _contentInsetsWindowObserver = null;
    }

    sealed class ContentInsetsWindowObserver : NSObject
    {
        readonly BlazorWebViewHandler _handler;
        readonly WKWebView _webView;

        public ContentInsetsWindowObserver(BlazorWebViewHandler handler, WKWebView webView)
        {
            _handler = handler;
            _webView = webView;
        }

        public override void ObserveValue(NSString keyPath, NSObject ofObject,
            NSDictionary change, IntPtr context)
        {
            if (_webView.Window != null)
            {
                _handler.ApplyAutoContentInsets(_webView);
            }
        }
    }

    static void ApplyContentInsets(WKWebView wkWebView, Thickness insets)
    {
        // Use objc_msgSend to call setObscuredContentInsets: directly (macOS 14+)
        var selector = new ObjCRuntime.Selector("setObscuredContentInsets:");
        if (wkWebView.RespondsToSelector(selector))
        {
            _objc_msgSend_NSEdgeInsets(wkWebView.Handle, selector.Handle,
                new NSEdgeInsets((nfloat)insets.Top, (nfloat)insets.Left,
                                (nfloat)insets.Bottom, (nfloat)insets.Right));
            return;
        }

        // Fallback: _setTopContentInset: (private, older macOS versions)
        if (insets.Top > 0)
        {
            var topSelector = new ObjCRuntime.Selector("_setTopContentInset:");
            if (wkWebView.RespondsToSelector(topSelector))
            {
                _objc_msgSend_nfloat(wkWebView.Handle, topSelector.Handle, (nfloat)insets.Top);
            }
        }
    }

    [System.Runtime.InteropServices.DllImport(ObjCRuntime.Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    static extern void _objc_msgSend_nfloat(IntPtr receiver, IntPtr selector, nfloat arg1);

    [System.Runtime.InteropServices.DllImport(ObjCRuntime.Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    static extern void _objc_msgSend_NSEdgeInsets(IntPtr receiver, IntPtr selector, NSEdgeInsets arg1);

    public static void MapHideScrollPocketOverlay(
        BlazorWebViewHandler handler,
#if NET11_0_OR_GREATER
        IBlazorWebView view)
#else
        MacOSBlazorWebView view)
#endif
    {
        if (handler.PlatformView == null || view is not MacOSBlazorWebView macOSView)
            return;

        var wkWebView = handler.PlatformView;
        var hide = macOSView.HideScrollPocketOverlay;

        // The scroll pocket views may not exist yet if the WKWebView hasn't been laid out.
        // Defer until the next layout pass to ensure the subview hierarchy is populated.
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
            ApplyScrollPocketVisibility(wkWebView, hide));
    }

    static void ApplyScrollPocketVisibility(WKWebView wkWebView, bool hide)
    {
        static void SetVisibility(NSView view, bool hidden)
        {
            var name = view.Class?.Name ?? string.Empty;
            // NSScrollPocket is the container for the scroll pocket overlay views.
            // BackdropView in WKFlippedView also contributes to the overlay.
            if (name.Contains("ScrollPocket") || name.Contains("BackdropView"))
            {
                view.Hidden = hidden;
                return;
            }
            foreach (var sub in view.Subviews)
                SetVisibility(sub, hidden);
        }

        foreach (var child in wkWebView.Subviews)
            SetVisibility(child, hide);
    }

    sealed class WebViewScriptMessageHandler : NSObject, IWKScriptMessageHandler
    {
        readonly Action<Uri, string> _messageReceivedAction;

        public WebViewScriptMessageHandler(Action<Uri, string> messageReceivedAction)
        {
            _messageReceivedAction = messageReceivedAction;
        }

        public void DidReceiveScriptMessage(WKUserContentController userContentController, WKScriptMessage message)
        {
            _messageReceivedAction(AppOriginUri, ((NSString)message.Body).ToString());
        }
    }

    sealed class SchemeHandler : NSObject, IWKUrlSchemeHandler
    {
        readonly BlazorWebViewHandler _handler;

        public SchemeHandler(BlazorWebViewHandler handler) => _handler = handler;

        [Export("webView:startURLSchemeTask:")]
        public void StartUrlSchemeTask(WKWebView webView, IWKUrlSchemeTask urlSchemeTask)
        {
            var url = urlSchemeTask.Request.Url?.AbsoluteString;
            if (string.IsNullOrEmpty(url))
            {
                urlSchemeTask.DidFailWithError(new NSError(NSError.NSUrlErrorDomain, -1));
                return;
            }

            try
            {
                var responseBytes = GetResponseBytes(url, out var contentType, out var statusCode);
                using var dic = new NSMutableDictionary<NSString, NSString>();

                if (statusCode == 200)
                {
                    dic.Add((NSString)"Content-Length", (NSString)responseBytes.Length.ToString(CultureInfo.InvariantCulture));
                    dic.Add((NSString)"Content-Type", (NSString)contentType);
                    dic.Add((NSString)"Cache-Control", (NSString)"no-cache, max-age=0, must-revalidate, no-store");
                }
                else
                {
                    dic.Add((NSString)"Content-Length", (NSString)"0");
                    dic.Add((NSString)"Content-Type", (NSString)"text/plain");
                }

                if (urlSchemeTask.Request.Url != null)
                {
                    using var response = new NSHttpUrlResponse(urlSchemeTask.Request.Url, statusCode, "HTTP/1.1", dic);
                    urlSchemeTask.DidReceiveResponse(response);
                }

                urlSchemeTask.DidReceiveData(NSData.FromArray(statusCode == 200 ? responseBytes : Array.Empty<byte>()));
                urlSchemeTask.DidFinish();
            }
            catch (Exception ex)
            {
                urlSchemeTask.DidFailWithError(new NSError(NSError.NSUrlErrorDomain, -1, NSDictionary.FromObjectAndKey(
                    new NSString(ex.Message), NSError.LocalizedDescriptionKey)));
            }
        }

        byte[] GetResponseBytes(string? url, out string contentType, out int statusCode)
        {
            contentType = string.Empty;

            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                statusCode = 400;
                return Array.Empty<byte>();
            }

            // Don't fall back to host page for framework/content files
            var allowFallbackOnHostPage = AppOriginUri.IsBaseOf(uri)
                && !uri.AbsolutePath.StartsWith("/_framework/", StringComparison.Ordinal)
                && !uri.AbsolutePath.StartsWith("/_content/", StringComparison.Ordinal);
            var queryIndex = url.IndexOf('?');
            if (queryIndex >= 0)
                url = url[..queryIndex];

            var webviewManager = System.Threading.Volatile.Read(ref _handler._webviewManager);
            if (webviewManager == null)
            {
                statusCode = 503;
                return Array.Empty<byte>();
            }

            if (webviewManager.TryGetResponseContentInternal(url, allowFallbackOnHostPage, out statusCode, out var statusMsg, out var content, out var headers))
            {
                statusCode = 200;
                using var ms = new MemoryStream();
                content.CopyTo(ms);
                content.Dispose();
                if (!headers.TryGetValue("Content-Type", out var responseContentType)
                    || string.IsNullOrEmpty(responseContentType))
                    contentType = "application/octet-stream";
                else
                    contentType = responseContentType;
                return ms.ToArray();
            }

            statusCode = 404;
            return Array.Empty<byte>();
        }

        [Export("webView:stopURLSchemeTask:")]
        public void StopUrlSchemeTask(WKWebView webView, IWKUrlSchemeTask urlSchemeTask)
        {
        }
    }

    TitlebarDragOverlayView? _titlebarDragOverlay;

    void InstallTitlebarDragOverlay(WKWebView webView)
    {
        // Defer until the view is in a window so we can read the titlebar height
        void TryInstall()
        {
            var window = webView.Window;
            if (window != null)
                _lastWindow = new WeakReference<NSWindow>(window);
            if (window == null)
            {
                // View isn't in a window yet — observe via viewDidMoveToWindow
                if (_titlebarWindowObserver == null)
                {
                    _titlebarWindowObserver = new TitlebarWindowObserver(this, webView);
                    webView.AddObserver(_titlebarWindowObserver,
                        WindowKey, NSKeyValueObservingOptions.New, IntPtr.Zero);
                }
                return;
            }

            RemoveTitlebarWindowObserver(webView);

            _titlebarDragOverlay?.RemoveFromSuperview();
            _titlebarDragOverlay = null;
            if (!window.StyleMask.HasFlag(NSWindowStyle.FullSizeContentView) ||
                Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation.IsTitleBarVisible(window))
                return;

            // The draggable zone covers the titlebar + toolbar area.
            // frame.Height - contentLayoutRect.Height gives that combined height.
            var overlayHeight = window.Frame.Height - window.ContentLayoutRect.Height;
            if (overlayHeight <= 0)
                overlayHeight = 38;

            // Add overlay to the window's themeFrame (the top-level content view)
            // so it covers the titlebar/toolbar zone even when the WebView is
            // positioned below the toolbar by a split view controller.
            // The overlay passes through events that land on toolbar items.
            var themeFrame = window.ContentView?.Superview;
            if (themeFrame == null)
                return;

            _titlebarDragOverlay = new TitlebarDragOverlayView(overlayHeight);
            _titlebarDragOverlay.TranslatesAutoresizingMaskIntoConstraints = false;
            themeFrame.AddSubview(_titlebarDragOverlay, NSWindowOrderingMode.Above, null);

            NSLayoutConstraint.ActivateConstraints(new[]
            {
                _titlebarDragOverlay.LeadingAnchor.ConstraintEqualTo(themeFrame.LeadingAnchor),
                _titlebarDragOverlay.TrailingAnchor.ConstraintEqualTo(themeFrame.TrailingAnchor),
                _titlebarDragOverlay.TopAnchor.ConstraintEqualTo(themeFrame.TopAnchor),
                _titlebarDragOverlay.HeightAnchor.ConstraintEqualTo(overlayHeight),
            });
        }

        TryInstall();
    }

    void RemoveTitlebarWindowObserver(WKWebView webView)
    {
        if (_titlebarWindowObserver == null)
            return;

        webView.RemoveObserver(_titlebarWindowObserver, WindowKey);
        _titlebarWindowObserver = null;
    }

    sealed class TitlebarWindowObserver : NSObject
    {
        readonly BlazorWebViewHandler _handler;
        readonly WKWebView _webView;

        public TitlebarWindowObserver(BlazorWebViewHandler handler, WKWebView webView)
        {
            _handler = handler;
            _webView = webView;
        }

        public override void ObserveValue(NSString keyPath, NSObject ofObject,
            NSDictionary change, IntPtr context)
        {
            if (_webView.Window != null)
            {
                _handler.InstallTitlebarDragOverlay(_webView);
            }
        }
    }

    /// <summary>
    /// Transparent overlay that captures mouse events in the titlebar zone
    /// and initiates window drag. All other events pass through to the WKWebView.
    /// </summary>
    sealed class TitlebarDragOverlayView : NSView
    {
        readonly nfloat _titlebarHeight;

        public TitlebarDragOverlayView(nfloat titlebarHeight)
        {
            _titlebarHeight = titlebarHeight;
        }

        public override NSView HitTest(CGPoint point)
        {
            // A window TitleBar owns the band and its own dragging, and its passthrough controls must get the clicks.
            if (Microsoft.Maui.Platforms.MacOS.Platform.MacOSTitleBarReservation.IsTitleBarVisible(Window))
                return null!;

            // Convert point to our coordinate space
            var localPoint = ConvertPointFromView(point, Superview);

            // Only intercept events in our overlay zone
            if (localPoint.Y < 0 || localPoint.Y > _titlebarHeight
                || localPoint.X < 0 || localPoint.X > Frame.Width)
            {
                return null!;
            }

            // Without full-size content nothing sits under the titlebar, and a strip below the current chrome (if it
            // has shrunk since the overlay was installed) belongs to the content.
            if (Window is { } owner)
            {
                if (!owner.StyleMask.HasFlag(NSWindowStyle.FullSizeContentView))
                    return null!;
                var fromTop = IsFlipped ? localPoint.Y : Bounds.Height - localPoint.Y;
                if (fromTop > owner.Frame.Height - owner.ContentLayoutRect.Height)
                    return null!;
            }

            // Check if there's a toolbar item under this point — if so, pass through
            // so toolbar buttons remain clickable
            var window = Window;
            if (window?.Toolbar != null)
            {
                // Convert to window coordinates and check if any toolbar item view
                // contains this point
                var windowPoint = ConvertPointToView(localPoint, null);
                foreach (var item in window.Toolbar.Items)
                {
                    if (item.View != null && item.View.Window != null)
                    {
                        var itemPoint = item.View.ConvertPointFromView(windowPoint, null);
                        if (item.View.Bounds.Contains(itemPoint))
                            return null!; // let the toolbar item handle it
                    }
                }
            }

            return this;
        }

        public override void MouseDown(NSEvent theEvent)
        {
            Window?.PerformWindowDrag(theEvent);
        }

        public override void MouseDragged(NSEvent theEvent)
        {
            // Already handled by PerformWindowDrag
        }

        public override void MouseUp(NSEvent theEvent)
        {
            // Double-click on titlebar should zoom the window
            if (theEvent.ClickCount == 2)
            {
                Window?.PerformZoom(this);
            }
        }
    }
}
