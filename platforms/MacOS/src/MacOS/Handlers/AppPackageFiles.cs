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

    // The writable APFS Data volume, which /Users, /Library, /private and other firmlinks lead into. realpath keeps a path
    // spelled through it, so the same folder has two canonical names.
    const string DataVolume = "/System/Volumes/Data";

    /// <summary>
    /// The path with symbolic links resolved, or null when it does not exist. A path on the Data volume that a firmlink
    /// leads to is spelled through the firmlink, as /Users/... rather than /System/Volumes/Data/Users/..., so containment
    /// checks see one name. Only the same file system object is renamed: some folders exist on both volumes.
    /// </summary>
    internal static string? Canonical(string? path)
    {
        var resolved = RealPathOrNull(path);
        if (resolved == null || !resolved.StartsWith(DataVolume + "/", StringComparison.Ordinal))
            return resolved;

        var firmlinked = resolved[DataVolume.Length..];
        return RealPathOrNull(firmlinked) == firmlinked && SameItem(resolved, firmlinked) ? firmlinked : resolved;
    }

    static bool SameItem(string first, string second)
    {
        var a = NSFileManager.DefaultManager.GetAttributes(first, out _);
        var b = NSFileManager.DefaultManager.GetAttributes(second, out _);
        return a?.SystemNumber is { } device && a.SystemFileNumber is { } item &&
            device == b?.SystemNumber && item == b.SystemFileNumber;
    }

    static string? RealPathOrNull(string? path)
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

    /// <summary>Whether a canonical path is the root itself or below it.</summary>
    internal static bool IsInside(string canonicalPath, string? canonicalRoot)
    {
        if (canonicalRoot == null)
            return false;

        var root = canonicalRoot.TrimEnd('/');
        return canonicalPath.TrimEnd('/') == root || canonicalPath.StartsWith(root + "/", StringComparison.Ordinal);
    }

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
        return suffix.Length == 0 ? url : NSUrl.FromString(url.AbsoluteString + EncodeSuffix(suffix));
    }

    /// <summary>
    /// Percent-encodes what a URL's query and fragment cannot hold as is, such as spaces, while keeping existing escapes,
    /// so "?q=a b" loads like "?q=a%20b" instead of failing to form a URL.
    /// </summary>
    internal static string EncodeSuffix(string suffix)
    {
        const string Allowed = "-._~!$&'()*+,;=:@/?";
        var fragmentStart = suffix.IndexOf('#');
        var builder = new System.Text.StringBuilder(suffix.Length);
        for (var i = 0; i < suffix.Length; i++)
        {
            var c = suffix[i];
            // The leading '?' or '#', and the '#' that starts the fragment, are delimiters.
            if (i == 0 || i == fragmentStart)
            {
                builder.Append(c);
            }
            else if (c == '%' && i + 2 < suffix.Length && Uri.IsHexDigit(suffix[i + 1]) && Uri.IsHexDigit(suffix[i + 2]))
            {
                builder.Append(suffix, i, 3);
                i += 2;
            }
            else if (char.IsAsciiLetterOrDigit(c) || Allowed.Contains(c))
            {
                builder.Append(c);
            }
            else
            {
                var length = char.IsSurrogatePair(suffix, i) ? 2 : 1;
                foreach (var b in System.Text.Encoding.UTF8.GetBytes(suffix.Substring(i, length)))
                    builder.Append('%').Append(b.ToString("X2"));
                i += length - 1;
            }
        }

        return builder.ToString();
    }
}
