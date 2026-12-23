using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using GtkBlazorWebViewHandler = Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView.BlazorWebViewHandler;
using MauiBlazorWebView = Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;

/// <summary>
/// Selects the GTK4 handler for the standard MAUI <c>BlazorWebView</c> whenever this package is referenced, so
/// <c>AddMauiBlazorWebView()</c> alone is enough. Found by <c>UseMauiAppLinuxGtk4</c>.
/// </summary>
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
sealed class BlazorWebViewPackageExtension : IOptionalPackageExtension
{
	public void Configure(IServiceCollection services) =>
		services.ConfigureMauiHandlers(handlers =>
			// The concrete control type outranks the IBlazorWebView registration of MAUI's own handler, whichever of
			// AddMauiBlazorWebView() and UseMauiAppLinuxGtk4() the app calls first.
			handlers.AddHandler(typeof(MauiBlazorWebView), typeof(GtkBlazorWebViewHandler)));
}
