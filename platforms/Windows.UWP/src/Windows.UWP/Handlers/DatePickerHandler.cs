using System.Globalization;
using Windows.UI.Xaml.Controls;
using XDatePickerFlyout = global::Windows.UI.Xaml.Controls.DatePickerFlyout;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class DatePickerHandler : ValuePickerHandler<IDatePicker, XDatePickerFlyout>
{
    public static readonly IPropertyMapper<IDatePicker, DatePickerHandler> Mapper =
        new PropertyMapper<IDatePicker, DatePickerHandler>(UWPViewMappers.Properties)
        {
            [nameof(IDatePicker.Date)] = MapDate,
            [nameof(IDatePicker.MinimumDate)] = MapDate,
            [nameof(IDatePicker.MaximumDate)] = MapDate,
            [nameof(IDatePicker.Format)] = MapFormat,
            [nameof(IDatePicker.IsOpen)] = (handler, picker) => handler.UpdateIsOpen(picker),
            [nameof(ITextStyle.TextColor)] = (handler, picker) => handler.UpdateTextStyle(picker),
            [nameof(ITextStyle.Font)] = (handler, picker) => handler.UpdateTextStyle(picker),
        };

    bool _confirming;

    public DatePickerHandler() : base(Mapper, new XDatePickerFlyout()) { }

    protected override void ConnectHandler(global::Windows.UI.Xaml.Controls.Button platformView)
    {
        base.ConnectHandler(platformView);
        Flyout.DatePicked += OnDatePicked;
    }

    protected override void DisconnectHandler(global::Windows.UI.Xaml.Controls.Button platformView)
    {
        Flyout.DatePicked -= OnDatePicked;
        base.DisconnectHandler(platformView);
    }

    protected override bool IsOpen(IDatePicker picker) => picker.IsOpen;
    protected override void SetIsOpen(IDatePicker picker, bool value) => picker.IsOpen = value;

    protected override void PrepareFlyout(IDatePicker picker)
    {
        var today = DateTime.Today;
        var (min, max) = PickerValues.NativeBounds(picker.Date, picker.MinimumDate, picker.MaximumDate, today);
        var zone = TimeZoneInfo.Local;
        var nativeMin = PickerValues.ToNativeDate(min, zone);
        var nativeMax = PickerValues.ToNativeDate(max, zone);

        if (nativeMin > Flyout.MaxYear)
            Flyout.MaxYear = nativeMax;
        if (nativeMax < Flyout.MinYear)
            Flyout.MinYear = nativeMin;
        Flyout.MinYear = nativeMin;
        Flyout.MaxYear = nativeMax;
        Flyout.Date = PickerValues.ToNativeDate(
            PickerValues.InitialDate(picker.Date, min, max, today), zone);
    }

    void OnDatePicked(DatePickerFlyout sender, DatePickedEventArgs args)
    {
        if (VirtualView is not { } picker)
            return;

        _confirming = true;
        try { picker.Date = PickerValues.InitialDate(args.NewDate.Date, picker.MinimumDate, picker.MaximumDate, DateTime.Today); }
        finally { _confirming = false; }
    }

    static void MapDate(DatePickerHandler handler, IDatePicker picker)
    {
        MapFormat(handler, picker);
        if (handler.IsShown && !handler._confirming)
            handler.RefreshFlyout();
    }

    static void MapFormat(DatePickerHandler handler, IDatePicker picker) =>
        handler.PlatformView.Content = PickerValues.DateText(picker.Date, picker.Format, CultureInfo.CurrentCulture);
}
