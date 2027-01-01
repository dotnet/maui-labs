using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal static class CollectionViewConfiguration
{
    public static void Validate(CollectionView view)
    {
        if (view.IsGrouped || view.GroupHeaderTemplate is not null || view.GroupFooterTemplate is not null)
            throw new NotSupportedException("UWP CollectionView does not support grouping.");
        if (view.ItemsLayout is not LinearItemsLayout { Orientation: ItemsLayoutOrientation.Vertical } layout)
            throw new NotSupportedException("UWP CollectionView supports only a vertical linear layout.");
        if (layout.ItemSpacing != 0 || layout.SnapPointsType != SnapPointsType.None)
            throw new NotSupportedException("UWP CollectionView does not support item spacing or snap points.");
        if (view.Header is not null || view.HeaderTemplate is not null ||
            view.Footer is not null || view.FooterTemplate is not null)
            throw new NotSupportedException("UWP CollectionView does not support headers or footers.");
        if (view.EmptyView is not null || view.EmptyViewTemplate is not null)
            throw new NotSupportedException("UWP CollectionView does not support an empty view.");
        if (view.RemainingItemsThreshold >= 0)
            throw new NotSupportedException("UWP CollectionView does not support remaining-items thresholds.");
        if (view.ItemSizingStrategy != ItemSizingStrategy.MeasureAllItems)
            throw new NotSupportedException("UWP CollectionView only supports measuring each realized item.");
        if (view.ItemsUpdatingScrollMode != ItemsUpdatingScrollMode.KeepItemsInView)
            throw new NotSupportedException("UWP CollectionView does not support changing the items-updating scroll mode.");
    }
}
