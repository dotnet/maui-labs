#if NET11_0_OR_GREATER
using Microsoft.Maui.ApplicationModel;

namespace Microsoft.Maui.Platforms.MacOS.Essentials;

internal enum NativePermission
{
    LocationWhenInUse, LocationAlways, Camera, Microphone, Photos, PhotosAddOnly, Contacts, CalendarRead, CalendarWrite, Reminders, Notifications
}

internal interface IMacOSNativePermissions
{
    Task<PermissionStatus> CheckAsync(NativePermission permission);
    Task<PermissionStatus> RequestAsync(NativePermission permission);
}

internal sealed class MacOSPermissions(IMacOSNativePermissions native) : IPermissions
{
    static readonly HashSet<Type> Ungated =
    [
        typeof(Permissions.Battery), typeof(Permissions.Flashlight), typeof(Permissions.LaunchApp),
        typeof(Permissions.Maps), typeof(Permissions.NetworkState), typeof(Permissions.Vibrate)
    ];

    static readonly HashSet<Type> Unavailable =
    [
        typeof(Permissions.Bluetooth), typeof(Permissions.Media), typeof(Permissions.NearbyWifiDevices),
        typeof(Permissions.Phone), typeof(Permissions.Sensors), typeof(Permissions.Sms),
        typeof(Permissions.Speech), typeof(Permissions.StorageRead), typeof(Permissions.StorageWrite)
    ];

    static NativePermission? GetNative(Type type) =>
        type == typeof(Permissions.LocationWhenInUse) ? NativePermission.LocationWhenInUse :
        type == typeof(Permissions.LocationAlways) ? NativePermission.LocationAlways :
        type == typeof(Permissions.Camera) ? NativePermission.Camera :
        type == typeof(Permissions.Microphone) ? NativePermission.Microphone :
        type == typeof(Permissions.Photos) ? NativePermission.Photos :
        type == typeof(Permissions.PhotosAddOnly) ? NativePermission.PhotosAddOnly :
        type == typeof(Permissions.ContactsRead) || type == typeof(Permissions.ContactsWrite) ? NativePermission.Contacts :
        type == typeof(Permissions.CalendarRead) ? NativePermission.CalendarRead :
        type == typeof(Permissions.CalendarWrite) ? NativePermission.CalendarWrite :
        type == typeof(Permissions.Reminders) ? NativePermission.Reminders :
        type == typeof(Permissions.PostNotifications) ? NativePermission.Notifications : null;

    public Task<PermissionStatus> CheckStatusAsync<TPermission>() where TPermission : Permissions.BasePermission, new()
    {
        var type = typeof(TPermission);
        if (GetNative(type) is { } mapped)
            return native.CheckAsync(mapped);
        if (Ungated.Contains(type))
            return Task.FromResult(PermissionStatus.Granted);
        if (Unavailable.Contains(type))
            return Task.FromResult(PermissionStatus.Unknown);
        return new TPermission().CheckStatusAsync();
    }

    public Task<PermissionStatus> RequestAsync<TPermission>() where TPermission : Permissions.BasePermission, new()
    {
        var type = typeof(TPermission);
        if (GetNative(type) is { } mapped)
            return native.RequestAsync(mapped);
        if (Ungated.Contains(type))
            return Task.FromResult(PermissionStatus.Granted);
        if (Unavailable.Contains(type))
            return Task.FromResult(PermissionStatus.Unknown);
        return new TPermission().RequestAsync();
    }

    public bool ShouldShowRationale<TPermission>() where TPermission : Permissions.BasePermission, new()
    {
        var type = typeof(TPermission);
        return GetNative(type) is not null || Ungated.Contains(type) || Unavailable.Contains(type)
            ? false
            : new TPermission().ShouldShowRationale();
    }
}
#endif
