using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Hosting;

public static class WebViewBuilderExtensions
{
    /// <summary>
    /// Configures the AppKit <c>WebView</c>, for example the directories, besides the app package, it may load
    /// <c>file:</c> URLs from. Calls add to each other; the options are fixed once the app is built.
    /// </summary>
    public static MauiAppBuilder ConfigureMacOSWebView(this MauiAppBuilder builder, Action<MacOSWebViewOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        MacOSWebViewOptions? options = null;
        var freezes = false;
        foreach (var service in builder.Services)
        {
            if (service.ServiceType == typeof(MacOSWebViewOptions) && service.ImplementationInstance is MacOSWebViewOptions existing)
                options = existing;
            freezes |= service.ImplementationInstance is FreezeOptions;
        }

        if (options == null)
        {
            options = new MacOSWebViewOptions();
            builder.Services.AddSingleton(options);
        }

        // Freezes whichever instance the app resolves, also one it registered itself.
        if (!freezes)
            builder.Services.AddSingleton<IMauiInitializeService>(new FreezeOptions());

        configure(options);
        return builder;
    }

    sealed class FreezeOptions : IMauiInitializeService
    {
        public void Initialize(IServiceProvider services) => services.GetService<MacOSWebViewOptions>()?.Freeze();
    }
}
