using AppKit;
using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

internal static class ContextFlyoutManager
{
    internal static void Map(NSView view, View source)
    {
        view.Menu = FlyoutBase.GetContextFlyout(source) is MenuFlyout flyout
            ? new FlyoutMenu(flyout)
            : null;
    }

    sealed class FlyoutMenu : NSMenu
    {
        readonly Updater _updater;

        internal FlyoutMenu(MenuFlyout flyout)
        {
            _updater = new Updater(flyout);
            Delegate = _updater;
            _updater.NeedsUpdate(this);
        }

        sealed class Updater(MenuFlyout flyout) : NSMenuDelegate
        {
            public override void NeedsUpdate(NSMenu menu)
            {
                menu.RemoveAllItems();
                MauiMenuBuilder.AddItems(menu, flyout);
            }
        }
    }
}
