using Foundation;
using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

public sealed partial class MacOSWebViewOptions
{
    private static partial string? DefaultCanonicalize(string path) => AppPackageFiles.Canonical(path);

    // Folders shared with other apps or holding the user's files. Outside the App Sandbox the Library, Caches and
    // Application Support folders are the user's own, which FileSystem.AppDataDirectory and CacheDirectory return.
    private static partial IEnumerable<string> DefaultProtectedDirectories()
    {
        yield return "/";
        // Reached as / through firmlinks; protected so a folder above it, such as /System, is refused too.
        yield return "/System/Volumes/Data";
        if (NSFileManager.HomeDirectory is { Length: > 0 } home)
            yield return home;
        yield return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var directory in new[]
        {
            NSSearchPathDirectory.LibraryDirectory,
            NSSearchPathDirectory.CachesDirectory,
            NSSearchPathDirectory.ApplicationSupportDirectory,
        })
        {
            foreach (var path in NSSearchPath.GetDirectories(directory, NSSearchPathDomain.User))
                yield return path;
        }

        yield return Path.GetTempPath();
        if (NSFileManager.TemporaryDirectory is { Length: > 0 } temporary)
            yield return temporary;
        yield return "/tmp";
    }
}
