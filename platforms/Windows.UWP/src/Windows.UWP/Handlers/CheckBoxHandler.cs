using Windows.UI.Xaml;
using XCheckBox = global::Windows.UI.Xaml.Controls.CheckBox;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class CheckBoxHandler : UWPViewHandler<ICheckBox, XCheckBox>
{
    public static readonly IPropertyMapper<ICheckBox, CheckBoxHandler> Mapper =
        new PropertyMapper<ICheckBox, CheckBoxHandler>(UWPViewMappers.Properties)
        {
            [nameof(ICheckBox.IsChecked)] = MapIsChecked,
        };

    public CheckBoxHandler() : base(Mapper)
    {
    }

    protected override XCheckBox CreatePlatformView() => new()
    {
        MinWidth = 0,
        HorizontalAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Left,
    };

    protected override void ConnectHandler(XCheckBox platformView)
    {
        base.ConnectHandler(platformView);
        platformView.Checked += OnCheckedChanged;
        platformView.Unchecked += OnCheckedChanged;
    }

    protected override void DisconnectHandler(XCheckBox platformView)
    {
        platformView.Checked -= OnCheckedChanged;
        platformView.Unchecked -= OnCheckedChanged;
        base.DisconnectHandler(platformView);
    }

    void OnCheckedChanged(object sender, RoutedEventArgs e)
    {
        var isChecked = PlatformView.IsChecked == true;
        if (VirtualView is { } view && view.IsChecked != isChecked)
            view.IsChecked = isChecked;
    }

    static void MapIsChecked(CheckBoxHandler handler, ICheckBox view) => handler.PlatformView.IsChecked = view.IsChecked;
}
