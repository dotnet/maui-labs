using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using LaunchActivatedEventArgs = global::Windows.ApplicationModel.Activation.LaunchActivatedEventArgs;
using XApplication = global::Windows.UI.Xaml.Application;
using XWindow = global::Windows.UI.Xaml.Window;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Base class for the UWP application that hosts a MAUI app.</summary>
public abstract partial class MauiUWPApplication : XApplication, IPlatformApplication
{
    public IServiceProvider Services { get; private set; } = null!;

    public IApplication Application { get; private set; } = null!;

    protected abstract MauiApp CreateMauiApp();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (Application is null)
            Start();

        XWindow.Current.Activate();
    }

    void Start()
    {
        IPlatformApplication.Current = this;
        // MAUI objects capture a dispatcher as they are constructed.
        DispatcherProvider.SetCurrent(new UWPDispatcherProvider());

        var mauiApp = CreateMauiApp();
        Services = mauiApp.Services.CreateScope().ServiceProvider;
#if NET10_0
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            System.Diagnostics.Debug.WriteLine(UWPAlertProxy.Unsupported);
#endif
        var context = new UWPMauiContext(Services);

        Application = Services.GetRequiredService<IApplication>();
        Application.ToHandler(context);

        var window = Application.CreateWindow(new ActivationState(context));
        window.ToHandler(context);
        if (window is Microsoft.Maui.Controls.Window controlsWindow)
            BackNavigation.Connect(controlsWindow);
        window.Created();
        window.Activated();
    }
}
