using System.Globalization;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal static class PickerValues
{
    public static DateTime InitialDate(DateTime? date, DateTime? minimum, DateTime? maximum, DateTime today)
    {
        var value = (date ?? today).Date;
        if (minimum is { } min && value < min.Date)
            value = min.Date;
        if (maximum is { } max && value > max.Date)
            value = max.Date;
        return value;
    }

    public static (DateTime Min, DateTime Max) NativeBounds(DateTime? date, DateTime? minimum, DateTime? maximum, DateTime today)
    {
        var min = minimum?.Date ?? today.Date.AddYears(-100);
        var max = maximum?.Date ?? today.Date.AddYears(100);
        if (minimum is null)
        {
            if (date is { } selected && selected.Date < min) min = selected.Date;
            if (maximum is { } upper && upper.Date < min) min = upper.Date;
        }
        if (maximum is null)
        {
            if (date is { } selected && selected.Date > max) max = selected.Date;
            if (minimum is { } lower && lower.Date > max) max = lower.Date;
        }
        return (min, max);
    }

    public static DateTimeOffset ToNativeDate(DateTime date, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
        var offset = zone.GetUtcOffset(local);
        if (local.Ticks - offset.Ticks < DateTime.MinValue.Ticks ||
            local.Ticks - offset.Ticks > DateTime.MaxValue.Ticks)
            throw new ArgumentOutOfRangeException(nameof(date), date, "This date cannot be represented in the local time zone.");
        var result = new DateTimeOffset(local, offset);
        if (TimeZoneInfo.ConvertTime(result, zone).Date != local.Date)
            throw new ArgumentOutOfRangeException(nameof(date), date, "This calendar date does not exist in the local time zone.");
        return result;
    }

    public static TimeSpan ConfirmTime(TimeSpan selected, TimeSpan? previous) =>
        TimeSpan.FromTicks(selected.Ticks - selected.Ticks % TimeSpan.TicksPerMinute
            + (previous?.Ticks ?? 0) % TimeSpan.TicksPerMinute);

    public static string DateText(DateTime? date, string format, CultureInfo culture) =>
        date?.ToString(format, culture) ?? string.Empty;

    public static string TimeText(TimeSpan? time, string format, CultureInfo culture) =>
        time is { } value ? DateTime.Today.Add(value).ToString(format, culture) : string.Empty;
}
