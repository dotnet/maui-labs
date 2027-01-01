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
                e.Handled = BackRouter.GoBack(window.Page);
        };

        XWindow.Current.CoreWindow.Dispatcher.AcceleratorKeyActivated += (_, e) =>
        {
            var isBack = e.VirtualKey == VirtualKey.GoBack
                || (e.VirtualKey == VirtualKey.Left && e.KeyStatus.IsMenuKeyDown);
            if (isBack && !e.Handled
                && e.EventType is CoreAcceleratorKeyEventType.KeyDown or CoreAcceleratorKeyEventType.SystemKeyDown)
                e.Handled = BackRouter.GoBack(window.Page);
        };
    }
}
