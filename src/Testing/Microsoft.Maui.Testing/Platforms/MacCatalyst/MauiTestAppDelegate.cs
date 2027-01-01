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
        MauiTestAppleHost.Run(_application);
        return true;
    }
}
