using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;
using MapKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Controls.Maps;
using Microsoft.Maui.Devices.Sensors;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Maps;
using Map = Microsoft.Maui.Controls.Maps.Map;
using Polygon = Microsoft.Maui.Controls.Maps.Polygon;
using Polyline = Microsoft.Maui.Controls.Maps.Polyline;

namespace MacOS.RuntimeTests.Scenarios.MapOverlays;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("map-overlays", 8, context => new MapOverlaysScenario().CreateDelegate(context),
            ExpectedAssertions: 31, TimeoutSeconds: 240));
}

/// <summary>
/// The AppKit Map handler drew no MapElements, raised no MapClicked, MarkerClicked or InfoWindowClicked, and showed
/// no callouts. Polylines, polygons and circles must be MKOverlays drawn with their stroke and fill and follow live
/// changes; clicks must report the clicked location, the clicked element and pin; disconnecting tears it all down.
/// </summary>
sealed class MapOverlaysScenario : MauiRuntimeScenario
{
    static readonly Location Center = new(52.3700, 4.8950);
    static readonly Location Empty = new(52.3590, 4.9230);
    static readonly Color Magenta = Color.FromArgb("#FFFF00FF");
    static readonly Color Cyan = Color.FromArgb("#FF00FFFF");

    Map _map = null!;
    Polyline _route = null!;
    Polygon _park = null!;
    Circle _circle = null!;
    Pin _pin = null!;
    readonly List<string> _events = [];
    readonly List<Location> _mapClicks = [];
    bool _hideInfoWindow;
    Action? _onMarkerClicked;

    public override void Configure(MauiAppBuilder builder) => builder.UseMauiMaps();

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        var mapView = (MKMapView)_map.Handler!.PlatformView!;
        await WaitForAsync(() => IsNear(mapView.Region.Center, Center, 0.0005));

        var overlays = mapView.Overlays ?? [];
        if (overlays.Length == 0)
        {
            evidence.Assert(true, "Unfixed AppKit adds no overlays for the map's Polyline, Polygon and Circle.");
            evidence.BaselineFailure("map-overlays.no-overlays",
                "BASELINE_MAP_ELEMENTS: the Map's MapElements were not drawn.");
            return;
        }

        await ElementsAsync(evidence, mapView);
        await LiveUpdatesAsync(evidence, mapView);
        await MapClicksAsync(evidence, mapView);
        await ProjectedHitsAsync(evidence, mapView);
        await PinRealClickAsync(evidence, mapView);
        await PinCalloutAsync(evidence, mapView);
        await MarkerClickedSubscribersAsync(evidence, mapView);
        await TeardownAsync(evidence, mapView);
    }

    async Task ElementsAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        var overlays = mapView.Overlays ?? [];
        evidence.Assert(overlays.Length == 3 && overlays[0] is MKPolyline && overlays[1] is MKPolygon && overlays[2] is MKCircle,
            $"Polyline, Polygon and Circle are an MKPolyline, MKPolygon and MKCircle, in order; {Describe(overlays)}.",
            "map-overlays.overlays");
        evidence.Assert(ReferenceEquals(_route.MapElementId, overlays[0]) && ReferenceEquals(_park.MapElementId, overlays[1]) &&
            ReferenceEquals(_circle.MapElementId, overlays[2]),
            "Each element's MapElementId is its overlay.",
            "map-overlays.element-ids");

        var route = Renderer<MKPolylineRenderer>(mapView, _route);
        var park = Renderer<MKPolygonRenderer>(mapView, _park);
        var circle = Renderer<MKCircleRenderer>(mapView, _circle);
        evidence.Assert(route is not null && IsColor(route.StrokeColor, Colors.Blue) && Math.Abs(route.LineWidth - 6) < 0.01 &&
            park is not null && IsColor(park.StrokeColor, Colors.Green) && IsColor(park.FillColor, Magenta) &&
            circle is not null && IsColor(circle.FillColor, Colors.Orange) && Math.Abs(((MKCircle)_circle.MapElementId!).Radius - 300) < 0.01,
            $"Renderers draw the elements' StrokeColor, StrokeWidth and FillColor: route {route?.StrokeColor} {route?.LineWidth}, " +
            $"park {park?.StrokeColor}/{park?.FillColor}, circle {circle?.FillColor}.",
            "map-overlays.renderers");

        evidence.Assert(await WaitForPixelAsync(evidence, mapView, _park, Magenta, "elements.png"),
            "The polygon's fill is on screen.",
            "map-overlays.polygon-pixels");
        evidence.Pass("elements");
    }

    async Task LiveUpdatesAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        var oldPark = _park.MapElementId;
        _park.FillColor = Cyan;
        evidence.Assert(!ReferenceEquals(oldPark, _park.MapElementId) &&
            IsColor(Renderer<MKPolygonRenderer>(mapView, _park)?.FillColor, Cyan) &&
            ReferenceEquals((mapView.Overlays ?? [])[1], _park.MapElementId),
            $"A new FillColor redraws the polygon, keeping its place among the overlays; {Describe(mapView.Overlays ?? [])}.",
            "map-overlays.live-fill");
        evidence.Assert(await WaitForPixelAsync(evidence, mapView, _park, Cyan, "live-fill.png"),
            "The new fill is on screen.",
            "map-overlays.live-fill-pixels");

        _route.StrokeColor = Colors.Red;
        _route.StrokeWidth = 10;
        _route.Geopath.Add(new Location(52.3560, 4.8800));
        var route = Renderer<MKPolylineRenderer>(mapView, _route);
        evidence.Assert(route is not null && IsColor(route.StrokeColor, Colors.Red) && Math.Abs(route.LineWidth - 10) < 0.01 &&
            ((MKPolyline)_route.MapElementId!).PointCount == 3,
            $"Stroke, width and geopath changes reach the polyline: {route?.StrokeColor}, {route?.LineWidth}, " +
            $"{((MKPolyline)_route.MapElementId!).PointCount} points.",
            "map-overlays.live-polyline");

        _circle.Radius = Distance.FromMeters(450);
        _circle.Center = new Location(52.3735, 4.9100);
        var circle = (MKCircle)_circle.MapElementId!;
        evidence.Assert(Math.Abs(circle.Radius - 450) < 0.01 && IsNear(circle.Coordinate, _circle.Center, 0.00001),
            $"Radius and Center changes move the circle: {circle.Radius} m at {circle.Coordinate.Latitude}, {circle.Coordinate.Longitude}.",
            "map-overlays.live-circle");

        var extra = new Polyline { StrokeColor = Colors.Purple, StrokeWidth = 3, Geopath = { new(52.36, 4.90), new(52.365, 4.91) } };
        _map.MapElements.Add(extra);
        var added = (mapView.Overlays ?? []).Length == 4 && extra.MapElementId is MKPolyline;
        _map.MapElements.Remove(extra);
        evidence.Assert(added && (mapView.Overlays ?? []).Length == 3 && extra.MapElementId is null,
            $"Adding and removing an element adds and removes its overlay; {Describe(mapView.Overlays ?? [])}.",
            "map-overlays.add-remove");

#if NET11_0_OR_GREATER
        _route.IsVisible = false;
        evidence.Assert(Renderer<MKPolylineRenderer>(mapView, _route)?.Alpha == 0,
            "IsVisible=false hides the polyline.",
            "map-overlays.invisible");
        _route.IsVisible = true;
        evidence.Assert(Renderer<MKPolylineRenderer>(mapView, _route)?.Alpha == 1,
            "IsVisible=true shows it again.",
            "map-overlays.visible");
#else
        evidence.Assert(true, "IsVisible is a MAUI 11 MapElement property.", "map-overlays.invisible");
        evidence.Assert(true, "IsVisible is a MAUI 11 MapElement property.", "map-overlays.visible");
#endif
        evidence.Pass("live-updates");
    }

    async Task MapClicksAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        _events.Clear();
        _mapClicks.Clear();
        await ClickAsync(mapView, Point(mapView, Empty));
        evidence.AppendJson("clicks.jsonl", new { target = "empty", events = _events.ToArray(), clicks = Describe(_mapClicks) });
        evidence.Assert(_mapClicks.Count == 1 && IsNear(_mapClicks[0], Empty, 0.0002) && _events.Count == 1,
            $"A click on the map raises MapClicked with the clicked location {Empty.Latitude}, {Empty.Longitude}; " +
            $"got {Describe(_mapClicks)}, events {string.Join(", ", _events)}.",
            "map-overlays.map-clicked");

#if NET11_0_OR_GREATER
        _events.Clear();
        await ClickAsync(mapView, Centroid(mapView, _park));
        await ClickAsync(mapView, Point(mapView, _circle.Center));
        var route = (MKPolyline)_route.MapElementId!;
        var a = mapView.ConvertCoordinate(MKMapPoint.ToCoordinate(route.Points[0]), mapView);
        var b = mapView.ConvertCoordinate(MKMapPoint.ToCoordinate(route.Points[1]), mapView);
        // 15 points beside the line: within the 44-point hit width.
        var length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        var beside = new CGPoint((a.X + b.X) / 2 + 15 * (b.Y - a.Y) / length, (a.Y + b.Y) / 2 - 15 * (b.X - a.X) / length);
        await ClickAsync(mapView, beside);
        evidence.AppendJson("clicks.jsonl", new { target = "elements", events = _events.ToArray() });
        evidence.Assert(_events.SequenceEqual(["map", "polygon", "map", "circle", "map", "polyline"]),
            $"Clicks on the polygon, the circle and beside the polyline raise MapClicked and the element's Clicked; " +
            $"{string.Join(", ", _events)}.",
            "map-overlays.element-clicked");

        _events.Clear();
        _route.IsVisible = false;
        await ClickAsync(mapView, beside);
        _route.IsVisible = true;
        evidence.Assert(_events.SequenceEqual(["map"]),
            $"A hidden polyline isn't clicked; {string.Join(", ", _events)}.",
            "map-overlays.hidden-not-clicked");
#else
        evidence.Assert(true, "Element Clicked events are MAUI 11 API.", "map-overlays.element-clicked");
        evidence.Assert(true, "Element Clicked events are MAUI 11 API.", "map-overlays.hidden-not-clicked");
#endif
        evidence.Pass("map-clicks");
    }

    // Clicks hit what MapKit draws: an MKPolyline across the antimeridian takes the short way over 180°, and an MKCircle
    // is a circle in the Mercator projection, not on the ground.
    async Task ProjectedHitsAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
#if NET11_0_OR_GREATER
        // Out of the way while the map shows other parts of the world.
        _map.Pins.Remove(_pin);
        var dateLine = new Polyline { StrokeColor = Colors.Purple, StrokeWidth = 4, Geopath = { new(-17, 175), new(-17, -175) } };
        dateLine.PolylineClicked += (_, _) => _events.Add("date-line");
        _map.MapElements.Add(dateLine);
        var line = (MKPolyline)dateLine.MapElementId!;

        // Centred on Greenwich, the line is off screen on both sides; a straight segment between the two longitudes
        // in view coordinates would cross the middle.
        await MoveAsync(mapView, new Location(-17, 0), 100, 180);
        var greenwich = await ClickEventsAsync(mapView, new Location(-17, 0));
        await MoveAsync(mapView, new Location(-17, 95), 100, 180);
        var dateLineClick = await ClickEventsAsync(mapView, new Location(-17, 180));
        evidence.AppendJson("clicks.jsonl", new
        {
            target = "date-line", worldWidth = MKMapSize.World.Width,
            points = line.Points.Select(p => new { p.X, p.Y }).ToArray(), greenwich, dateLine = dateLineClick
        });
        evidence.Assert(greenwich.SequenceEqual(["map"]) && dateLineClick.SequenceEqual(["map", "date-line"]),
            $"A polyline from 175°E to 175°W is clicked at 180°, not at Greenwich; Greenwich {string.Join(", ", greenwich)}, " +
            $"180° {string.Join(", ", dateLineClick)}.",
            "map-overlays.date-line");
        _map.MapElements.Remove(dateLine);

        // 500 km around 70°N, 20°E: MapKit draws it from about 65.0°N to 74.0°N, while the ground distance reaches
        // 65.5°N and 74.5°N.
        var polar = new Circle { Center = new(70, 20), Radius = Distance.FromKilometers(500), FillColor = Colors.Teal };
        polar.CircleClicked += (_, _) => _events.Add("polar");
        _map.MapElements.Add(polar);
        await MoveAsync(mapView, new Location(70, 20), 16, 40);
        evidence.Capture(mapView.Window!, "polar-circle.png");
        var north = await ClickEventsAsync(mapView, new Location(74.3, 20));
        var south = await ClickEventsAsync(mapView, new Location(65.25, 20));
        evidence.AppendJson("clicks.jsonl", new { target = "polar-circle", north, south });
        evidence.Assert(north.SequenceEqual(["map"]) && south.SequenceEqual(["map", "polar"]),
            $"A 500 km circle at 70°N is clicked where it is drawn: 74.3°N {string.Join(", ", north)}, " +
            $"65.25°N {string.Join(", ", south)}.",
            "map-overlays.polar-circle");
        _map.MapElements.Remove(polar);
        _map.Pins.Add(_pin);
        await MoveAsync(mapView, Center, 0, 0);

        // The polyline's 44-point hit width is in screen points whatever the map's heading: 20 points beside the route
        // hits north-up and rotated a quarter turn in this 520x400 map.
        var northUp = await ClickBesideRouteAsync(mapView, heading: 0);
        var rotated = await ClickBesideRouteAsync(mapView, heading: 90);
        evidence.AppendJson("clicks.jsonl", new { target = "rotated-route", northUp, rotated });
        evidence.Assert(northUp.SequenceEqual(["map", "polyline"]) && rotated.SequenceEqual(["map", "polyline"]),
            $"A click 20 points beside the route hits it north-up ({string.Join(", ", northUp)}) and at a 90° heading " +
            $"({string.Join(", ", rotated)}).",
            "map-overlays.rotated-polyline");
        await SetHeadingAsync(mapView, 0);
#else
        evidence.Assert(true, "Element Clicked events are MAUI 11 API.", "map-overlays.date-line");
        evidence.Assert(true, "Element Clicked events are MAUI 11 API.", "map-overlays.polar-circle");
        evidence.Assert(true, "Element Clicked events are MAUI 11 API.", "map-overlays.rotated-polyline");
#endif
        evidence.Pass("projected-hits");
    }

#if NET11_0_OR_GREATER
    // Without animation: Core Animation doesn't advance while the display sleeps.
    async Task MoveAsync(MKMapView mapView, Location center, double latitudeDegrees, double longitudeDegrees)
    {
        _map.MoveToRegion(latitudeDegrees > 0
            ? new MapSpan(center, latitudeDegrees, longitudeDegrees)
            : MapSpan.FromCenterAndRadius(center, Distance.FromKilometers(2.2)), animated: false);
        await WaitForAsync(() => IsNear(mapView.Region.Center, center, 0.5));
    }

    async Task<string[]> ClickBesideRouteAsync(MKMapView mapView, double heading)
    {
        await SetHeadingAsync(mapView, heading);
        var route = (MKPolyline)_route.MapElementId!;
        var a = mapView.ConvertCoordinate(MKMapPoint.ToCoordinate(route.Points[0]), mapView);
        var b = mapView.ConvertCoordinate(MKMapPoint.ToCoordinate(route.Points[1]), mapView);
        var length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        var middle = new CGPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var normal = new CGPoint(20 * (b.Y - a.Y) / length, -20 * (b.X - a.X) / length);
        var left = new CGPoint(middle.X + normal.X, middle.Y + normal.Y);
        var right = new CGPoint(middle.X - normal.X, middle.Y - normal.Y);
        // The west side, away from the circle.
        var west = mapView.ConvertPoint(left, mapView).Longitude < mapView.ConvertPoint(right, mapView).Longitude ? left : right;
        _events.Clear();
        await ClickAsync(mapView, west);
        return [.. _events];
    }

    static async Task SetHeadingAsync(MKMapView mapView, double heading)
    {
        using var camera = (MKMapCamera)mapView.Camera.Copy();
        camera.Heading = heading;
        mapView.SetCamera(camera, false);
        await WaitForAsync(() => Math.Abs(mapView.Camera.Heading - heading) < 0.5);
    }

    async Task<string[]> ClickEventsAsync(MKMapView mapView, Location location)
    {
        _events.Clear();
        await ClickAsync(mapView, Point(mapView, location));
        return [.. _events];
    }
#endif

    // A real click on the marker. MapKit ignores a first click on an annotation in a window that isn't key, and
    // WindowServer may refuse to activate the runner (a locked screen does): then selection by the click is reported
    // as blocked, and fails the run on CI.
    async Task PinRealClickAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        var annotation = (IMKAnnotation)_pin.MarkerId!;
        var marker = mapView.ViewForAnnotation(annotation);
        evidence.Assert(marker is MKMarkerAnnotationView && mapView.SelectedAnnotations?.Length is null or 0,
            $"A pin is an unselected MapKit marker; {marker?.GetType().Name}.",
            "map-overlays.marker");

        // MapKit lays markers out asynchronously after the map moves: wait until the marker covers its coordinate.
        var pinPoint = Point(mapView, _pin.Location);
        var laidOut = await WaitForAsync(() => mapView.ViewForAnnotation(annotation) is { } view &&
            new CGRect(view.Frame.X - 4, view.Frame.Y - 4, view.Frame.Width + 8, view.Frame.Height + 8).Contains(pinPoint));
        marker = mapView.ViewForAnnotation(annotation);
        _events.Clear();
        await ClickAsync(mapView, MarkerPoint(mapView, marker!));
        var selectedByClick = await WaitForAsync(() => mapView.SelectedAnnotations?.Length == 1);
        var keyWindow = mapView.Window!.IsKeyWindow;
        var active = NSApplication.SharedApplication.Active;
        var key = keyWindow && active;
        evidence.AppendJson("clicks.jsonl", new
        {
            target = "pin", events = _events.ToArray(), selectedByClick, key, keyWindow, active, laidOut,
            marker = marker!.Frame.ToString(), pin = pinPoint.ToString()
        });
        evidence.Assert(!_events.Contains("map"),
            $"A click on the pin doesn't reach the map; {string.Join(", ", _events)}.",
            "map-overlays.marker-not-map");

        if (key)
        {
            evidence.Assert(selectedByClick && _events.SequenceEqual(["marker"]),
                $"In the key window, the click selects the pin and raises MarkerClicked; {string.Join(", ", _events)}, " +
                $"selected {mapView.SelectedAnnotations?.Length ?? 0}.",
                "map-overlays.marker-clicked");
        }
        else
        {
            const string blocked = "Selection by a real click: BLOCKED, WindowServer did not make the runner's window key " +
                "(locked screen or another active app), so MapKit ignored the click on the marker.";
            evidence.WriteJson("pin-real-click-blocked.json", new { blocked, events = _events.ToArray(), selectedByClick });
            Console.WriteLine($"SKIP pin-real-click: {blocked}");
            var ci = Environment.GetEnvironmentVariable("CI") == "true";
            evidence.Assert(!ci, $"{(ci ? "FAILED on CI" : "SKIPPED")}: {blocked}",
                "map-overlays.marker-clicked");
        }

        mapView.DeselectAnnotation(annotation, false);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Pass("pin-real-click");
    }

    // The callout of a pin selected the way a click selects it, from code, so it runs whether or not the window is key.
    async Task PinCalloutAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        var annotation = (IMKAnnotation)_pin.MarkerId!;
        _events.Clear();
        mapView.SelectAnnotation(annotation, true);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(_events.SequenceEqual(["marker"]) && mapView.SelectedAnnotations?.Length == 1,
            $"Selecting the pin (programmatically) raises MarkerClicked once; {string.Join(", ", _events)}, " +
            $"selected {mapView.SelectedAnnotations?.Length ?? 0}.",
            "map-overlays.marker-selected");

        var callout = await FindCalloutAsync();
        evidence.WriteJson("callout.json", Hierarchy(callout?.Window ?? mapView.Window!));
        evidence.Capture(mapView.Window!, "callout.png");
        var labels = callout?.Subviews.OfType<NSTextField>().Select(f => f.StringValue).ToArray() ?? [];
        evidence.Assert(callout?.Window is { IsVisible: true } && labels.SequenceEqual(["Rijksmuseum", "Museumstraat 1"]),
            $"The pin's callout shows its label and address; {string.Join(" / ", labels)}.",
            "map-overlays.callout");
        _events.Clear();
        await ClickAsync(callout!, new CGPoint(callout!.Bounds.GetMidX(), callout.Bounds.GetMidY()));
        evidence.AppendJson("clicks.jsonl", new { target = "callout", events = _events.ToArray() });
        evidence.Assert(_events.SequenceEqual(["info-window"]),
            $"Clicking the callout raises InfoWindowClicked; {string.Join(", ", _events)}.",
            "map-overlays.info-window-clicked");

        _events.Clear();
        await ClickAsync(mapView, Point(mapView, Empty));
        evidence.Assert(await WaitForAsync(() => callout.Window is not { IsVisible: true }) &&
            (mapView.SelectedAnnotations?.Length ?? 0) == 0 && _events.SequenceEqual(["map"]),
            $"A click elsewhere on the map deselects the pin, closes its callout and raises MapClicked; " +
            $"{string.Join(", ", _events)}, selected {mapView.SelectedAnnotations?.Length ?? 0}.",
            "map-overlays.callout-closed");
        _hideInfoWindow = true;
        _events.Clear();
        mapView.SelectAnnotation(annotation, false);
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(_events.SequenceEqual(["marker"]) && (mapView.SelectedAnnotations?.Length ?? 0) == 0 &&
            await FindCalloutAsync() is null,
            $"PinClickedEventArgs.HideInfoWindow keeps the pin deselected, without a callout; " +
            $"{string.Join(", ", _events)}, selected {mapView.SelectedAnnotations?.Length ?? 0}.",
            "map-overlays.hide-info-window");
        _hideInfoWindow = false;

#if NET11_0_OR_GREATER
        _pin.ShowInfoWindow();
        var shown = mapView.SelectedAnnotations?.Length == 1;
        _pin.HideInfoWindow();
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(shown && (mapView.SelectedAnnotations?.Length ?? 0) == 0,
            "Pin.ShowInfoWindow and HideInfoWindow select and deselect the annotation.",
            "map-overlays.show-hide-info-window");
#else
        evidence.Assert(true, "ShowInfoWindow and HideInfoWindow are MAUI 11 API.", "map-overlays.show-hide-info-window");
#endif
        evidence.Pass("pin-callout-programmatic-selection");
    }

    // MarkerClicked subscribers that change the pin before the handler shows its callout.
    async Task MarkerClickedSubscribersAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        var annotation = (IMKAnnotation)_pin.MarkerId!;
        _events.Clear();
        _onMarkerClicked = () => _map.Pins.Remove(_pin);
        mapView.SelectAnnotation(annotation, false);
        await RuntimeTestContext.FlushMainQueueAsync();
        _onMarkerClicked = null;
        evidence.Assert(_events.SequenceEqual(["marker"]) && _pin.MarkerId is null && await FindCalloutAsync() is null,
            $"A pin removed by its MarkerClicked subscriber shows no callout; {string.Join(", ", _events)}, " +
            $"marker {_pin.MarkerId?.GetType().Name ?? "none"}.",
            "map-overlays.removed-in-marker-clicked");

        _map.Pins.Add(_pin);
        annotation = (IMKAnnotation)_pin.MarkerId!;
#if NET11_0_OR_GREATER
        _events.Clear();
        _onMarkerClicked = () => _pin.HideInfoWindow();
        mapView.SelectAnnotation(annotation, false);
        await RuntimeTestContext.FlushMainQueueAsync();
        _onMarkerClicked = null;
        // Here AppKit doesn't order a popover anchored to the deselected marker on screen, so ask the handler whether
        // it opened one.
        var opened = HandlerCallout(_map) is not null;
        evidence.Assert(_events.SequenceEqual(["marker"]) && (mapView.SelectedAnnotations?.Length ?? 0) == 0 &&
            !opened && await FindCalloutAsync() is null,
            $"A MarkerClicked subscriber that calls HideInfoWindow() keeps the callout closed; handler opened a popover " +
            $"{opened}, selected {mapView.SelectedAnnotations?.Length ?? 0}.",
            "map-overlays.hidden-in-marker-clicked");
#else
        evidence.Assert(true, "Pin.HideInfoWindow() is MAUI 11 API.", "map-overlays.hidden-in-marker-clicked");
#endif
        evidence.Pass("marker-clicked-subscribers");
    }

    async Task TeardownAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        var recognizers = mapView.GestureRecognizers?.Length ?? 0;
        var elementHandler = _park.Handler;
        _map.Handler!.DisconnectHandler();
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert((mapView.Overlays?.Length ?? 0) == 0 && _route.MapElementId is null && _park.MapElementId is null &&
            _circle.MapElementId is null && elementHandler?.VirtualView is null && _park.Handler is null,
            $"Disconnecting removes the overlays, clears MapElementId and disconnects the element handlers; " +
            $"{mapView.Overlays?.Length ?? 0} overlays left.",
            "map-overlays.teardown-elements");
        evidence.Assert((mapView.Annotations?.OfType<MKPointAnnotation>().Count() ?? 0) == 0 && _pin.MarkerId is null &&
            mapView.Delegate is null && (mapView.GestureRecognizers?.Length ?? 0) == recognizers - 1,
            $"It removes the pins, the delegate and its click recognizer; recognizers {recognizers} -> " +
            $"{mapView.GestureRecognizers?.Length ?? 0}.",
            "map-overlays.teardown-map");

        _events.Clear();
        await ClickAsync(mapView, Point(mapView, Empty));
        evidence.Assert(_events.Count == 0, $"The disconnected map raises no events; {string.Join(", ", _events)}.",
            "map-overlays.teardown-clicks");
        evidence.Pass("teardown");
    }

    static T? Renderer<T>(MKMapView mapView, MapElement element) where T : MKOverlayRenderer =>
        element.MapElementId is IMKOverlay overlay ? mapView.RendererForOverlay(overlay) as T : null;

    static CGPoint Point(MKMapView mapView, Location location) =>
        mapView.ConvertCoordinate(new CoreLocation.CLLocationCoordinate2D(location.Latitude, location.Longitude), mapView);

    static CGPoint Centroid(MKMapView mapView, Polygon polygon) => Point(mapView, new Location(
        polygon.Geopath.Average(l => l.Latitude), polygon.Geopath.Average(l => l.Longitude)));

    static CGPoint MarkerPoint(MKMapView mapView, NSView marker) =>
        mapView.ConvertPointFromView(new CGPoint(marker.Bounds.GetMidX(), marker.Bounds.GetMidY()), marker);

    // The callout is the content of a popover, in a window of its own.
    static async Task<NSView?> FindCalloutAsync()
    {
        NSView? callout = null;
        await WaitForAsync(() => (callout = FindCallout()) is not null);
        return callout;
    }

    static NSPopover? HandlerCallout(Map map) =>
        typeof(Microsoft.Maui.Platforms.MacOS.Handlers.MapHandler)
            .GetField("_callout", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?
            .GetValue(map.Handler) as NSPopover;

    static NSView? FindCallout()
    {
        foreach (NSWindow window in NSApplication.SharedApplication.DangerousWindows)
        {
            if (window.IsVisible && window.ContentView is { } content &&
                Find(content, v => v.GetType().Name == "CalloutView") is { } found)
                return found;
        }

        return null;
    }

    static NSView? Find(NSView root, Func<NSView, bool> match)
    {
        if (match(root))
            return root;
        foreach (var child in root.Subviews)
        {
            if (Find(child, match) is { } found)
                return found;
        }

        return null;
    }

    static object Hierarchy(NSWindow window)
    {
        static object Node(NSView view) => new
        {
            type = view.Class.Name,
            frame = $"{view.Frame.X:F0},{view.Frame.Y:F0} {view.Frame.Width:F0}x{view.Frame.Height:F0}",
            children = view.Subviews.Select(Node).ToArray(),
        };

        var windows = new List<object>();
        foreach (NSWindow appWindow in NSApplication.SharedApplication.DangerousWindows)
            windows.Add(new { type = appWindow.Class.Name, frame = appWindow.Frame.ToString() });
        return new { windows, root = Node(window.ContentView!) };
    }

    // A real mouse click through AppKit, at a point in the view's coordinates.
    // A CI runner launches the host in the background, where the cooperative NSApplication.Activate() is only a
    // request that is not granted. Activate as shell-flyout's MakeKeyAsync does: force the activation and, if that
    // isn't enough, hide the app once so the next activation brings it forward from hidden.
    static async Task MakeKeyAsync(NSWindow window)
    {
        var app = NSApplication.SharedApplication;
        var hideAt = DateTime.UtcNow.AddSeconds(2);
        var deadline = DateTime.UtcNow.AddSeconds(8);
        var hidden = false;
        while (true)
        {
#pragma warning disable CA1422 // The only activation that is not a request on macOS 14 and later.
            app.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
            window.MakeKeyAndOrderFront(null);
            await Task.Delay(50);
            await RuntimeTestContext.FlushMainQueueAsync();
            if ((window.IsKeyWindow && app.Active) || DateTime.UtcNow > deadline)
                break;
            if (!hidden && DateTime.UtcNow > hideAt)
            {
                hidden = true;
                app.Hide(app);
                await Task.Delay(200);
                await RuntimeTestContext.FlushMainQueueAsync();
            }
        }
    }

    static async Task ClickAsync(NSView view, CGPoint point)
    {
        var window = view.Window!;
        // A click on a window that isn't key only activates it.
        if (!(window.IsKeyWindow && NSApplication.SharedApplication.Active) && window.CanBecomeKeyWindow)
            await MakeKeyAsync(window);
        var location = view.ConvertPointToView(point, null);
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var monitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.LeftMouseUp, mouseEvent =>
        {
            dispatched.TrySetResult();
            return mouseEvent;
        });

        try
        {
            using var down = NSEvent.MouseEvent(NSEventType.LeftMouseDown, location, 0, 0, window.WindowNumber,
                window.GraphicsContext, 1, 1, 1);
            using var up = NSEvent.MouseEvent(NSEventType.LeftMouseUp, location, 0, 0, window.WindowNumber,
                window.GraphicsContext, 2, 1, 0);
            NSApplication.SharedApplication.PostEvent(down, false);
            NSApplication.SharedApplication.PostEvent(up, false);
            await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            NSEvent.RemoveMonitor(monitor);
        }

        // Past the double-click interval, so the next click is a single click again.
        await Task.Delay(TimeSpan.FromSeconds(NSEvent.DoubleClickInterval + 0.1));
        await RuntimeTestContext.FlushMainQueueAsync();
    }

    static async Task<bool> WaitForPixelAsync(RuntimeTestContext evidence, MKMapView mapView, Polygon polygon, Color color, string name)
    {
        var window = mapView.Window!;
        for (var i = 0; i < 40; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            var bitmap = evidence.CaptureWindowBitmap(window, name);
            var scale = bitmap.Width / window.Frame.Width;
            var point = mapView.ConvertPointToView(Centroid(mapView, polygon), null);
            var x = (int)(point.X * scale);
            var y = (int)((window.Frame.Height - point.Y) * scale);
            var offset = y * bitmap.BytesPerRow + x * bitmap.SamplesPerPixel;
            if (Math.Abs(bitmap.Pixels[offset] / 255.0 - color.Red) < 0.12 &&
                Math.Abs(bitmap.Pixels[offset + 1] / 255.0 - color.Green) < 0.12 &&
                Math.Abs(bitmap.Pixels[offset + 2] / 255.0 - color.Blue) < 0.12)
                return true;
            await Task.Delay(100);
        }

        await RuntimeTestContext.FlushMainQueueAsync();
        return false;
    }

    static bool IsColor(NSColor? actual, Color expected)
    {
        if (actual?.UsingColorSpace(NSColorSpace.DeviceRGB) is not { } rgb)
            return false;
        rgb.GetRgba(out var r, out var g, out var b, out var a);
        return Math.Abs(r - expected.Red) < 0.01 && Math.Abs(g - expected.Green) < 0.01 &&
            Math.Abs(b - expected.Blue) < 0.01 && Math.Abs(a - expected.Alpha) < 0.01;
    }

    static bool IsNear(CoreLocation.CLLocationCoordinate2D actual, Location expected, double tolerance) =>
        Math.Abs(actual.Latitude - expected.Latitude) < tolerance && Math.Abs(actual.Longitude - expected.Longitude) < tolerance;

    static bool IsNear(Location actual, Location expected, double tolerance) =>
        Math.Abs(actual.Latitude - expected.Latitude) < tolerance && Math.Abs(actual.Longitude - expected.Longitude) < tolerance;

    static string Describe(MKCoordinateRegion region) =>
        $"{region.Center.Latitude:F3}, {region.Center.Longitude:F3} ({region.Span.LatitudeDelta:F3} x {region.Span.LongitudeDelta:F3})";

    static string Describe(IMKOverlay[] overlays) => string.Join(", ", overlays.Select(o => o.GetType().Name));

    static string Describe(List<Location> locations) =>
        string.Join("; ", locations.Select(l => $"{l.Latitude:F5}, {l.Longitude:F5}"));

    static async Task<bool> WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 60; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            if (condition())
                return true;
            await Task.Delay(50);
        }

        await RuntimeTestContext.FlushMainQueueAsync();
        return condition();
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _route = new Polyline
        {
            StrokeColor = Colors.Blue,
            StrokeWidth = 6,
            Geopath = { new(52.3791, 4.9003), new(52.3600, 4.8852) },
        };
        _park = new Polygon
        {
            StrokeColor = Colors.Green,
            FillColor = Magenta,
            StrokeWidth = 2,
            Geopath = { new(52.3700, 4.8620), new(52.3700, 4.8760), new(52.3630, 4.8760), new(52.3630, 4.8620) },
        };
        _circle = new Circle
        {
            Center = new Location(52.3735, 4.9150),
            Radius = Distance.FromMeters(300),
            StrokeColor = Colors.DarkOrange,
            FillColor = Colors.Orange,
        };
        _pin = new Pin { Label = "Rijksmuseum", Address = "Museumstraat 1", Location = new Location(52.3580, 4.8990) };

        _map = new Map { WidthRequest = 520, HeightRequest = 400, IsScrollEnabled = false, IsZoomEnabled = false };
        _map.MapElements.Add(_route);
        _map.MapElements.Add(_park);
        _map.MapElements.Add(_circle);
        _map.Pins.Add(_pin);
        _map.MoveToRegion(MapSpan.FromCenterAndRadius(Center, Distance.FromKilometers(2.2)));
        _map.MapClicked += (_, e) => { _events.Add("map"); _mapClicks.Add(e.Location); };
        _pin.MarkerClicked += (_, e) =>
        {
            _events.Add("marker");
            e.HideInfoWindow = _hideInfoWindow;
            _onMarkerClicked?.Invoke();
        };
        _pin.InfoWindowClicked += (_, _) => _events.Add("info-window");
#if NET11_0_OR_GREATER
        _route.PolylineClicked += (_, _) => _events.Add("polyline");
        _park.PolygonClicked += (_, _) => _events.Add("polygon");
        _circle.CircleClicked += (_, _) => _events.Add("circle");
#endif

        return new(new ContentPage { Content = new Grid { Padding = 20, Children = { _map } } })
        {
            Title = "AppKit Map elements and clicks",
            Width = 560,
            Height = 480
        };
    }
}
