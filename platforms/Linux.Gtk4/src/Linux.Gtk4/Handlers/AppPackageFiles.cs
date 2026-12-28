using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Storage;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

internal static class AppPackageFiles
{
	[DllImport("libc", EntryPoint = "realpath")]
	static extern IntPtr RealPath(string path, IntPtr resolved);

	[DllImport("libc", EntryPoint = "free")]
	static extern void Free(IntPtr pointer);

	internal static string AssetRootPath => AppPackageAssets.Root;

	internal static string? Root => Canonical(AssetRootPath);

	internal static string? Canonical(string? path)
	{
		if (string.IsNullOrEmpty(path) || path.Contains('\0'))
			return null;

		var resolved = RealPath(path, IntPtr.Zero);
		if (resolved == IntPtr.Zero)
			return null;

		try
		{
			return Marshal.PtrToStringUTF8(resolved);
		}
		finally
		{
			Free(resolved);
		}
	}

	internal static bool IsInside(string? path, string? root) =>
		path != null && root != null &&
		(path == root || path.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal));

	internal static string? Find(string relativePath)
	{
		var root = Root;
		if (root == null || string.IsNullOrEmpty(relativePath) || relativePath.Contains('\0'))
			return null;

		var normalized = relativePath.Replace('\\', '/');
		if (Path.IsPathRooted(normalized))
			return null;

		var found = Canonical(Path.Combine(root, normalized));
		return IsInside(found, root) ? found : null;
	}

	internal static (string Path, string Suffix) Split(string url)
	{
		var index = url.IndexOfAny(['?', '#']);
		return index < 0 ? (url, string.Empty) : (url[..index], url[index..]);
	}

	internal static string PackageUrl(string path, string suffix = "")
	{
		var root = Root!;
		var relative = Path.GetRelativePath(root, path);
		var encoded = string.Join("/", relative.Split('/').Select(Uri.EscapeDataString));
		var location = $"maui-app://package/{(relative == "." ? "" : encoded)}";
		if (Directory.Exists(path) && !location.EndsWith('/'))
			location += "/";
		return location + EncodeSuffix(suffix);
	}

	static string EncodeSuffix(string suffix)
	{
		const string allowed = "-._~!$&'()*+,;=:@/?";
		var fragment = suffix.IndexOf('#');
		var result = new StringBuilder(suffix.Length);
		for (var i = 0; i < suffix.Length; i++)
		{
			if (i == 0 || i == fragment)
				result.Append(suffix[i]);
			else if (suffix[i] == '%' && i + 2 < suffix.Length &&
				Uri.IsHexDigit(suffix[i + 1]) && Uri.IsHexDigit(suffix[i + 2]))
			{
				result.Append(suffix, i, 3);
				i += 2;
			}
			else if (char.IsAsciiLetterOrDigit(suffix[i]) || allowed.Contains(suffix[i]))
				result.Append(suffix[i]);
			else
			{
				var length = char.IsSurrogatePair(suffix, i) ? 2 : 1;
				foreach (var b in Encoding.UTF8.GetBytes(suffix.Substring(i, length)))
					result.Append('%').Append(b.ToString("X2"));
				i += length - 1;
			}
		}
		return result.ToString();
	}
}
