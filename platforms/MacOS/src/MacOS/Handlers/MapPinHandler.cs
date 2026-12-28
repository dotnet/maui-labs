using CoreLocation;
using MapKit;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Maps;
using Microsoft.Maui.Maps.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// A .NET MAUI Maps <c>Pin</c> as an MKPointAnnotation, like .NET MAUI's iOS MapPinHandler. The map's
/// <see cref="MapHandler"/> adds the annotation to its MKMapView; changes to the pin update it in place.
/// </summary>
public partial class MapPinHandler : ElementHandler<IMapPin, MKPointAnnotation>, IMapPinHandler
{
    public static readonly IPropertyMapper<IMapPin, MapPinHandler> Mapper =
        new PropertyMapper<IMapPin, MapPinHandler>(ElementMapper)
        {
            [nameof(IMapPin.Location)] = MapLocation,
            [nameof(IMapPin.Label)] = MapLabel,
            [nameof(IMapPin.Address)] = MapAddress,
        };

    public MapPinHandler() : base(Mapper)
    {
    }

    public MapPinHandler(IPropertyMapper? mapper) : base(mapper ?? Mapper)
    {
    }

    IMapPin IMapPinHandler.VirtualView => VirtualView;

    object IMapPinHandler.PlatformView => PlatformView;

    protected override MKPointAnnotation CreatePlatformElement() => new();

    public static void MapLocation(MapPinHandler handler, IMapPin pin)
    {
        if (pin.Location is { } location)
            handler.PlatformView.Coordinate = new CLLocationCoordinate2D(location.Latitude, location.Longitude);
    }

    public static void MapLabel(MapPinHandler handler, IMapPin pin) => handler.PlatformView.Title = pin.Label;

    public static void MapAddress(MapPinHandler handler, IMapPin pin) => handler.PlatformView.Subtitle = pin.Address;
}
