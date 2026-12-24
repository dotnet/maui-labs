using Microsoft.Maui.Controls;
using Microsoft.Maui.DevFlow.Agent.Core;

namespace Microsoft.Maui.DevFlow.Tests;

public class ShellPageSelectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WalkElement_ShellContentTitle_ReportsTitleAndFlyoutVisibility(bool flyoutIsPresented)
    {
        var (shell, _) = CreateShell();
        shell.FlyoutIsPresented = flyoutIsPresented;

        var walker = new VisualTreeWalker();
        var elements = VisualTreeWalker.FlattenElementInfos(
            new[] { walker.WalkElement(shell, null, 0, 0)! });

        var title = Assert.Single(elements, element => element.Type == "NavBarTitle");
        Assert.Equal("Home", title.Text);
        var flyoutItem = Assert.Single(elements, element => element.Type == "FlyoutItem");
        Assert.Equal(flyoutIsPresented, flyoutItem.IsVisible);
        var marker = new VisualTreeWalker.ShellFlyoutItemMarker { Shell = shell, Item = shell.CurrentItem };
        Assert.Equal(flyoutItem.IsVisible, walker.BuildSyntheticElementInfo(flyoutItem.Id, marker)!.IsVisible);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WalkElement_CustomShellTitleView_DoesNotAddSyntheticTitle(bool inherited)
    {
        var (shell, page) = CreateShell();
        Shell.SetTitleView(inherited ? shell : page, new Label { Text = "Custom title" });

        var pageInfo = new VisualTreeWalker().WalkElement(page, null, 0, 0)!;

        Assert.DoesNotContain(pageInfo.Children ?? [], element => element.Type == "NavBarTitle");
    }

    [Fact]
    public void WalkElement_HiddenTabs_ReportsTheShellCurrentPage()
    {
        var home = new ContentPage { AutomationId = "home" };
        var catalog = new ContentPage { AutomationId = "catalog" };
        var first = new ShellSection { Items = { new ShellContent { Title = "Home", Content = home } } };
        var second = new ShellSection { Items = { new ShellContent { Title = "Catalog", Content = catalog } } };
        var tabs = new TabBar { Items = { first, second } };
        var shell = new Shell { Items = { tabs }, CurrentItem = tabs };
        Shell.SetTabBarIsVisible(shell, false);
        tabs.CurrentItem = first;
        var walker = new VisualTreeWalker();

        Assert.Same(home, shell.CurrentPage);
        Assert.True(walker.WalkElement(home, null, 0, 1)!.IsSelected);
        Assert.False(walker.WalkElement(catalog, null, 0, 1)!.IsSelected);
        Assert.DoesNotContain(walker.WalkElement(catalog, null, 0, 1)!.Children ?? [],
            element => element.Type == "NavBarTitle");

        tabs.CurrentItem = second;

        Assert.Same(catalog, shell.CurrentPage);
        Assert.False(walker.WalkElement(home, null, 0, 1)!.IsSelected);
        Assert.True(walker.WalkElement(catalog, null, 0, 1)!.IsSelected);
    }

    private static (Shell Shell, ContentPage Page) CreateShell()
    {
        var page = new ContentPage();
        var content = new ShellContent { Title = "Home", Content = page };
        var section = new ShellSection { Items = { content } };
        var item = new ShellItem { Items = { section } };
        var shell = new Shell { Items = { item }, CurrentItem = item };
        return (shell, page);
    }
}
