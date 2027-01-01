using Windows.System;
using Windows.UI.Core;
using XWindow = global::Windows.UI.Xaml.Window;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Routes the system back button (gamepad B on Xbox), Alt+Left and the Back key to MAUI.</summary>
internal static class BackNavigation
{
    public static void Connect(Microsoft.Maui.Controls.Window window)
    {
        SystemNavigationManager.GetForCurrentView().BackRequested += (_, e) =>
        {
            // Unhandled at the root, so the system can leave the app.
            if (!e.Handled)
                e.Handled = GoBack(window);
        };

        XWindow.Current.CoreWindow.Dispatcher.AcceleratorKeyActivated += (_, e) =>
        {
            var isBack = e.VirtualKey == VirtualKey.GoBack
                || (e.VirtualKey == VirtualKey.Left && e.KeyStatus.IsMenuKeyDown);
            if (isBack && !e.Handled
                && e.EventType is CoreAcceleratorKeyEventType.KeyDown or CoreAcceleratorKeyEventType.SystemKeyDown)
                e.Handled = GoBack(window);
        };
    }

    // An open dialog takes the request, so it can't also leave the page underneath.
    static bool GoBack(Microsoft.Maui.Controls.Window window) =>
        UWPDialogService.Dismiss() || PickerDismissal.Dismiss() || BackRouter.GoBackInWindow(window);
}
