using System.Collections.Concurrent;
using WebKit;
using WebView = WebKit.WebView;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;

/// <summary>
/// Registers the <c>app://</c> scheme once per WebKit <see cref="WebContext"/> and routes each request to the
/// <see cref="GtkBlazorWebView"/> that issued it. WebKit rejects a second registration of a scheme on a context, so
/// a registration per view would leave every later view served by the first one, or by none once it is disposed.
/// </summary>
static class BlazorUriScheme
{
	const string RegistrationKey = "microsoft-maui-linux-gtk4-blazor-scheme";

	static readonly ConcurrentDictionary<IntPtr, WeakReference<GtkBlazorWebView>> Views = new();

	// Kept in a field: WebKit holds only a native callback that the runtime would otherwise be free to collect.
	static readonly URISchemeRequestCallback ServeCallback = Serve;

	internal static void Register(string scheme, WebView webView, GtkBlazorWebView view)
	{
		Views[webView.Handle.DangerousGetHandle()] = new WeakReference<GtkBlazorWebView>(view);

		var context = webView.GetContext();
		// Native object data follows the WebContext lifetime, unlike a process-wide registration flag.
		if (context.GetData(RegistrationKey) != IntPtr.Zero)
			return;

		context.RegisterUriScheme(scheme, ServeCallback);
		context.SetData(RegistrationKey, new IntPtr(1));
	}

	internal static void Unregister(WebView webView) =>
		Views.TryRemove(webView.Handle.DangerousGetHandle(), out _);

	static void Serve(URISchemeRequest request)
	{
		GtkBlazorWebView? view = null;
		try
		{
			var webView = request.GetWebView();
			if (webView != null && Views.TryGetValue(webView.Handle.DangerousGetHandle(), out var reference))
				reference.TryGetTarget(out view);
		}
		catch (Exception) { } // Exceptions cannot escape a native WebKit callback.

		if (view != null)
			view.HandleUriScheme(request);
		else
			GtkBlazorWebView.FinishUriSchemeRequest(request, 503, "Service Unavailable", "Blazor WebView is not ready yet.");
	}
}
