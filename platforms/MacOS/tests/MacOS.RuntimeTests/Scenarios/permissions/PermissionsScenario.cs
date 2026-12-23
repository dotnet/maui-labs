#if NET11_0_OR_GREATER
using System.Runtime.CompilerServices;
using AVFoundation;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace MacOS.RuntimeTests.Scenarios.PermissionsSupport;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("permissions", 1, context => new PermissionsScenario().CreateDelegate(context),
            ExpectedAssertions: 8));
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
        var microphone = await Permissions.CheckStatusAsync<Permissions.Microphone>();
        var microphoneHandled = false;
        try
        {
            microphoneHandled = microphone != PermissionStatus.Unknown &&
                await Permissions.RequestAsync<Permissions.Microphone>() == microphone;
            if (microphone == PermissionStatus.Unknown)
                await Permissions.RequestAsync<Permissions.Microphone>();
        }
        catch (PermissionException ex)
        {
            microphoneHandled = microphone == PermissionStatus.Unknown &&
                ex.Message.Contains("NSMicrophoneUsageDescription", StringComparison.Ordinal);
        }
        evidence.Assert(microphoneHandled, "An undetermined microphone request without its usage key fails before prompting.");
        evidence.Assert(await Permissions.CheckStatusAsync<CustomPermission>() == PermissionStatus.Restricted,
            "Custom permission checks are dispatched to the app.");
        evidence.Assert(await Permissions.RequestAsync<CustomPermission>() == PermissionStatus.Denied,
            "Custom permission requests are dispatched to the app.");
        evidence.Assert(Permissions.ShouldShowRationale<CustomPermission>(), "Custom rationale is preserved.");
        evidence.Pass("permissions");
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
