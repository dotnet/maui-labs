using MapKit;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Maps;
using Microsoft.Maui.Maps.Handlers;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// A .NET MAUI Maps <c>Polyline</c>, <c>Polygon</c> or <c>Circle</c> as the MKOverlayRenderer of the overlay the map's
/// <see cref="MapHandler"/> added for it (the element's MapElementId), like .NET MAUI's iOS MapElementHandler.
/// </summary>
public partial class MapElementHandler : ElementHandler<IMapElement, MKOverlayRenderer>, IMapElementHandler
{
    public static readonly IPropertyMapper<IMapElement, MapElementHandler> Mapper =
        new PropertyMapper<IMapElement, MapElementHandler>(ElementMapper)
        {
            [nameof(IMapElement.Stroke)] = MapStroke,
            [nameof(IMapElement.StrokeThickness)] = MapStrokeThickness,
            [nameof(IFilledMapElement.Fill)] = MapFill,
#if NET11_0_OR_GREATER
            [nameof(IMapElement.IsVisible)] = MapIsVisible,
#endif
        };

    public MapElementHandler() : base(Mapper)
    {
    }

    public MapElementHandler(IPropertyMapper? mapper) : base(mapper ?? Mapper)
    {
    }

    IMapElement IMapElementHandler.VirtualView => VirtualView;

    object IMapElementHandler.PlatformView => PlatformView;

    protected override MKOverlayRenderer CreatePlatformElement() => VirtualView.MapElementId switch
    {
        MKPolygon polygon => new MKPolygonRenderer(polygon),
        MKPolyline polyline => new MKPolylineRenderer(polyline),
        MKCircle circle => new MKCircleRenderer(circle),
        _ => new MKOverlayRenderer(),
    };

    public static void MapStroke(MapElementHandler handler, IMapElement mapElement)
    {
        if (handler.PlatformView is MKOverlayPathRenderer renderer)
            renderer.StrokeColor = ToPlatformColor(mapElement.Stroke);
    }

    public static void MapStrokeThickness(MapElementHandler handler, IMapElement mapElement)
    {
        if (handler.PlatformView is MKOverlayPathRenderer renderer)
            renderer.LineWidth = (nfloat)mapElement.StrokeThickness;
    }

    public static void MapFill(MapElementHandler handler, IMapElement mapElement)
    {
        if (mapElement is IFilledMapElement filled && handler.PlatformView is MKPolygonRenderer or MKCircleRenderer)
            ((MKOverlayPathRenderer)handler.PlatformView).FillColor = ToPlatformColor(filled.Fill);
    }

#if NET11_0_OR_GREATER
    public static void MapIsVisible(MapElementHandler handler, IMapElement mapElement) =>
        handler.PlatformView.Alpha = mapElement.IsVisible ? 1 : 0;
#endif

    static AppKit.NSColor? ToPlatformColor(Paint? paint) => (paint as SolidPaint)?.Color?.ToPlatformColor();
}
