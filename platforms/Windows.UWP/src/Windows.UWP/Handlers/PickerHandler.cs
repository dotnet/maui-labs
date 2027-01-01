using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using XComboBox = global::Windows.UI.Xaml.Controls.ComboBox;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class PickerHandler : UWPViewHandler<IPicker, XComboBox>
{
    public static readonly IPropertyMapper<IPicker, PickerHandler> Mapper =
        new PropertyMapper<IPicker, PickerHandler>(UWPViewMappers.Properties)
        {
            [nameof(IPicker.Items)] = MapItems,
            [nameof(IPicker.SelectedIndex)] = MapSelectedIndex,
            [nameof(IPicker.Title)] = MapTitle,
            [nameof(IPicker.TitleColor)] = MapTitleColor,
            [nameof(IPicker.IsOpen)] = MapIsOpen,
            [nameof(ITextStyle.TextColor)] = MapTextStyle,
            [nameof(ITextStyle.Font)] = MapTextStyle,
            [nameof(ITextAlignment.HorizontalTextAlignment)] = MapAlignment,
            [nameof(ITextAlignment.VerticalTextAlignment)] = MapAlignment,
        };

    bool _reloading;
    bool _restoreFocus;

    public PickerHandler() : base(Mapper) { }

    protected override XComboBox CreatePlatformView() => new()
    {
        HorizontalAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Stretch,
        VerticalAlignment = global::Windows.UI.Xaml.VerticalAlignment.Stretch,
    };

    protected override void ConnectHandler(XComboBox platformView)
    {
        base.ConnectHandler(platformView);
        platformView.SelectionChanged += OnSelectionChanged;
        platformView.DropDownOpened += OnOpened;
        platformView.DropDownClosed += OnClosed;
        platformView.Loaded += OnLoaded;
    }

    protected override void DisconnectHandler(XComboBox platformView)
    {
        PickerDismissal.Unregister(this);
        platformView.IsDropDownOpen = false;
        if (VirtualView is { } picker)
            picker.IsOpen = false;
        platformView.SelectionChanged -= OnSelectionChanged;
        platformView.DropDownOpened -= OnOpened;
        platformView.DropDownClosed -= OnClosed;
        platformView.Loaded -= OnLoaded;
        base.DisconnectHandler(platformView);
    }

    void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_reloading && VirtualView is { } picker && picker.SelectedIndex != PlatformView.SelectedIndex)
            picker.SelectedIndex = PlatformView.SelectedIndex;
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (VirtualView is { } picker)
            MapIsOpen(this, picker);
    }

    void OnOpened(object? sender, object e)
    {
        PickerDismissal.Register(this, Dismiss);
        if (VirtualView is { } picker)
            picker.IsOpen = true;
    }

    void OnClosed(object? sender, object e)
    {
        PickerDismissal.Unregister(this);
        if (VirtualView is { } picker)
            picker.IsOpen = false;
        if (_restoreFocus)
        {
            _restoreFocus = false;
            PlatformView.Focus(FocusState.Programmatic);
        }
    }

    void Dismiss()
    {
        _restoreFocus = true;
        PlatformView.IsDropDownOpen = false;
    }

    static void MapItems(PickerHandler handler, IPicker picker)
    {
        handler._reloading = true;
        try
        {
            handler.PlatformView.Items.Clear();
            for (var i = 0; i < picker.GetCount(); i++)
                handler.PlatformView.Items.Add(picker.GetItem(i));
            handler.PlatformView.SelectedIndex = picker.SelectedIndex;
        }
        finally
        {
            handler._reloading = false;
        }
    }

    static void MapSelectedIndex(PickerHandler handler, IPicker picker) =>
        handler.PlatformView.SelectedIndex = picker.SelectedIndex;

    static void MapTitle(PickerHandler handler, IPicker picker) =>
        handler.PlatformView.PlaceholderText = picker.Title ?? string.Empty;

    static void MapTitleColor(PickerHandler handler, IPicker picker) =>
        UWPViewMappers.SetBrush(handler.PlatformView, XComboBox.PlaceholderForegroundProperty, picker.TitleColor);

    static void MapIsOpen(PickerHandler handler, IPicker picker)
    {
        if (handler.PlatformView.IsLoaded || !picker.IsOpen)
            handler.PlatformView.IsDropDownOpen = picker.IsOpen;
    }

    static void MapTextStyle(PickerHandler handler, IPicker picker) =>
        UWPViewMappers.ApplyTextStyle(handler, handler.PlatformView, picker);

    static void MapAlignment(PickerHandler handler, IPicker picker)
    {
        handler.PlatformView.HorizontalContentAlignment = picker.HorizontalTextAlignment switch
        {
            TextAlignment.Center => global::Windows.UI.Xaml.HorizontalAlignment.Center,
            TextAlignment.End => global::Windows.UI.Xaml.HorizontalAlignment.Right,
            _ => global::Windows.UI.Xaml.HorizontalAlignment.Left,
        };
        handler.PlatformView.VerticalContentAlignment = picker.VerticalTextAlignment switch
        {
            TextAlignment.Center => global::Windows.UI.Xaml.VerticalAlignment.Center,
            TextAlignment.End => global::Windows.UI.Xaml.VerticalAlignment.Bottom,
            _ => global::Windows.UI.Xaml.VerticalAlignment.Top,
        };
    }
}
