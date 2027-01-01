using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal static class ShellConfiguration
{
    public static void Validate(Shell shell, Page? page)
    {
        if (shell.FlyoutHeader is not null || shell.FlyoutFooter is not null
            || shell.FlyoutHeaderTemplate is not null || shell.FlyoutFooterTemplate is not null
            || shell.ItemTemplate is not null || shell.MenuItemTemplate is not null
            || shell.IsSet(Shell.FlyoutBackgroundProperty) && shell.FlyoutBackgroundColor is null
            || shell.FlyoutBackgroundImage is not null
            || Shell.GetTitleView(shell) is not null || page is not null && Shell.GetTitleView(page) is not null)
            throw new NotSupportedException(
                "UWP Shell does not support flyout header/footer content, custom flyout templates, title views, or custom flyout brushes/images.");

        if (shell.ToolbarItems.Count > 0 || page?.ToolbarItems.Count > 0)
            throw new NotSupportedException("UWP Shell does not support toolbar items.");
    }
}
