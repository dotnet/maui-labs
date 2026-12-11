namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>
/// Options for the AppKit <c>WebView</c>, configured with
/// <c>MauiAppBuilder.ConfigureMacOSWebView</c>. They are fixed once the app is built.
/// </summary>
/// <remarks>
/// A <c>WebView</c> always loads files from the app package. Each directory added here also lets an absolute <c>file:</c>
/// URL to a file inside it load, with read access to that whole directory: the page can load every file in it (style
/// sheets, images, scripts, linked pages). Add a directory that only holds content the app trusts, such as
/// <c>Path.Combine(FileSystem.CacheDirectory, "MyApp", "web")</c>.
/// </remarks>
public sealed partial class MacOSWebViewOptions
{
    readonly List<string> _readAccessDirectories = [];
    readonly Func<string, string?> _canonicalize;
    readonly Func<IEnumerable<string>> _protectedDirectories;
    bool _frozen;

    /// <summary>Creates options that allow only the app package.</summary>
    public MacOSWebViewOptions()
        : this(DefaultCanonicalize, DefaultProtectedDirectories)
    {
    }

    internal MacOSWebViewOptions(Func<string, string?> canonicalize, Func<IEnumerable<string>> protectedDirectories)
    {
        _canonicalize = canonicalize;
        _protectedDirectories = protectedDirectories;
        ReadAccessDirectories = _readAccessDirectories.AsReadOnly();
    }

    /// <summary>The directories, besides the app package, that a <c>WebView</c> may load <c>file:</c> URLs from.</summary>
    public IReadOnlyList<string> ReadAccessDirectories { get; }

    /// <summary>
    /// Lets a <c>WebView</c> load an absolute <c>file:</c> URL to a file inside <paramref name="directory"/>, giving the
    /// page read access to the whole directory. The directory does not need to exist yet.
    /// </summary>
    /// <param name="directory">An absolute path to a directory the app owns.</param>
    /// <returns>These options, for chaining.</returns>
    /// <exception cref="ArgumentException">
    /// The path is not absolute, or the directory is the file system root, <c>/Applications</c>, <c>/Library</c>,
    /// <c>/Users/Shared</c>, <c>/Volumes</c>, the home folder, the user's Library, Caches or Application Support folder, a
    /// temporary folder, or a folder that contains one of them. Those folders hold other apps' or the user's files; use a
    /// folder of your own inside them instead.
    /// </exception>
    /// <exception cref="InvalidOperationException">The app has already been built.</exception>
    public MacOSWebViewOptions AddReadAccessDirectory(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (_frozen)
            throw new InvalidOperationException("WebView read access directories can only be added while the app is being built.");

        var full = FullPath(directory)
            ?? throw new ArgumentException($"The WebView read access directory '{directory}' must be an absolute path.", nameof(directory));
        var broad = FindProtectedDirectory(Resolve(full));
        if (broad != null)
            throw new ArgumentException(
                $"The WebView read access directory '{directory}' would expose '{broad}', which holds files that are not the app's. " +
                "Add a directory of the app's own inside it, such as Path.Combine(FileSystem.CacheDirectory, \"MyApp\", \"web\").",
                nameof(directory));

        if (!_readAccessDirectories.Contains(full, StringComparer.Ordinal))
            _readAccessDirectories.Add(full);
        return this;
    }

    internal void Freeze() => _frozen = true;

    /// <summary>Folders on every Mac that hold other apps' or users' files, besides the current user's own folders.</summary>
    internal static readonly string[] SharedDirectories =
        ["/", "/Applications", "/Library", "/Users/Shared", "/Volumes", "/System/Volumes/Data", "/tmp"];

    /// <summary>
    /// The directory a canonical file path may be loaded with, resolving each directory again, so a symbolic link that
    /// now points somewhere else is followed and checked: the most specific existing directory that contains the file and
    /// is still not a protected folder, or null.
    /// </summary>
    internal string? FindReadAccessDirectory(string canonicalPath)
    {
        string? best = null;
        foreach (var directory in _readAccessDirectories)
        {
            var root = _canonicalize(directory);
            if (root == null || !Directory.Exists(root) || FindProtectedDirectory(root) != null)
                continue;
            if (IsInside(canonicalPath, root) && (best == null || root.Length > best.Length))
                best = root;
        }

        return best;
    }

    /// <summary>The protected folder that a resolved directory is, or contains, or null.</summary>
    string? FindProtectedDirectory(string directory)
    {
        foreach (var protectedDirectory in _protectedDirectories())
        {
            if (string.IsNullOrEmpty(protectedDirectory))
                continue;
            // Resolved like the candidate, so a protected folder that does not exist yet under a linked parent still matches.
            var resolved = FullPath(protectedDirectory) is { } full ? Resolve(full) : null;
            foreach (var form in new[] { protectedDirectory, resolved })
            {
                // APFS is usually case-insensitive, so the check ignores case to err on the side of rejecting.
                if (form != null && IsInside(form, directory, StringComparison.OrdinalIgnoreCase))
                    return protectedDirectory;
            }
        }

        return null;
    }

    /// <summary>
    /// A full path with its existing part resolved: the deepest existing ancestor is canonicalized (following symbolic
    /// links) and the rest appended, so a directory that does not exist yet is checked where it will be created.
    /// </summary>
    string Resolve(string fullPath)
    {
        var missing = new Stack<string>();
        var current = fullPath;
        while (true)
        {
            var canonical = _canonicalize(current);
            if (canonical != null)
            {
                while (missing.Count > 0)
                    canonical = Path.Combine(canonical, missing.Pop());
                return canonical;
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || parent == current)
                return fullPath;
            missing.Push(Path.GetFileName(current));
            current = parent;
        }
    }

    static string? FullPath(string path)
    {
        if (path.Length == 0 || path.Contains('\0') || !path.StartsWith('/'))
            return null;

        var full = Path.GetFullPath(path);
        return full.Length > 1 ? full.TrimEnd('/') : full;
    }

    /// <summary>Whether a path is the root itself or below it; the root "/" contains every absolute path.</summary>
    internal static bool IsInside(string path, string root, StringComparison comparison = StringComparison.Ordinal)
    {
        var trimmedRoot = root.TrimEnd('/');
        if (trimmedRoot.Length == 0)
            return path.StartsWith('/');

        var trimmedPath = path.TrimEnd('/');
        return string.Equals(trimmedPath, trimmedRoot, comparison) || trimmedPath.StartsWith(trimmedRoot + "/", comparison);
    }

    private static partial string? DefaultCanonicalize(string path);

    private static partial IEnumerable<string> DefaultProtectedDirectories();
}
