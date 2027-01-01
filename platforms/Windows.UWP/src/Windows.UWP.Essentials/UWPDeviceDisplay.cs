using Microsoft.Maui.Devices;
using Windows.ApplicationModel.Core;
using Windows.Graphics.Display;
using Windows.System.Display;
using Windows.UI.Core;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

public sealed class UWPDeviceDisplay : IDeviceDisplay, IDisposable
{
    DisplayInformation? _display;
    DisplayRequest? _request;
    EventHandler<DisplayInfoChangedEventArgs>? _changed;
    DisplayInfo _last;
    bool _disposed;

    public bool KeepScreenOn
    {
        get => _request is not null;
        set
        {
            VerifyAccess();
            if (value && _request is null)
            {
                var request = new DisplayRequest();
                request.RequestActive();
                _request = request;
            }
            else if (!value && _request is not null)
            {
                _request.RequestRelease();
                _request = null;
            }
        }
    }

    public DisplayInfo MainDisplayInfo
    {
        get
        {
            VerifyAccess();
            var display = _display ?? DisplayInformation.GetForCurrentView();
            var orientation = display.CurrentOrientation;
            return new DisplayInfo(display.ScreenWidthInRawPixels, display.ScreenHeightInRawPixels,
                display.RawPixelsPerViewPixel, DisplayValues.Orientation(orientation),
                DisplayValues.Rotation(orientation, display.NativeOrientation), 0);
        }
    }

    public event EventHandler<DisplayInfoChangedEventArgs> MainDisplayInfoChanged
    {
        add
        {
            if (value is null)
                return;
            VerifyAccess();
            if (_changed is null)
            {
                _display = DisplayInformation.GetForCurrentView();
                _last = MainDisplayInfo;
                _display.DpiChanged += OnDisplayChanged;
                _display.OrientationChanged += OnDisplayChanged;
                DisplayInformation.DisplayContentsInvalidated += OnDisplayChanged;
            }
            _changed += value;
        }
        remove
        {
            if (value is null)
                return;
            VerifyAccess();
            _changed -= value;
            if (_changed is null)
                StopListening();
        }
    }

    void OnDisplayChanged(DisplayInformation sender, object args)
    {
        var current = MainDisplayInfo;
        if (!_last.Equals(current))
        {
            _last = current;
            _changed?.Invoke(this, new DisplayInfoChangedEventArgs(current));
        }
    }

    void StopListening()
    {
        if (_display is null)
            return;
        _display.DpiChanged -= OnDisplayChanged;
        _display.OrientationChanged -= OnDisplayChanged;
        DisplayInformation.DisplayContentsInvalidated -= OnDisplayChanged;
        _display = null;
    }

    void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CoreApplication.MainView.CoreWindow.Dispatcher.HasThreadAccess)
            throw new InvalidOperationException("UWP device display must be accessed on the UI thread.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        if (_display is null && _request is null)
        {
            _disposed = true;
            return;
        }

        var dispatcher = CoreApplication.MainView.CoreWindow.Dispatcher;
        if (!dispatcher.HasThreadAccess)
        {
            dispatcher.RunAsync(CoreDispatcherPriority.Normal, DisposeCore).AsTask().GetAwaiter().GetResult();
            return;
        }
        DisposeCore();
    }

    void DisposeCore()
    {
        if (_disposed)
            return;
        StopListening();
        if (_request is not null)
        {
            _request.RequestRelease();
            _request = null;
        }
        _changed = null;
        _disposed = true;
    }
}

internal static class DisplayValues
{
    public static DisplayOrientation Orientation(DisplayOrientations orientation) => orientation switch
    {
        DisplayOrientations.Landscape or DisplayOrientations.LandscapeFlipped => DisplayOrientation.Landscape,
        DisplayOrientations.Portrait or DisplayOrientations.PortraitFlipped => DisplayOrientation.Portrait,
        _ => DisplayOrientation.Unknown,
    };

    public static DisplayRotation Rotation(DisplayOrientations orientation, DisplayOrientations native)
    {
        var current = Angle(orientation);
        var baseline = Angle(native);
        if (current < 0 || baseline < 0)
            return DisplayRotation.Unknown;
        return ((current - baseline + 360) % 360) switch
        {
            0 => DisplayRotation.Rotation0,
            90 => DisplayRotation.Rotation90,
            180 => DisplayRotation.Rotation180,
            270 => DisplayRotation.Rotation270,
            _ => DisplayRotation.Unknown,
        };
    }

    static int Angle(DisplayOrientations orientation) => orientation switch
    {
        DisplayOrientations.Landscape => 0,
        DisplayOrientations.Portrait => 270,
        DisplayOrientations.LandscapeFlipped => 180,
        DisplayOrientations.PortraitFlipped => 90,
        _ => -1,
    };
}
