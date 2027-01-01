using System.Globalization;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Platforms.Windows.UWP.Essentials;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class EssentialsValuesTests
{
    [Fact]
    public void DeviceVersion_DecodesPackedWindowsVersion()
    {
        var packed = (10UL << 48) | (26100UL << 16) | 1234;
        Assert.Equal(new Version(10, 0, 26100, 1234), DeviceInfoValues.ParseVersion(packed.ToString(CultureInfo.InvariantCulture)));
        Assert.Throws<FormatException>(() => DeviceInfoValues.ParseVersion("not a version"));
    }

    [Fact]
    public void DeviceFamily_MapsXboxAndUnknownDevices()
    {
        Assert.Equal(DeviceIdiom.TV, DeviceInfoValues.GetIdiom("Windows.Xbox"));
        Assert.Equal(DeviceIdiom.Desktop, DeviceInfoValues.GetIdiom("Windows.Desktop"));
        Assert.Equal(DeviceIdiom.Unknown, DeviceInfoValues.GetIdiom("Windows.Unrecognized"));
        Assert.Equal(DeviceType.Virtual, DeviceInfoValues.GetDeviceType("Virtual Machine"));
        Assert.Equal(DeviceType.Unknown, DeviceInfoValues.GetDeviceType("Device"));
    }

    [Fact]
    public void Preferences_DateValuesRoundTripWithKindAndOffset()
    {
        var date = new DateTime(2024, 5, 6, 12, 30, 45, DateTimeKind.Utc).AddTicks(123);
        var offset = new DateTimeOffset(2024, 5, 6, 12, 30, 45, TimeSpan.FromHours(5.5)).AddTicks(123);
        var decoded = PreferenceValues.Decode<DateTime>(PreferenceValues.Encode(date));
        Assert.Equal(date, decoded);
        Assert.Equal(DateTimeKind.Utc, decoded.Kind);
        Assert.Equal(offset, PreferenceValues.Decode<DateTimeOffset>(PreferenceValues.Encode(offset)));
        Assert.Equal(offset.Offset, PreferenceValues.Decode<DateTimeOffset>(PreferenceValues.Encode(offset)).Offset);
    }

    [Fact]
    public void Preferences_UnsupportedTypesAndMismatchedValuesFail()
    {
        PreferenceValues.CheckType<string>();
        PreferenceValues.CheckType<DateTimeOffset>();
        Assert.Throws<NotSupportedException>(() => PreferenceValues.CheckType<Guid>());
        Assert.Throws<InvalidCastException>(() => PreferenceValues.Decode<int>("not an integer"));
    }
}
