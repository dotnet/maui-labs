using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Maui.Hosting;
#if NET11_0_OR_GREATER
using Microsoft.AspNetCore.Components.WebView.Maui;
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
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IMauiInitializeService, BlazorWebViewHandlerFallback>());

    // Runs once every handler registration of the app is in place, so it can leave the app's own choice alone.
    sealed class BlazorWebViewHandlerFallback : IMauiInitializeService
    {
        public void Initialize(IServiceProvider services)
        {
            var handlers = services.GetRequiredService<IMauiHandlersCollection>();
#if NET11_0_OR_GREATER
            // An app's own mapping for the control, or an IBlazorWebView handler other than MAUI's default, stays.
            if (handlers.TryGetService(typeof(MauiBlazorWebView), out _))
                return;
            if (handlers.TryGetService(typeof(IBlazorWebView), out var registered) && !IsMauiDefault(registered))
                return;

            // The concrete control type outranks the IBlazorWebView registration of MAUI's own handler.
            handlers.AddHandler(typeof(MauiBlazorWebView), typeof(Handlers.BlazorWebViewHandler));
#else
            if (!handlers.TryGetService(typeof(MacOSBlazorWebView), out _))
                handlers.AddHandler<MacOSBlazorWebView, Handlers.BlazorWebViewHandler>();
#endif
        }

#if NET11_0_OR_GREATER
        // AddMauiBlazorWebView() registers a factory defined in MAUI's own assembly, never a handler type.
        static bool IsMauiDefault(ServiceDescriptor? descriptor) =>
            descriptor?.ImplementationType is null &&
            descriptor?.ImplementationFactory?.Method.DeclaringType?.Assembly == typeof(MauiBlazorWebView).Assembly;
#endif
    }
}
