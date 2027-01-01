#if NET10_0
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Storage;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

internal sealed class EssentialsInitializer : IMauiInitializeService, IDisposable
{
    readonly List<IDisposable> _assignments = [];

    public void Initialize(IServiceProvider services)
    {
        var initialized = false;
        try
        {
            Set<IAppInfo>(typeof(AppInfo), "currentImplementation", services);
            Set<IDeviceInfo>(typeof(DeviceInfo), "currentImplementation", services);
            Set<IDeviceDisplay>(typeof(DeviceDisplay), "currentImplementation", services);
            Set<IFileSystem>(typeof(FileSystem), "currentImplementation", services);
            Set<IPreferences>(typeof(Preferences), "defaultImplementation", services);
            initialized = true;
        }
        finally
        {
            if (!initialized)
                Dispose();
        }
    }

    void Set<T>(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.NonPublicFields)] Type facade,
        string fieldName, IServiceProvider services) where T : class =>
        _assignments.Add(FacadeAssignment<T>.Register(facade, fieldName, services.GetRequiredService<T>()));

    public void Dispose()
    {
        for (var i = _assignments.Count - 1; i >= 0; i--)
            _assignments[i].Dispose();
        _assignments.Clear();
    }

    sealed class FacadeAssignment<T> : IDisposable where T : class
    {
        static readonly object Gate = new();
        static readonly List<FacadeAssignment<T>> Owners = [];
        static T? _previous;
        readonly FieldInfo _field;
        readonly MethodInfo _setter;
        readonly T _implementation;
        bool _disposed;

        FacadeAssignment(FieldInfo field, MethodInfo setter, T implementation)
        {
            _field = field;
            _setter = setter;
            _implementation = implementation;
        }

        public static FacadeAssignment<T> Register(
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.NonPublicFields)] Type facade,
            string fieldName, T implementation)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var field = facade.GetField(fieldName, flags)
                ?? throw new MissingFieldException(facade.FullName, fieldName);
            var setter = facade.GetMethod("SetDefault", flags, [typeof(T)])
                ?? facade.GetMethod("SetCurrent", flags, [typeof(T)])
                ?? throw new MissingMethodException(facade.FullName, "SetDefault/SetCurrent");
            lock (Gate)
            {
                if (Owners.Count == 0)
                    _previous = (T?)field.GetValue(null);
                var assignment = new FacadeAssignment<T>(field, setter, implementation);
                setter.Invoke(null, [implementation]);
                Owners.Add(assignment);
                return assignment;
            }
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                Owners.Remove(this);
                if (ReferenceEquals(_field.GetValue(null), _implementation))
                    _setter.Invoke(null, [Owners.Count > 0 ? Owners[^1]._implementation : _previous]);
                if (Owners.Count == 0)
                    _previous = null;
            }
        }
    }
}
#endif
