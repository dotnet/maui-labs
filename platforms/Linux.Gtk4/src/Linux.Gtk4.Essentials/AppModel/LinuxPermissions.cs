#if NET11_0_OR_GREATER
using Microsoft.Maui.ApplicationModel;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.AppModel;

internal sealed class LinuxPermissions : IPermissions
{
	static readonly HashSet<Type> Ungated =
	[
		typeof(Permissions.Battery), typeof(Permissions.Flashlight), typeof(Permissions.LaunchApp),
		typeof(Permissions.Vibrate)
	];

	static readonly HashSet<Type> Mediated =
	[
		typeof(Permissions.Bluetooth), typeof(Permissions.CalendarRead), typeof(Permissions.CalendarWrite),
		typeof(Permissions.Camera), typeof(Permissions.ContactsRead), typeof(Permissions.ContactsWrite),
		typeof(Permissions.LocationWhenInUse), typeof(Permissions.LocationAlways), typeof(Permissions.Maps),
		typeof(Permissions.Media), typeof(Permissions.Microphone), typeof(Permissions.NearbyWifiDevices),
		typeof(Permissions.NetworkState), typeof(Permissions.Phone), typeof(Permissions.Photos),
		typeof(Permissions.PhotosAddOnly), typeof(Permissions.PostNotifications), typeof(Permissions.Reminders),
		typeof(Permissions.Sensors), typeof(Permissions.Sms), typeof(Permissions.Speech),
		typeof(Permissions.StorageRead), typeof(Permissions.StorageWrite)
	];

	public Task<PermissionStatus> CheckStatusAsync<TPermission>() where TPermission : Permissions.BasePermission, new()
	{
		var type = typeof(TPermission);
		if (Ungated.Contains(type))
			return Task.FromResult(PermissionStatus.Granted);
		if (Mediated.Contains(type))
			return Task.FromResult(PermissionStatus.Unknown);
		return new TPermission().CheckStatusAsync();
	}

	public Task<PermissionStatus> RequestAsync<TPermission>() where TPermission : Permissions.BasePermission, new()
	{
		var type = typeof(TPermission);
		if (Ungated.Contains(type))
			return Task.FromResult(PermissionStatus.Granted);
		if (Mediated.Contains(type))
			return Task.FromResult(PermissionStatus.Unknown);
		return new TPermission().RequestAsync();
	}

	public bool ShouldShowRationale<TPermission>() where TPermission : Permissions.BasePermission, new() =>
		Ungated.Contains(typeof(TPermission)) || Mediated.Contains(typeof(TPermission))
			? false
			: new TPermission().ShouldShowRationale();
}
#endif
