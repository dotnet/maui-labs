using Microsoft.Maui.Platforms.Windows.UWP;
using Microsoft.Maui.Hosting;
#if DEBUG
using UwpSample.TestScenarios;
#endif

namespace UwpSample;

public partial class App : MauiUWPApplication
{
    internal App() => UnhandledException += (_, e) => StartupLog.Write(e.Exception);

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
            else if (args.Arguments == "--essentials-tests")
                EssentialsChecks.RunWhenLoaded();
            else if (args.Arguments == "--essentials-write-tests")
                EssentialsChecks.RunWhenLoaded("write");
            else if (args.Arguments == "--essentials-read-tests")
                EssentialsChecks.RunWhenLoaded("read");
            else if (args.Arguments == "--collection-tests")
                CollectionChecks.RunWhenLoaded();
            else if (args.Arguments == "--shell-tests")
                ShellChecks.RunWhenLoaded();
            else if (args.Arguments == "--webview-tests")
                WebViewChecks.RunWhenLoaded();
            else if (args.Arguments == "--gallery-tests")
                GalleryChecks.RunWhenLoaded();
#endif
        }
        catch (Exception exception)
        {
            StartupLog.Write(exception);
            throw;
        }
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
