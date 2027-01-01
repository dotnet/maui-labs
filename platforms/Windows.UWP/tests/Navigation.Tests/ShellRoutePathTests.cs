using Microsoft.Maui.Platforms.Windows.UWP.Handlers;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class ShellRoutePathTests
{
    [Fact]
    public void Create_WithAllHierarchySegments_ReturnsAbsoluteRoute()
    {
        Assert.Equal("//workspace/settings/settings-content", ShellRoutePath.Create(
            "workspace",
            "settings",
            "settings-content"));
    }

    [Fact]
    public void Create_WithOnlyShellItem_ReturnsAbsoluteItemRoute() =>
        Assert.Equal("//reports", ShellRoutePath.Create("reports"));

    [Theory]
    [InlineData(null, "home", "home-content")]
    [InlineData("workspace", null, "home-content")]
    [InlineData("workspace", "home", " ")]
    public void Create_WithMissingSegment_ReturnsNull(string? item, string? section, string? content)
    {
        Assert.Null(ShellRoutePath.Create(item, section, content));
    }
}
