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

    // Hit-tests the shape MapKit draws, in map points, where a polyline across the antimeridian runs past the world's
    // edge and a circle is round in the Mercator projection. The click is tried in the world copies on either side too.
    bool Contains(IMapElement element, CLLocationCoordinate2D coordinate)
    {
        var clicked = MKMapPoint.FromCoordinate(coordinate);
        if (element.MapElementId is MKPolyline polyline)
            return PolylineContains(polyline, element.StrokeThickness, clicked);

        using var renderer = element.MapElementId switch
        {
            MKPolygon polygon => (MKOverlayPathRenderer)new MKPolygonRenderer(polygon),
            MKCircle circle => new MKCircleRenderer(circle),
            _ => null,
        };
        if (renderer is null)
            return false;

        renderer.CreatePath();
        if (renderer.Path is not { } path)
            return false;

        foreach (var offset in WorldOffsets)
        {
            if (path.ContainsPoint(renderer.PointForMapPoint(new MKMapPoint(clicked.X + offset, clicked.Y)), true))
                return true;
        }

        return false;
    }

    static double[] WorldOffsets => [0, MKMapSize.World.Width, -MKMapSize.World.Width];

    // The hit width is in screen points, so the line's map points are taken to the view, rotation included.
    bool PolylineContains(MKPolyline polyline, double strokeThickness, MKMapPoint clicked)
    {
        var points = polyline.Points;
        if (points.Length == 0 || MapToView(clicked) is not { } toView)
            return false;

        using var path = new CGPath();
        path.AddLines([.. points.Select(point => toView.TransformPoint(new CGPoint(point.X, point.Y)))]);
        using var stroke = path.CopyByStrokingPath(
            (nfloat)Math.Max(strokeThickness, PolylineHitWidth), CGLineCap.Round, CGLineJoin.Round, 1);
        foreach (var offset in WorldOffsets)
        {
            if (stroke.ContainsPoint(toView.TransformPoint(new CGPoint(clicked.X + offset, clicked.Y)), false))
                return true;
        }

        return false;
    }

    // Without pitch, MKMapView draws map points with one scale and rotation, so three points around the click fix the
    // transform from map points to the view's points, also for map points past the world's edge.
    CGAffineTransform? MapToView(MKMapPoint origin)
    {
        var step = PlatformView.VisibleMapRect.Width / 10;
        if (step <= 0)
            return null;

        var dx = origin.X + step <= MKMapSize.World.Width ? step : -step;
        var dy = origin.Y + step <= MKMapSize.World.Height ? step : -step;
        var o = ToView(origin);
        var x = ToView(new MKMapPoint(origin.X + dx, origin.Y));
        var y = ToView(new MKMapPoint(origin.X, origin.Y + dy));
        var xx = (x.X - o.X) / dx;
        var yx = (x.Y - o.Y) / dx;
        var xy = (y.X - o.X) / dy;
        var yy = (y.Y - o.Y) / dy;
        return new CGAffineTransform((nfloat)xx, (nfloat)yx, (nfloat)xy, (nfloat)yy,
            (nfloat)(o.X - xx * origin.X - xy * origin.Y), (nfloat)(o.Y - yx * origin.X - yy * origin.Y));
    }

    CGPoint ToView(MKMapPoint point) => PlatformView.ConvertCoordinate(MKMapPoint.ToCoordinate(point), PlatformView);

#if NET11_0_OR_GREATER
    static bool IsVisible(IMapElement element) => element.IsVisible;
#else
    static bool IsVisible(IMapElement element) => true;
#endif
}
