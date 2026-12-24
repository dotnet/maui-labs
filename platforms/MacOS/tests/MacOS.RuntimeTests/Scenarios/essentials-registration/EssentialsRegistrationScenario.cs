using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Media;
using Microsoft.Maui.Platforms.MacOS.Essentials;
using Microsoft.Maui.Platforms.MacOS.Hosting;
using Microsoft.Maui.Storage;
using AppKitEssentials = Microsoft.Maui.Platforms.MacOS.Essentials.EssentialsExtensions;

namespace MacOS.RuntimeTests.Scenarios;

static class EssentialsRegistrationScenario
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(
        new("essentials-registration", ExpectedCases: 4, RunManaged: Run));

    static void Run(RuntimeTestContext context)
    {
        var builder = MauiApp.CreateBuilder().UseMauiAppMacOS<Application>();
#if !NET11_0_OR_GREATER
        context.Assert(!string.IsNullOrEmpty(FileSystem.CacheDirectory),
            "The MAUI 10 file-system facade works before Build.");
#endif
        using (var app = builder.Build())
        {
            Type[] services = [typeof(IPreferences), typeof(IAppInfo), typeof(IDeviceInfo), typeof(IFileSystem)];
            foreach (var service in services)
            {
                var implementation = app.Services.GetService(service);
                context.Assert(implementation?.GetType().Assembly == typeof(AppKitEssentials).Assembly,
                    $"{service.Name} resolves to AppKit Essentials without an explicit registration call.");
            }
        }
        context.Pass("one-call startup");

        CheckExplicitRegistration(context, "explicit before", builder =>
            builder.AddMacOSEssentials().UseMauiAppMacOS<Application>());
        CheckExplicitRegistration(context, "explicit after", builder =>
            builder.UseMauiAppMacOS<Application>().AddMacOSEssentials());
        CheckExplicitRegistration(context, "explicit twice", builder =>
            builder.AddMacOSEssentials().UseMauiAppMacOS<Application>().AddMacOSEssentials());
    }

    static void CheckExplicitRegistration(RuntimeTestContext context, string name, Action<MauiAppBuilder> configure)
    {
        var builder = MauiApp.CreateBuilder();
        var earlyOverride = new OverrideScreenshot();
        builder.Services.AddSingleton<IScreenshot>(earlyOverride);
        configure(builder);

        using var provider = builder.Services.BuildServiceProvider();
        context.Assert(provider.GetServices<IPreferences>().Count() == 1,
            "Explicit registration does not duplicate the AppKit default.");
        context.Assert(provider.GetServices<IScreenshot>().Single() == earlyOverride,
            "Neither registration path replaces or duplicates a preconfigured service.");

        var lateOverride = new OverrideScreenshot();
        builder.Services.AddSingleton<IScreenshot>(lateOverride);
        using var updatedProvider = builder.Services.BuildServiceProvider();
        context.Assert(updatedProvider.GetRequiredService<IScreenshot>() == lateOverride,
            "An app can still override a service after configuring the backend.");
        context.Pass(name);
    }

    sealed class OverrideScreenshot : IScreenshot
    {
        public bool IsCaptureSupported => false;

        public Task<IScreenshotResult> CaptureAsync() => throw new NotSupportedException();
    }
}
