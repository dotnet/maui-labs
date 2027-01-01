using Microsoft.Maui.Devices;
using Windows.Security.ExchangeActiveSyncProvisioning;
using Windows.System.Profile;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

public sealed class UWPDeviceInfo : IDeviceInfo
{
    readonly Lazy<EasClientDeviceInformation> _device = new(() => new EasClientDeviceInformation());

    public string Model => _device.Value.SystemProductName;
    public string Manufacturer => _device.Value.SystemManufacturer;
    public string Name => _device.Value.FriendlyName;
    public string VersionString => Version.ToString();
    public Version Version => DeviceInfoValues.ParseVersion(AnalyticsInfo.VersionInfo.DeviceFamilyVersion);
    public DevicePlatform Platform => DevicePlatform.Create("UWP");
    public DeviceIdiom Idiom => DeviceInfoValues.GetIdiom(AnalyticsInfo.VersionInfo.DeviceFamily);
    public DeviceType DeviceType => DeviceInfoValues.GetDeviceType(Model);
}
