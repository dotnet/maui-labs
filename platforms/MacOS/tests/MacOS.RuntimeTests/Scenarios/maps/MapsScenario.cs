using System.Runtime.CompilerServices;
using MapKit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Controls.Maps;
using Microsoft.Maui.Devices.Sensors;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Maps;
using Microsoft.Maui.Platforms.MacOS.Handlers;
using Microsoft.Maui.Platforms.MacOS.Hosting;
using IMap = Microsoft.Maui.Maps.IMap;
using Map = Microsoft.Maui.Controls.Maps.Map;

namespace MacOS.RuntimeTests.Scenarios.Maps;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("maps", 4, context => new MapsScenario().CreateDelegate(context),
            ExpectedAssertions: 22));
}

/// <summary>
/// .NET MAUI's Map (Microsoft.Maui.Controls.Maps) had no AppKit handler: UseMauiMaps registered .NET MAUI's own,
/// whose platform view throws NotImplementedException off iOS, Android and Windows. The backend's MKMapView handlers
/// must win in either call order, and map the Map's properties, MoveToRegion, VisibleRegion and pins.
/// </summary>
sealed class MapsScenario : MauiRuntimeScenario
{
    static readonly Location Amsterdam = new(52.3676, 4.9041);
    static readonly Location Tokyo = new(35.6762, 139.6503);

    Grid _host = null!;
    Map _map = null!;
    Pin _museum = null!;
    Pin _station = null!;

    // The order a cross-platform MauiProgram uses: UseMauiMaps after UseMauiAppMacOS.
    public override void Configure(MauiAppBuilder builder) => builder.UseMauiMaps();

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        var factory = window.Handler!.MauiContext!.Handlers;

        if (factory.GetHandlerType(typeof(Map)) != typeof(MapHandler))
        {
            evidence.Assert(true,
                $"Unfixed AppKit resolves Map to {factory.GetHandlerType(typeof(Map))?.FullName ?? "nothing"}.");
            evidence.BaselineFailure("maps.maui-handler-registered",
                "BASELINE_MAPS: UseMauiMaps left .NET MAUI's Map handler, which has no AppKit implementation.");
            return;
        }

        // Added only now: without the fix, creating the map's handler throws and the window never opens.
        _host.Children.Add(_map);
        await RuntimeTestContext.FlushMainQueueAsync();
        await RegistrationAsync(evidence, factory);
        var mapView = (MKMapView)_map.Handler!.PlatformView!;
        await PropertiesAsync(evidence, mapView);
        await RegionAsync(evidence, mapView);
        await PinsAsync(evidence, mapView);
    }

    async Task RegistrationAsync(RuntimeTestContext evidence, IMauiHandlersFactory factory)
    {
        evidence.Assert(factory.GetHandlerType(typeof(Pin)) == typeof(MapPinHandler),
            $"UseMauiMaps after UseMauiAppMacOS keeps the backend's Pin handler; got {factory.GetHandlerType(typeof(Pin))}.",
            "maps.pin-handler");
        evidence.Assert(_map.Handler is MapHandler { PlatformView: MKMapView { Window: not null } },
            $"The Map is an MKMapView in the window; handler {_map.Handler?.GetType().FullName}.",
            "maps.native-view");

        // The other order: UseMauiMaps before UseMauiAppMacOS.
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiMaps();
        builder.UseMauiAppMacOS<RuntimeMauiApplication>();
        await using var app = builder.Build();
        var otherOrder = app.Services.GetRequiredService<IMauiHandlersFactory>();
        evidence.Assert(otherOrder.GetHandlerType(typeof(Map)) == typeof(MapHandler) &&
            otherOrder.GetHandlerType(typeof(Pin)) == typeof(MapPinHandler),
            $"UseMauiMaps before UseMauiAppMacOS also resolves the backend's handlers; got {otherOrder.GetHandlerType(typeof(Map))}.",
            "maps.other-order");

        // An app's own handlers, registered after UseMauiAppMacOS and UseMauiMaps, stay.
        var overriding = MauiApp.CreateBuilder();
        overriding.UseMauiAppMacOS<RuntimeMauiApplication>();
        overriding.UseMauiMaps();
        overriding.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<Map, AppMapHandler>();
            handlers.AddHandler<Pin, AppPinHandler>();
            handlers.AddHandler<MapElement, AppMapElementHandler>();
        });
        await using var overridden = overriding.Build();
        var appHandlers = overridden.Services.GetRequiredService<IMauiHandlersFactory>();
        evidence.Assert(appHandlers.GetHandlerType(typeof(Map)) == typeof(AppMapHandler) &&
            appHandlers.GetHandlerType(typeof(Pin)) == typeof(AppPinHandler) &&
            appHandlers.GetHandlerType(typeof(Circle)) == typeof(AppMapElementHandler),
            $"The app's own Map, Pin and MapElement handlers win over the backend's; got " +
            $"{appHandlers.GetHandlerType(typeof(Map))?.Name}, {appHandlers.GetHandlerType(typeof(Pin))?.Name}, " +
            $"{appHandlers.GetHandlerType(typeof(Circle))?.Name}.",
            "maps.app-handlers");

        // Handlers an app registers for the interfaces, without UseMauiMaps, stay too: the backend's concrete
        // registrations would otherwise resolve first.
        var byInterface = MauiApp.CreateBuilder();
        byInterface.UseMauiAppMacOS<RuntimeMauiApplication>();
        byInterface.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<IMap, AppMapHandler>();
            handlers.AddHandler<IMapPin, AppPinHandler>();
            handlers.AddHandler<IMapElement, AppMapElementHandler>();
        });
        await using var interfaceApp = byInterface.Build();
        var interfaceHandlers = interfaceApp.Services.GetRequiredService<IMauiHandlersFactory>();
        evidence.Assert(interfaceHandlers.GetHandlerType(typeof(Map)) == typeof(AppMapHandler) &&
            interfaceHandlers.GetHandlerType(typeof(Pin)) == typeof(AppPinHandler) &&
            interfaceHandlers.GetHandlerType(typeof(Circle)) == typeof(AppMapElementHandler),
            $"The app's IMap, IMapPin and IMapElement handlers win over the backend's; got " +
            $"{interfaceHandlers.GetHandlerType(typeof(Map))?.Name}, {interfaceHandlers.GetHandlerType(typeof(Pin))?.Name}, " +
            $"{interfaceHandlers.GetHandlerType(typeof(Circle))?.Name}.",
            "maps.app-interface-handlers");

        // With UseMauiMaps too: .NET MAUI's own concrete Map and Pin handlers would resolve before the app's interface
        // registrations, and they throw on AppKit.
        var byInterfaceWithMaps = MauiApp.CreateBuilder();
        byInterfaceWithMaps.UseMauiAppMacOS<RuntimeMauiApplication>();
        byInterfaceWithMaps.UseMauiMaps();
        byInterfaceWithMaps.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<IMap, AppMapHandler>();
            handlers.AddHandler<IMapPin, AppPinHandler>();
            handlers.AddHandler<IMapElement, AppMapElementHandler>();
        });
        await using var interfaceMapsApp = byInterfaceWithMaps.Build();
        var interfaceMapsHandlers = interfaceMapsApp.Services.GetRequiredService<IMauiHandlersFactory>();
        evidence.Assert(interfaceMapsHandlers.GetHandlerType(typeof(Map)) == typeof(AppMapHandler) &&
            interfaceMapsHandlers.GetHandlerType(typeof(Pin)) == typeof(AppPinHandler) &&
            interfaceMapsHandlers.GetHandlerType(typeof(Circle)) == typeof(AppMapElementHandler) &&
            interfaceMapsHandlers.GetHandler(typeof(Map)) is AppMapHandler,
            $"With UseMauiMaps as well, the app's IMap, IMapPin and IMapElement handlers are used for Map, Pin and Circle; " +
            $"got {interfaceMapsHandlers.GetHandlerType(typeof(Map))?.FullName}, " +
            $"{interfaceMapsHandlers.GetHandlerType(typeof(Pin))?.FullName}, {interfaceMapsHandlers.GetHandlerType(typeof(Circle))?.FullName}.",
            "maps.app-interface-handlers-with-maui-maps");
        evidence.Pass("registration");
    }

    async Task PropertiesAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        evidence.Assert(mapView.MapType == MKMapType.Satellite && !mapView.ScrollEnabled && mapView.ZoomEnabled &&
            !mapView.ShowsTraffic,
            $"Initial MapType, IsScrollEnabled, IsZoomEnabled and IsTrafficEnabled reach the MKMapView: {mapView.MapType}, " +
            $"scroll {mapView.ScrollEnabled}, zoom {mapView.ZoomEnabled}, traffic {mapView.ShowsTraffic}.",
            "maps.initial-properties");

        _map.MapType = MapType.Hybrid;
        _map.IsScrollEnabled = true;
        _map.IsZoomEnabled = false;
        _map.IsTrafficEnabled = true;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(mapView.MapType == MKMapType.Hybrid && mapView.ScrollEnabled && !mapView.ZoomEnabled &&
            mapView.ShowsTraffic,
            $"Live changes reach it: {mapView.MapType}, scroll {mapView.ScrollEnabled}, zoom {mapView.ZoomEnabled}, " +
            $"traffic {mapView.ShowsTraffic}.",
            "maps.live-properties");

        _map.MapType = MapType.Street;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(mapView.MapType == MKMapType.Standard, $"Street is MKMapType.Standard; got {mapView.MapType}.",
            "maps.street");

        _map.IsShowingUser = true;
        var showing = mapView.ShowsUserLocation;
        _map.IsShowingUser = false;
        evidence.Assert(showing && !mapView.ShowsUserLocation,
            $"IsShowingUser turns ShowsUserLocation on and off; on {showing}, off {mapView.ShowsUserLocation}.",
            "maps.showing-user");
        evidence.Pass("properties");
    }

    async Task RegionAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        // CreateWindow moved the map to Amsterdam before it had a handler, let alone a size.
        evidence.Assert(await WaitForAsync(() => IsNear(mapView.Region.Center, Amsterdam)),
            $"A MoveToRegion made before the handler existed applies: center {Describe(mapView.Region)}.",
            "maps.initial-region");
        evidence.Assert(await WaitForAsync(() => _map.VisibleRegion is { } r && IsNear(r.Center, Amsterdam)),
            $"VisibleRegion reports it; got {Describe(_map.VisibleRegion)}.",
            "maps.initial-visible-region");

#if NET11_0_OR_GREATER
        _map.MoveToRegion(MapSpan.FromCenterAndRadius(Tokyo, Distance.FromKilometers(5)), animated: false);
#else
        _map.MoveToRegion(MapSpan.FromCenterAndRadius(Tokyo, Distance.FromKilometers(5)));
#endif
        evidence.Assert(await WaitForAsync(() => IsNear(mapView.Region.Center, Tokyo)),
            $"MoveToRegion moves the MKMapView: center {Describe(mapView.Region)}.",
            "maps.move-to-region");
        var span = mapView.Region.Span.LatitudeDelta;
        evidence.Assert(span > 0.05 && span < 0.4,
            $"It zooms to the requested 5 km radius (about 0.09 degrees of latitude); span {span}.",
            "maps.region-span");
        evidence.Assert(await WaitForAsync(() => _map.VisibleRegion is { } r && IsNear(r.Center, Tokyo)),
            $"VisibleRegion follows the native region; got {Describe(_map.VisibleRegion)}.",
            "maps.visible-region");
        evidence.Pass("region");
    }

    async Task PinsAsync(RuntimeTestContext evidence, MKMapView mapView)
    {
        _map.MoveToRegion(MapSpan.FromCenterAndRadius(Amsterdam, Distance.FromKilometers(2)));
        await WaitForAsync(() => IsNear(mapView.Region.Center, Amsterdam));
        evidence.Capture(mapView.Window!, "map-window.png");
        var museum = Annotation(mapView, "Rijksmuseum");
        evidence.Assert(PinAnnotations(mapView).Length == 2 && museum is not null &&
            museum.Subtitle == "Museumstraat 1" &&
            IsNear(museum.Coordinate, _museum.Location) &&
            ReferenceEquals(_museum.MarkerId, museum),
            $"Each pin is an MKPointAnnotation with its label, address and location, and is the pin's MarkerId; " +
            $"annotations {Titles(mapView)}.",
            "maps.initial-pins");

        var added = new Pin { Label = "Dam Square", Address = "Dam", Location = new Location(52.3731, 4.8926) };
        _map.Pins.Add(added);
        evidence.Assert(PinAnnotations(mapView).Length == 3 && Annotation(mapView, "Dam Square") is not null &&
            ReferenceEquals(Annotation(mapView, "Rijksmuseum"), museum),
            $"An added pin appears and the others keep their annotation; {Titles(mapView)}.",
            "maps.add-pin");

        _station.Location = new Location(52.3800, 4.9010);
        _station.Label = "Centraal";
        _station.Address = "Stationsplein";
        var station = (MKPointAnnotation)_station.MarkerId!;
        evidence.Assert(IsNear(station.Coordinate, _station.Location) &&
            station.Title == "Centraal" && station.Subtitle == "Stationsplein" &&
            PinAnnotations(mapView).Contains(station),
            $"Moving and renaming a pin updates its annotation in place: {station.Title}, {station.Subtitle}, " +
            $"{station.Coordinate.Latitude}, {station.Coordinate.Longitude}.",
            "maps.update-pin");

        _map.Pins.Remove(_museum);
        evidence.Assert(PinAnnotations(mapView).Length == 2 && Annotation(mapView, "Rijksmuseum") is null &&
            _museum.MarkerId is null,
            $"A removed pin's annotation leaves the map and its MarkerId is cleared; {Titles(mapView)}.",
            "maps.remove-pin");

        _map.Pins.Clear();
        evidence.Assert(PinAnnotations(mapView).Length == 0 && added.MarkerId is null && _station.MarkerId is null,
            $"Clearing the pins removes every pin annotation; {Titles(mapView)}.",
            "maps.clear-pins");

        _map.Pins.Add(_museum);
        evidence.Assert(ReferenceEquals(Annotation(mapView, "Rijksmuseum"), museum),
            "A pin added again reuses its handler's annotation.",
            "maps.re-add-pin");

        _host.Children.Remove(_map);
        _map.Handler!.DisconnectHandler();
        evidence.Assert(PinAnnotations(mapView).Length == 0 && _museum.MarkerId is null && mapView.Delegate is null &&
            _map.Handler is null,
            $"Disconnecting the handler removes its annotations and native delegate; {Titles(mapView)}.",
            "maps.disconnect");
        evidence.WriteJson("maps.json", new
        {
            pins = _map.Pins.Select(p => new { p.Label, marker = p.MarkerId?.GetType().Name }),
            visibleRegion = Describe(_map.VisibleRegion),
        });
        evidence.Pass("pins");
    }

    sealed class AppMapHandler : MapHandler;

    sealed class AppPinHandler : MapPinHandler;

    sealed class AppMapElementHandler : MapElementHandler;

    static MKPointAnnotation[] PinAnnotations(MKMapView mapView) =>
        mapView.Annotations?.OfType<MKPointAnnotation>().ToArray() ?? [];

    static MKPointAnnotation? Annotation(MKMapView mapView, string title) =>
        PinAnnotations(mapView).FirstOrDefault(a => a.Title == title);

    static string Titles(MKMapView mapView) => string.Join(", ", PinAnnotations(mapView).Select(a => a.Title));

    static bool IsNear(CoreLocation.CLLocationCoordinate2D actual, Location expected) =>
        Math.Abs(actual.Latitude - expected.Latitude) < 0.001 && Math.Abs(actual.Longitude - expected.Longitude) < 0.001;

    static bool IsNear(Location actual, Location expected) =>
        Math.Abs(actual.Latitude - expected.Latitude) < 0.001 && Math.Abs(actual.Longitude - expected.Longitude) < 0.001;

    static string Describe(MKCoordinateRegion region) =>
        $"{region.Center.Latitude:F4}, {region.Center.Longitude:F4} ({region.Span.LatitudeDelta:F4} x {region.Span.LongitudeDelta:F4})";

    static string Describe(MapSpan? span) => span is null
        ? "null"
        : $"{span.Center.Latitude:F4}, {span.Center.Longitude:F4} ({span.LatitudeDegrees:F4} x {span.LongitudeDegrees:F4})";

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
        _museum = new Pin { Label = "Rijksmuseum", Address = "Museumstraat 1", Location = new Location(52.3600, 4.8852) };
        _station = new Pin { Label = "Amsterdam Centraal", Address = "Station", Location = new Location(52.3791, 4.9003) };
        _map = new Map
        {
            MapType = MapType.Satellite,
            IsScrollEnabled = false,
            WidthRequest = 480,
            HeightRequest = 320,
        };
        _map.Pins.Add(_museum);
        _map.Pins.Add(_station);
        _map.MoveToRegion(MapSpan.FromCenterAndRadius(Amsterdam, Distance.FromKilometers(2)));
        _host = new Grid { Padding = 20 };

        return new(new ContentPage { Content = _host })
        {
            Title = "AppKit Map",
            Width = 540,
            Height = 400
        };
    }
}
