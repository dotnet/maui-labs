using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;

/// <summary>
/// Implemented by an optional backend package that registers itself when the app references it, so the app
/// needs no call into the package. <see cref="AppHostBuilderExtensions.UseMauiAppLinuxGtk4{TApp}"/> discovers these.
/// </summary>
internal interface IOptionalPackageExtension
{
	void Configure(IServiceCollection services);
}

static class OptionalPackageExtensions
{
	// A constant, so the trimmer keeps the type of a referenced package. Type.GetType returns null for a package
	// the app doesn't reference.
	const string BlazorWebView =
		"Microsoft.Maui.Platforms.Linux.Gtk4.Hosting.BlazorWebViewPackageExtension, Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView";

	[UnconditionalSuppressMessage("Trimming", "IL2072",
		Justification = "The package's extension class is annotated to keep its public constructor.")]
	public static void Apply(IServiceCollection services)
	{
		if (Type.GetType(BlazorWebView, throwOnError: false) is { } type &&
			Activator.CreateInstance(type) is IOptionalPackageExtension extension)
			extension.Configure(services);
	}
}
