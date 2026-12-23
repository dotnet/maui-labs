using CoreGraphics;
using CoreLocation;
using Foundation;
using MapKit;
using Microsoft.Maui.Maps;
using Microsoft.Maui.Maps.Handlers;
using Microsoft.Maui.Platform;
using IMap = Microsoft.Maui.Maps.IMap;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

// The map's Polyline, Polygon and Circle elements: an MKPolyline, MKPolygon or MKCircle overlay each (the element's
// MapElementId), drawn by the MKOverlayRenderer of the element's MapElementHandler.
public partial class MapHandler
{
    // Polylines are hard to hit with their drawn width alone; like MAUI's iOS handler, a click counts within 44 points.
    const double PolylineHitWidth = 44;

    readonly List<IMapElement> _elements = [];

    public static void MapElements(MapHandler handler, IMap map)
    {
        handler.RemoveMapElements(handler.PlatformView, [.. handler._elements]);
        foreach (var element in map.Elements)
            handler.AddMapElement(element);
    }

    public static void MapUpdateMapElement(MapHandler handler, IMap map, object? arg)
    {
        if (arg is MapElementHandlerUpdate update)
            handler.UpdateMapElement(update.MapElement);
    }

    /// <summary>
    /// Replaces the element's overlay: an MKShape's geometry can't change, and the new overlay gets a renderer with the
    /// element's current stroke, fill and visibility. It keeps the element's place among the overlays.
    /// </summary>
    public void UpdateMapElement(IMapElement element)
    {
        var index = _elements.FindIndex(e => ReferenceEquals(e, element));
        if (index < 0)
            return;

        var old = element.MapElementId as IMKOverlay;
        if (CreateOverlay(element) is not { } overlay)
            return;

        element.Handler?.DisconnectHandler();
        element.MapElementId = overlay;
        if (old is not null)
        {
            PlatformView.InsertOverlayAbove(overlay, old);
            PlatformView.RemoveOverlay(old);
        }
        else
        {
            PlatformView.AddOverlay(overlay);
        }
    }

    void AddMapElement(IMapElement element)
    {
        if (CreateOverlay(element) is not { } overlay)
            return;

        element.MapElementId = overlay;
        _elements.Add(element);
        PlatformView.AddOverlay(overlay);
    }

    void RemoveMapElements(MKMapView mapView, IMapElement[] elements)
    {
        var overlays = new List<IMKOverlay>(elements.Length);
        foreach (var element in elements)
        {
            if (element.MapElementId is IMKOverlay overlay)
                overlays.Add(overlay);
            element.MapElementId = null;
            element.Handler?.DisconnectHandler();
            _elements.Remove(element);
        }

        if (overlays.Count > 0)
            mapView.RemoveOverlays([.. overlays]);
    }

    static IMKOverlay? CreateOverlay(IMapElement element) => element switch
    {
        IGeoPathMapElement path when path is IFilledMapElement => MKPolygon.FromCoordinates(Coordinates(path)),
        IGeoPathMapElement path => MKPolyline.FromCoordinates(Coordinates(path)),
        ICircleMapElement circle => MKCircle.Circle(
            new CLLocationCoordinate2D(circle.Center.Latitude, circle.Center.Longitude), circle.Radius.Meters),
        _ => null,
    };

    static CLLocationCoordinate2D[] Coordinates(IGeoPathMapElement path) =>
        [.. path.Select(location => new CLLocationCoordinate2D(location.Latitude, location.Longitude))];

    IMapElement? FindElement(IMKOverlay overlay) =>
        _elements.FirstOrDefault(e => e.MapElementId is NSObject id && id.Handle == overlay.Handle);

    // MapKit asks for a renderer when the overlay is added: the element's handler, created for this overlay.
    MKOverlayRenderer? GetRenderer(IMKOverlay overlay)
    {
        if (FindElement(overlay) is not { } element || MauiContext is not { } context)
            return null;

        element.Handler?.DisconnectHandler();
        return element.ToHandler(context).PlatformView as MKOverlayRenderer;
    }

    // The topmost element under a click: within a circle's radius, inside a polygon, or near a polyline.
    IMapElement? FindClickedElement(CGPoint point, CLLocationCoordinate2D coordinate)
    {
        for (var i = _elements.Count - 1; i >= 0; i--)
        {
            var element = _elements[i];
            if (IsVisible(element) && Contains(element, point, coordinate))
                return element;
        }

        return null;
    }

    bool Contains(IMapElement element, CGPoint point, CLLocationCoordinate2D coordinate)
    {
        switch (element.MapElementId)
        {
            case MKCircle circle:
                using (var center = new CLLocation(circle.Coordinate.Latitude, circle.Coordinate.Longitude))
                using (var clicked = new CLLocation(coordinate.Latitude, coordinate.Longitude))
                    return center.DistanceFrom(clicked) <= circle.Radius;
            case MKPolygon polygon:
                using (var path = CreatePath(polygon))
                    return path.ContainsPoint(point, true);
            case MKPolyline polyline:
                using (var path = CreatePath(polyline))
                using (var stroke = path.CopyByStrokingPath(
                    (nfloat)Math.Max(element.StrokeThickness, PolylineHitWidth), CGLineCap.Round, CGLineJoin.Round, 1))
                    return stroke.ContainsPoint(point, false);
            default:
                return false;
        }
    }

    // The shape's outline in the map view's coordinates, so hit widths are in points at any zoom level.
    CGPath CreatePath(MKMultiPoint shape)
    {
        var path = new CGPath();
        var points = shape.Points;
        for (var i = 0; i < points.Length; i++)
        {
            var point = PlatformView.ConvertCoordinate(MKMapPoint.ToCoordinate(points[i]), PlatformView);
            if (i == 0)
                path.MoveToPoint(point);
            else
                path.AddLineToPoint(point);
        }

        if (shape is MKPolygon)
            path.CloseSubpath();
        return path;
    }

#if NET11_0_OR_GREATER
    static bool IsVisible(IMapElement element) => element.IsVisible;
#else
    static bool IsVisible(IMapElement element) => true;
#endif
}
