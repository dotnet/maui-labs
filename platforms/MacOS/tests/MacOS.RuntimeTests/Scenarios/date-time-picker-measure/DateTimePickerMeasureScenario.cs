using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.DateTimePickerMeasure;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("date-time-picker-measure", 3, context => new DateTimePickerMeasureScenario().CreateDelegate(context),
            ExpectedAssertions: 9));
}

/// <summary>
/// The DatePicker and TimePicker handlers measured the NSDatePicker by its intrinsic size, which AppKit does not update
/// when the shown elements change, and never asked MAUI to measure again, so a picker whose Format added seconds or a
/// time was cut off. The picker's cell sizes itself to what it currently shows.
/// </summary>
sealed class DateTimePickerMeasureScenario : MauiRuntimeScenario
{
    TimePicker _time = null!;
    DatePicker _date = null!;
    TimePicker _requested = null!;

    static async Task SettleAsync()
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(80);
        }
    }

    static NSDatePicker Native(View view) =>
        view.Handler?.PlatformView as NSDatePicker ?? throw new InvalidOperationException($"{view.GetType().Name} has no NSDatePicker.");

    static double Fitting(View view) => Math.Ceiling((double)Native(view).Cell.CellSize.Width);

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await SettleAsync();
        var timeBefore = _time.Width;
        var dateBefore = _date.Width;

        _time.Format = "HH:mm:ss";
        _time.Time = new TimeSpan(9, 30, 15);
        _date.Format = "dd/MM/yyyy HH:mm";
        await SettleAsync();

        evidence.WriteJson("sizes.json", new
        {
            time = new { before = timeBefore, after = _time.Width, fitting = Fitting(_time) },
            date = new { before = dateBefore, after = _date.Width, fitting = Fitting(_date) },
            requested = new { _requested.Width, fitting = Fitting(_requested) }
        });

        evidence.Assert(Fitting(_time) > timeBefore,
            $"Showing seconds makes the NSDatePicker wider; before {timeBefore}, fitting {Fitting(_time)}.",
            "date-time-picker-measure.premise");
        if (_time.Width + 0.5 < Fitting(_time))
        {
            evidence.BaselineFailure("date-time-picker-measure.cut-off",
                "BASELINE_PICKER: a TimePicker stayed narrower than the time it shows.");
            return;
        }

        evidence.Assert(_time.Width >= Fitting(_time) && _time.Width > timeBefore,
            $"The TimePicker is measured again after its Format changed; before {timeBefore}, after {_time.Width}, fitting {Fitting(_time)}.",
            "date-time-picker-measure.time-width");
        evidence.Assert(_time.Height >= Math.Ceiling((double)Native(_time).Cell.CellSize.Height),
            $"It is tall enough for its content; {_time.Height}.",
            "date-time-picker-measure.time-height");
        evidence.Pass("time-format");

        evidence.Assert(_date.Width >= Fitting(_date) && _date.Width > dateBefore,
            $"The DatePicker grows when its Format adds a time; before {dateBefore}, after {_date.Width}, fitting {Fitting(_date)}.",
            "date-time-picker-measure.date-width");
        var wide = _time.Width;
        _time.Time = new TimeSpan(23, 59, 59);
        await SettleAsync();
        evidence.Assert(_time.Width >= Fitting(_time),
            $"A new Time is measured too; width {_time.Width}, fitting {Fitting(_time)}.",
            "date-time-picker-measure.time-value");
        evidence.Assert(_time.Width >= wide - 40 && _time.Width <= wide + 40,
            $"Changing the value keeps the width in range; {wide} -> {_time.Width}.",
            "date-time-picker-measure.time-value-range");
        evidence.Pass("value-and-date");

        evidence.Assert(Math.Abs(_requested.Width - 300) < 1,
            $"A WidthRequest wins over the content; actual {_requested.Width}.",
            "date-time-picker-measure.width-request");
        evidence.Assert(_requested.Width > Fitting(_requested),
            $"The requested width is larger than the content; fitting {Fitting(_requested)}.",
            "date-time-picker-measure.width-request-premise");
        evidence.Assert(_requested.Height > 0,
            $"A WidthRequest still measures the height from content; {_requested.Height}.",
            "date-time-picker-measure.width-request-height");
        evidence.Pass("explicit-size");
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _time = new TimePicker { Format = "HH:mm", Time = new TimeSpan(9, 30, 0), HorizontalOptions = LayoutOptions.Start };
        _date = new DatePicker { Format = "d", Date = new DateTime(2026, 5, 4), HorizontalOptions = LayoutOptions.Start };
        _requested = new TimePicker { WidthRequest = 300, HorizontalOptions = LayoutOptions.Start };

        return new(new ContentPage
        {
            Content = new VerticalStackLayout { Spacing = 8, Children = { _time, _date, _requested } }
        })
        {
            Title = "AppKit date and time picker measure",
            Width = 520,
            Height = 300
        };
    }
}
