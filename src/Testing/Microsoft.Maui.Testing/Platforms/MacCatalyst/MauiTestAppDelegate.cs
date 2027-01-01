using Foundation;
using ObjCRuntime;
using UIKit;

namespace Microsoft.Maui.Testing;

public abstract class MauiTestAppDelegate : UIApplicationDelegate
{
    private MauiTestApp? _application;

    protected abstract MauiTestApp CreateMauiTestApp();

    public override bool FinishedLaunching(
        UIApplication application,
        NSDictionary? launchOptions)
    {
        // By default, AppKit swallows a managed exception thrown on the UI thread, and the run passes.
        // Added before CreateMauiTestApp, so that a handler in the test project can choose another mode.
        Runtime.MarshalManagedException += static (_, e) =>
        {
            if (e.ExceptionMode is MarshalManagedExceptionMode.Default)
            {
                e.ExceptionMode = MarshalManagedExceptionMode.Abort;
            }
        };

        _application ??= CreateMauiTestApp();
        // The first scene connects only after this method returns, so the tests wait for it.
        MauiTestAppleHost.Run(_application, MauiTestAppleHost.ObserveWindowScene(application));
        return true;
    }
}
