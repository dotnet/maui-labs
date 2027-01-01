using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class ShellConfigurationTests
{
    [Fact]
    public void Validate_WithCoreShellConfiguration_DoesNotThrow()
    {
        ShellConfiguration.Validate(new Shell(), new ContentPage());
    }

    [Fact]
    public void Validate_WithCustomFlyoutTemplate_ThrowsNotSupported()
    {
        var shell = new Shell { ItemTemplate = new DataTemplate(() => new Label()) };

        Assert.Throws<NotSupportedException>(() => ShellConfiguration.Validate(shell, null));
    }

    [Fact]
    public void Validate_WithToolbarItems_ThrowsNotSupported()
    {
        var page = new ContentPage();
        page.ToolbarItems.Add(new ToolbarItem { Text = "Unsupported" });

        Assert.Throws<NotSupportedException>(() => ShellConfiguration.Validate(new Shell(), page));
    }

    [Fact]
    public void Validate_WithTitleView_ThrowsNotSupported()
    {
        var page = new ContentPage();
        Shell.SetTitleView(page, new Label());

        Assert.Throws<NotSupportedException>(() => ShellConfiguration.Validate(new Shell(), page));
    }

    [Fact]
    public void Validate_WithCustomFlyoutBrush_ThrowsNotSupported()
    {
        var shell = new Shell
        {
            FlyoutBackground = new SolidColorBrush(Colors.CornflowerBlue),
        };

        Assert.Throws<NotSupportedException>(() => ShellConfiguration.Validate(shell, null));
    }
}
