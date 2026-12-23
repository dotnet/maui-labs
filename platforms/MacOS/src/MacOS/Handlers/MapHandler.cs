using CoreLocation;
using MapKit;
using Microsoft.Maui.Devices.Sensors;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Maps;
using Microsoft.Maui.Maps.Handlers;
using Microsoft.Maui.Platform;
using IMap = Microsoft.Maui.Maps.IMap;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// The .NET MAUI Maps <c>Map</c> (Microsoft.Maui.Controls.Maps) on an AppKit MKMapView, following .NET MAUI's iOS
/// MapHandler: map type, user location, scroll, zoom and traffic, pins and their callouts, map elements, clicks,
/// MoveToRegion and VisibleRegion.
/// </summary>
public partial class MapHandler : MacOSViewHandler<IMap, MKMapView>, IMapHandler
{
    public static readonly IPropertyMapper<IMap, MapHandler> Mapper =
        new PropertyMapper<IMap, MapHandler>(ViewMapper)
        {
            [nameof(IMap.MapType)] = MapMapType,
            [nameof(IMap.IsShowingUser)] = MapIsShowingUser,
            [nameof(IMap.IsScrollEnabled)] = MapIsScrollEnabled,
            [nameof(IMap.IsTrafficEnabled)] = MapIsTrafficEnabled,
            [nameof(IMap.IsZoomEnabled)] = MapIsZoomEnabled,
            [nameof(IMap.Pins)] = MapPins,
            [nameof(IMap.Elements)] = MapElements,
        };

    public static readonly CommandMapper<IMap, MapHandler> CommandMapper =
        new(ViewCommandMapper)
        {
            [nameof(IMap.MoveToRegion)] = MapMoveToRegion,
            [nameof(IMapHandler.UpdateMapElement)] = MapUpdateMapElement,
#if NET11_0_OR_GREATER
            [nameof(IMap.ShowInfoWindow)] = MapShowInfoWindow,
            [nameof(IMap.HideInfoWindow)] = MapHideInfoWindow,
#endif
        };

    readonly HashSet<IMapPin> _pins = new(ReferenceEqualityComparer.Instance);
    MapDelegate? _mapDelegate;
    CLLocationManager? _locationManager;
    MapSpan? _pendingRegion;

    public MapHandler() : base(Mapper, CommandMapper)
    {
    }

    public MapHandler(IPropertyMapper? mapper, CommandMapper? commandMapper = null)
        : base(mapper ?? Mapper, commandMapper ?? CommandMapper)
    {
    }

    IMap IMapHandler.VirtualView => VirtualView;

    object IMapHandler.PlatformView => PlatformView;

    protected override MKMapView CreatePlatformView() => new() { WantsLayer = true };

    protected override void ConnectHandler(MKMapView platformView)
    {
        base.ConnectHandler(platformView);
        _mapDelegate = new MapDelegate(this);
        platformView.Delegate = _mapDelegate;
        AddClickRecognizer(platformView);
    }

    protected override void DisconnectHandler(MKMapView platformView)
    {
        RemoveClickRecognizer(platformView);
        RemoveMapElements(platformView, [.. _elements]);
        RemovePins(platformView, [.. _pins]);
        platformView.ShowsUserLocation = false;
        platformView.Delegate = null!;
        _mapDelegate?.Dispose();
        _mapDelegate = null;
        _locationManager?.Dispose();
        _locationManager = null;
        base.DisconnectHandler(platformView);
    }

    // A map has no content size: like WebView, it takes its size requests, else the space it is offered.
    public override Size GetDesiredSize(double widthConstraint, double heightConstraint) =>
        WebViewSizing.Measure(VirtualView, widthConstraint, heightConstraint);

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        if (_pendingRegion is { } region && HasSize(PlatformView))
        {
            _pendingRegion = null;
            PlatformView.SetRegion(ToRegion(region), false);
        }
    }

    public static void MapMapType(MapHandler handler, IMap map) =>
        handler.PlatformView.MapType = map.MapType switch
        {
            MapType.Satellite => MKMapType.Satellite,
            MapType.Hybrid => MKMapType.Hybrid,
            _ => MKMapType.Standard,
        };

    public static void MapIsShowingUser(MapHandler handler, IMap map)
    {
        if (map.IsShowingUser)
        {
            // As on iOS: ask for when-in-use access (the app's Info.plist must describe why). A no-op once decided.
            handler._locationManager ??= new CLLocationManager();
            handler._locationManager.RequestWhenInUseAuthorization();
        }

        handler.PlatformView.ShowsUserLocation = map.IsShowingUser;
    }

    public static void MapIsScrollEnabled(MapHandler handler, IMap map) =>
        handler.PlatformView.ScrollEnabled = map.IsScrollEnabled;

    public static void MapIsTrafficEnabled(MapHandler handler, IMap map) =>
        handler.PlatformView.ShowsTraffic = map.IsTrafficEnabled;

    public static void MapIsZoomEnabled(MapHandler handler, IMap map) =>
        handler.PlatformView.ZoomEnabled = map.IsZoomEnabled;

    public static void MapPins(MapHandler handler, IMap map) => handler.UpdatePins();

    public static void MapMoveToRegion(MapHandler handler, IMap map, object? arg)
    {
#if NET11_0_OR_GREATER
        if (arg is MoveToRegionRequest request)
        {
            if (request.Region is { } region)
                handler.MoveToRegion(region, request.Animated);
            return;
        }
#endif
        if (arg is MapSpan span)
            handler.MoveToRegion(span, animated: true);
    }

    void MoveToRegion(MapSpan span, bool animated)
    {
        // MapKit fits a region to the view's size, so one set before the map has a size (a Map moved to a region in
        // its page's constructor) ends up off-centre: it is set again once the map is arranged.
        _pendingRegion = HasSize(PlatformView) ? null : span;
        PlatformView.SetRegion(ToRegion(span), animated);
    }

    static bool HasSize(MKMapView mapView) => mapView.Bounds.Width > 0 && mapView.Bounds.Height > 0;

    static MKCoordinateRegion ToRegion(MapSpan span) => new(
        new CLLocationCoordinate2D(span.Center.Latitude, span.Center.Longitude),
        new MKCoordinateSpan(span.LatitudeDegrees, span.LongitudeDegrees));

    // Adds the annotations of new pins and removes those of pins that left the map, keeping the others (and any
    // selection) in place. Pins compare by reference: Pin.Equals compares their values.
    void UpdatePins()
    {
        if (MauiContext is not { } context)
            return;

        var pins = VirtualView.Pins;
        var current = new HashSet<IMapPin>(pins, ReferenceEqualityComparer.Instance);
        RemovePins(PlatformView, [.. _pins.Where(pin => !current.Contains(pin))]);

        foreach (var pin in pins.Where(pin => !_pins.Contains(pin)))
        {
            if (pin.ToHandler(context).PlatformView is IMKAnnotation annotation)
            {
                pin.MarkerId = annotation;
                _pins.Add(pin);
                PlatformView.AddAnnotation(annotation);
            }
        }
    }

    void RemovePins(MKMapView mapView, IMapPin[] pins)
    {
        var annotations = new List<IMKAnnotation>(pins.Length);
        foreach (var pin in pins)
        {
            if (pin.MarkerId is IMKAnnotation annotation)
                annotations.Add(annotation);
            pin.MarkerId = null;
            _pins.Remove(pin);
        }

        if (annotations.Count > 0)
            mapView.RemoveAnnotations([.. annotations]);
    }

    void OnRegionChanged(MKMapView mapView)
    {
        var region = mapView.Region;
        VirtualView.VisibleRegion = new MapSpan(
            new Location(region.Center.Latitude, region.Center.Longitude),
            region.Span.LatitudeDelta,
            region.Span.LongitudeDelta);
    }

    void OnUserLocationUpdated(MKUserLocation userLocation)
    {
#if NET11_0_OR_GREATER
        if (userLocation.Location is { } location)
            VirtualView.UserLocationUpdated(new Location(location.Coordinate.Latitude, location.Coordinate.Longitude));
#endif
    }

    sealed class MapDelegate(MapHandler handler) : MKMapViewDelegate
    {
        readonly WeakReference<MapHandler> _handler = new(handler);

        MapHandler? Handler => _handler.TryGetTarget(out var target) && target.VirtualView is not null ? target : null;

        public override void RegionChanged(MKMapView mapView, bool animated) => Handler?.OnRegionChanged(mapView);

        public override void DidUpdateUserLocation(MKMapView mapView, MKUserLocation userLocation) =>
            Handler?.OnUserLocationUpdated(userLocation);

        public override MKOverlayRenderer OverlayRenderer(MKMapView mapView, IMKOverlay overlay) =>
            Handler?.GetRenderer(overlay) ?? new MKOverlayRenderer(overlay);

        public override void DidSelectAnnotationView(MKMapView mapView, MKAnnotationView view) =>
            Handler?.OnAnnotationSelected(mapView, view);

        public override void DidDeselectAnnotationView(MKMapView mapView, MKAnnotationView view) =>
            Handler?.CloseCallout();
    }
}
