using Microsoft.Maui.Handlers;
using XApplication = global::Windows.UI.Xaml.Application;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class ApplicationHandler : ElementHandler<IApplication, XApplication>
{
    public static readonly IPropertyMapper<IApplication, ApplicationHandler> Mapper =
        new PropertyMapper<IApplication, ApplicationHandler>(ElementMapper);

    public ApplicationHandler() : base(Mapper)
    {
    }

    protected override XApplication CreatePlatformElement() => XApplication.Current;
}
