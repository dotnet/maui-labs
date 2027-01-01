using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using XButton = global::Windows.UI.Xaml.Controls.Button;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class ButtonHandler : UWPViewHandler<IButton, XButton>
{
    public static readonly IPropertyMapper<IButton, ButtonHandler> Mapper =
        new PropertyMapper<IButton, ButtonHandler>(UWPViewMappers.Properties)
        {
            [nameof(IText.Text)] = MapText,
            [nameof(ITextStyle.TextColor)] = MapTextStyle,
            [nameof(ITextStyle.Font)] = MapTextStyle,
        };

    PointerEventHandler? _pressed;
    PointerEventHandler? _released;

    public ButtonHandler() : base(Mapper)
    {
    }

    protected override XButton CreatePlatformView() => new()
    {
        HorizontalAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Stretch,
        VerticalAlignment = global::Windows.UI.Xaml.VerticalAlignment.Stretch,
    };

    protected override void ConnectHandler(XButton platformView)
    {
        base.ConnectHandler(platformView);
        _pressed = (_, _) => VirtualView?.Pressed();
        _released = (_, _) => VirtualView?.Released();
        platformView.Click += OnClick;
        // Button marks pointer events as handled, so ask for handled events too.
        platformView.AddHandler(UIElement.PointerPressedEvent, _pressed, true);
        platformView.AddHandler(UIElement.PointerReleasedEvent, _released, true);
    }

    protected override void DisconnectHandler(XButton platformView)
    {
        platformView.Click -= OnClick;
        platformView.RemoveHandler(UIElement.PointerPressedEvent, _pressed);
        platformView.RemoveHandler(UIElement.PointerReleasedEvent, _released);
        base.DisconnectHandler(platformView);
    }

    void OnClick(object sender, RoutedEventArgs e) => VirtualView?.Clicked();

    static void MapText(ButtonHandler handler, IButton button) =>
        handler.PlatformView.Content = (button as IText)?.Text ?? string.Empty;

    static void MapTextStyle(ButtonHandler handler, IButton button)
    {
        if (button is ITextStyle style)
            UWPViewMappers.ApplyTextStyle(handler, handler.PlatformView, style);
    }
}
