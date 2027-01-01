using Windows.UI.Xaml.Controls.Primitives;
using XSlider = global::Windows.UI.Xaml.Controls.Slider;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class SliderHandler : UWPViewHandler<ISlider, XSlider>
{
    public static readonly IPropertyMapper<ISlider, SliderHandler> Mapper =
        new PropertyMapper<ISlider, SliderHandler>(UWPViewMappers.Properties)
        {
            [nameof(IRange.Minimum)] = MapRange,
            [nameof(IRange.Maximum)] = MapRange,
            [nameof(IRange.Value)] = MapRange,
        };

    bool _updating;

    public SliderHandler() : base(Mapper)
    {
    }

    // The tooltip would round MAUI's fractional ranges to meaningless values.
    protected override XSlider CreatePlatformView() => new() { IsThumbToolTipEnabled = false };

    protected override void ConnectHandler(XSlider platformView)
    {
        base.ConnectHandler(platformView);
        platformView.ValueChanged += OnValueChanged;
    }

    protected override void DisconnectHandler(XSlider platformView)
    {
        platformView.ValueChanged -= OnValueChanged;
        base.DisconnectHandler(platformView);
    }

    void OnValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_updating && VirtualView is { } slider)
            slider.Value = e.NewValue;
    }

    // XAML coerces Value while the range changes; don't report that back to MAUI.
    static void MapRange(SliderHandler handler, ISlider slider)
    {
        var native = handler.PlatformView;
        handler._updating = true;
        try
        {
            native.Minimum = slider.Minimum;
            native.Maximum = slider.Maximum;

            // The default step of 1 would make MAUI's default 0..1 range a toggle.
            var step = (slider.Maximum - slider.Minimum) / 1000;
            if (step > 0)
                native.StepFrequency = native.SmallChange = step;

            native.Value = slider.Value;
        }
        finally
        {
            handler._updating = false;
        }
    }
}
