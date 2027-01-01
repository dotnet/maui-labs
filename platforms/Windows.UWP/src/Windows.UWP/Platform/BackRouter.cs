using FlyoutPage = Microsoft.Maui.Controls.FlyoutPage;
using MauiPage = Microsoft.Maui.Controls.Page;
using MauiShell = Microsoft.Maui.Controls.Shell;
using NavigationPage = Microsoft.Maui.Controls.NavigationPage;
using TabbedPage = Microsoft.Maui.Controls.TabbedPage;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Decides what a back request does. Has no native dependencies, so it is unit tested.</summary>
internal static class BackRouter
{
    /// <returns>False at the root, so the system can handle the request.</returns>
    public static bool GoBack(MauiPage? page) =>
        page is not null && (CloseFlyout(page) || page.SendBackButtonPressed());

    /// <summary>The top modal page takes the request before the window's page.</summary>
    public static bool GoBackInWindow(Microsoft.Maui.Controls.Window window)
    {
        var modals = window.Navigation.ModalStack;
        if (modals.Count == 0)
            return GoBack(window.Page);

        if (!GoBack(modals[modals.Count - 1]))
            _ = window.Navigation.PopModalAsync();
        return true;
    }

    static bool CloseFlyout(MauiPage? page)
    {
        switch (page)
        {
            case MauiShell shell:
                if (shell.FlyoutBehavior == FlyoutBehavior.Flyout && shell.FlyoutIsPresented)
                {
                    shell.FlyoutIsPresented = false;
                    return true;
                }
                return CloseFlyout(shell.CurrentPage);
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
