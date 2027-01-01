using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using Windows.UI.Xaml;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class LayoutHandler : UWPViewHandler<ILayout, LayoutPanel>
{
    public static readonly IPropertyMapper<ILayout, LayoutHandler> Mapper =
        new PropertyMapper<ILayout, LayoutHandler>(UWPViewMappers.Properties);

    public static readonly CommandMapper<ILayout, LayoutHandler> CommandMapper = new(UWPViewMappers.Commands)
    {
        [nameof(ILayoutHandler.Add)] = MapChildren,
        [nameof(ILayoutHandler.Remove)] = MapChildren,
        [nameof(ILayoutHandler.Clear)] = MapChildren,
        [nameof(ILayoutHandler.Insert)] = MapChildren,
        [nameof(ILayoutHandler.Update)] = MapChildren,
    };

    public LayoutHandler() : base(Mapper, CommandMapper)
    {
    }

    protected override LayoutPanel CreatePlatformView() => new();

    public override void SetVirtualView(IView view)
    {
        base.SetVirtualView(view);
        PlatformView.CrossPlatformLayout = VirtualView;
        SyncChildren();
    }

    protected override void DisconnectHandler(LayoutPanel platformView)
    {
        platformView.Children.Clear();
        platformView.CrossPlatformLayout = null;
        base.DisconnectHandler(platformView);
    }

    static void MapChildren(LayoutHandler handler, ILayout layout, object? args) => handler.SyncChildren();

    // Rebuilding keeps the native order identical to MAUI's. ZIndex is not supported yet.
    void SyncChildren()
    {
        PlatformView.Children.Clear();
        foreach (var child in VirtualView)
            PlatformView.Children.Add((UIElement)child.ToPlatform(MauiContext!));
        Taps?.Update();
        PlatformView.InvalidateMeasure();
    }
}
