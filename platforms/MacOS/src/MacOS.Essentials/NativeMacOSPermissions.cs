#if NET11_0_OR_GREATER
using AVFoundation;
using AppKit;
using Contacts;
using CoreFoundation;
using CoreLocation;
using EventKit;
using Foundation;
using Microsoft.Maui.ApplicationModel;
using Photos;
using UserNotifications;
using System.Runtime.InteropServices;

namespace Microsoft.Maui.Platforms.MacOS.Essentials;

internal sealed class NativeMacOSPermissions : IMacOSNativePermissions
{
    public async Task<PermissionStatus> CheckAsync(NativePermission permission)
    {
        var entitled = HasRequiredEntitlement(permission);
        if (entitled == false)
            return PermissionStatus.Denied;
        if (entitled is null)
            return PermissionStatus.Unknown;
        return permission switch
        {
            NativePermission.LocationWhenInUse => GetLocationStatus(true),
            NativePermission.LocationAlways => GetLocationStatus(false),
            NativePermission.Camera => Convert(AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Video)),
            NativePermission.Microphone => Convert(AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Audio)),
            NativePermission.Photos => Convert(PHPhotoLibrary.GetAuthorizationStatus(PHAccessLevel.ReadWrite)),
            NativePermission.PhotosAddOnly => Convert(PHPhotoLibrary.GetAuthorizationStatus(PHAccessLevel.AddOnly)),
            NativePermission.Contacts => Convert(CNContactStore.GetAuthorizationStatus(CNEntityType.Contacts)),
            NativePermission.CalendarRead => EventStatus(EKEntityType.Event, false),
            NativePermission.CalendarWrite => EventStatus(EKEntityType.Event, true),
            NativePermission.Reminders => EventStatus(EKEntityType.Reminder, false),
            NativePermission.Notifications => Convert((await UNUserNotificationCenter.Current.GetNotificationSettingsAsync()).AuthorizationStatus),
            _ => PermissionStatus.Unknown
        };
    }

    public async Task<PermissionStatus> RequestAsync(NativePermission permission)
    {
        EnsureEntitlement(permission);
        var status = await CheckAsync(permission);
        if (status != PermissionStatus.Unknown &&
            !(permission == NativePermission.CalendarRead && status == PermissionStatus.Limited))
            return status;

        EnsureDeclared(permission);

        switch (permission)
        {
            case NativePermission.LocationWhenInUse:
            case NativePermission.LocationAlways:
                return await RequestLocationAsync(permission == NativePermission.LocationWhenInUse);
            case NativePermission.Camera:
                await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Video);
                break;
            case NativePermission.Microphone:
                await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Audio);
                break;
            case NativePermission.Photos:
                return Convert(await PHPhotoLibrary.RequestAuthorizationAsync(PHAccessLevel.ReadWrite));
            case NativePermission.PhotosAddOnly:
                return Convert(await PHPhotoLibrary.RequestAuthorizationAsync(PHAccessLevel.AddOnly));
            case NativePermission.Contacts:
                using (var store = new CNContactStore())
                    await store.RequestAccessAsync(CNEntityType.Contacts);
                break;
            case NativePermission.CalendarRead:
            case NativePermission.CalendarWrite:
            case NativePermission.Reminders:
                using (var store = new EKEventStore())
                {
                    if (OperatingSystem.IsMacOSVersionAtLeast(14))
                    {
                        if (permission == NativePermission.CalendarWrite)
                            await store.RequestWriteOnlyAccessToEventsAsync();
                        else if (permission == NativePermission.CalendarRead)
                            await store.RequestFullAccessToEventsAsync();
                        else
                            await store.RequestFullAccessToRemindersAsync();
                    }
                    else
                        await store.RequestAccessAsync(permission == NativePermission.Reminders ? EKEntityType.Reminder : EKEntityType.Event);
                }
                break;
            case NativePermission.Notifications:
                await UNUserNotificationCenter.Current.RequestAuthorizationAsync(
                    UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound | UNAuthorizationOptions.Badge);
                break;
        }

        return await CheckAsync(permission);
    }

    static void EnsureDeclared(NativePermission permission)
    {
        string? key = permission switch
        {
            NativePermission.LocationWhenInUse or NativePermission.LocationAlways => "NSLocationUsageDescription",
            NativePermission.Camera => "NSCameraUsageDescription",
            NativePermission.Microphone => "NSMicrophoneUsageDescription",
            NativePermission.Photos => "NSPhotoLibraryUsageDescription",
            NativePermission.PhotosAddOnly => "NSPhotoLibraryAddUsageDescription",
            NativePermission.Contacts => "NSContactsUsageDescription",
            NativePermission.CalendarRead => OperatingSystem.IsMacOSVersionAtLeast(14) ? "NSCalendarsFullAccessUsageDescription" : "NSCalendarsUsageDescription",
            NativePermission.CalendarWrite => OperatingSystem.IsMacOSVersionAtLeast(14) ? "NSCalendarsWriteOnlyAccessUsageDescription" : "NSCalendarsUsageDescription",
            NativePermission.Reminders => OperatingSystem.IsMacOSVersionAtLeast(14) ? "NSRemindersFullAccessUsageDescription" : "NSRemindersUsageDescription",
            _ => null
        };

        if (key is not null && NSBundle.MainBundle.ObjectForInfoDictionary(key) is not NSString { Length: > 0 })
            throw new PermissionException($"You must set `{key}` in Info.plist before requesting {permission}.");
    }

    static PermissionStatus GetLocationStatus(bool whenInUse)
    {
        using var manager = new CLLocationManager();
        return GetLocationStatus(manager, whenInUse);
    }

    static PermissionStatus GetLocationStatus(CLLocationManager manager, bool whenInUse) =>
        ConvertLocationStatus(manager.AuthorizationStatus, whenInUse, CLLocationManager.LocationServicesEnabled);

    static PermissionStatus ConvertLocationStatus(CLAuthorizationStatus status, bool whenInUse, bool enabled)
    {
        if (!enabled)
            return PermissionStatus.Disabled;
#pragma warning disable CA1422 // macOS still reports this deprecated authorization status.
        return status switch
        {
            CLAuthorizationStatus.AuthorizedAlways => PermissionStatus.Granted,
            CLAuthorizationStatus.AuthorizedWhenInUse => whenInUse ? PermissionStatus.Granted : PermissionStatus.Denied,
            CLAuthorizationStatus.Denied => PermissionStatus.Denied,
            CLAuthorizationStatus.Restricted => PermissionStatus.Restricted,
            _ => PermissionStatus.Unknown
        };
#pragma warning restore CA1422
    }

    static Task<PermissionStatus> RequestLocationAsync(bool whenInUse, CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource<PermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            PendingLocationAuthorization? pending = null;
            try
            {
                var manager = new CLLocationManager();
                EventHandler? changed = null;
                IDisposable? termination = null;
                CancellationTokenRegistration registration = default;
                pending = new PendingLocationAuthorization(
                    () => GetLocationStatus(manager, whenInUse),
                    () =>
                    {
                        manager.DidChangeAuthorization -= changed;
                        termination?.Dispose();
                        registration.Dispose();
                        manager.Dispose();
                    },
                    completion);
                changed = (_, _) => pending.StatusChanged();
                manager.DidChangeAuthorization += changed;
                termination = NSApplication.Notifications.ObserveWillTerminate((_, _) => pending.Cancel());
                registration = cancellationToken.Register(() => DispatchQueue.MainQueue.DispatchAsync(pending.Cancel));

                if (cancellationToken.IsCancellationRequested)
                    pending.Cancel();
                else
                {
                    pending.StatusChanged();
                    if (!pending.Task.IsCompleted)
                    {
                        if (whenInUse)
                            manager.RequestWhenInUseAuthorization();
                        else
                            manager.RequestAlwaysAuthorization();
                    }
                }

            }
            catch (Exception exception)
            {
                if (pending is null)
                    completion.TrySetException(exception);
                else
                    pending.Fail(exception);
            }
        });
        return completion.Task;
    }

    static PermissionStatus Convert(AVAuthorizationStatus status) => status switch
    {
        AVAuthorizationStatus.Authorized => PermissionStatus.Granted,
        AVAuthorizationStatus.Denied => PermissionStatus.Denied,
        AVAuthorizationStatus.Restricted => PermissionStatus.Restricted,
        _ => PermissionStatus.Unknown
    };

    static PermissionStatus Convert(PHAuthorizationStatus status) => status switch
    {
        PHAuthorizationStatus.Authorized => PermissionStatus.Granted,
#pragma warning disable CA1416 // Preserve the limited native value despite the binding's platform annotations.
        PHAuthorizationStatus.Limited => PermissionStatus.Limited,
#pragma warning restore CA1416
        PHAuthorizationStatus.Denied => PermissionStatus.Denied,
        PHAuthorizationStatus.Restricted => PermissionStatus.Restricted,
        _ => PermissionStatus.Unknown
    };

    static PermissionStatus Convert(CNAuthorizationStatus status) => status switch
    {
        CNAuthorizationStatus.Authorized => PermissionStatus.Granted,
#pragma warning disable CA1416 // Preserve the limited native value despite the binding's platform annotations.
        CNAuthorizationStatus.Limited => PermissionStatus.Limited,
#pragma warning restore CA1416
        CNAuthorizationStatus.Denied => PermissionStatus.Denied,
        CNAuthorizationStatus.Restricted => PermissionStatus.Restricted,
        _ => PermissionStatus.Unknown
    };

    static PermissionStatus Convert(UNAuthorizationStatus status) => status switch
    {
        UNAuthorizationStatus.Authorized or UNAuthorizationStatus.Provisional => PermissionStatus.Granted,
        UNAuthorizationStatus.Denied => PermissionStatus.Denied,
        _ => PermissionStatus.Unknown
    };

    static PermissionStatus EventStatus(EKEntityType type, bool write)
    {
        var status = EKEventStore.GetAuthorizationStatus(type);
        if (status == EKAuthorizationStatus.WriteOnly)
            return write ? PermissionStatus.Granted : PermissionStatus.Limited;
        return status switch
        {
            EKAuthorizationStatus.Authorized => PermissionStatus.Granted,
            EKAuthorizationStatus.Denied => PermissionStatus.Denied,
            EKAuthorizationStatus.Restricted => PermissionStatus.Restricted,
            _ => PermissionStatus.Unknown
        };
    }

    static string? RequiredEntitlement(NativePermission permission) => permission switch
    {
        NativePermission.LocationWhenInUse or NativePermission.LocationAlways => "com.apple.security.personal-information.location",
        NativePermission.Camera => "com.apple.security.device.camera",
        NativePermission.Microphone => "com.apple.security.device.audio-input",
        NativePermission.Photos or NativePermission.PhotosAddOnly => "com.apple.security.personal-information.photos-library",
        NativePermission.Contacts => "com.apple.security.personal-information.addressbook",
        NativePermission.CalendarRead or NativePermission.CalendarWrite or NativePermission.Reminders => "com.apple.security.personal-information.calendars",
        _ => null
    };

    static bool? HasRequiredEntitlement(NativePermission permission)
    {
        var required = RequiredEntitlement(permission);
        if (required is null)
            return true;
        var task = SecTaskCreateFromSelf(IntPtr.Zero);
        if (task == IntPtr.Zero)
            return null;
        try
        {
            var sandboxed = HasEntitlement(task, "com.apple.security.app-sandbox");
            return sandboxed switch
            {
                false => true,
                true => HasEntitlement(task, required),
                _ => null
            };
        }
        finally
        {
            CFRelease(task);
        }
    }

    static void EnsureEntitlement(NativePermission permission)
    {
        var entitled = HasRequiredEntitlement(permission);
        if (entitled == false)
            throw new PermissionException($"The sandbox entitlement `{RequiredEntitlement(permission)}` is required for {permission}.");
        if (entitled is null)
            throw new PermissionException($"Cannot inspect the app's sandbox entitlements for {permission}.");
    }

    static bool? HasEntitlement(IntPtr task, string name)
    {
        using var key = new NSString(name);
        var value = SecTaskCopyValueForEntitlement(task, key.Handle, out var error);
        if (error != IntPtr.Zero)
        {
            CFRelease(error);
            if (value != IntPtr.Zero)
                CFRelease(value);
            return null;
        }
        if (value == IntPtr.Zero)
            return false;
        try
        {
            return CFGetTypeID(value) == CFBooleanGetTypeID() && CFBooleanGetValue(value);
        }
        finally
        {
            CFRelease(value);
        }
    }

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    static extern IntPtr SecTaskCreateFromSelf(IntPtr allocator);

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    static extern IntPtr SecTaskCopyValueForEntitlement(IntPtr task, IntPtr entitlement, out IntPtr error);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    static extern void CFRelease(IntPtr value);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    static extern nuint CFGetTypeID(IntPtr value);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    static extern nuint CFBooleanGetTypeID();

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CFBooleanGetValue(IntPtr value);
}
#endif
