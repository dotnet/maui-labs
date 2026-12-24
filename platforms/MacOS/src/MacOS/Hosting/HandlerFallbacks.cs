using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;

namespace Microsoft.Maui.Platforms.MacOS.Hosting;

// Handlers the backend supplies for controls whose .NET MAUI registration has no AppKit implementation. Added once every
// handler registration of the app is in place, and only where the control has none or still has .NET MAUI's default,
// so a handler the app registered itself wins.
static class HandlerFallbacks
{
    public static void AddFallbackHandler<TView, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        this IMauiHandlersCollection handlers, params Assembly[] mauiAssemblies)
        where TView : IElement
        where THandler : IElementHandler
    {
        if (handlers.TryGetService(typeof(TView), out var registered) && !IsMauiDefault(registered, mauiAssemblies))
            return;

        handlers.AddHandler<TView, THandler>();
    }

    // .NET MAUI registers either a handler type of its own or a factory it declares (UseMauiMaps on MAUI 11 registers
    // `_ => new MapHandler()`), never the app's.
    static bool IsMauiDefault(ServiceDescriptor? descriptor, Assembly[] mauiAssemblies) =>
        descriptor is not null &&
        (mauiAssemblies.Contains(descriptor.ImplementationType?.Assembly) ||
         mauiAssemblies.Contains(descriptor.ImplementationFactory?.Method.DeclaringType?.Assembly));
}
