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
    // TInterface is the control's handler interface (IMap). A concrete registration resolves before an interface one, so
    // an app's handler for the interface also takes over .NET MAUI's concrete default, and the fallback stays out.
    public static void AddFallbackHandler<TView, TInterface, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(
        this IMauiHandlersCollection handlers, params Assembly[] mauiAssemblies)
        where TView : TInterface
        where TInterface : IElement
        where THandler : IElementHandler
    {
        if (AppRegistration(handlers, typeof(TView), mauiAssemblies) is not null)
            return;

        if (AppRegistration(handlers, typeof(TInterface), mauiAssemblies) is { } appHandler)
        {
            if (handlers.TryGetService(typeof(TView), out _))
                handlers.Add(ForService(typeof(TView), appHandler));
            return;
        }

        handlers.AddHandler<TView, THandler>();
    }

    static ServiceDescriptor? AppRegistration(IMauiHandlersCollection handlers, Type type, Assembly[] mauiAssemblies) =>
        handlers.TryGetService(type, out var registered) && registered is not null && !IsMauiDefault(registered, mauiAssemblies)
            ? registered
            : null;

    // The app's registration, under another key.
    static ServiceDescriptor ForService(Type serviceType, ServiceDescriptor registered) => registered switch
    {
        { ImplementationType: { } type } => new ServiceDescriptor(serviceType, type, registered.Lifetime),
        { ImplementationFactory: { } factory } => new ServiceDescriptor(serviceType, factory, registered.Lifetime),
        _ => new ServiceDescriptor(serviceType, registered.ImplementationInstance!),
    };

    // .NET MAUI registers either a handler type of its own or a factory it declares (UseMauiMaps on MAUI 11 registers
    // `_ => new MapHandler()`), never the app's.
    static bool IsMauiDefault(ServiceDescriptor? descriptor, Assembly[] mauiAssemblies) =>
        descriptor is not null &&
        (mauiAssemblies.Contains(descriptor.ImplementationType?.Assembly) ||
         mauiAssemblies.Contains(descriptor.ImplementationFactory?.Method.DeclaringType?.Assembly));
}
