using Microsoft.Maui.Platform;
using Windows.UI.Xaml;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Handles content pages and content views.</summary>
public class PageHandler : UWPViewHandler<IContentView, LayoutPanel>
{
    public static readonly IPropertyMapper<IContentView, PageHandler> Mapper =
        new PropertyMapper<IContentView, PageHandler>(UWPViewMappers.Properties)
        {
            [nameof(IContentView.Content)] = MapContent,
        };

    public PageHandler() : base(Mapper)
    {
    }

    protected override LayoutPanel CreatePlatformView() => new();

    public override void SetVirtualView(IView view)
    {
        base.SetVirtualView(view);
        PlatformView.CrossPlatformLayout = VirtualView;
    }

    protected override void DisconnectHandler(LayoutPanel platformView)
    {
        platformView.Children.Clear();
        platformView.CrossPlatformLayout = null;
        base.DisconnectHandler(platformView);
    }

    static void MapContent(PageHandler handler, IContentView page)
    {
        handler.PlatformView.Children.Clear();
        if (page.PresentedContent is { } content)
            handler.PlatformView.Children.Add((UIElement)content.ToPlatform(handler.MauiContext!));
        handler.PlatformView.InvalidateMeasure();
    }
}
