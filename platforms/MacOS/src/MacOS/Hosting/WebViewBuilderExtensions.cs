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

        ServiceDescriptor? registration = null;
        var freezes = false;
        foreach (var service in builder.Services)
        {
            if (service.ServiceType == typeof(MacOSWebViewOptions))
                registration = service;
            freezes |= service.ImplementationInstance is FreezeOptions;
        }

        // The app resolves the last registration; it must be the instance configured here, not one made later.
        var options = registration?.ImplementationInstance as MacOSWebViewOptions;
        if (registration != null && options == null)
            throw new InvalidOperationException(
                "MacOSWebViewOptions is registered by type or factory, so the options configured by ConfigureMacOSWebView " +
                "would not be the ones the WebView uses. Register an instance, or only use ConfigureMacOSWebView.");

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
