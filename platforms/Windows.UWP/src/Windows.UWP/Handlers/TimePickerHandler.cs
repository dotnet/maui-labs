using System.Globalization;
using Windows.UI.Xaml.Controls;
using XTimePickerFlyout = global::Windows.UI.Xaml.Controls.TimePickerFlyout;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class TimePickerHandler : ValuePickerHandler<ITimePicker, XTimePickerFlyout>
{
    public static readonly IPropertyMapper<ITimePicker, TimePickerHandler> Mapper =
        new PropertyMapper<ITimePicker, TimePickerHandler>(UWPViewMappers.Properties)
        {
            [nameof(ITimePicker.Time)] = MapTime,
            [nameof(ITimePicker.Format)] = MapFormat,
            [nameof(ITimePicker.IsOpen)] = (handler, picker) => handler.UpdateIsOpen(picker),
            [nameof(ITextStyle.TextColor)] = (handler, picker) => handler.UpdateTextStyle(picker),
            [nameof(ITextStyle.Font)] = (handler, picker) => handler.UpdateTextStyle(picker),
        };

    bool _confirming;

    public TimePickerHandler() : base(Mapper, new XTimePickerFlyout()) { }

    protected override void ConnectHandler(global::Windows.UI.Xaml.Controls.Button platformView)
    {
        base.ConnectHandler(platformView);
        Flyout.TimePicked += OnTimePicked;
    }

    protected override void DisconnectHandler(global::Windows.UI.Xaml.Controls.Button platformView)
    {
        Flyout.TimePicked -= OnTimePicked;
        base.DisconnectHandler(platformView);
    }

    protected override bool IsOpen(ITimePicker picker) => picker.IsOpen;
    protected override void SetIsOpen(ITimePicker picker, bool value) => picker.IsOpen = value;

    protected override void PrepareFlyout(ITimePicker picker) =>
        Flyout.Time = PickerValues.ConfirmTime(picker.Time ?? DateTime.Now.TimeOfDay, null);

    void OnTimePicked(TimePickerFlyout sender, TimePickedEventArgs args)
    {
        if (VirtualView is not { } picker)
            return;

        _confirming = true;
        try { picker.Time = PickerValues.ConfirmTime(args.NewTime, picker.Time); }
        finally { _confirming = false; }
    }

    static void MapTime(TimePickerHandler handler, ITimePicker picker)
    {
        MapFormat(handler, picker);
        if (handler.IsShown && !handler._confirming)
            handler.RefreshFlyout();
    }

    static void MapFormat(TimePickerHandler handler, ITimePicker picker) =>
        handler.PlatformView.Content = PickerValues.TimeText(picker.Time, picker.Format, CultureInfo.CurrentCulture);
}
