using System.Globalization;
using Microsoft.Maui.Devices;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

internal static class DeviceInfoValues
{
    public static Version ParseVersion(string value)
    {
        var version = ulong.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
        return new Version((int)(version >> 48), (int)((version >> 32) & 0xffff),
            (int)((version >> 16) & 0xffff), (int)(version & 0xffff));
    }

    public static DeviceIdiom GetIdiom(string family) => family switch
    {
        "Windows.Xbox" or "Windows.Team" => DeviceIdiom.TV,
        "Windows.Mobile" => DeviceIdiom.Phone,
        "Windows.Desktop" => DeviceIdiom.Desktop,
        _ => DeviceIdiom.Unknown,
    };

    public static DeviceType GetDeviceType(string? model) =>
        model is not null && (model.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
            || model.Equals("HMV domU", StringComparison.OrdinalIgnoreCase))
            ? DeviceType.Virtual : DeviceType.Unknown;
}
