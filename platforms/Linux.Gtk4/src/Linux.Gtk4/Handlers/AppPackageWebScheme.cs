namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

internal static class AppPackageWebScheme
{
	const string RegistrationKey = "microsoft-maui-linux-gtk4-package-scheme";

	internal static void Register(WebKit.WebContext context)
	{
		// Native object data follows the WebContext lifetime, unlike a process-wide registration flag.
		if (context.GetData(RegistrationKey) != IntPtr.Zero)
			return;

		context.RegisterUriScheme("maui-app", Serve);
		context.GetSecurityManager().RegisterUriSchemeAsDisplayIsolated("maui-app");
		context.SetData(RegistrationKey, new IntPtr(1));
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
		var mime = MimeFor(file, static name =>
			Gio.Functions.ContentTypeGetMimeType(Gio.Functions.ContentTypeGuess(name, [], out _)));
		using var nativeFile = Gio.FileHelper.NewForPath(file);
		return (nativeFile.Read(null), length, mime);
	}

	internal static string MimeFor(string file, Func<string, string?> guess) =>
		Path.GetExtension(file).ToLowerInvariant() switch
		{
			".htm" or ".html" => "text/html",
			".css" => "text/css",
			".js" or ".mjs" => "text/javascript",
			".json" or ".map" => "application/json",
			".webmanifest" => "application/manifest+json",
			".wasm" => "application/wasm",
			".svg" => "image/svg+xml",
			".png" => "image/png",
			".jpg" or ".jpeg" => "image/jpeg",
			".gif" => "image/gif",
			".webp" => "image/webp",
			".avif" => "image/avif",
			".ico" => "image/x-icon",
			".woff" => "font/woff",
			".woff2" => "font/woff2",
			".ttf" => "font/ttf",
			".otf" => "font/otf",
			".txt" => "text/plain",
			_ => guess(file) ?? "application/octet-stream",
		};
}
