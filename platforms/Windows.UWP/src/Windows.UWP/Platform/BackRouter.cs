using FlyoutPage = Microsoft.Maui.Controls.FlyoutPage;
using MauiPage = Microsoft.Maui.Controls.Page;
using NavigationPage = Microsoft.Maui.Controls.NavigationPage;
using TabbedPage = Microsoft.Maui.Controls.TabbedPage;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Decides what a back request does. Has no native dependencies, so it is unit tested.</summary>
internal static class BackRouter
{
    /// <returns>False at the root, so the system can handle the request.</returns>
    public static bool GoBack(MauiPage? page) =>
        page is not null && (CloseFlyout(page) || page.SendBackButtonPressed());

    static bool CloseFlyout(MauiPage? page)
    {
        switch (page)
        {
            case FlyoutPage flyout:
                IFlyoutView view = flyout;
                if (view.FlyoutBehavior != FlyoutBehavior.Flyout || !view.IsPresented)
                    return CloseFlyout(flyout.Detail);
                view.IsPresented = false;
                return true;
            case NavigationPage navigation:
                return CloseFlyout(navigation.CurrentPage);
            case TabbedPage tabs:
                return CloseFlyout(tabs.CurrentPage);
            default:
                return false;
        }
    }
}
