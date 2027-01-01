using System.Globalization;
using Microsoft.Maui.Platforms.Windows.UWP;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class PickerTests
{
    [Fact]
    public void InitialDate_ClampsProvisionalAndExistingValues()
    {
        var min = new DateTime(2024, 3, 10);
        var max = new DateTime(2024, 4, 20);
        Assert.Equal(min, PickerValues.InitialDate(null, min, max, new DateTime(2020, 1, 1)));
        Assert.Equal(max, PickerValues.InitialDate(new DateTime(2030, 2, 1), min, max, DateTime.Today));
        Assert.Equal(new DateTime(2024, 4, 5), PickerValues.InitialDate(new DateTime(2024, 4, 5, 23, 0, 0), min, max, DateTime.Today));
    }

    [Fact]
    public void NativeBounds_IncludeSelectedDateAndSingleExplicitBoundary()
    {
        var today = new DateTime(2024, 1, 1);
        var farPast = new DateTime(1700, 1, 1);
        var farFuture = new DateTime(2400, 1, 1);
        Assert.Equal(farPast, PickerValues.NativeBounds(farPast, null, null, today).Min);
        Assert.Equal(farFuture, PickerValues.NativeBounds(null, farFuture, null, today).Max);
        Assert.Equal(farPast, PickerValues.NativeBounds(null, null, farPast, today).Min);
    }

    [Fact]
    public void ToNativeDate_PreservesLocalCalendarDateAndRejectsOverflow()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus14", TimeSpan.FromHours(14), "plus14", "plus14");
        var converted = PickerValues.ToNativeDate(new DateTime(2024, 6, 12, 19, 0, 0), zone);
        Assert.Equal(new DateTime(2024, 6, 12), converted.Date);
        Assert.Equal(TimeSpan.FromHours(14), converted.Offset);
        Assert.Throws<ArgumentOutOfRangeException>(() => PickerValues.ToNativeDate(DateTime.MinValue, zone));
        if (TimeZoneInfo.TryFindSystemTimeZoneById("Pacific/Apia", out var apia))
            Assert.Throws<ArgumentOutOfRangeException>(() => PickerValues.ToNativeDate(new DateTime(2011, 12, 30), apia));
    }

    [Fact]
    public void ConfirmTime_PreservesSecondsAndFraction()
    {
        var previous = new TimeSpan(0, 12, 34, 56, 789).Add(TimeSpan.FromTicks(1234));
        var selected = new TimeSpan(15, 20, 0);
        Assert.Equal(new TimeSpan(0, 15, 20, 56, 789).Add(TimeSpan.FromTicks(1234)),
            PickerValues.ConfirmTime(selected, previous));
        Assert.Equal(selected, PickerValues.ConfirmTime(selected, null));
    }

    [Fact]
    public void Text_UsesCultureFormatAndKeepsNullEmpty()
    {
        var culture = CultureInfo.GetCultureInfo("fr-FR");
        Assert.Equal("14/03/2024", PickerValues.DateText(new DateTime(2024, 3, 14), "dd/MM/yyyy", culture));
        Assert.Equal("15:27:04", PickerValues.TimeText(new TimeSpan(15, 27, 4), "HH:mm:ss", culture));
        Assert.Equal(string.Empty, PickerValues.DateText(null, "d", culture));
        Assert.Equal(string.Empty, PickerValues.TimeText(null, "t", culture));
    }

    [Fact]
    public void Dismissal_OnlyCurrentOwnerCanUnregister()
    {
        var first = new object();
        var second = new object();
        var count = 0;
        PickerDismissal.Register(first, () => count += 10);
        PickerDismissal.Register(second, () => count++);
        PickerDismissal.Unregister(first);
        Assert.True(PickerDismissal.Dismiss());
        Assert.Equal(1, count);
        PickerDismissal.Unregister(second);
        Assert.False(PickerDismissal.Dismiss());
    }
}
