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
    IMapElement? FindClickedElement(CLLocationCoordinate2D coordinate)
    {
        for (var i = _elements.Count - 1; i >= 0; i--)
        {
            var element = _elements[i];
            if (IsVisible(element) && Contains(element, coordinate))
                return element;
        }

        return null;
    }

    // Hit-tests the shape MapKit draws: the renderer's path, in map points, where a polyline across the antimeridian
    // runs past the world's edge and a circle is round in the Mercator projection. The click is tried in the world
    // copies on either side too, and screen-point widths are converted at the current zoom.
    bool Contains(IMapElement element, CLLocationCoordinate2D coordinate)
    {
        using var renderer = element.MapElementId switch
        {
            MKPolygon polygon => (MKOverlayPathRenderer)new MKPolygonRenderer(polygon),
            MKPolyline polyline => new MKPolylineRenderer(polyline),
            MKCircle circle => new MKCircleRenderer(circle),
            _ => null,
        };
        if (renderer is null)
            return false;

        renderer.CreatePath();
        if (renderer.Path is not { } path || PlatformView.VisibleMapRect.Width <= 0)
            return false;

        var mapPointsPerPoint = PlatformView.VisibleMapRect.Width / PlatformView.Bounds.Width;
        using var stroke = renderer is MKPolylineRenderer
            ? path.CopyByStrokingPath(
                (nfloat)(Math.Max(element.StrokeThickness, PolylineHitWidth) * mapPointsPerPoint),
                CGLineCap.Round, CGLineJoin.Round, 1)
            : null;

        var clicked = MKMapPoint.FromCoordinate(coordinate);
        var world = MKMapSize.World.Width;
        foreach (var offset in (ReadOnlySpan<double>)[0, world, -world])
        {
            var point = renderer.PointForMapPoint(new MKMapPoint(clicked.X + offset, clicked.Y));
            if (stroke?.ContainsPoint(point, false) ?? path.ContainsPoint(point, true))
                return true;
        }

        return false;
    }

#if NET11_0_OR_GREATER
    static bool IsVisible(IMapElement element) => element.IsVisible;
#else
    static bool IsVisible(IMapElement element) => true;
#endif
}
