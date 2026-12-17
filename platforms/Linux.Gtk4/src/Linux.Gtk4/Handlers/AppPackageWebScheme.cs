namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

internal static class AppPackageWebScheme
{
	static bool _registered;

	internal static void Register(WebKit.WebContext context)
	{
		// WebView.New uses the process-wide default context; the scheme is registered once on it.
		if (_registered)
			return;

		context.RegisterUriScheme("maui-app", Serve);
		_registered = true;
	}

	static void Serve(WebKit.URISchemeRequest request)
	{
		try
		{
			var uri = new Uri(request.GetUri());
			var file = uri.Host == "package" && uri.AbsolutePath.StartsWith('/')
				? AppPackageFiles.Find(Uri.UnescapeDataString(uri.AbsolutePath[1..]))
				: null;
			if (file != null && File.Exists(file))
			{
				var data = File.ReadAllBytes(file);
				var type = Gio.Functions.ContentTypeGuess(file, data, out _);
				var mime = Gio.Functions.ContentTypeGetMimeType(type);
				using var bytes = GLib.Bytes.New(data.Length == 0 ? [0] : data);
				using var stream = Gio.MemoryInputStream.NewFromBytes(bytes);
				request.Finish(stream, data.Length, mime);
				return;
			}
		}
		catch (Exception) { } // Exceptions cannot escape a native WebKit callback.

		using var error = GLib.Error.NewLiteral(
			GLib.Functions.QuarkFromString("maui-app-package"), 1, "File not found in app package");
		request.FinishError(error);
	}
}
