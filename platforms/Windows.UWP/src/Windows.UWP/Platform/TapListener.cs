using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using XBorder = global::Windows.UI.Xaml.Controls.Border;
using XControl = global::Windows.UI.Xaml.Controls.Control;
using SolidColorBrush = global::Windows.UI.Xaml.Media.SolidColorBrush;
using XPanel = global::Windows.UI.Xaml.Controls.Panel;
using MauiPoint = Microsoft.Maui.Graphics.Point;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Raises a view's TapGestureRecognizers from native pointer, keyboard and gamepad input.</summary>
internal sealed class TapListener : IDisposable
{
    readonly View _view;
    readonly FrameworkElement _element;
    SolidColorBrush? _hitTestBrush;
    FocusProxy? _focusProxy;

    public TapListener(View view, FrameworkElement element)
    {
        _view = view;
        _element = element;
        ((INotifyCollectionChanged)view.GestureRecognizers).CollectionChanged += OnRecognizersChanged;
        element.Tapped += OnTapped;
        element.DoubleTapped += OnDoubleTapped;
        element.KeyUp += OnKeyUp;
        Update();
    }

    IEnumerable<TapGestureRecognizer> Recognizers => _view.GestureRecognizers.OfType<TapGestureRecognizer>();

    /// <summary>Keeps views with tap recognizers hit testable and reachable with a gamepad.</summary>
    public void Update()
    {
        var hasTap = Recognizers.Any();

        // XAML ignores pointer input over areas that have no brush.
        var (target, property) = _element switch
        {
            BorderPanel border => (border.Chrome, XBorder.BackgroundProperty),
            XPanel panel => ((DependencyObject)panel, XPanel.BackgroundProperty),
            _ => (null, null),
        };
        if (target is not null)
        {
            if (hasTap && target.GetValue(property) is null)
                target.SetValue(property, _hitTestBrush ??= new SolidColorBrush(global::Windows.UI.Colors.Transparent));
            else if (!hasTap && _hitTestBrush is not null && ReferenceEquals(target.GetValue(property), _hitTestBrush))
                target.ClearValue(property);
        }

        // Controls manage their own focus, and other non-panel elements can't take it.
        if (_element is XPanel host && (hasTap || _focusProxy is not null))
        {
            _focusProxy ??= new FocusProxy { UseSystemFocusVisuals = true };
            // Keep its hit-test surface behind content so child controls still receive pointer input.
            if (!host.Children.Contains(_focusProxy))
                host.Children.Insert(0, _focusProxy);
            _focusProxy.IsEnabled = _view.IsEnabled;
            _focusProxy.IsTabStop = hasTap && _view.IsEnabled
                && ((IView)_view).Visibility == global::Microsoft.Maui.Visibility.Visible;
        }
    }

    public void Dispose()
    {
        ((INotifyCollectionChanged)_view.GestureRecognizers).CollectionChanged -= OnRecognizersChanged;
        _element.Tapped -= OnTapped;
        _element.DoubleTapped -= OnDoubleTapped;
        _element.KeyUp -= OnKeyUp;
        if (_focusProxy is not null && _element is XPanel host)
        {
            _focusProxy.IsTabStop = false;
            host.Children.Remove(_focusProxy);
        }
    }

    void OnRecognizersChanged(object? sender, NotifyCollectionChangedEventArgs e) => Update();

    void OnTapped(object sender, TappedRoutedEventArgs e) =>
        e.Handled |= Send(1, relative => e.GetPosition(relative));

    void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        e.Handled |= Send(2, relative => e.GetPosition(relative));

    void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (_focusProxy is not null && ReferenceEquals(e.OriginalSource, _focusProxy)
            && e.Key is VirtualKey.Enter or VirtualKey.Space or VirtualKey.GamepadA)
        {
            e.Handled |= Send(1, null);
        }
    }

    bool Send(int taps, Func<UIElement?, global::Windows.Foundation.Point>? position)
    {
        if (!_view.IsEnabled)
            return false;

        var matches = Recognizers.Where(r => r.NumberOfTapsRequired == taps).ToArray();
        foreach (var recognizer in matches)
        {
            SendTapped(recognizer, _view, relativeTo =>
            {
                if (position is null)
                    return null;

                var relative = relativeTo is null ? null : relativeTo.Handler?.PlatformView as UIElement;
                if (relativeTo is not null && relative is null)
                    return null;

                var point = position(relative);
                return new MauiPoint(point.X, point.Y);
            });
        }

        return matches.Length > 0;
    }

    // Public from MAUI 11, internal in MAUI 10. UnsafeAccessor covers both and survives AOT.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SendTapped")]
    static extern void SendTapped(TapGestureRecognizer recognizer, View sender, Func<IElement?, MauiPoint?>? getPosition);
}
