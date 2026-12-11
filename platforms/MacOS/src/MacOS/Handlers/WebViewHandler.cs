using System.Threading.Tasks;
using CoreGraphics;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using WebKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class WebViewHandler : MacOSViewHandler<IWebView, WKWebView>, IWebViewDelegate
{
    public static readonly IPropertyMapper<IWebView, WebViewHandler> Mapper =
        new PropertyMapper<IWebView, WebViewHandler>(ViewMapper)
        {
            [nameof(IWebView.Source)] = MapSource,
            [nameof(IWebView.UserAgent)] = MapUserAgent,
        };

    public static readonly CommandMapper<IWebView, WebViewHandler> CommandMapper =
        new(ViewCommandMapper)
        {
            [nameof(IWebView.GoBack)] = MapGoBack,
            [nameof(IWebView.GoForward)] = MapGoForward,
            [nameof(IWebView.Reload)] = MapReload,
            [nameof(IWebView.Eval)] = MapEval,
            [nameof(IWebView.EvaluateJavaScriptAsync)] = MapEvaluateJavaScriptAsync,
        };

    WebViewNavigationDelegate? _navigationDelegate;

    public WebViewHandler() : base(Mapper, CommandMapper)
    {
    }

    protected override WKWebView CreatePlatformView()
    {
        var config = new WKWebViewConfiguration();
        var webView = new WKWebView(CGRect.Empty, config);
        _navigationDelegate = new WebViewNavigationDelegate(this);
        webView.NavigationDelegate = _navigationDelegate;
        return webView;
    }

    protected override void DisconnectHandler(WKWebView platformView)
    {
        platformView.NavigationDelegate = null!;
        _navigationDelegate = null;
        _blankLoads.Clear();
        _pendingBlank = null;
        _afterBlank = null;
        _markupLoad = null;
        _recordsBlankPage = false;
        _generation++;
        base.DisconnectHandler(platformView);
    }

    public void LoadHtml(string? html, string? baseUrl)
    {
        if (html == null)
            return;

        CancelMarkup();
        var resolved = ResolveBaseUrl(baseUrl, Options, out var fileBase);
        // A simulated request keeps a file base URL as the page's location; unlike LoadFileUrl it grants no read access,
        // so a page based in the package reads it only because the bundle is always readable.
        if (fileBase)
            LoadMarkup(resolved, () => PlatformView.LoadSimulatedRequest(new NSUrlRequest(resolved), html));
        else
            PlatformView.LoadHtmlString(html, resolved);
    }

    public void LoadUrl(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return;

        CancelMarkup();
        _recordsBlankPage = false;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            PlatformView.LoadRequest(new NSUrlRequest(new NSUrl(url)));
            return;
        }

        // A relative path names a file of the app package; a file URL may name one, or one in a directory the app added
        // with MacOSWebViewOptions.AddReadAccessDirectory. WKWebView only loads files by file URL, and nothing else loads:
        // a page needs its folder for its own links and style sheets, and WebKit widens even read access to just the file
        // to its folder, so a file elsewhere would expose its neighbors. LoadRequest is never used for a file URL, as
        // WebKit then lets the page read any file the app can.
        var root = AppPackageFiles.Root;
        string? file;
        string suffix;
        if (uri != null)
        {
            file = AppPackageFiles.Canonical(uri.LocalPath);
            suffix = uri.Query + uri.Fragment;
        }
        else
        {
            var (path, rest) = AppPackageFiles.Split(url);
            file = AppPackageFiles.Find(Uri.UnescapeDataString(path));
            suffix = rest;
        }

        var readAccess = file == null ? null
            : AppPackageFiles.IsInside(file, root) ? root
            : uri != null ? Options?.FindReadAccessDirectory(file) : null;
        var fileUrl = readAccess != null && File.Exists(file) ? AppPackageFiles.FileUrl(file!, suffix) : null;
        if (fileUrl == null)
        {
            VirtualView?.Navigated(WebNavigationEvent.NewPage, url, WebNavigationResult.Failure);
            return;
        }

        // Read access to the whole package or directory covers the page's own links and style sheets.
        PlatformView.LoadFileUrl(fileUrl, new NSUrl(readAccess!, true));
    }

    MacOSWebViewOptions? Options => MauiContext?.Services.GetService<MacOSWebViewOptions>();

    // Like MAUI's iOS WebView, a page without a base URL resolves its relative links against the app package: iOS uses
    // the bundle root, where its MauiAsset files are, which on macOS is the bundle's Resources folder. A file base URL
    // outside the package and the app's read access directories, or a relative one that does not resolve in the package,
    // becomes about:blank, and a relative path is never read against the process's current directory. A base URL in a
    // read access directory is kept, but the page is given no read access to it.
    static NSUrl ResolveBaseUrl(string? baseUrl, MacOSWebViewOptions? options, out bool fileBase)
    {
        fileBase = false;
        var root = AppPackageFiles.Root;
        if (string.IsNullOrEmpty(baseUrl))
        {
            fileBase = root != null;
            return root != null ? new NSUrl(root, true) : new NSUrl("about:blank");
        }

        string? local;
        var allowed = false;
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
        {
            if (!uri.IsFile)
                return NSUrl.FromString(baseUrl) ?? new NSUrl("about:blank");

            local = AppPackageFiles.Canonical(uri.LocalPath);
            allowed = local != null && options?.FindReadAccessDirectory(local) != null;
        }
        else
        {
            local = AppPackageFiles.Find(Uri.UnescapeDataString(baseUrl));
        }

        if (local == null || !(allowed || AppPackageFiles.IsInside(local, root)))
            return new NSUrl("about:blank");

        // A folder URL ends in a slash, or relative links would resolve beside the folder.
        fileBase = true;
        return new NSUrl(local, Directory.Exists(local));
    }

    // WebKit hands a page's file read access on to the next file page that brings none of its own, such as an
    // HtmlWebViewSource based on a file URL, and a history item records the read access of the item before it unless it
    // was loaded with LoadFileUrl, to grant it again on back or forward. So when the app has read access directories,
    // markup with a file base is only loaded after the handler's blank page, in a folder the web content process cannot
    // otherwise read: loading it replaces any access to a directory, and the markup's history item records its folder.
    // Back and forward pass over the blank page, and the app sees no events for it.
    bool _recordsBlankPage;
    WKNavigation? _markupLoad;
    string? _approvedMarkup;
    readonly List<WKNavigation> _blankLoads = [];
    WKNavigation? _pendingBlank;
    Action? _afterBlank;
    int _generation;
    ObjCRuntime.NativeHandle? _committedItem;

    static string? s_blankPage;

    // A page in a folder of the app's own, outside every read access directory, so access to it always has to be
    // granted, which replaces whatever access the page had.
    string? BlankPage()
    {
        var name = NSBundle.MainBundle.BundleIdentifier ?? Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "app";
        foreach (var directory in new[] { NSSearchPathDirectory.CachesDirectory, NSSearchPathDirectory.ApplicationSupportDirectory })
        {
            foreach (var root in NSSearchPath.GetDirectories(directory, NSSearchPathDomain.User))
            {
                if (AppPackageFiles.Canonical(root) is not { } canonicalRoot)
                    continue;

                var page = Path.Combine(canonicalRoot, name, "Microsoft.Maui.Platforms.MacOS.WebView", "blank.html");
                if (Options?.FindReadAccessDirectory(page) != null)
                    continue;

                try
                {
                    if (!File.Exists(page))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(page)!);
                        File.WriteAllText(page, "<!DOCTYPE html><html><head><title></title></head><body></body></html>");
                    }

                    var canonical = AppPackageFiles.Canonical(page);
                    if (canonical != null && Options?.FindReadAccessDirectory(canonical) == null)
                        return s_blankPage = canonical;
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        return null;
    }

    // The page's own path is compared too, in case its folder was deleted after it loaded.
    internal static bool IsBlankPage(NSUrl? url) =>
        s_blankPage != null && url?.IsFileUrl == true && url.Path is { } path &&
        (AppPackageFiles.Canonical(path) ?? path) == s_blankPage;

    void LoadMarkup(NSUrl url, Func<WKNavigation?> load)
    {
        if (_recordsBlankPage || Options is not { ReadAccessDirectories.Count: > 0 })
        {
            _markupLoad = load();
            return;
        }

        // The app is asked before the blank page replaces its current page, and not again when the markup loads.
        var address = url.AbsoluteString ?? string.Empty;
        if (VirtualView?.Navigating(WebNavigationEvent.NewPage, address) == true)
            return;

        if (BlankPage() is not { } blank)
        {
            _navigationDelegate?.Fail(PlatformView);
            return;
        }

        var blankUrl = new NSUrl(blank, false);
        if (PlatformView.LoadFileUrl(blankUrl, blankUrl) is not { } navigation)
        {
            _navigationDelegate?.Fail(PlatformView);
            return;
        }

        _blankLoads.Add(navigation);
        _pendingBlank = navigation;
        _afterBlank = () =>
        {
            _approvedMarkup = address;
            _markupLoad = load();
        };
    }

    // A newer load or history navigation replaces markup waiting for the blank page and a pending pass over it.
    void CancelMarkup()
    {
        _approvedMarkup = null;
        _pendingBlank = null;
        _afterBlank = null;
        _markupLoad = null;
        _generation++;
        _navigationDelegate?.ForgetApprovedStep();
    }

    static bool Same(WKNavigation? a, WKNavigation? b) => a != null && b != null && a.Handle == b.Handle;

    bool IsBlankLoad(WKNavigation? navigation) => _blankLoads.Exists(r => Same(r, navigation));

    void OnCommitted(WKWebView webView, WKNavigation navigation)
    {
        // Markup loaded after the blank page records it too; anything else may record something else.
        _recordsBlankPage = IsBlankPage(webView.Url) || (Same(navigation, _markupLoad) && _recordsBlankPage);
        _markupLoad = null;
        _committedItem = webView.BackForwardList.CurrentItem?.Handle;
    }

    // Returns true for the handler's own load of the blank page, which the app sees no event for.
    bool OnBlankLoadEnded(WKNavigation navigation, bool finished)
    {
        if (!IsBlankLoad(navigation))
            return false;

        _blankLoads.RemoveAll(r => Same(r, navigation));
        // Only the latest blank page runs the markup waiting for it; one a newer load replaced just ends.
        if (!Same(navigation, _pendingBlank))
            return true;

        var load = _afterBlank;
        _pendingBlank = null;
        _afterBlank = null;
        if (load == null)
            return true;

        if (finished && _recordsBlankPage)
            load();
        else
            _navigationDelegate?.Fail(PlatformView);

        return true;
    }

    static void MapSource(WebViewHandler handler, IWebView webView)
    {
        webView.Source?.Load(handler);
        handler.PlatformView.UpdateCanGoBackForward(webView);
    }

    static void MapUserAgent(WebViewHandler handler, IWebView webView)
    {
        if (webView.UserAgent != null)
            handler.PlatformView.CustomUserAgent = webView.UserAgent;
    }

    // Back and forward go straight to the nearest page that is not the handler's blank page, which keeps the current
    // page when the app cancels Navigating.
    static void MapGoBack(WebViewHandler handler, IWebView webView, object? arg)
    {
        if (handler.PlatformView.BackForwardList.BackList?.LastOrDefault(item => !IsBlankPage(item.Url)) is { } item)
        {
            handler.CancelMarkup();
            handler._recordsBlankPage = false;
            if (handler._navigationDelegate != null)
                handler._navigationDelegate.CurrentNavigationEvent = WebNavigationEvent.Back;
            handler.PlatformView.GoTo(item);
        }
        handler.PlatformView.UpdateCanGoBackForward(webView);
    }

    static void MapGoForward(WebViewHandler handler, IWebView webView, object? arg)
    {
        if (handler.PlatformView.BackForwardList.ForwardList?.FirstOrDefault(item => !IsBlankPage(item.Url)) is { } item)
        {
            handler.CancelMarkup();
            handler._recordsBlankPage = false;
            if (handler._navigationDelegate != null)
                handler._navigationDelegate.CurrentNavigationEvent = WebNavigationEvent.Forward;
            handler.PlatformView.GoTo(item);
        }
        handler.PlatformView.UpdateCanGoBackForward(webView);
    }

    static void MapReload(WebViewHandler handler, IWebView webView, object? arg)
    {
        handler.CancelMarkup();
        handler._recordsBlankPage = false;
        if (handler._navigationDelegate != null)
            handler._navigationDelegate.CurrentNavigationEvent = WebNavigationEvent.Refresh;
        handler.PlatformView.Reload();
    }

    static void MapEval(WebViewHandler handler, IWebView webView, object? arg)
    {
        if (arg is string script)
            handler.PlatformView.EvaluateJavaScriptAsync(script);
    }

    static void MapEvaluateJavaScriptAsync(WebViewHandler handler, IWebView webView, object? arg)
    {
        if (arg is EvaluateJavaScriptAsyncRequest request)
        {
            handler.EvaluateJavaScript(request);
        }
    }

    async void EvaluateJavaScript(EvaluateJavaScriptAsyncRequest request)
    {
        try
        {
            var result = await PlatformView.EvaluateJavaScriptAsync(request.Script);
            var stringResult = result?.ToString() ?? "null";
            request.SetResult(stringResult);
        }
        catch (Exception ex)
        {
            request.SetException(ex);
        }
    }

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint) =>
        WebViewSizing.Measure(VirtualView, widthConstraint, heightConstraint);

    class WebViewNavigationDelegate : WKNavigationDelegate
    {
        readonly WebViewHandler _handler;
        public WebNavigationEvent CurrentNavigationEvent { get; set; } = WebNavigationEvent.NewPage;

        public WebViewNavigationDelegate(WebViewHandler handler) => _handler = handler;

        public override void DecidePolicy(WKWebView webView, WKNavigationAction navigationAction, Action<WKNavigationActionPolicy> decisionHandler)
        {
            var url = navigationAction.Request.Url?.AbsoluteString ?? string.Empty;
            var virtualView = _handler.VirtualView;

            var mainFrame = navigationAction.TargetFrame?.MainFrame != false;
            var history = navigationAction.NavigationType == WKNavigationType.BackForward;

            // The blank page is the handler's own. Back or forward passes over it, so the app is asked about the page
            // beyond it now, before the first step, and not again for the second.
            if (mainFrame && IsBlankPage(navigationAction.Request.Url))
            {
                // Script history steps leave the event as it was, so the direction comes from where the page it left went:
                // ahead of the blank page when going back. Items are compared, as two can have the same URL.
                if (history && !_approvedStep)
                    _stepForward = webView.BackForwardList.ForwardList?.Any(item => item.Handle == _handler._committedItem) != true;

                if (history && !_approvedStep && virtualView != null && PageBeyondBlank(webView) is { } beyond)
                {
                    if (virtualView.Navigating(CurrentNavigationEvent, beyond))
                    {
                        decisionHandler(WKNavigationActionPolicy.Cancel);
                        CurrentNavigationEvent = WebNavigationEvent.NewPage;
                        return;
                    }

                    _approvedStep = true;
                }

                decisionHandler(WKNavigationActionPolicy.Allow);
                return;
            }

            if (mainFrame && !history && _handler._approvedMarkup is { } approved && approved == url)
            {
                _handler._approvedMarkup = null;
                decisionHandler(WKNavigationActionPolicy.Allow);
                return;
            }

            if (mainFrame && history && _approvedStep)
            {
                _approvedStep = false;
                decisionHandler(WKNavigationActionPolicy.Allow);
                return;
            }

            if (virtualView != null)
            {
                var navigating = virtualView.Navigating(CurrentNavigationEvent, url);
                decisionHandler(navigating ? WKNavigationActionPolicy.Cancel : WKNavigationActionPolicy.Allow);
            }
            else
            {
                decisionHandler(WKNavigationActionPolicy.Allow);
            }
        }

        bool _approvedStep;
        bool _stepForward;

        internal void ForgetApprovedStep() => _approvedStep = false;

        // WebKit has already made the blank page the current item when it asks; the page the step continues to.
        string? PageBeyondBlank(WKWebView webView)
        {
            var list = webView.BackForwardList;
            var item = _stepForward
                ? list.ForwardList?.FirstOrDefault(i => !IsBlankPage(i.Url))
                : list.BackList?.LastOrDefault(i => !IsBlankPage(i.Url));
            return item?.Url?.AbsoluteString;
        }

        internal void Fail(WKWebView webView)
        {
            var url = webView.Url?.AbsoluteString ?? string.Empty;
            _handler.VirtualView?.Navigated(CurrentNavigationEvent, url, WebNavigationResult.Failure);
            CurrentNavigationEvent = WebNavigationEvent.NewPage;
        }

        public override void DidCommitNavigation(WKWebView webView, WKNavigation navigation) =>
            _handler.OnCommitted(webView, navigation);

        public override void DidFinishNavigation(WKWebView webView, WKNavigation navigation)
        {
            if (_handler.OnBlankLoadEnded(navigation, finished: true))
                return;

            if (IsBlankPage(webView.Url))
            {
                // Reached through history: continue in the same direction, or stop there if nothing is beyond it. The
                // next navigation starts on a later turn; started from this callback WebKit interrupts it.
                var generation = _handler._generation;
                void Step(Action step) => CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
                {
                    if (_handler._navigationDelegate == this && _handler._generation == generation && IsBlankPage(webView.Url))
                        step();
                });

                if (_stepForward && webView.CanGoForwardPastBlank())
                {
                    Step(() => webView.GoForward());
                    return;
                }

                if (!_stepForward && webView.CanGoBackPastBlank())
                {
                    Step(() => webView.GoBack());
                    return;
                }

                _approvedStep = false;
            }

            var url = webView.Url?.AbsoluteString ?? string.Empty;
            _handler.VirtualView?.Navigated(CurrentNavigationEvent, url, WebNavigationResult.Success);
            webView.UpdateCanGoBackForward(_handler.VirtualView!);
            CurrentNavigationEvent = WebNavigationEvent.NewPage;
        }

        public override void DidFailNavigation(WKWebView webView, WKNavigation navigation, NSError error)
        {
            if (_handler.OnBlankLoadEnded(navigation, finished: false))
                return;

            var url = webView.Url?.AbsoluteString ?? string.Empty;
            _handler.VirtualView?.Navigated(CurrentNavigationEvent, url, WebNavigationResult.Failure);
            CurrentNavigationEvent = WebNavigationEvent.NewPage;
        }

        public override void DidFailProvisionalNavigation(WKWebView webView, WKNavigation navigation, NSError error)
        {
            if (_handler.OnBlankLoadEnded(navigation, finished: false))
                return;

            var url = webView.Url?.AbsoluteString ?? string.Empty;
            _handler.VirtualView?.Navigated(CurrentNavigationEvent, url, WebNavigationResult.Failure);
            CurrentNavigationEvent = WebNavigationEvent.NewPage;
        }
    }
}

static class WKWebViewExtensions
{
    // The handler's blank page does not count as a page to go back or forward to.
    public static bool CanGoBackPastBlank(this WKWebView webView) =>
        webView.BackForwardList.BackList?.Any(item => !WebViewHandler.IsBlankPage(item.Url)) == true;

    public static bool CanGoForwardPastBlank(this WKWebView webView) =>
        webView.BackForwardList.ForwardList?.Any(item => !WebViewHandler.IsBlankPage(item.Url)) == true;

    public static void UpdateCanGoBackForward(this WKWebView webView, IWebView virtualView)
    {
        virtualView.CanGoBack = webView.CanGoBackPastBlank();
        virtualView.CanGoForward = webView.CanGoForwardPastBlank();
    }
}

