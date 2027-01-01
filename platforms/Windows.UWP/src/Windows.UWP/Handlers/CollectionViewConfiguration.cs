using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal static class CollectionViewConfiguration
{
    public static void Validate(CollectionView view)
    {
        if (view.IsGrouped)
            throw new NotSupportedException("UWP CollectionView does not support grouping.");
        if (view.ItemsLayout is not LinearItemsLayout { Orientation: ItemsLayoutOrientation.Vertical })
            throw new NotSupportedException("UWP CollectionView supports only a vertical linear layout.");
        if (view.Header is not null || view.HeaderTemplate is not null ||
            view.Footer is not null || view.FooterTemplate is not null)
            throw new NotSupportedException("UWP CollectionView does not support headers or footers.");
    }
}
