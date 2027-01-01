using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.UWP;

namespace UwpSample;

public partial class App : MauiUWPApplication
{
    App() => UnhandledException += (_, e) => StartupLog.Write(e.Exception);

    static void Main(string[] args)
    {
        try
        {
            global::WinRT.ComWrappersSupport.InitializeComWrappers();
            global::Windows.UI.Xaml.Application.Start(_ => new App());
        }
        catch (Exception exception)
        {
            StartupLog.Write(exception);
            throw;
        }
    }

    protected override void OnLaunched(global::Windows.ApplicationModel.Activation.LaunchActivatedEventArgs args)
    {
        try
        {
            base.OnLaunched(args);
#if DEBUG
            if (args.Arguments == "--focus-tests")
                FocusNavigationChecks.RunWhenLoaded();
            else if (args.Arguments == "--navigation-tests")
                NavigationChecks.RunWhenLoaded();
#endif
        }
        catch (Exception exception)
        {
            StartupLog.Write(exception);
            throw;
        }
    }

    protected override MauiApp CreateMauiApp() =>
        MauiApp.CreateBuilder()
            .UseMauiAppUwp<SampleApplication>()
            .ConfigureFonts(fonts => fonts.AddFont("OpenSans-Regular.ttf", "OpenSans"))
            .Build();
}
