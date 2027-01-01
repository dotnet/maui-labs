using Foundation;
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
        _application ??= CreateMauiTestApp();
        // The first scene connects only after this method returns, so the tests wait for it.
        MauiTestAppleHost.Run(_application, MauiTestAppleHost.ObserveWindowScene(application));
        return true;
    }
}
