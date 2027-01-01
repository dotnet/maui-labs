using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class SwitchHandler : UWPViewHandler<ISwitch, ToggleSwitch>
{
    public static readonly IPropertyMapper<ISwitch, SwitchHandler> Mapper =
        new PropertyMapper<ISwitch, SwitchHandler>(UWPViewMappers.Properties)
        {
            [nameof(ISwitch.IsOn)] = MapIsOn,
        };

    public SwitchHandler() : base(Mapper)
    {
    }

    protected override ToggleSwitch CreatePlatformView() => new()
    {
        // MAUI switches have no On/Off captions or minimum width.
        OnContent = null,
        OffContent = null,
        MinWidth = 0,
        HorizontalAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Left,
    };

    protected override void ConnectHandler(ToggleSwitch platformView)
    {
        base.ConnectHandler(platformView);
        platformView.Toggled += OnToggled;
    }

    protected override void DisconnectHandler(ToggleSwitch platformView)
    {
        platformView.Toggled -= OnToggled;
        base.DisconnectHandler(platformView);
    }

    void OnToggled(object sender, RoutedEventArgs e)
    {
        if (VirtualView is { } view && view.IsOn != PlatformView.IsOn)
            view.IsOn = PlatformView.IsOn;
    }

    static void MapIsOn(SwitchHandler handler, ISwitch view) => handler.PlatformView.IsOn = view.IsOn;
}
