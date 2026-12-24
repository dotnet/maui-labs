using AppKit;
using Foundation;
using MapKit;
using Microsoft.Maui.Devices.Sensors;
using Microsoft.Maui.Maps;
using IMap = Microsoft.Maui.Maps.IMap;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

// Clicks: Map.MapClicked (and an element's Clicked) for a click on the map, Pin.MarkerClicked when a pin is selected,
// and Pin.InfoWindowClicked for a click on its callout, as in MAUI's iOS handler. AppKit's MKMarkerAnnotationView
// shows no callout (its CanShowCallout is always false), so a selected pin's label and address show in a popover.
public partial class MapHandler
{
    NSClickGestureRecognizer? _clickRecognizer;
    ClickRecognizerDelegate? _clickRecognizerDelegate;
    NSPopover? _callout;

#if NET11_0_OR_GREATER
    public static void MapShowInfoWindow(MapHandler handler, IMap map, object? arg)
    {
        if (arg is IMapPin { MarkerId: IMKAnnotation annotation })
            handler.PlatformView.SelectAnnotation(annotation, true);
    }

    public static void MapHideInfoWindow(MapHandler handler, IMap map, object? arg)
    {
        if (arg is IMapPin { MarkerId: IMKAnnotation annotation })
            handler.PlatformView.DeselectAnnotation(annotation, true);
    }
#endif

    void AddClickRecognizer(MKMapView mapView)
    {
        _clickRecognizerDelegate = new ClickRecognizerDelegate();
        // MapKit still gets the clicks, so a click on the map also deselects a pin and closes its callout.
        _clickRecognizer = new NSClickGestureRecognizer(OnMapClicked)
        {
            Delegate = _clickRecognizerDelegate,
            DelaysPrimaryMouseButtonEvents = false,
        };
        mapView.AddGestureRecognizer(_clickRecognizer);
    }

    void RemoveClickRecognizer(MKMapView mapView)
    {
        CloseCallout();
        if (_clickRecognizer is not null)
        {
            mapView.RemoveGestureRecognizer(_clickRecognizer);
            _clickRecognizer.Dispose();
            _clickRecognizer = null;
        }

        _clickRecognizerDelegate?.Dispose();
        _clickRecognizerDelegate = null;
    }

    void OnMapClicked()
    {
        if (_clickRecognizer is not { } recognizer || VirtualView is null)
            return;

        var point = recognizer.LocationInView(PlatformView);
        var coordinate = PlatformView.ConvertPoint(point, PlatformView);
        VirtualView.Clicked(new Location(coordinate.Latitude, coordinate.Longitude));
#if NET11_0_OR_GREATER
        FindClickedElement(point, coordinate)?.Clicked();
#endif
    }

    IMapPin? FindPin(IMKAnnotation? annotation) => annotation is null
        ? null
        : _pins.FirstOrDefault(pin => pin.MarkerId is NSObject marker && marker.Handle == annotation.Handle);

    void OnAnnotationSelected(MKMapView mapView, MKAnnotationView view)
    {
        if (view.Annotation is not { } annotation || FindPin(annotation) is not { } pin)
            return;

        if (pin.SendMarkerClick())
        {
            mapView.DeselectAnnotation(annotation, false);
            return;
        }

        // The MarkerClicked subscriber may have removed the pin or hidden its info window.
        if (ReferenceEquals(FindPin(annotation), pin) && IsSelected(mapView, annotation) && view.Window is not null)
            ShowCallout(pin, view);
    }

    static bool IsSelected(MKMapView mapView, IMKAnnotation annotation) =>
        mapView.SelectedAnnotations?.Any(selected => selected.Handle == annotation.Handle) == true;

    void ShowCallout(IMapPin pin, MKAnnotationView view)
    {
        CloseCallout();
        var content = new CalloutView(pin.Label, pin.Address, () => OnCalloutClicked(pin));
        _callout = new NSPopover
        {
            Behavior = NSPopoverBehavior.ApplicationDefined,
            ContentViewController = new NSViewController { View = content },
            ContentSize = content.FittingSize,
        };
        _callout.Show(view.Bounds, view, view.IsFlipped ? NSRectEdge.MinYEdge : NSRectEdge.MaxYEdge);
    }

    void CloseCallout()
    {
        if (_callout is null)
            return;

        _callout.Close();
        _callout.ContentViewController?.Dispose();
        _callout.Dispose();
        _callout = null;
    }

    void OnCalloutClicked(IMapPin pin)
    {
        if (pin.SendInfoWindowClick() && pin.MarkerId is IMKAnnotation annotation)
            PlatformView?.DeselectAnnotation(annotation, true);
    }

    // A pin's callout: its label and address, like the iOS callout.
    sealed class CalloutView : NSStackView
    {
        public CalloutView(string label, string address, Action clicked)
        {
            Orientation = NSUserInterfaceLayoutOrientation.Vertical;
            Alignment = NSLayoutAttribute.Leading;
            Spacing = 2;
            EdgeInsets = new NSEdgeInsets(8, 12, 8, 12);
            var title = NSTextField.CreateLabel(label ?? string.Empty);
            title.Font = NSFont.BoldSystemFontOfSize(13);
            AddArrangedSubview(title);
            if (!string.IsNullOrEmpty(address))
            {
                var subtitle = NSTextField.CreateLabel(address);
                subtitle.Font = NSFont.SystemFontOfSize(11);
                subtitle.TextColor = NSColor.SecondaryLabel;
                AddArrangedSubview(subtitle);
            }

            AddGestureRecognizer(new NSClickGestureRecognizer(clicked));
        }

        // Like the map itself, the callout takes a click in a window that isn't key.
        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;
    }

    // A click on a pin is the pin's, not the map's.
    sealed class ClickRecognizerDelegate : NSGestureRecognizerDelegate
    {
        public override bool ShouldAttemptToRecognize(NSGestureRecognizer gestureRecognizer, NSEvent theEvent)
        {
            if (gestureRecognizer.View is not { Superview: { } superview } mapView)
                return false;

            var hit = mapView.HitTest(superview.ConvertPointFromView(theEvent.LocationInWindow, null));
            for (var view = hit; view is not null && view != mapView; view = view.Superview)
            {
                if (view is MKAnnotationView)
                    return false;
            }

            return true;
        }

        public override bool ShouldRecognizeSimultaneously(
            NSGestureRecognizer gestureRecognizer, NSGestureRecognizer otherGestureRecognizer) => true;
    }
}
