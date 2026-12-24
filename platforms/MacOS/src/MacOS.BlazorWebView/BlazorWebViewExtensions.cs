using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
#if !NET11_0_OR_GREATER
using Microsoft.Maui.Platforms.MacOS.Controls;
#endif
using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Hosting;

public static class BlazorWebViewExtensions
{
#if NET11_0_OR_GREATER
    /// <summary>
    /// Adds the shared MAUI BlazorWebView services and selects the AppKit handler. Referencing this package already
    /// selects the AppKit handler for <c>AddMauiBlazorWebView()</c>; this call stays for existing apps.
    /// </summary>
    public static IMauiBlazorWebViewBuilder AddMacOSBlazorWebView(this IServiceCollection services)
        => services
            .AddMauiBlazorWebView()
            .UsePlatformHandler<Microsoft.Maui.Platforms.MacOS.Handlers.BlazorWebViewHandler>();
#endif

    /// <summary>
    /// Adds Blazor Hybrid support for macOS AppKit. On .NET 11, referencing this package and calling
    /// <c>AddMauiBlazorWebView()</c> is enough; this call stays for existing apps.
    /// </summary>
    public static MauiAppBuilder AddMacOSBlazorWebView(this MauiAppBuilder builder)
    {
#if NET11_0_OR_GREATER
        builder.Services.AddMacOSBlazorWebView();
#else
        builder.Services.AddMauiBlazorWebView();
        builder.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<MacOSBlazorWebView, Microsoft.Maui.Platforms.MacOS.Handlers.BlazorWebViewHandler>();
        });
#endif
        return builder;
    }
}
