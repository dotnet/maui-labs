using System.Reflection;
using System.Collections.Specialized;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using WebKit;
using WebView = WebKit.WebView;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;

/// <summary>
/// WebKitGTK WebView wrapper for Blazor Hybrid on Linux.
/// Registers custom app:// URI scheme and handles JS interop.
/// Based on the DevToys.Linux BlazorWebView implementation.
/// </summary>
public sealed class GtkBlazorWebView : IDisposable
{
	private const string InteropName = "mauilinuxinterop";
	private const string Scheme = "app";
	internal const string AppHostAddress = "localhost";
	internal static readonly Uri AppOriginUri = new($"{Scheme}://{AppHostAddress}/");

	private const string BlazorInitScript =
		$$"""
		window.__receiveMessageCallbacks = [];
		window.__dispatchMessageCallback = function(message) {
			window.__receiveMessageCallbacks.forEach(
				function(callback) {
					try { callback(message); } catch { }
				});
		};
		window.external = {
			sendMessage: function(message) {
				window.webkit.messageHandlers.{{InteropName}}.postMessage(message);
			},
			receiveMessage: function(callback) {
				window.__receiveMessageCallbacks.push(callback);
			}
		};
		try { Blazor.start(); } catch {}
		(function () {
			window.onpageshow = function(event) {
				if (event.persisted) { window.location.reload(); }
			};
		})();
		""";

	private readonly IServiceProvider _serviceProvider;
	private GtkWebViewManager? _webViewManager;
	private UserContentManager? _userContentManager;
	private readonly Microsoft.Maui.Platforms.Shared.RootComponentReconciler<RootComponent> _rootComponentReconciler = new();
	private RootComponent[] _desiredRootComponents = [];
	private bool _disposed;
	private string? _hostPage;
	private static int _moduleInitialized;
	// MAUI 10 and 11 expose UrlLoading but keep its event-args factory internal.
	// Resolved lazily so a missing factory only affects link handling, not construction.
	private static readonly Lazy<(Func<Uri, Uri, UrlLoadingEventArgs>? Factory, Exception? Error)> UrlLoadingArgsFactory =
		new(ResolveUrlLoadingArgsFactory);
	private static int _urlLoadingFactoryErrorLogged;

	private static (Func<Uri, Uri, UrlLoadingEventArgs>?, Exception?) ResolveUrlLoadingArgsFactory()
	{
		try
		{
			var method = typeof(UrlLoadingEventArgs).GetMethod(
				"CreateWithDefaultLoadingStrategy",
				BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
				null, [typeof(Uri), typeof(Uri)], null)
				?? throw new MissingMethodException(typeof(UrlLoadingEventArgs).FullName, "CreateWithDefaultLoadingStrategy");
			return (method.CreateDelegate<Func<Uri, Uri, UrlLoadingEventArgs>>(), null);
		}
		catch (Exception ex)
		{
			return (null, ex);
		}
	}

	/// <summary>
	/// Ensures WebKitGTK native libraries are properly resolved and the sandbox
	/// is disabled for environments (VMs, containers) where bubblewrap fails.
	/// Call this early in Program.Main before any WebKit types are used.
	/// </summary>
	public static void InitializeWebKit()
	{
		if (Interlocked.Exchange(ref _moduleInitialized, 1) != 0) return;

		// Fail fast with a friendly message if GTK is missing or too old, before any
		// GirCore GTK/WebKit native initialization happens below.
		GtkRuntime.EnsureSupported();

		WebKitSandboxHelper.ConfigureSandbox();

		// Register GirCore DLL import resolver so "WebKit" maps to libwebkitgtk-6.0.so
		WebKit.Module.Initialize();
	}

	public GtkBlazorWebView(IServiceProvider serviceProvider)
	{
		InitializeWebKit();
		_serviceProvider = serviceProvider;
		WebKitWebView = CreateWebView();
		RootComponents = new RootComponentsCollection();
		RootComponents.CollectionChanged += OnRootComponentsCollectionChanged;
	}

	internal WebView WebKitWebView { get; }
	internal Action<UrlLoadingEventArgs>? UrlLoading { get; set; }
	internal Func<Uri, bool> OpenExternalUri { get; set; } =
		uri => Gio.AppInfoHelper.LaunchDefaultForUri(uri.AbsoluteUri, null);

	/// <summary>
	/// Gets the GTK widget for embedding in the UI tree.
	/// </summary>
	public Gtk.Widget Widget => WebKitWebView;

	public string? HostPage
	{
		get => _hostPage;
		set
		{
			_hostPage = value;
			StartWebViewCoreIfPossible();
		}
	}

	public string StartPath { get; set; } = "/";

	public RootComponentsCollection RootComponents { get; }

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		RootComponents.CollectionChanged -= OnRootComponentsCollectionChanged;
		GtkWebViewSignals.DecidePolicy.Disconnect(WebKitWebView, HandleDecidePolicy);
		UrlLoading = null;

		if (_userContentManager != null)
		{
			// The detailed signal connection is independent of the registered JS
			// message handler and must be disconnected before releasing its owner.
			GtkWebViewSignals.ScriptMessageReceived.Disconnect(_userContentManager, HandleScriptMessage);
			_userContentManager.UnregisterScriptMessageHandler(InteropName, null);
			_userContentManager = null;
		}

		if (_webViewManager != null)
		{
			// Offload blocking wait to thread pool to avoid deadlocking the GTK main thread
			var manager = _webViewManager;
			_webViewManager = null;
			Task.Run(async () =>
			{
				try { await manager.DisposeAsync(); }
				catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"GtkBlazorWebView: DisposeAsync failed: {ex.Message}"); }
			}).Wait(TimeSpan.FromSeconds(5));
		}
		WebKitWebView.Dispose();
	}

	private WebView CreateWebView()
	{
		var webView = WebView.New();

		// Make web view transparent for Blazor styling
		webView.SetBackgroundColor(new Gdk.RGBA { Red = 0, Blue = 0, Green = 0, Alpha = 0 });

		// Configure settings
		var settings = webView.GetSettings();
		settings.JavascriptCanAccessClipboard = true;
		settings.EnableBackForwardNavigationGestures = false;
		webView.SetSettings(settings);

		// Handle JS→.NET messages
		_userContentManager = webView.GetUserContentManager();
		GtkWebViewSignals.ScriptMessageReceived.Connect(
			_userContentManager,
			HandleScriptMessage,
			after: false,
			detail: InteropName);
		_userContentManager.RegisterScriptMessageHandler(InteropName, null);

		// Inject Blazor initialization script
		_userContentManager.AddScript(
			UserScript.New(
				BlazorInitScript,
				injectedFrames: UserContentInjectedFrames.AllFrames,
				injectionTime: UserScriptInjectionTime.End,
				allowList: null,
				blockList: null));

		// Register app:// scheme for Blazor static content
		webView.WebContext?.RegisterUriScheme(Scheme, HandleUriScheme);
		GtkWebViewSignals.DecidePolicy.Connect(webView, HandleDecidePolicy, after: false);

		return webView;
	}

	private bool HandleDecidePolicy(WebView sender, GtkWebViewSignals.DecidePolicyArgs args)
	{
		using var signalArgs = args;
		if (args.DecisionType is not (PolicyDecisionType.NavigationAction or PolicyDecisionType.NewWindowAction))
			return false;

		using var decision = args.Decision;
		try
		{
			if (_disposed)
			{
				decision.Ignore();
				return true;
			}

			if (decision is not NavigationPolicyDecision navigation)
			{
				decision.Ignore();
				return true;
			}

			using var action = navigation.GetNavigationAction();
			// Only intercept link clicks. NavigationAction also covers automatic iframe
			// loads, reloads and scripted navigations; NewWindowAction also covers
			// window.open and targeted form submissions, which must not launch apps.
			if (action.GetNavigationType() != WebKit.NavigationType.LinkClicked)
				return false;

			using var request = action.GetRequest();
			if (!Uri.TryCreate(request.GetUri(), UriKind.Absolute, out var uri))
				throw new InvalidOperationException("WebKit supplied an invalid navigation URI.");

			var webOnlyScheme = uri.Scheme is "blob" or "data";
			if (args.DecisionType == PolicyDecisionType.NewWindowAction && webOnlyScheme)
				return false;

			// MAUI opens new-window links externally without raising UrlLoading.
			var strategy = UrlLoadingStrategy.OpenExternally;
			if (args.DecisionType == PolicyDecisionType.NavigationAction)
				strategy = GetUrlLoadingStrategy(uri, webOnlyScheme);

			if (strategy == UrlLoadingStrategy.OpenInWebView)
			{
				decision.Use();
			}
			else
			{
				// Cancel before launching, including when no desktop URI handler exists.
				decision.Ignore();
				if (strategy == UrlLoadingStrategy.OpenExternally && !OpenExternalUri(uri))
					LogNavigationError(new InvalidOperationException($"No application could open '{uri}'."), uri.ToString());
			}
		}
		catch (Exception ex)
		{
			decision.Ignore();
			LogNavigationError(ex, "WebKit navigation");
		}
		return true;
	}

	private UrlLoadingStrategy GetUrlLoadingStrategy(Uri uri, bool webOnlyScheme)
	{
		var (factory, error) = UrlLoadingArgsFactory.Value;
		if (factory is null)
		{
			// Without MAUI's factory UrlLoading cannot be raised; apply MAUI's default policy.
			if (Interlocked.Exchange(ref _urlLoadingFactoryErrorLogged, 1) == 0)
				LogNavigationError(error!, "UrlLoading callback unavailable");
			return webOnlyScheme || AppOriginUri.IsBaseOf(uri)
				? UrlLoadingStrategy.OpenInWebView
				: UrlLoadingStrategy.OpenExternally;
		}

		var callbackArgs = factory(uri, AppOriginUri);
		if (webOnlyScheme)
			callbackArgs.UrlLoadingStrategy = UrlLoadingStrategy.OpenInWebView;
		UrlLoading?.Invoke(callbackArgs);
		return callbackArgs.UrlLoadingStrategy;
	}

	private void LogNavigationError(Exception exception, string uri)
	{
		_serviceProvider.GetService<ILogger<GtkBlazorWebView>>()?
			.LogError(exception, "GTK Blazor navigation failed for {Uri}.", uri);
		System.Diagnostics.Trace.TraceError($"GTK Blazor navigation failed for {uri}: {exception}");
	}

	private void HandleScriptMessage(
		UserContentManager ucm,
		GtkWebViewSignals.ScriptMessageArgs args)
	{
		using var signalArgs = args;
		// The message JSCValue is only valid while its JavaScript context lives. Release GirCore's
		// wrapper here, on the GTK thread, instead of leaving it to a finalizer whose queued
		// toggle-ref removal can run after navigation has destroyed that context.
		using var result = args.Value;
		_webViewManager?.MessageReceivedInternal(AppOriginUri, result.ToString());
	}

	private void HandleUriScheme(URISchemeRequest request)
	{
		if (request.GetScheme() != Scheme)
		{
			FinishUriSchemeRequest(request, 400, "Bad Request", "Unsupported URI scheme.");
			return;
		}

		if (_webViewManager == null)
		{
			FinishUriSchemeRequest(request, 503, "Service Unavailable", "Blazor WebView is not ready yet.");
			return;
		}

		string uri = UriHelpers.RemoveQueryAndFragment(request.GetUri());
		bool allowFallbackOnHostPage = !System.IO.Path.HasExtension(uri);

		if (_webViewManager.TryGetResponseContentInternal(
			uri,
			allowFallbackOnHostPage,
			out int statusCode,
			out string statusMessage,
			out Stream content,
			out IDictionary<string, string> headers))
		{
			using var ms = new MemoryStream();
			content.CopyTo(ms);
			content.Dispose();

			var contentType = headers.TryGetValue("Content-Type", out var ct) ? ct : "application/octet-stream";
			using var bytes = GLib.Bytes.New(ms.GetBuffer().AsSpan(0, (int)ms.Length));
			using var inputStream = Gio.MemoryInputStream.NewFromBytes(bytes);

			using var response = URISchemeResponse.New(inputStream, ms.Length);
			response.SetContentType(contentType);
			response.SetStatus((uint)statusCode, statusMessage);
			request.FinishWithResponse(response);
			return;
		}

		FinishUriSchemeRequest(request, 404, "Not Found", $"No Blazor content was found for '{uri}'.");
	}

	private void StartWebViewCoreIfPossible()
	{
		if (HostPage == null || _webViewManager != null)
			return;

		string contentRootDir = System.IO.Path.GetDirectoryName(HostPage!) ?? string.Empty;
		string hostPageRelativePath = System.IO.Path.GetRelativePath(contentRootDir, HostPage!);

		var fileProvider = CreateFileProvider(contentRootDir);

		_webViewManager = new GtkWebViewManager(
			AppOriginUri,
			this,
			_serviceProvider,
			fileProvider,
			RootComponents.JSComponents,
			contentRootDir,
			hostPageRelativePath);

		SynchronizeRootComponents(navigate: true);
	}

	private void OnRootComponentsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs eventArgs)
		=> SynchronizeRootComponents();

	internal void SetRootComponents(IEnumerable<RootComponent> components)
	{
		RootComponents.CollectionChanged -= OnRootComponentsCollectionChanged;
		try
		{
			RootComponents.Clear();
			foreach (var component in components)
				RootComponents.Add(component);
		}
		finally
		{
			RootComponents.CollectionChanged += OnRootComponentsCollectionChanged;
		}
		SynchronizeRootComponents();
	}

	private async void SynchronizeRootComponents(bool navigate = false)
	{
		var manager = _webViewManager;
		if (manager == null || _disposed)
			return;

		Volatile.Write(ref _desiredRootComponents, RootComponents.ToArray());
		try
		{
			await manager.Dispatcher.InvokeAsync(async () =>
			{
				await _rootComponentReconciler.SynchronizeAsync(
					() => _disposed ? [] : Volatile.Read(ref _desiredRootComponents),
					item => item.AddToWebViewManagerAsync(manager),
					item => item.RemoveFromWebViewManagerAsync(manager));
				if (navigate && !_disposed)
					manager.Navigate(StartPath);
			});
		}
		catch (Exception ex)
		{
			_serviceProvider.GetService<ILogger<GtkBlazorWebView>>()?
				.LogError(ex, "GTK Blazor root component synchronization failed.");
			System.Diagnostics.Trace.TraceError($"GTK Blazor root component synchronization failed: {ex}");
		}
	}

	internal static IFileProvider CreateFileProvider(string contentRootDir)
	{
		string contentRoot = System.IO.Path.GetDirectoryName(Assembly.GetEntryAssembly()!.Location)!;
		string bundleRootDir = System.IO.Path.Combine(contentRoot, contentRootDir);

		if (Directory.Exists(bundleRootDir))
			return new PhysicalFileProvider(bundleRootDir);

		return new NullFileProvider();
	}

#if NET11_0_OR_GREATER
	internal Task<bool> TryDispatchAsync(Action<IServiceProvider> workItem)
	{
		ArgumentNullException.ThrowIfNull(workItem);
		return _webViewManager?.TryDispatchAsync(workItem) ?? Task.FromResult(false);
	}
#endif

	private static void FinishUriSchemeRequest(URISchemeRequest request, uint statusCode, string statusText, string message)
	{
		var body = Encoding.UTF8.GetBytes($"<html><body><h1>{statusCode} {statusText}</h1><p>{message}</p></body></html>");
		using var bytes = GLib.Bytes.New(body);
		using var stream = Gio.MemoryInputStream.NewFromBytes(bytes);
		using var response = URISchemeResponse.New(stream, body.Length);
		response.SetContentType("text/html; charset=utf-8");
		response.SetStatus(statusCode, statusText);
		request.FinishWithResponse(response);
	}
}
