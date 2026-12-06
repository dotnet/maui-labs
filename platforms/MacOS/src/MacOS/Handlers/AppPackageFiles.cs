using System.Runtime.InteropServices;
using Foundation;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// Resolves paths against the app bundle's Resources folder, where MauiAsset files are packaged. A path only resolves to
/// a file or folder that exists there once symbolic links and ".." are resolved, so it can never leave the folder.
/// </summary>
static class AppPackageFiles
{
    [DllImport("/usr/lib/libSystem.dylib", EntryPoint = "realpath")]
    static extern IntPtr RealPath(string path, IntPtr resolved);

    [DllImport("/usr/lib/libSystem.dylib", EntryPoint = "free")]
    static extern void Free(IntPtr pointer);

    internal static string? Root => Canonical(NSBundle.MainBundle.ResourcePath);

    /// <summary>The path with symbolic links resolved, or null when it does not exist.</summary>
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

    internal static bool IsInside(string canonicalPath, string? canonicalRoot) =>
        canonicalRoot != null && canonicalPath.StartsWith(canonicalRoot.TrimEnd('/') + "/", StringComparison.Ordinal);

    /// <summary>Finds an existing file or folder of the package from a relative path (already percent-decoded).</summary>
    internal static string? Find(string relativePath)
    {
        var root = Root;
        if (root == null || string.IsNullOrEmpty(relativePath) || Path.IsPathRooted(relativePath))
            return null;

        var found = Canonical(Path.Combine(root, relativePath.Replace('\\', '/')));
        return found != null && IsInside(found, root) ? found : null;
    }

    /// <summary>Splits a relative URL into its path and its query and fragment, which stay percent-encoded.</summary>
    internal static (string Path, string Suffix) Split(string url)
    {
        var index = url.IndexOfAny(['?', '#']);
        return index < 0 ? (url, string.Empty) : (url[..index], url[index..]);
    }

    /// <summary>A file URL for a canonical path, keeping the query and fragment.</summary>
    internal static NSUrl? FileUrl(string canonicalPath, string suffix)
    {
        var url = new NSUrl(canonicalPath, Directory.Exists(canonicalPath));
        return suffix.Length == 0 ? url : NSUrl.FromString(url.AbsoluteString + suffix);
    }
}
