using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
#if NET11_0_OR_GREATER
using MauiBlazorWebView = Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView;
#else
using Microsoft.Maui.Platforms.MacOS.Controls;
#endif

namespace Microsoft.Maui.Platforms.MacOS.Hosting;

/// <summary>
/// Selects the AppKit handler for the standard MAUI <c>BlazorWebView</c> whenever this package is referenced, so
/// <c>AddMauiBlazorWebView()</c> alone is enough. Found by <c>UseMauiAppMacOS</c>.
/// </summary>
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
sealed class BlazorWebViewPackageExtension : IOptionalPackageExtension
{
    public void Configure(IServiceCollection services) =>
        services.ConfigureMauiHandlers(handlers =>
        {
            // The concrete control type outranks the IBlazorWebView registration of MAUI's own handler, whichever of
            // AddMauiBlazorWebView() and UseMauiAppMacOS() the app calls first.
#if NET11_0_OR_GREATER
            handlers.AddHandler(typeof(MauiBlazorWebView), typeof(Handlers.BlazorWebViewHandler));
#else
            handlers.AddHandler<MacOSBlazorWebView, Handlers.BlazorWebViewHandler>();
#endif
        });
}
