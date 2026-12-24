using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IMauiInitializeService, BlazorWebViewHandlerFallback>());

	// Runs once every handler registration of the app is in place, so it can leave the app's own choice alone.
	sealed class BlazorWebViewHandlerFallback : IMauiInitializeService
	{
		public void Initialize(IServiceProvider services)
		{
			var handlers = services.GetRequiredService<IMauiHandlersCollection>();
			// An app's own mapping for the control, or an IBlazorWebView handler other than MAUI's default, stays.
			if (handlers.TryGetService(typeof(MauiBlazorWebView), out _))
				return;
			if (handlers.TryGetService(typeof(IBlazorWebView), out var registered) && !IsMauiDefault(registered))
				return;

			// The concrete control type outranks the IBlazorWebView registration of MAUI's own handler.
			handlers.AddHandler(typeof(MauiBlazorWebView), typeof(GtkBlazorWebViewHandler));
		}

		// AddMauiBlazorWebView() registers a factory defined in MAUI's own assembly, never a handler type.
		static bool IsMauiDefault(ServiceDescriptor? descriptor) =>
			descriptor?.ImplementationType is null &&
			descriptor?.ImplementationFactory?.Method.DeclaringType?.Assembly == typeof(MauiBlazorWebView).Assembly;
	}
}
