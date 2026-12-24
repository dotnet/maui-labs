#if NET11_0_OR_GREATER
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Platforms.MacOS.Essentials;
using System.Reflection;

namespace Microsoft.Maui.Platforms.MacOS.Tests;

public class PermissionsTests
{
    [Fact]
    public async Task StaticPermission_UsesAppKitProvider()
    {
        var builder = MauiApp.CreateBuilder();
        builder.Services.AddSingleton<IPermissions>(new MacOSPermissions(new FakeNative()));
        using var app = builder.Build();
        Assert.Equal(PermissionStatus.Granted, await Permissions.CheckStatusAsync<Permissions.Battery>());
        Assert.Equal(PermissionStatus.Denied, await Permissions.CheckStatusAsync<Permissions.Camera>());
        Assert.Equal(PermissionStatus.Granted, await Permissions.RequestAsync<Permissions.Camera>());
        Assert.False(Permissions.ShouldShowRationale<Permissions.Camera>());
        Assert.Equal(PermissionStatus.Restricted, await Permissions.CheckStatusAsync<CustomPermission>());
        Assert.Equal(PermissionStatus.Denied, await Permissions.RequestAsync<CustomPermission>());
        Assert.True(Permissions.ShouldShowRationale<CustomPermission>());
    }

    [Theory]
    [InlineData(typeof(Permissions.LocationWhenInUse), (int)NativePermission.LocationWhenInUse)]
    [InlineData(typeof(Permissions.LocationAlways), (int)NativePermission.LocationAlways)]
    [InlineData(typeof(Permissions.Camera), (int)NativePermission.Camera)]
    [InlineData(typeof(Permissions.Microphone), (int)NativePermission.Microphone)]
    [InlineData(typeof(Permissions.Photos), (int)NativePermission.Photos)]
    [InlineData(typeof(Permissions.PhotosAddOnly), (int)NativePermission.PhotosAddOnly)]
    [InlineData(typeof(Permissions.ContactsRead), (int)NativePermission.Contacts)]
    [InlineData(typeof(Permissions.CalendarRead), (int)NativePermission.CalendarRead)]
    [InlineData(typeof(Permissions.CalendarWrite), (int)NativePermission.CalendarWrite)]
    [InlineData(typeof(Permissions.Reminders), (int)NativePermission.Reminders)]
    [InlineData(typeof(Permissions.PostNotifications), (int)NativePermission.Notifications)]
    public async Task StaticPermission_MapsEachNativePermission(Type type, int expected)
    {
        var native = new FakeNative();
        var provider = new MacOSPermissions(native);
        var check = typeof(MacOSPermissions).GetMethod(nameof(IPermissions.CheckStatusAsync))!;
        await (Task<PermissionStatus>)check.MakeGenericMethod(type).Invoke(provider, null)!;
        Assert.Equal((NativePermission)expected, native.LastPermission);
    }

    [Fact]
    public async Task EveryStandardPermission_CanBeCheckedAndRequested()
    {
        var provider = new MacOSPermissions(new FakeNative());
        var check = typeof(MacOSPermissions).GetMethod(nameof(IPermissions.CheckStatusAsync))!;
        var request = typeof(MacOSPermissions).GetMethod(nameof(IPermissions.RequestAsync))!;
        var rationale = typeof(MacOSPermissions).GetMethod(nameof(IPermissions.ShouldShowRationale))!;
        var types = typeof(Permissions).GetNestedTypes(BindingFlags.Public)
            .Where(t => !t.IsAbstract && typeof(Permissions.BasePlatformPermission).IsAssignableFrom(t));
        foreach (var type in types)
        {
            await (Task<PermissionStatus>)check.MakeGenericMethod(type).Invoke(provider, null)!;
            await (Task<PermissionStatus>)request.MakeGenericMethod(type).Invoke(provider, null)!;
            Assert.False((bool)rationale.MakeGenericMethod(type).Invoke(provider, null)!);
        }
    }

    [Fact]
    public async Task LocationRequest_AlreadyGranted_CompletesImmediately()
    {
        var cleanups = 0;
        var request = new PendingLocationAuthorization(() => PermissionStatus.Granted, () => cleanups++);
        request.StatusChanged();
        Assert.True(request.Task.IsCompleted);
        Assert.Equal(PermissionStatus.Granted, await request.Task);
        Assert.Equal(1, cleanups);
    }

    [Fact]
    public async Task LocationRequest_StaysPendingUntilAuthorizationChanges()
    {
        // The request has no timeout: only a determined status, cancellation or a failure completes it.
        var current = PermissionStatus.Unknown;
        var cleanups = 0;
        var request = new PendingLocationAuthorization(() => current, () => cleanups++);
        for (var i = 0; i < 3; i++)
            request.StatusChanged();
        Assert.False(request.Task.IsCompleted);
        Assert.Equal(0, cleanups);
        current = PermissionStatus.Granted;
        request.StatusChanged();
        Assert.Equal(PermissionStatus.Granted, await request.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        request.Cancel();
        Assert.Equal(1, cleanups);
    }

    [Theory]
    [InlineData(PermissionStatus.Granted)]
    [InlineData(PermissionStatus.Denied)]
    [InlineData(PermissionStatus.Restricted)]
    [InlineData(PermissionStatus.Disabled)]
    [InlineData(PermissionStatus.Unknown)]
    public async Task LocationRequest_CancellationOrTeardown_ReturnsCurrentStatus(PermissionStatus current)
    {
        var cleanups = 0;
        var request = new PendingLocationAuthorization(() => current, () => cleanups++);
        using var cancellation = new CancellationTokenSource();
        using var registration = cancellation.Token.Register(request.Cancel);
        cancellation.Cancel();
        Assert.Equal(current, await request.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        request.Cancel();
        Assert.Equal(1, cleanups);
    }

    [Fact]
    public async Task LocationRequest_TeardownCompletesCallerTaskImmediately()
    {
        var caller = new TaskCompletionSource<PermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new PendingLocationAuthorization(() => PermissionStatus.Denied, () => { }, caller);
        request.Cancel();
        Assert.True(caller.Task.IsCompleted);
        Assert.Equal(PermissionStatus.Denied, await caller.Task);
    }

    sealed class FakeNative : IMacOSNativePermissions
    {
        public NativePermission? LastPermission { get; private set; }
        public Task<PermissionStatus> CheckAsync(NativePermission permission)
        {
            LastPermission = permission;
            return Task.FromResult(PermissionStatus.Denied);
        }
        public Task<PermissionStatus> RequestAsync(NativePermission permission) => Task.FromResult(PermissionStatus.Granted);
    }

    public class CustomPermission : Permissions.BasePermission
    {
        public override Task<PermissionStatus> CheckStatusAsync() => Task.FromResult(PermissionStatus.Restricted);
        public override Task<PermissionStatus> RequestAsync() => Task.FromResult(PermissionStatus.Denied);
        public override bool ShouldShowRationale() => true;
        public override void EnsureDeclared() { }
    }
}
#endif
