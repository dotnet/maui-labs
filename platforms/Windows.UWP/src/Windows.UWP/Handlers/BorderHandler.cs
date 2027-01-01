using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Platform;
using Windows.UI.Xaml;
using XBorder = global::Windows.UI.Xaml.Controls.Border;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Solid strokes with rectangular or rounded-rectangle shapes. Content isn't clipped to the corners.</summary>
public class BorderHandler : UWPViewHandler<IBorderView, BorderPanel>
{
    public static readonly IPropertyMapper<IBorderView, BorderHandler> Mapper =
        new PropertyMapper<IBorderView, BorderHandler>(UWPViewMappers.Properties)
        {
            [nameof(IView.Background)] = MapBackground,
            [nameof(IContentView.Content)] = MapContent,
            [nameof(IStroke.Stroke)] = MapStroke,
            [nameof(IStroke.StrokeThickness)] = MapStroke,
            [nameof(IBorderStroke.Shape)] = MapShape,
            ["StrokeShape"] = MapShape,
        };

    public BorderHandler() : base(Mapper)
    {
    }

    protected override BorderPanel CreatePlatformView() => new();

    public override void SetVirtualView(IView view)
    {
        base.SetVirtualView(view);
        PlatformView.CrossPlatformLayout = VirtualView;
    }

    protected override void DisconnectHandler(BorderPanel platformView)
    {
        platformView.Children.Clear();
        platformView.CrossPlatformLayout = null;
        base.DisconnectHandler(platformView);
    }

    static void MapContent(BorderHandler handler, IBorderView border)
    {
        var panel = handler.PlatformView;
        panel.Children.Clear();
        panel.Children.Add(panel.Chrome);
        if (border.PresentedContent is { } content)
            panel.Children.Add((UIElement)content.ToPlatform(handler.MauiContext!));
        handler.Taps?.Update();
        panel.InvalidateMeasure();
    }

    static void MapBackground(BorderHandler handler, IBorderView border)
    {
        UWPViewMappers.SetBrush(handler.PlatformView.Chrome, XBorder.BackgroundProperty, border.Background);
        handler.Taps?.Update();
    }

    static void MapStroke(BorderHandler handler, IBorderView border)
    {
        var chrome = handler.PlatformView.Chrome;
        UWPViewMappers.SetBrush(chrome, XBorder.BorderBrushProperty, border.Stroke);
        chrome.BorderThickness = new global::Windows.UI.Xaml.Thickness(Math.Max(0, border.StrokeThickness));
        handler.PlatformView.InvalidateMeasure();
    }

    static void MapShape(BorderHandler handler, IBorderView border)
    {
        var radius = (border.Shape as RoundRectangle)?.CornerRadius ?? default;
        // MAUI orders the bottom corners left then right; XAML is clockwise.
        handler.PlatformView.Chrome.CornerRadius = new global::Windows.UI.Xaml.CornerRadius(
            radius.TopLeft, radius.TopRight, radius.BottomRight, radius.BottomLeft);
    }
}
