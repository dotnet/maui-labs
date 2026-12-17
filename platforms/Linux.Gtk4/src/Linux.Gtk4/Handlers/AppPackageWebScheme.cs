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
		context.GetSecurityManager().RegisterUriSchemeAsDisplayIsolated("maui-app");
		_registered = true;
	}

	static void Serve(WebKit.URISchemeRequest request)
	{
		try
		{
			var origin = request.GetHttpHeaders()?.GetOne("Origin");
			if (origin != null && !string.Equals(origin, "maui-app://package", StringComparison.OrdinalIgnoreCase))
				throw new UnauthorizedAccessException("Package assets cannot be requested from another origin.");

			var uri = new Uri(request.GetUri());
			var file = uri.Host == "package" && uri.AbsolutePath.StartsWith('/')
				? AppPackageFiles.Find(Uri.UnescapeDataString(uri.AbsolutePath[1..]))
				: null;
			if (file != null && File.Exists(file))
			{
				var (stream, length, mime) = OpenFile(file);
				using (stream)
					request.Finish(stream, length, mime);
				return;
			}
		}
		catch (Exception) { } // Exceptions cannot escape a native WebKit callback.

		using var error = GLib.Error.NewLiteral(
			GLib.Functions.QuarkFromString("maui-app-package"), 1, "File not found in app package");
		request.FinishError(error);
	}

	internal static (Gio.InputStream Stream, long Length, string Mime) OpenFile(string file)
	{
		var length = new FileInfo(file).Length;
		var type = Gio.Functions.ContentTypeGuess(file, [], out _);
		var mime = Gio.Functions.ContentTypeGetMimeType(type) ?? "application/octet-stream";
		using var nativeFile = Gio.FileHelper.NewForPath(file);
		return (nativeFile.Read(null), length, mime);
	}
}
