using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CoreFoundation;
using CoreGraphics;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using UniformTypeIdentifiers;
using WebKit;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

internal sealed class HybridWebViewHandler()
    : MacOSViewHandler<IHybridWebView, WKWebView>(ViewMapper, Commands), IHybridWebViewHandler
{
    const string Scheme = "app";
    const string Host = "0.0.0.1";
    const string Origin = Scheme + "://" + Host;
    const string MessageHandler = "webwindowinterop";
    const string BridgeScript = "_framework/hybridwebview.js";
    const string InvokePath = "__hwvInvokeDotNet";

    static readonly Regex JavaScriptMethod = new(
        @"\A[$A-Z_a-z][$0-9A-Z_a-z]*(?:\.[$A-Z_a-z][$0-9A-Z_a-z]*)*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    static readonly Regex RequestBodyHeader = new(@",\s*'X-Maui-Request-Body':\s*[A-Za-z_]+",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    static readonly CommandMapper<IHybridWebView, HybridWebViewHandler> Commands = new(ViewCommandMapper)
    {
        [nameof(IHybridWebView.EvaluateJavaScriptAsync)] = static (handler, _, arg) =>
        {
            if (arg is EvaluateJavaScriptAsyncRequest request)
                OnMainThread(() => handler.Evaluate(request));
        },
        [nameof(IHybridWebView.InvokeJavaScriptAsync)] = static (handler, _, arg) =>
        {
            if (arg is HybridWebViewInvokeJavaScriptRequest request)
                OnMainThread(() => handler.InvokeJavaScript(request));
        },
        [nameof(IHybridWebView.SendRawMessage)] = static (handler, _, arg) =>
        {
            if (arg is HybridWebViewRawMessage message)
                OnMainThread(() => handler.SendRawMessage(message.Message ?? ""));
        }
    };

    readonly Dictionary<string, TaskCompletionSource<string>> _pending = [];
    Bridge? _bridge;
    Navigation? _navigation;

    object IHybridWebViewHandler.PlatformView => PlatformView;

    protected override WKWebView CreatePlatformView()
    {
        using var configuration = new WKWebViewConfiguration();
        configuration.DefaultWebpagePreferences!.AllowsContentJavaScript = true;
        var bridge = _bridge = new Bridge(this);
        configuration.SetUrlSchemeHandler(bridge, Scheme);
        configuration.UserContentController.AddScriptMessageHandler(bridge, MessageHandler);
        return new WKWebView(CGRect.Empty, configuration);
    }

    protected override void ConnectHandler(WKWebView platformView)
    {
        base.ConnectHandler(platformView);
        _navigation = new Navigation(this);
        platformView.NavigationDelegate = _navigation;
        using var url = new NSUrl(Origin + "/");
        using var request = new NSUrlRequest(url);
        platformView.LoadRequest(request);
    }

    protected override void DisconnectHandler(WKWebView platformView)
    {
        _bridge?.Detach();
        _bridge = null;
        platformView.StopLoading();
        platformView.Configuration.UserContentController.RemoveScriptMessageHandler(MessageHandler);
        platformView.NavigationDelegate = null!;
        _navigation = null;
        CancelInvocations();
        base.DisconnectHandler(platformView);
    }

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint) =>
        WebViewSizing.Measure(VirtualView, widthConstraint, heightConstraint);

    static void OnMainThread(Action work)
    {
        if (NSThread.IsMain)
            work();
        else
            DispatchQueue.MainQueue.DispatchAsync(work);
    }

    static bool IsAppOrigin(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Scheme &&
        uri.Host == Host && uri.Port == -1 && uri.UserInfo.Length == 0;

    WKWebView? GetConnectedView() => _bridge == null ? null : PlatformView;

    async void Evaluate(EvaluateJavaScriptAsyncRequest request)
    {
        var webView = GetConnectedView();
        if (webView == null)
        {
            request.TrySetCanceled();
            return;
        }

        try
        {
            var source = Quote(request.Script);
            var result = await webView.EvaluateJavaScriptAsync($"try {{ JSON.stringify(eval({source})) }} catch {{ 'null' }}");
            var json = result?.ToString();
            request.TrySetResult(json == "null" ? null! : json?.Trim('"')!);
        }
        catch (Exception ex)
        {
            request.TrySetException(ex);
        }
    }

    async void SendRawMessage(string message)
    {
        try
        {
            if (GetConnectedView() is { } webView && IsAppOrigin(webView.Url?.AbsoluteString))
                await webView.EvaluateJavaScriptAsync($"window.external.receiveMessage({Quote(message)}); true");
        }
        catch (Exception ex)
        {
            Log(ex, "Unable to deliver a raw message to HybridWebView.");
        }
    }

    async void InvokeJavaScript(HybridWebViewInvokeJavaScriptRequest request)
    {
        var webView = GetConnectedView();
        if (webView == null)
        {
            request.TrySetCanceled();
            return;
        }

        var id = Guid.NewGuid().ToString("N");
        var callback = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending.Add(id, callback);
        try
        {
            if (!IsAppOrigin(webView.Url?.AbsoluteString))
                throw new InvalidOperationException("The HybridWebView page is not loaded.");
            if (!JavaScriptMethod.IsMatch(request.MethodName))
                throw new ArgumentException("The JavaScript method must be an identifier or dotted identifier path.",
                    nameof(request.MethodName));

            var parameters = request.ParamValues?.Select((value, index) => value == null
                ? "null"
                : JsonSerializer.Serialize(value, request.ParamJsonTypeInfos![index]!)) ?? [];
            // Global evaluation also resolves lexical bindings (const/let), which are not window properties.
            var script = $"window.HybridWebView.__InvokeJavaScript({Quote(id)}, {request.MethodName}, [{string.Join(", ", parameters)}])";
            await webView.EvaluateJavaScriptAsync($"eval({Quote(script)}); true");
            var json = await callback.Task;
            request.TrySetResult(json is "null" or "undefined" || request.ReturnTypeJsonTypeInfo == null
                ? null : JsonSerializer.Deserialize(json, request.ReturnTypeJsonTypeInfo));
        }
        catch (OperationCanceledException)
        {
            request.TrySetCanceled();
        }
        catch (Exception ex)
        {
            request.TrySetException(ex);
        }
        finally
        {
            OnMainThread(() => _pending.Remove(id));
        }
    }

    void ReceiveMessage(string message)
    {
        var separator = message.IndexOf('|');
        if (separator < 0)
            return;

        var type = message[..separator];
        var payload = message[(separator + 1)..];
        if (type == "__RawMessage")
        {
            VirtualView.RawMessageReceived(Uri.UnescapeDataString(payload));
            return;
        }

        var delimiter = payload.IndexOf('|');
        if (delimiter < 0 || !_pending.TryGetValue(payload[..delimiter], out var callback))
            return;

        var value = payload[(delimiter + 1)..];
        if (type == "__InvokeJavaScriptCompleted")
            callback.TrySetResult(value);
        else if (type == "__InvokeJavaScriptFailed")
        {
            if (!AppContext.TryGetSwitch("HybridWebView.InvokeJavaScriptThrowsExceptions", out var enabled) || enabled)
            {
                var error = value.Length == 0 ? null : JsonSerializer.Deserialize(value, HybridBridgeJson.Default.ScriptError);
                var exception = new InvalidOperationException(error?.Message ?? "HybridWebView JavaScript invocation failed.");
                if (error?.Name != null)
                    exception.Data["JavaScriptErrorName"] = error.Name;
                callback.TrySetException(exception);
            }
            else
                callback.TrySetResult("null");
        }
    }

    void CancelInvocations()
    {
        foreach (var callback in _pending.Values)
            callback.TrySetCanceled();
        _pending.Clear();
    }

    void Log(Exception exception, string message) =>
        MauiContext?.Services.GetService<ILogger<HybridWebViewHandler>>()?.LogWarning(exception, "{Message}", message);

    static string Quote(string text) => JsonSerializer.Serialize(text, HybridBridgeJson.Default.String);

    sealed class Navigation(HybridWebViewHandler handler) : WKNavigationDelegate
    {
        public override void DidStartProvisionalNavigation(WKWebView webView, WKNavigation navigation) =>
            handler.CancelInvocations();
    }

    sealed class Bridge(HybridWebViewHandler handler) : NSObject, IWKUrlSchemeHandler, IWKScriptMessageHandler
    {
        readonly WeakReference<HybridWebViewHandler> _owner = new(handler);
        readonly HashSet<IntPtr> _activeRequests = [];
        bool _detached;

        public void Detach()
        {
            _detached = true;
            _activeRequests.Clear();
        }

        public void DidReceiveScriptMessage(WKUserContentController controller, WKScriptMessage message)
        {
            if (_detached || !_owner.TryGetTarget(out var owner) || message.Body is not NSString body ||
                !message.FrameInfo.MainFrame || !IsAppOrigin(message.FrameInfo.Request.Url?.AbsoluteString))
                return;

            var origin = message.FrameInfo.SecurityOrigin;
            if (origin.Protocol != Scheme || origin.Host != Host || origin.Port != 0)
                return;

            try
            {
                owner.ReceiveMessage(body.ToString());
            }
            catch (Exception ex)
            {
                owner.Log(ex, "HybridWebView received an invalid script message.");
            }
        }

        [Export("webView:startURLSchemeTask:")]
        public async void StartUrlSchemeTask(WKWebView webView, IWKUrlSchemeTask task)
        {
            var key = task.Handle;
            _activeRequests.Add(key);
            try
            {
                var request = task.Request;
                if (_detached || !_owner.TryGetTarget(out var owner) ||
                    !IsAppOrigin(request.Url?.AbsoluteString))
                {
                    Finish(task, key, 403);
                    return;
                }

                var url = new Uri(request.Url!.AbsoluteString!);
                var path = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/'));
                if (path == InvokePath)
                {
                    if (request.HttpMethod != "POST")
                    {
                        Finish(task, key, 405);
                        return;
                    }

                    // The marker header identifies the protocol; it is not an origin credential.
                    var origin = request["Origin"];
                    var referer = request["Referer"];
                    if (!IsAppOrigin(webView.Url?.AbsoluteString) ||
                        !(origin != null ? IsAppOrigin(origin) : IsAppOrigin(referer)) ||
                        request["X-Maui-Invoke-Token"] != "HybridWebView" ||
                        request.Body is not { Length: > 0 } data)
                    {
                        Finish(task, key, 403);
                        return;
                    }

                    using var body = data.AsStream();
                    var response = await InvokeDotNet(owner.VirtualView, body);
                    OnMainThread(() => Finish(task, key, response == null ? 500 : 200,
                        response == null ? null : NSData.FromArray(response), "application/json"));
                    return;
                }

                if (request.HttpMethod is not ("GET" or "HEAD"))
                {
                    Finish(task, key, 405);
                    return;
                }

                if (path == BridgeScript)
                {
                    using var script = typeof(IHybridWebView).Assembly.GetManifestResourceStream(BridgeScript);
                    if (script == null)
                    {
                        Finish(task, key, 404);
                        return;
                    }

                    using var reader = new StreamReader(script);
                    // MAUI copies POST bodies into a header for Android. WebKit fetch rejects non-Latin-1
                    // header values; AppKit reads the body, so it does not need this redundant header.
                    var javascript = RequestBodyHeader.Replace(reader.ReadToEnd(), "");
                    Finish(task, key, 200, NSData.FromString(javascript), "application/javascript");
                    return;
                }

                var view = owner.VirtualView;
                var root = string.IsNullOrEmpty(view.HybridRoot) ? AppPackageFiles.Root : AppPackageFiles.Find(view.HybridRoot);
                var relative = path.Length == 0 ? view.DefaultFile : path;
                var file = root == null || string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative)
                    ? null : AppPackageFiles.Canonical(Path.Combine(root, relative.Replace('\\', '/')));
                if (file == null || !AppPackageFiles.IsInside(file, root) || !File.Exists(file))
                {
                    Finish(task, key, 404);
                    return;
                }

                var mimeType = path.Length == 0 ? "text/html" : GetMimeType(file);
                Finish(task, key, 200, NSData.FromFile(file), mimeType);
            }
            catch (Exception ex)
            {
                if (_owner.TryGetTarget(out var owner))
                    owner.Log(ex, "HybridWebView could not serve a request.");
                OnMainThread(() => Finish(task, key, 500));
            }
        }

        [Export("webView:stopURLSchemeTask:")]
        public void StopUrlSchemeTask(WKWebView webView, IWKUrlSchemeTask task) =>
            _activeRequests.Remove(task.Handle);

        // A stopped or disconnected WebKit task must never receive a late response from managed code.
        void Finish(IWKUrlSchemeTask task, IntPtr key, int status, NSData? content = null, string? contentType = null)
        {
            using (content)
            {
                if (!_activeRequests.Remove(key) || task.Request.Url is not { } url)
                    return;

                using var headers = new NSMutableDictionary<NSString, NSString>
                {
                    [(NSString)"Cache-Control"] = (NSString)"no-store",
                    [(NSString)"Content-Length"] = (NSString)(content?.Length ?? 0).ToString(CultureInfo.InvariantCulture),
                    [(NSString)"Content-Type"] = (NSString)(contentType ?? "text/plain")
                };
                using var response = new NSHttpUrlResponse(url, status, "HTTP/1.1", headers);
                task.DidReceiveResponse(response);
                if (task.Request.HttpMethod != "HEAD" && content is { Length: > 0 })
                    task.DidReceiveData(content);
                task.DidFinish();
            }
        }

        static string GetMimeType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".js" or ".mjs" => "application/javascript",
            ".wasm" => "application/wasm",
            ".css" => "text/css",
            var extension when extension.Length > 1 =>
                UTType.CreateFromExtension(extension[1..])?.PreferredMimeType ?? "application/octet-stream",
            _ => "application/octet-stream"
        };
    }

    static async Task<byte[]?> InvokeDotNet(IHybridWebView view, Stream body)
    {
#if NET11_0_OR_GREATER
        DotNetReply reply;
        try
        {
            var payload = JsonSerializer.Deserialize(body, HybridBridgeJson.Default.DotNetCall);
            if (string.IsNullOrEmpty(payload?.MethodName))
                throw new InvalidOperationException("The request did not specify a .NET method.");

            var result = await view.Invoker.InvokeMethodAsync(payload.MethodName, payload.ParamValues);
            reply = new(result, result != null, false, null, null, null);
        }
        catch (Exception ex)
        {
            reply = new(null, false, true, ex.Message, ex.GetType().Name, ex.StackTrace);
        }
        return JsonSerializer.SerializeToUtf8Bytes(reply, HybridBridgeJson.Default.DotNetReply);
#else
        // MAUI 10 exposes only the target object, not the method invoker. Reuse its wire format,
        // overload handling and serialization without attaching its non-platform handler to the view.
        var bridge = new Microsoft.Maui.Handlers.HybridWebViewHandler();
        SetInvokerView(bridge, view);
        return await InvokeLegacyDotNet(bridge, body, null);
#endif
    }

#if !NET11_0_OR_GREATER
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_VirtualView")]
    static extern void SetInvokerView(ElementHandler handler, IElement view);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "InvokeDotNetAsync")]
    static extern Task<byte[]?> InvokeLegacyDotNet(
        Microsoft.Maui.Handlers.HybridWebViewHandler handler, Stream? streamBody, string? stringBody);
#endif
}

internal sealed record ScriptError(string? Name, string? Message);
internal sealed record DotNetCall(string? MethodName, string[]? ParamValues);
internal sealed record DotNetReply(string? Result, bool IsJson, bool IsError, string? ErrorMessage,
    string? ErrorType, string? ErrorStackTrace);

[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(ScriptError))]
[JsonSerializable(typeof(DotNetCall))]
[JsonSerializable(typeof(DotNetReply))]
internal partial class HybridBridgeJson : JsonSerializerContext;
