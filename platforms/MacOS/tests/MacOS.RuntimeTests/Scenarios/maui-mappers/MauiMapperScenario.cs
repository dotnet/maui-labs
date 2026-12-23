using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Hosting;
using MauiEntryHandler = Microsoft.Maui.Handlers.EntryHandler;
using MauiSliderHandler = Microsoft.Maui.Handlers.SliderHandler;

namespace MacOS.RuntimeTests.Scenarios.MauiMappers;

static class Registration
{
    [ModuleInitializer]
    internal static void Register() => ScenarioRegistry.Register(new("maui-mappers", 1,
        context => new MauiMapperScenario().CreateDelegate(context), ExpectedAssertions: 10));
}

sealed class MauiMapperScenario : MauiRuntimeScenario
{
    const string Decoration = "MapperScenario.Decoration";
    const string Command = "MapperScenario.Command";
    const string LateKey = "MapperScenario.Late";
    readonly Entry _entry = new() { Text = "initial" };
    readonly Slider _slider = new() { Value = 0.25 };
    int _decorationCalls;
    int _afterHostCalls;
    int _commandCalls;
    int _valueCalls;
    int _baseCalls;
    int _overlappingCalls;
    double _observedValue;

    protected override void Prepare(RuntimeTestContext context)
    {
        ViewHandler.ViewMapper.AppendToMapping("MapperScenario.Base", (_, view) =>
        {
            if (ReferenceEquals(view, _entry))
                _baseCalls++;
        });
        MauiEntryHandler.Mapper.AppendToMapping(Decoration, (handler, view) =>
        {
            if (ReferenceEquals(view, _entry) && handler.PlatformView is NSTextField field)
            {
                _decorationCalls++;
                field.Bezeled = false;
            }
        });
        MauiSliderHandler.Mapper.ModifyMapping(nameof(ISlider.Value), (handler, view, previous) =>
        {
            previous?.Invoke(handler, view);
            if (ReferenceEquals(view, _slider) && handler.PlatformView is NSSlider slider)
            {
                _valueCalls++;
                _observedValue = slider.DoubleValue;
            }
        });
    }

    public override void Configure(MauiAppBuilder builder)
    {
        MauiEntryHandler.Mapper.AppendToMapping(nameof(IEntry.Placeholder), (_, view) =>
        {
            if (ReferenceEquals(view, _entry))
                _overlappingCalls++;
        });
        MauiEntryHandler.Mapper.AppendToMapping(Decoration, (_, view) =>
        {
            if (ReferenceEquals(view, _entry))
                _afterHostCalls++;
        });
        MauiEntryHandler.CommandMapper.Add(Command, (handler, view, arg) =>
        {
            if (ReferenceEquals(view, _entry) && ReferenceEquals(handler, _entry.Handler) && arg is true)
                _commandCalls++;
        });
    }

    public override Window CreateWindow(IActivationState? activationState) =>
        new(new ContentPage { Content = new VerticalStackLayout { _entry, _slider } });

    public override Task RunAsync(RuntimeTestContext context, Window window)
    {
        var field = (NSTextField)_entry.Handler!.PlatformView!;
        context.Assert(!field.Bezeled && _decorationCalls == 1, "The MAUI append runs once after native Entry setup.");
        context.Assert(_afterHostCalls == 1, "The append registered after UseMauiApp runs once.");
        context.Assert(_baseCalls == 1, "The shared ViewHandler mapping is not replayed by the Entry mapper.");
        _entry.Placeholder = "Backend placeholder";
        context.Assert(field.PlaceholderString == "Backend placeholder" && _overlappingCalls == 0,
            "The backend owns shared property keys whose standard mapping is not forwarded.");
        _entry.Handler.UpdateValue(Decoration);
        context.Assert(_decorationCalls == 2 && _afterHostCalls == 2, "UpdateValue reruns both callbacks once.");
        _entry.Handler.UpdateValue(LateKey);
        var lateCalls = 0;
        MauiEntryHandler.Mapper.AppendToMapping(LateKey, (_, view) =>
        {
            if (ReferenceEquals(view, _entry))
                lateCalls++;
        });
        _entry.Handler.UpdateValue(LateKey);
        context.Assert(lateCalls == 1, "An already connected handler sees new shared keys on explicit update.");
        _entry.Handler.Invoke(Command, true);
        context.Assert(_commandCalls == 1, "The stock command mapper receives the real AppKit handler and argument.");
        _entry.Text = "changed";
        context.Assert(field.StringValue == "changed", "The backend still maps normal Entry text changes.");
        context.Assert(_valueCalls == 1 && _observedValue == 0.25, "The slider callback observes the initial native position.");
        _slider.Value = 0.75;
        context.Assert(_valueCalls == 2 && _observedValue == 0.75, "The slider callback runs once after the new native position.");
        context.Pass("standard-maui-mappers");
        return Task.CompletedTask;
    }
}
