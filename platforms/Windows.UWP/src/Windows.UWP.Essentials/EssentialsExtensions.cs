using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Storage;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

public static class EssentialsExtensions
{
    public static MauiAppBuilder UseUwpEssentials(this MauiAppBuilder builder)
    {
        builder.Services.TryAddSingleton<IAppInfo, UWPAppInfo>();
        builder.Services.TryAddSingleton<IDeviceInfo, UWPDeviceInfo>();
        builder.Services.TryAddSingleton<IDeviceDisplay, UWPDeviceDisplay>();
        builder.Services.TryAddSingleton<IFileSystem, UWPFileSystem>();
        builder.Services.TryAddSingleton<IPreferences, UWPPreferences>();
#if NET10_0
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMauiInitializeService, EssentialsInitializer>());
#else
        builder.ConfigureEssentials();
#endif
        return builder;
    }
}
