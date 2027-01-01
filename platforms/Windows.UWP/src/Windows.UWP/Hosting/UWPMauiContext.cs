using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Maui.Platforms.Windows.UWP;

public class UWPMauiContext : IMauiContext
{
    public UWPMauiContext(IServiceProvider services) => Services = services;

    public IServiceProvider Services { get; }

    public IMauiHandlersFactory Handlers => Services.GetRequiredService<IMauiHandlersFactory>();
}
