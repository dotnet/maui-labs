using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal interface ITapHost
{
    TapListener? Taps { get; }
}

/// <summary>Common view properties. MAUI's platform-neutral mappers don't touch native views.</summary>
internal static class UWPViewMappers
{
    public static readonly IPropertyMapper<IView, IViewHandler> Properties =
        new PropertyMapper<IView, IViewHandler>(ViewHandler.ViewMapper)
        {
            [nameof(IView.Visibility)] = MapVisibility,
            [nameof(IView.Opacity)] = MapVisibility,
            [nameof(IView.IsEnabled)] = MapIsEnabled,
            [nameof(IView.Background)] = MapBackground,
            [nameof(IView.AutomationId)] = MapAutomationId,
            [nameof(IView.TranslationX)] = MapTransform,
            [nameof(IView.TranslationY)] = MapTransform,
            [nameof(IView.Scale)] = MapTransform,
            [nameof(IView.ScaleX)] = MapTransform,
            [nameof(IView.ScaleY)] = MapTransform,
            [nameof(IView.Rotation)] = MapTransform,
            [nameof(IView.RotationX)] = MapTransform,
            [nameof(IView.RotationY)] = MapTransform,
            [nameof(IView.AnchorX)] = MapTransform,
            [nameof(IView.AnchorY)] = MapTransform,
        };

    public static readonly CommandMapper<IView, IViewHandler> Commands =
        new(ViewHandler.ViewCommandMapper)
        {
            [nameof(IView.InvalidateMeasure)] = (handler, _, _) => (handler.PlatformView as UIElement)?.InvalidateMeasure(),
        };

    // Hidden views keep their layout space, unlike XAML's Collapsed, so they are made transparent.
    static void MapVisibility(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is not UIElement element)
            return;

        element.Visibility = view.Visibility == global::Microsoft.Maui.Visibility.Collapsed
            ? global::Windows.UI.Xaml.Visibility.Collapsed
            : global::Windows.UI.Xaml.Visibility.Visible;

        var hidden = view.Visibility == global::Microsoft.Maui.Visibility.Hidden;
        element.Opacity = hidden ? 0 : view.Opacity;
        element.IsHitTestVisible = !hidden;
        MapIsEnabled(handler, view);
    }

    // Panels have no enabled state; MAUI propagates it to their children.
    // Hidden controls are disabled too, so a gamepad or keyboard can't focus them.
    static void MapIsEnabled(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is Control control)
            control.IsEnabled = view.IsEnabled && view.Visibility != global::Microsoft.Maui.Visibility.Hidden;
        (handler as ITapHost)?.Taps?.Update();
    }

    static void MapBackground(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is Control control)
            SetBrush(control, Control.BackgroundProperty, view.Background);
        else if (handler.PlatformView is Panel panel)
            SetBrush(panel, Panel.BackgroundProperty, view.Background);
        (handler as ITapHost)?.Taps?.Update();
    }

    static void MapAutomationId(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is DependencyObject element && !string.IsNullOrEmpty(view.AutomationId))
            AutomationProperties.SetAutomationId(element, view.AutomationId);
    }

    static void MapTransform(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is not FrameworkElement element)
            return;

        var transform = element.RenderTransform as CompositeTransform ?? new CompositeTransform();
        transform.TranslateX = view.TranslationX;
        transform.TranslateY = view.TranslationY;
        transform.ScaleX = view.Scale * view.ScaleX;
        transform.ScaleY = view.Scale * view.ScaleY;
        transform.Rotation = view.Rotation;
        element.RenderTransform = transform;
        element.RenderTransformOrigin = new global::Windows.Foundation.Point(view.AnchorX, view.AnchorY);

        if (view.RotationX != 0 || view.RotationY != 0 || element.Projection is PlaneProjection)
        {
            var projection = element.Projection as PlaneProjection ?? new PlaneProjection();
            projection.CenterOfRotationX = view.AnchorX;
            projection.CenterOfRotationY = view.AnchorY;
            projection.RotationX = view.RotationX;
            projection.RotationY = view.RotationY;
            element.Projection = projection;
        }
    }

    /// <summary>Sets a solid brush, or restores the theme default. Gradients are not supported yet.</summary>
    public static void SetBrush(DependencyObject element, DependencyProperty property, Paint? paint) =>
        SetBrush(element, property, (paint as SolidPaint)?.Color);

    public static void SetBrush(DependencyObject element, DependencyProperty property, Color? color)
    {
        if (color is null)
        {
            element.ClearValue(property);
            return;
        }

        color.ToRgba(out var r, out var g, out var b, out var a);
        element.SetValue(property, new SolidColorBrush(global::Windows.UI.Color.FromArgb(a, r, g, b)));
    }

    public static void SetFontSize(DependencyObject element, DependencyProperty property, double size)
    {
        if (size > 0)
            element.SetValue(property, size);
        else
            element.ClearValue(property);
    }

    public static void ApplyTextStyle(IViewHandler handler, Control control, ITextStyle style)
    {
        SetBrush(control, Control.ForegroundProperty, style.TextColor);
        SetFontSize(control, Control.FontSizeProperty, style.Font.Size);
        SetFont(handler, control, style.Font, Control.FontFamilyProperty, Control.FontWeightProperty, Control.FontStyleProperty);
    }

    public static void SetFont(
        IViewHandler handler,
        DependencyObject element,
        global::Microsoft.Maui.Font font,
        DependencyProperty family,
        DependencyProperty weight,
        DependencyProperty style)
    {
        if (string.IsNullOrEmpty(font.Family))
        {
            element.ClearValue(family);
        }
        else
        {
            // Unregistered names are treated as installed system fonts.
            var registrar = handler.MauiContext?.Services.GetService(typeof(IFontRegistrar)) as IFontRegistrar;
            element.SetValue(family, new FontFamily(registrar?.GetFont(font.Family) ?? font.Family));
        }

        if (font.Weight == FontWeight.Regular)
            element.ClearValue(weight);
        else
            element.SetValue(weight, new global::Windows.UI.Text.FontWeight { Weight = (ushort)font.Weight });

        if (font.Slant == FontSlant.Default)
            element.ClearValue(style);
        else
            element.SetValue(style, global::Windows.UI.Text.FontStyle.Italic);
    }
}
