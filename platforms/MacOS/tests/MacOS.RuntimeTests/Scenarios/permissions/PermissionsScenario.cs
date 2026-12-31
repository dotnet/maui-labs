#if NET11_0_OR_GREATER
using System.Runtime.CompilerServices;
using AVFoundation;
using Contacts;
using CoreLocation;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Photos;
using System.Reflection;

namespace MacOS.RuntimeTests.Scenarios.PermissionsSupport;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("permissions", 1, context => new PermissionsScenario().CreateDelegate(context),
            ExpectedAssertions: 16));
}

sealed class PermissionsScenario : MauiRuntimeScenario
{
    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        PermissionStatus battery;
        try
        {
            battery = await Permissions.CheckStatusAsync<Permissions.Battery>();
        }
        catch (Exception ex) when (ex.GetType().Name == "NotImplementedInReferenceAssemblyException")
        {
            evidence.Assert(true, "The portable permission implementation throws.");
            evidence.BaselineFailure("permissions.unregistered",
                "BASELINE_PERMISSIONS: the static permission facade has no AppKit provider.");
            return;
        }

        evidence.Assert(battery == PermissionStatus.Granted, "Battery has no desktop authorization prompt.");
        evidence.Assert(await Permissions.RequestAsync<Permissions.Battery>() == PermissionStatus.Granted,
            "Requesting battery permission completes without a prompt.");
        evidence.Assert(!Permissions.ShouldShowRationale<Permissions.Camera>(), "Camera has no rationale on macOS.");
        var expectedCamera = AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Video) switch
        {
            AVAuthorizationStatus.Authorized => PermissionStatus.Granted,
            AVAuthorizationStatus.Denied => PermissionStatus.Denied,
            AVAuthorizationStatus.Restricted => PermissionStatus.Restricted,
            _ => PermissionStatus.Unknown
        };
        evidence.Assert(await Permissions.CheckStatusAsync<Permissions.Camera>() == expectedCamera,
            "Camera status matches AVCaptureDevice.");
        var microphoneCheck = await MissingDeclaration(() => Permissions.CheckStatusAsync<Permissions.Microphone>());
        evidence.Assert(microphoneCheck?.Message.Contains("NSMicrophoneUsageDescription", StringComparison.Ordinal) == true,
            "Checking the microphone without its usage key throws, as on iOS and Mac Catalyst.");
        var microphoneRequest = await MissingDeclaration(() => Permissions.RequestAsync<Permissions.Microphone>());
        evidence.Assert(microphoneRequest?.Message.Contains("NSMicrophoneUsageDescription", StringComparison.Ordinal) == true,
            "Requesting the microphone without its usage key fails before prompting or reporting a status.");
        evidence.Assert(await Permissions.CheckStatusAsync<CustomPermission>() == PermissionStatus.Restricted,
            "Custom permission checks are dispatched to the app.");
        evidence.Assert(await Permissions.RequestAsync<CustomPermission>() == PermissionStatus.Denied,
            "Custom permission requests are dispatched to the app.");
        evidence.Assert(Permissions.ShouldShowRationale<CustomPermission>(), "Custom rationale is preserved.");
        var native = typeof(Microsoft.Maui.Platforms.MacOS.Essentials.EssentialsExtensions).Assembly.GetType("Microsoft.Maui.Platforms.MacOS.Essentials.NativeMacOSPermissions")!;
        var photoConversion = native.GetMethod("Convert", BindingFlags.Static | BindingFlags.NonPublic, [typeof(PHAuthorizationStatus)])!;
        var contactConversion = native.GetMethod("Convert", BindingFlags.Static | BindingFlags.NonPublic, [typeof(CNAuthorizationStatus)])!;
        var expected = new[] { PermissionStatus.Unknown, PermissionStatus.Restricted, PermissionStatus.Denied, PermissionStatus.Granted, PermissionStatus.Limited };
        evidence.Assert(Enumerable.Range(0, 5).Select(i => (PermissionStatus)photoConversion.Invoke(null, [(PHAuthorizationStatus)i])!).SequenceEqual(expected),
            "All Photos authorization statuses, including Limited, map faithfully.");
        evidence.Assert(Enumerable.Range(0, 5).Select(i => (PermissionStatus)contactConversion.Invoke(null, [(CNAuthorizationStatus)i])!).SequenceEqual(expected),
            "All Contacts authorization statuses, including Limited, map faithfully.");
        var locationConversion = native.GetMethod("ConvertLocationStatus", BindingFlags.Static | BindingFlags.NonPublic);
        PermissionStatus Location(CLAuthorizationStatus status, bool whenInUse, bool enabled = true) =>
            locationConversion is null ? PermissionStatus.Unknown :
                (PermissionStatus)locationConversion.Invoke(null, [status, whenInUse, enabled])!;
        evidence.Assert(Location((CLAuthorizationStatus)4, true) == PermissionStatus.Granted,
            "When-in-use location access satisfies LocationWhenInUse.");
        evidence.Assert(Location((CLAuthorizationStatus)4, false) == PermissionStatus.Denied,
            "When-in-use location access does not satisfy LocationAlways.");
        evidence.Assert(Location(CLAuthorizationStatus.AuthorizedAlways, true) == PermissionStatus.Granted &&
                        Location(CLAuthorizationStatus.AuthorizedAlways, false) == PermissionStatus.Granted &&
                        Location(CLAuthorizationStatus.AuthorizedAlways, true, false) == PermissionStatus.Disabled,
            "Always access satisfies both modes and disabled services take precedence.");
        evidence.Assert(Location(CLAuthorizationStatus.NotDetermined, true) == PermissionStatus.Unknown &&
                        Location(CLAuthorizationStatus.Restricted, true) == PermissionStatus.Restricted &&
                        Location(CLAuthorizationStatus.Denied, false) == PermissionStatus.Denied,
            "Undetermined, restricted, and denied location states map faithfully.");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var requestLocation = native.GetMethod("RequestLocationAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var cancelled = (Task<PermissionStatus>)requestLocation.Invoke(null, [true, cancellation.Token])!;
        var cancelledStatus = await cancelled.WaitAsync(TimeSpan.FromSeconds(5));
        using var locationManager = new CLLocationManager();
        evidence.Assert(cancelledStatus == Location(locationManager.AuthorizationStatus, true, CLLocationManager.LocationServicesEnabled),
            "A cancelled native location request returns the current authorization status.");
        evidence.Pass("permissions");
    }

    static async Task<PermissionException?> MissingDeclaration(Func<Task<PermissionStatus>> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (PermissionException ex)
        {
            return ex;
        }
    }

    public override Window CreateWindow(IActivationState? activationState) =>
        new(new ContentPage { Content = new Label { Text = "Permissions" } });

    public sealed class CustomPermission : Permissions.BasePermission
    {
        public override Task<PermissionStatus> CheckStatusAsync() => Task.FromResult(PermissionStatus.Restricted);
        public override Task<PermissionStatus> RequestAsync() => Task.FromResult(PermissionStatus.Denied);
        public override bool ShouldShowRationale() => true;
        public override void EnsureDeclared() { }
    }
}
#endif
