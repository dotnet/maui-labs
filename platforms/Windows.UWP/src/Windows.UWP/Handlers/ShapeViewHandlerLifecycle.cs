namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal static class ShapeViewHandlerLifecycle
{
    public static TPlatformView SetVirtualView<TPlatformView>(
        Action setVirtualView,
        Func<TPlatformView> getPlatformView)
    {
        setVirtualView();
        return getPlatformView();
    }
}
