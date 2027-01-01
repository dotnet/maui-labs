using Microsoft.Maui.Platforms.Windows.UWP.Handlers;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class ShapeViewHandlerLifecycleTests
{
    [Fact]
    public void FirstSetVirtualView_CreatesPlatformViewBeforeAccess()
    {
        object? platformView = null;
        var created = false;

        var result = ShapeViewHandlerLifecycle.SetVirtualView(
            () =>
            {
                created = true;
                platformView = new object();
            },
            () =>
            {
                Assert.True(created);
                return platformView ?? throw new InvalidOperationException("Platform view was not created.");
            });

        Assert.Same(platformView, result);
    }
}
