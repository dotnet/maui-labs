using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

public class MacOSMauiContext : IMauiContext
{
    readonly WrappedServiceProvider _services;
    readonly Lazy<IMauiHandlersFactory> _handlers;

    public MacOSMauiContext(IServiceProvider services)
    {
        _services = services switch
        {
            null => throw new ArgumentNullException(nameof(services)),
#if !NET11_0_OR_GREATER
            IKeyedServiceProvider keyedServices => new KeyedWrappedServiceProvider(keyedServices),
#endif
            _ => new WrappedServiceProvider(services),
        };
        _handlers = new Lazy<IMauiHandlersFactory>(() => _services.GetRequiredService<IMauiHandlersFactory>());
    }

    public IServiceProvider Services => _services;

    public IMauiHandlersFactory Handlers => _handlers.Value;

    internal void AddSpecific<TService>(TService instance) where TService : class
    {
        _services.AddSpecific(typeof(TService), static state => state, instance);
    }

    internal void AddWeakSpecific<TService>(TService instance) where TService : class
    {
        _services.AddSpecific(typeof(TService), static state => ((WeakReference)state).Target, new WeakReference(instance));
    }

    class WrappedServiceProvider : IServiceProvider
    {
        readonly ConcurrentDictionary<Type, (object State, Func<object, object?> Getter)> _scopeStatic = new();

        public WrappedServiceProvider(IServiceProvider serviceProvider)
        {
            Inner = serviceProvider;
        }

        public IServiceProvider Inner { get; }

        public object? GetService(Type serviceType)
        {
            if (_scopeStatic.TryGetValue(serviceType, out var scope))
            {
                var (state, getter) = scope;
                return getter.Invoke(state);
            }

            return Inner.GetService(serviceType);
        }

        public void AddSpecific(Type type, Func<object, object?> getter, object state)
        {
            _scopeStatic[type] = (state, getter);
        }
    }

#if !NET11_0_OR_GREATER
    // MAUI 10 routes view and window captures through keyed services on the handler context.
    sealed class KeyedWrappedServiceProvider : WrappedServiceProvider, IKeyedServiceProvider
    {
        readonly IKeyedServiceProvider _keyedServices;

        public KeyedWrappedServiceProvider(IKeyedServiceProvider services) : base(services)
            => _keyedServices = services;

        public object? GetKeyedService(Type serviceType, object? serviceKey)
            => _keyedServices.GetKeyedService(serviceType, serviceKey);

        public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
            => _keyedServices.GetRequiredKeyedService(serviceType, serviceKey);
    }
#endif
}
