using Microsoft.Maui.Storage;
using Windows.ApplicationModel;
using Windows.Storage;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

public sealed class UWPFileSystem : IFileSystem
{
    public string CacheDirectory => ApplicationData.Current.LocalCacheFolder.Path;
    public string AppDataDirectory => ApplicationData.Current.LocalFolder.Path;

    public Task<Stream> OpenAppPackageFileAsync(string filename) =>
        Task.FromResult<Stream>(File.OpenRead(PackagePath(filename)));

    public Task<bool> AppPackageFileExistsAsync(string filename) =>
        Task.FromResult(File.Exists(PackagePath(filename)));

    static string PackagePath(string filename)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filename);
        if (Path.IsPathRooted(filename))
            throw new ArgumentException("The package file path must be relative.", nameof(filename));
        var root = Path.GetFullPath(Package.Current.InstalledLocation.Path);
        var path = Path.GetFullPath(Path.Combine(root, filename));
        if (!path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The package file path must stay inside the app package.", nameof(filename));
        return path;
    }
}
