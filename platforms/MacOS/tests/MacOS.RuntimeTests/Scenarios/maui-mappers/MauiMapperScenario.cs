using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Hosting;
using AppKitCheckBoxHandler = Microsoft.Maui.Platforms.MacOS.Handlers.CheckBoxHandler;
using AppKitEntryHandler = Microsoft.Maui.Platforms.MacOS.Handlers.EntryHandler;
using MauiEntryHandler = Microsoft.Maui.Handlers.EntryHandler;
using MauiSliderHandler = Microsoft.Maui.Handlers.SliderHandler;

namespace MacOS.RuntimeTests.Scenarios.MauiMappers;

static class Registration
{
    [ModuleInitializer]
    internal static void Register() => ScenarioRegistry.Register(new("maui-mappers", 1,
        context => new MauiMapperScenario().CreateDelegate(context), ExpectedAssertions: 31));
}

sealed class MauiMapperScenario : MauiRuntimeScenario
{
    const string Decoration = "MapperScenario.Decoration";
    const string BackendDecoration = "MapperScenario.BackendDecoration";
    const string Command = "MapperScenario.Command";
    const string LateKey = "MapperScenario.Late";
    readonly Entry _entry = new() { Text = "initial", IsPassword = true };
    readonly Slider _slider = new() { Value = 0.25 };
    readonly CheckBox _checkBox = new();
    readonly CheckBox _recolored = new() { Color = Colors.Blue };
    readonly List<(View View, List<IElementHandler> Calls)> _probes = [];
    readonly List<string> _observedText = [];
    NSTextField? _decoratedField;
    NSTextField? _placeholderField;
    int _decorationCalls;
    int _backendDecorationCalls;
    int _afterHostCalls;
    int _commandCalls;
    int _valueCalls;
    int _baseCalls;
    int _overlappingCalls;
    int _foregroundCalls;
    int _colorCalls;
    int _isPasswordCalls;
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
                _decoratedField = field;
                field.Bezeled = false;
            }
        });
        AppKitEntryHandler.Mapper.AppendToMapping(BackendDecoration, (handler, view) =>
        {
            if (ReferenceEquals(view, _entry))
            {
                _backendDecorationCalls++;
                handler.PlatformView.ToolTip = "Backend decoration";
            }
        });
        AppKitEntryHandler.Mapper.AppendToMapping(nameof(IEntry.IsPassword), (_, view) =>
        {
            if (ReferenceEquals(view, _entry))
                _isPasswordCalls++;
        });
        AppKitEntryHandler.Mapper.AppendToMapping(nameof(IEntry.Placeholder), (handler, view) =>
        {
            if (ReferenceEquals(view, _entry))
                _placeholderField = handler.PlatformView;
        });
        AppKitCheckBoxHandler.Mapper.AppendToMapping(nameof(ICheckBox.Foreground), (_, view) =>
        {
            if (ReferenceEquals(view, _checkBox))
                _foregroundCalls++;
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
        MauiEntryHandler.Mapper.AppendToMapping(nameof(IEntry.Text), (handler, view) =>
        {
            if (ReferenceEquals(view, _entry) && handler.PlatformView is NSTextField field)
                _observedText.Add(field.StringValue);
        });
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
        CheckBoxHandler.Mapper.AppendToMapping(nameof(CheckBox.Color), (_, view) =>
        {
            if (ReferenceEquals(view, _checkBox))
                _colorCalls++;
            if (ReferenceEquals(view, _recolored) && Equals(_recolored.Color, Colors.Blue))
                _recolored.Color = Colors.Red;
        });
        MauiEntryHandler.CommandMapper.Add(Command, (handler, view, arg) =>
        {
            if (ReferenceEquals(view, _entry) && ReferenceEquals(handler, _entry.Handler) && arg is true)
                _commandCalls++;
        });
        Probe(LabelHandler.Mapper, new Label());
        Probe(SwitchHandler.Mapper, new Switch());
        Probe(EditorHandler.Mapper, new Editor());
        Probe(ActivityIndicatorHandler.Mapper, new ActivityIndicator());
        Probe(CheckBoxHandler.Mapper, _checkBox);
        Probe(DatePickerHandler.Mapper, new DatePicker());
        Probe(TimePickerHandler.Mapper, new TimePicker());
        Probe(RadioButtonHandler.Mapper, new RadioButton { Content = "Choice" });
    }

    void Probe<TView, THandler>(IPropertyMapper<TView, THandler> mapper, View target)
        where TView : IElement
        where THandler : IElementHandler
    {
        var calls = new List<IElementHandler>();
        mapper.AppendToMapping("MapperScenario.Probe", (handler, view) =>
        {
            if (ReferenceEquals(view, target))
                calls.Add(handler);
        });
        _probes.Add((target, calls));
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        var layout = new VerticalStackLayout { _entry, _slider, _recolored };
        foreach (var (view, _) in _probes)
            layout.Add(view);
        return new Window(new ContentPage { Content = layout });
    }

    public override Task RunAsync(RuntimeTestContext context, Window window)
    {
        var field = (NSTextField)_entry.Handler!.PlatformView!;
        context.Assert(field is NSSecureTextField && ReferenceEquals(field, _decoratedField)
            && !field.Bezeled && _decorationCalls == 1, "The MAUI append runs once on the final secure field.");
        context.Assert(field.ToolTip == "Backend decoration" && _backendDecorationCalls == 1,
            "The backend's own append runs once on the final secure field.");
        context.Assert(_observedText.SequenceEqual(["initial"]), "The MAUI Text append sees the mapped initial text once.");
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
        context.Assert(_observedText.SequenceEqual(["initial", "changed"]), "The MAUI Text append sees the new native text once.");
        var decorationCount = _decorationCalls;
        var backendDecorationCount = _backendDecorationCalls;
        var textCount = _observedText.Count;
        var isPasswordCount = _isPasswordCalls;
        foreach (var isPassword in new[] { false, true })
        {
            _entry.IsPassword = isPassword;
            context.Assert(_isPasswordCalls == ++isPasswordCount,
                $"Swapping IsPassword to {isPassword} runs an appended IsPassword callback once ({_isPasswordCalls - isPasswordCount + 1} runs).");
            var replacement = (NSTextField)_entry.Handler.PlatformView!;
            decorationCount++;
            backendDecorationCount++;
            textCount++;
            context.Assert(!ReferenceEquals(field, replacement) && (replacement is NSSecureTextField) == isPassword
                && ReferenceEquals(replacement, _decoratedField) && !replacement.Bezeled
                && replacement.ToolTip == "Backend decoration" && replacement.StringValue == "changed"
                && _decorationCalls == decorationCount && _backendDecorationCalls == backendDecorationCount
                && _observedText.Count == textCount && _observedText[^1] == "changed",
                $"Swapping IsPassword to {isPassword} reapplies both decorations once on the replacement.");
            context.Assert(ReferenceEquals(replacement, _placeholderField) && replacement.PlaceholderString == "Backend placeholder"
                && _baseCalls == 1,
                $"Swapping IsPassword to {isPassword} reapplies the existing Placeholder key with its backend customization, not shared ViewMapper keys.");
            field = replacement;
        }
        context.Assert(_valueCalls == 1 && _observedValue == 0.25, "The slider callback observes the initial native position.");
        _slider.Value = 0.75;
        context.Assert(_valueCalls == 2 && _observedValue == 0.75, "The slider callback runs once after the new native position.");
        foreach (var (view, calls) in _probes)
            context.Assert(calls.Count == 1 && ReferenceEquals(calls[0], view.Handler) && calls[0].PlatformView is NSView,
                $"{view.GetType().Name} runs its stock append once with the actual AppKit handler.");
        context.Assert(_foregroundCalls == 1, "The CheckBox.Color redirect does not run Foreground twice on connect.");
        context.Assert(_colorCalls == 1, "An app callback on the stock CheckBox.Color key runs once on connect.");
        var tint = ((NSButton)_recolored.Handler!.PlatformView!).ContentTintColor?.UsingColorSpace(NSColorSpace.SRGBColorSpace);
        context.Assert(Equals(_recolored.Color, Colors.Red) && tint is { } final &&
            final.RedComponent > 0.9 && final.GreenComponent < 0.1 && final.BlueComponent < 0.1,
            $"A Color callback that recolors the CheckBox while it connects leaves the native tint at the final color ({tint}).");
        _checkBox.Color = Colors.Red;
        context.Assert(_foregroundCalls == 2 && _colorCalls == 2,
            "Changing CheckBox.Color runs the app callback and redirects to the AppKit Foreground mapping once.");
        context.Pass("standard-maui-mappers");
        return Task.CompletedTask;
    }
}
