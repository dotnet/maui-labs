using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class CollectionViewConfigurationTests
{
    [Fact]
    public void Validate_VerticalList_Succeeds() =>
        CollectionViewConfiguration.Validate(new CollectionView());

    [Fact]
    public void Validate_GroupedList_Throws() =>
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView { IsGrouped = true }));

    [Fact]
    public void Validate_GridOrHorizontalLayout_Throws()
    {
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView { ItemsLayout = new GridItemsLayout(2, ItemsLayoutOrientation.Vertical) }));
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView { ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) }));
    }

    [Fact]
    public void Validate_HeaderOrFooter_Throws()
    {
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView { Header = "Header" }));
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView { Footer = "Footer" }));
    }

    [Fact]
    public void Validate_UnsupportedCollectionOptions_Throws()
    {
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView { EmptyView = "Empty" }));
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView { RemainingItemsThreshold = 0 }));
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView
            {
                ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 4 },
            }));
        Assert.Throws<NotSupportedException>(() =>
            CollectionViewConfiguration.Validate(new CollectionView
            {
                ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepLastItemInView,
            }));
    }
}
