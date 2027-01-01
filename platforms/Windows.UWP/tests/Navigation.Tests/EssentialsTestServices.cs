using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

public class UWPAppInfo : IAppInfo
{
    public string PackageName => "test";
    public string Name => "test";
    public string VersionString => "1.0";
    public Version Version => new(1, 0);
    public string BuildString => "0";
    public LayoutDirection RequestedLayoutDirection => LayoutDirection.LeftToRight;
    public AppTheme RequestedTheme => AppTheme.Unspecified;
    public AppPackagingModel PackagingModel => AppPackagingModel.Packaged;
    public void ShowSettingsUI() => throw new NotSupportedException();
}

public class UWPDeviceInfo : IDeviceInfo
{
    public string Model => "test";
    public string Manufacturer => "test";
    public string Name => "test";
    public string VersionString => "1.0";
    public Version Version => new(1, 0);
    public DevicePlatform Platform => DevicePlatform.Create("UWP");
    public DeviceIdiom Idiom => DeviceIdiom.Unknown;
    public DeviceType DeviceType => DeviceType.Unknown;
}

public class UWPDeviceDisplay : IDeviceDisplay
{
    public bool KeepScreenOn { get; set; }
    public DisplayInfo MainDisplayInfo => default;
    public event EventHandler<DisplayInfoChangedEventArgs>? MainDisplayInfoChanged { add { } remove { } }
}

public class UWPFileSystem : IFileSystem
{
    public string CacheDirectory => "cache";
    public string AppDataDirectory => "data";
    public Task<Stream> OpenAppPackageFileAsync(string filename) => throw new NotSupportedException();
    public Task<bool> AppPackageFileExistsAsync(string filename) => throw new NotSupportedException();
}

public class UWPPreferences : IPreferences
{
    public bool ContainsKey(string key, string? sharedName = null) => false;
    public void Remove(string key, string? sharedName = null) { }
    public void Clear(string? sharedName = null) { }
    public void Set<T>(string key, T value, string? sharedName = null) { }
    public T Get<T>(string key, T defaultValue, string? sharedName = null) => defaultValue;
}
