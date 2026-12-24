using AppKit;
using Foundation;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>
/// Localized native menu and toolbar strings. The app's MauiMenuBar.strings table overrides
/// the backend's MauiMenuBar.bundle translations.
/// </summary>
internal static class MenuStrings
{
    static readonly Lazy<NSBundle> _resources = new(() =>
    {
        var path = NSBundle.MainBundle.PathForResource("MauiMenuBar", "bundle")
            ?? throw new InvalidOperationException("The MauiMenuBar.bundle localization resources are missing.");
        return NSBundle.FromPath(path)
            ?? throw new InvalidOperationException($"Cannot load menu localization bundle '{path}'.");
    });

    internal static string Get(string key) =>
        NSBundle.MainBundle.GetLocalizedString(key,
            _resources.Value.GetLocalizedString(key, key, "MenuBar"), "MauiMenuBar");
}
