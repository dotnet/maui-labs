using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using WebKit;
using WebView = WebKit.WebView;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

internal sealed class HybridWebViewHandler()
	: GtkViewHandler<IHybridWebView, WebView>(ViewMapper, Commands), IHybridWebViewHandler
{
	// Same app-local origin as MAUI's Apple handlers, on a private WebKit context (Blazor owns app:// on the default one).
	const string Scheme = "app";
	const string Host = "0.0.0.1";
	const string Origin = Scheme + "://" + Host;
	const string InvokePath = "__hwvInvokeDotNet";
	const string MessagePath = "__hwvSendMessage";
	const string ScriptPath = "_framework/hybridwebview.js";
	const int MaxRequestBytes = 8 * 1024 * 1024;
	static readonly GtkDispatcher Dispatcher = new();
	static readonly Lazy<byte[]?> BridgeScript = new(ReadBridgeScript);
	static readonly Dictionary<IntPtr, WeakReference<HybridWebViewHandler>> ConnectedViews = [];
	static WebContext? _context;
	static readonly Regex JavaScriptMethod = new(
		@"\A[$A-Z_a-z][$0-9A-Z_a-z]*(?:\.[$A-Z_a-z][$0-9A-Z_a-z]*)*\z",
		RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
	static readonly Regex RequestBodyHeader = new(@",\s*'X-Maui-Request-Body':\s*[A-Za-z_]+",
		RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

	static readonly CommandMapper<IHybridWebView, HybridWebViewHandler> Commands = new(ViewCommandMapper)
	{
		[nameof(IHybridWebView.EvaluateJavaScriptAsync)] = static (handler, view, arg) =>
		{
			if (arg is EvaluateJavaScriptAsyncRequest request)
				Dispatcher.Dispatch(() => _ = handler.EvaluateAsync(request));
		},
		[nameof(IHybridWebView.InvokeJavaScriptAsync)] = static (handler, view, arg) =>
		{
			if (arg is HybridWebViewInvokeJavaScriptRequest request)
				Dispatcher.Dispatch(() => _ = handler.InvokeJavaScriptAsync(request));
		},
		[nameof(IHybridWebView.SendRawMessage)] = static (handler, view, arg) =>
		{
			if (arg is HybridWebViewRawMessage message)
				Dispatcher.Dispatch(() => _ = handler.SendRawMessageAsync(message.Message ?? ""));
		}
	};

	readonly Dictionary<string, TaskCompletionSource<string>> _pending = [];
	WebView? _connectedView;
	CancellationTokenSource? _documentLifetime;

	object IHybridWebViewHandler.PlatformView => PlatformView;

	protected override WebView CreatePlatformView()
	{
		WebViewHandler.EnsureWebKitInitialized();
		using var context = new GObject.Value(_context ??= CreateHybridContext());
		return WebView.NewWithProperties([new GObject.ConstructArgument("web-context", context)]);
	}

	static WebContext CreateHybridContext()
	{
		var context = WebContext.New();
		var security = context.GetSecurityManager();
		security.RegisterUriSchemeAsSecure(Scheme);
		security.RegisterUriSchemeAsCorsEnabled(Scheme);
		security.RegisterUriSchemeAsDisplayIsolated(Scheme);
		context.RegisterUriScheme(Scheme, Serve);
		return context;
	}

	protected override void ConnectHandler(WebView platformView)
	{
		base.ConnectHandler(platformView);
		_connectedView = platformView;
		ConnectedViews[platformView.Handle.DangerousGetHandle()] = new(this);
		GtkWebViewSignals.LoadChanged.Connect(platformView, OnLoadChanged);
		LoadDocument(platformView);
	}

	public override void SetVirtualView(IView view)
	{
		var previous = ((IElementHandler)this).VirtualView;
		base.SetVirtualView(view);
		if (previous != null && previous != view && _connectedView is { } native)
			LoadDocument(native);
	}

	void LoadDocument(WebView native)
	{
		EndDocument();
		_documentLifetime = new();
		native.LoadUri(Origin + "/");
	}

	void OnLoadChanged(WebView sender, GtkWebViewSignals.LoadChangedArgs args)
	{
		using var signalArgs = args;
		if (args.LoadEvent == LoadEvent.Started)
		{
			EndDocument();
			_documentLifetime = new();
		}
	}

	protected override void DisconnectHandler(WebView platformView)
	{
		ConnectedViews.Remove(platformView.Handle.DangerousGetHandle());
		GtkWebViewSignals.LoadChanged.Disconnect(platformView, OnLoadChanged);
		_connectedView = null;
		EndDocument();
		platformView.StopLoading();
		platformView.LoadUri("about:blank");
		base.DisconnectHandler(platformView);
	}

	void EndDocument()
	{
		_documentLifetime?.Cancel();
		_documentLifetime?.Dispose();
		_documentLifetime = null;
		foreach (var callback in _pending.Values)
			callback.TrySetCanceled();
		_pending.Clear();
	}

	async Task EvaluateAsync(EvaluateJavaScriptAsyncRequest request)
	{
		try
		{
			if (_connectedView is not { } native || _documentLifetime is not { } document)
			{
				request.TrySetCanceled();
				return;
			}

			var script = $"try {{ JSON.stringify(eval({Quote(request.Script)})) }} catch {{ 'null' }}";
			var json = await native.EvaluateJavaScriptToStringAsync(script).WaitAsync(document.Token);
			request.TrySetResult(json is "null" or "undefined" ? null! :
				json is { Length: > 0 } && json[0] == '"'
					? JsonSerializer.Deserialize(json, BridgeJson.Default.String)!
					: json!);
		}
		catch (OperationCanceledException)
		{
			request.TrySetCanceled();
		}
		catch (Exception ex)
		{
			request.TrySetException(ex);
		}
	}

	async Task SendRawMessageAsync(string message)
	{
		try
		{
			if (_connectedView is { } native && _documentLifetime is { } document && IsTrustedUrl(native.GetUri()))
				await native.RunJavaScriptAsync(
					$"window.dispatchEvent(new CustomEvent('HybridWebViewMessageReceived', {{detail: {{message: {Quote(message)}}}}})); true")
					.WaitAsync(document.Token);
		}
		catch (OperationCanceledException) { }
		catch (Exception ex)
		{
			Log(ex, "Unable to deliver a raw message to HybridWebView.");
		}
	}

	async Task InvokeJavaScriptAsync(HybridWebViewInvokeJavaScriptRequest request)
	{
		if (_connectedView is not { } native || _documentLifetime is not { } document)
		{
			request.TrySetCanceled();
			return;
		}

		var token = document.Token;
		var id = Guid.NewGuid().ToString("N");
		var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		_pending.Add(id, completion);
		try
		{
			if (!IsTrustedUrl(native.GetUri()))
				throw new InvalidOperationException("The HybridWebView page is not loaded.");
			if (!JavaScriptMethod.IsMatch(request.MethodName))
				throw new ArgumentException("The JavaScript method must be an identifier or dotted identifier path.",
					nameof(request.MethodName));

			var parameters = request.ParamValues?.Select((value, i) => value == null
				? "null" : JsonSerializer.Serialize(value, request.ParamJsonTypeInfos![i]!)) ?? [];
			// Like MAUI, the method is a global-scope expression, so top-level const/let bindings resolve too.
			await native.RunJavaScriptAsync(
				$"window.HybridWebView.__InvokeJavaScript({Quote(id)}, {request.MethodName}, [{string.Join(", ", parameters)}]); true")
				.WaitAsync(token);
			var result = await completion.Task.WaitAsync(token);
			request.TrySetResult(result is "null" or "undefined" || request.ReturnTypeJsonTypeInfo == null
				? null : JsonSerializer.Deserialize(result, request.ReturnTypeJsonTypeInfo));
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
			Dispatcher.Dispatch(() => _pending.Remove(id));
		}
	}

	bool ReceiveMessage(string message)
	{
		var split = message.IndexOf('|');
		if (split < 0)
			return false;

		var type = message[..split];
		var payload = message[(split + 1)..];
		if (type == "__RawMessage")
		{
			VirtualView.RawMessageReceived(Uri.UnescapeDataString(payload));
			return true;
		}

		var resultStart = payload.IndexOf('|');
		if (resultStart < 0 || !_pending.TryGetValue(payload[..resultStart], out var pending))
			return false;

		var result = payload[(resultStart + 1)..];
		if (type == "__InvokeJavaScriptCompleted")
			pending.TrySetResult(result);
		else if (type == "__InvokeJavaScriptFailed")
		{
			if (AppContext.TryGetSwitch("HybridWebView.InvokeJavaScriptThrowsExceptions", out var enabled) && !enabled)
				pending.TrySetResult("null");
			else
			{
				try
				{
					// Same shape as MAUI's internal HybridWebViewInvokeJavaScriptException.
					var error = string.IsNullOrWhiteSpace(result) ? null : JsonSerializer.Deserialize(result, BridgeJson.Default.ScriptError);
					var inner = new InvalidOperationException(error?.Message);
					if (!string.IsNullOrWhiteSpace(error?.Name))
						inner.Data["JavaScriptErrorName"] = error.Name;
					pending.TrySetException(error == null ? inner
						: new InvalidOperationException($"InvokeJavaScriptAsync threw an exception: {inner.Message}", inner));
				}
				catch (JsonException ex)
				{
					pending.TrySetException(ex);
				}
			}
		}
		else
			return false;

		return true;
	}

	static void Serve(URISchemeRequest request)
	{
		HybridWebViewHandler? handler = null;
		try
		{
			var view = request.GetWebView();
			if (view == null || !ConnectedViews.TryGetValue(view.Handle.DangerousGetHandle(), out var reference) ||
				!reference.TryGetTarget(out handler))
			{
				Reply(request, 404);
				return;
			}

			handler.ServeRequest(request);
		}
		catch (Exception ex)
		{
			handler?.Log(ex, "HybridWebView could not serve a request.");
			FailRequest(request);
		}
	}

	void ServeRequest(URISchemeRequest request)
	{
		if (!Uri.TryCreate(request.GetUri(), UriKind.Absolute, out var uri) || !IsTrustedUri(uri))
		{
			Reply(request, 403);
			return;
		}

		var path = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
		var method = request.GetHttpMethod();
		var headers = request.GetHttpHeaders();
		var origin = headers?.GetOne("Origin");
		var referer = headers?.GetOne("Referer");
		var trustedSender = origin != null
			? string.Equals(origin, Origin, StringComparison.OrdinalIgnoreCase)
			: IsTrustedUrl(referer);

		if (path is InvokePath or MessagePath)
		{
			if (method != "POST")
			{
				Reply(request, 405);
				return;
			}

			// A top-level WebView URL isn't the requester; embedded frames share that WebView.
			if (!trustedSender || headers?.GetOne("X-Maui-Invoke-Token") != "HybridWebView" ||
				_connectedView is not { } native || !IsTrustedUrl(native.GetUri()) || _documentLifetime == null)
			{
				Reply(request, 403);
				return;
			}

			var body = ReadBody(request);
			if (body == null)
				Reply(request, 400);
			else if (path == MessagePath)
				Reply(request, ReceiveMessage(Encoding.UTF8.GetString(body)) ? 200u : 400u);
			else
				_ = InvokeDotNetAndReplyAsync(request, body, _documentLifetime.Token);
			return;
		}

		if (!trustedSender && (origin != null || referer != null))
		{
			Reply(request, 403);
			return;
		}

		if (method is not ("GET" or "HEAD"))
		{
			Reply(request, 405);
			return;
		}

		if (path == ScriptPath)
		{
			var script = BridgeScript.Value;
			Reply(request, script == null ? 404u : 200u, method == "HEAD" ? [] : script, "text/javascript");
			return;
		}

		var root = string.IsNullOrEmpty(VirtualView.HybridRoot) ? AppPackageFiles.Root : AppPackageFiles.Find(VirtualView.HybridRoot);
		var relative = (path.Length == 0 ? VirtualView.DefaultFile : path)?.Replace('\\', '/');
		var file = root == null || string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative)
			? null : AppPackageFiles.Canonical(Path.Combine(root, relative));
		if (file == null || !AppPackageFiles.IsInside(file, root) || !File.Exists(file))
		{
			Reply(request, 404);
			return;
		}

		var (stream, length, mime) = AppPackageWebScheme.OpenFile(file);
		using (stream)
		{
			var contentType = path.Length == 0 ? "text/html" : mime;
			if (method == "HEAD")
				Reply(request, 200, [], contentType);
			else
				Reply(request, 200, stream, length, contentType);
		}
	}

	static bool IsTrustedUrl(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && IsTrustedUri(uri);
	static bool IsTrustedUri(Uri uri) => uri.Scheme == Scheme && uri.Host == Host && uri.Port == -1 && uri.UserInfo.Length == 0;

	static byte[]? ReadBody(URISchemeRequest request)
	{
		using var input = request.GetHttpBody();
		if (input == null)
			return null;

		using var body = new MemoryStream();
		var buffer = new byte[8192];
		long length;
		while ((length = input.Read(buffer, null)) > 0)
		{
			if (body.Length + length > MaxRequestBytes)
				return null;
			body.Write(buffer, 0, (int)length);
		}
		return body.Length == 0 ? null : body.ToArray();
	}

	async Task InvokeDotNetAndReplyAsync(URISchemeRequest request, byte[] bytes, CancellationToken token)
	{
		byte[]? response;
		try
		{
			using var body = new MemoryStream(bytes, writable: false);
			response = await InvokeDotNetAsync(VirtualView, body).WaitAsync(token);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			return;
		}
		catch (Exception ex)
		{
			Log(ex, "HybridWebView could not invoke the .NET target.");
			response = null;
		}

		Dispatcher.Dispatch(() =>
		{
			if (!token.IsCancellationRequested)
			{
				try
				{
					Reply(request, response == null ? 500u : 200u, response, "application/json");
				}
				catch (Exception ex)
				{
					Log(ex, "HybridWebView could not send the .NET result.");
					FailRequest(request);
				}
			}
		});
	}

	static void FailRequest(URISchemeRequest request)
	{
		using var error = GLib.Error.NewLiteral(GLib.Functions.QuarkFromString("maui-hybrid-web-view"), 1,
			"The hybrid web view request could not be completed.");
		request.FinishError(error);
	}

	static void Reply(URISchemeRequest request, uint status, byte[]? body = null, string mime = "text/plain")
	{
		if (body is not { Length: > 0 })
		{
			using var empty = Gio.MemoryInputStream.New();
			Reply(request, status, empty, 0, mime);
			return;
		}

		using var bytes = GLib.Bytes.New(body);
		using var stream = Gio.MemoryInputStream.NewFromBytes(bytes);
		Reply(request, status, stream, body.Length, mime);
	}

	static void Reply(URISchemeRequest request, uint status, Gio.InputStream stream, long length, string mime)
	{
		using var response = URISchemeResponse.New(stream, length);
		response.SetStatus(status, null);
		response.SetContentType(mime);
		var headers = Soup.MessageHeaders.New(Soup.MessageHeadersType.Response);
		headers.Append("Cache-Control", "no-store");
		response.SetHttpHeaders(headers);
		request.FinishWithResponse(response);
	}

	static byte[]? ReadBridgeScript()
	{
		using var script = typeof(IHybridWebView).Assembly.GetManifestResourceStream(ScriptPath);
		if (script == null)
			return null;

		using var reader = new StreamReader(script);
		var javascript = reader.ReadToEnd();
		// The original MAUI 10 bootstrap expects an Android host object instead of using fetch.
		// Supply that older JS hook without registering any native script-message handler.
		if (javascript.Contains("window.hybridWebViewHost.sendMessage", StringComparison.Ordinal))
		{
			// Give its old Android receiver the same window-sender check as current MAUI.
			const string legacyDispatch = "dispatchHybridWebViewMessage(arg.data);";
			javascript = LegacyTransport + "\n" +
				javascript.Replace(legacyDispatch, "if (arg.source === null) " + legacyDispatch, StringComparison.Ordinal);
		}

		// MAUI copies each POST body into an X-Maui-Request-Body header for Android. WebKit's fetch rejects header
		// values outside Latin-1 (e.g. "✨"), which would drop the call; this handler reads the body instead.
		javascript = RequestBodyHeader.Replace(javascript, "");
		return Encoding.UTF8.GetBytes(javascript);
	}

	const string LegacyTransport = """
		window.hybridWebViewHost = (() => {
			let queue = Promise.resolve();
			return {
				sendMessage(wire) {
					const prefix = '__RawMessage|';
					const body = wire.startsWith(prefix) ? prefix + encodeURIComponent(wire.slice(prefix.length)) : wire;
					queue = queue.then(() => fetch('/__hwvSendMessage', {
						method: 'POST',
						headers: { 'X-Maui-Invoke-Token': 'HybridWebView' },
						body
					})).catch(error => console.error('HybridWebView message failed', error));
				}
			};
		})();
		""";

	void Log(Exception exception, string message) =>
		MauiContext?.Services.GetService<ILogger<HybridWebViewHandler>>()?.LogWarning(exception, "{Message}", message);

	static string Quote(string value) => JsonSerializer.Serialize(value, BridgeJson.Default.String);

	static async Task<byte[]?> InvokeDotNetAsync(IHybridWebView view, Stream body)
	{
#if NET11_0_OR_GREATER
		DotNetReply reply;
		try
		{
			var call = JsonSerializer.Deserialize(body, BridgeJson.Default.DotNetCall);
			if (string.IsNullOrEmpty(call?.MethodName))
				throw new InvalidOperationException("The request did not specify a .NET method.");

			var result = await view.Invoker.InvokeMethodAsync(call.MethodName, call.ParamValues);
			reply = new(result, result != null, false, null, null, null);
		}
		catch (Exception ex)
		{
			reply = new(null, false, true, ex.Message, ex.GetType().Name, ex.StackTrace);
		}
		return JsonSerializer.SerializeToUtf8Bytes(reply, BridgeJson.Default.DotNetReply);
#else
		// MAUI 10 has no public invoker. Reuse its JSON contract without attaching the stub handler to the view.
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
internal partial class BridgeJson : JsonSerializerContext;
