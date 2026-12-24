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
        context => new MauiMapperScenario().CreateDelegate(context), ExpectedAssertions: 35));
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
    readonly CheckBox _replaced = new() { Color = Colors.Blue };
    readonly CheckBox _checkedOnConnect = new() { Color = Colors.Blue };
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
        // A backend Foreground mapping whose tint follows IsChecked.
        AppKitCheckBoxHandler.Mapper.AppendToMapping(nameof(ICheckBox.Foreground), (handler, view) =>
        {
            if (ReferenceEquals(view, _checkedOnConnect))
                handler.PlatformView.ContentTintColor = view.IsChecked ? NSColor.FromSrgb(0.5f, 0, 1, 1) : NSColor.FromSrgb(0.5f, 0.5f, 0.5f, 1);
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
            if (ReferenceEquals(view, _checkedOnConnect))
                _checkedOnConnect.IsChecked = true;
        });
        // A replacement that sets the native tint itself and skips MAUI's Color-to-Foreground redirect.
        CheckBoxHandler.Mapper.ModifyMapping(nameof(CheckBox.Color), (handler, view, previous) =>
        {
            if (ReferenceEquals(view, _replaced))
                ((NSButton)handler.PlatformView!).ContentTintColor = NSColor.FromSrgb(1, 0.5f, 0, 1);
            else
                previous?.Invoke(handler, view);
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
        var layout = new VerticalStackLayout { _entry, _slider, _recolored, _replaced, _checkedOnConnect };
        foreach (var (view, _) in _probes)
            layout.Add(view);
        return new Window(new ContentPage { Content = layout });
    }

    static NSColor? Tint(CheckBox checkBox) =>
        ((NSButton)checkBox.Handler!.PlatformView!).ContentTintColor?.UsingColorSpace(NSColorSpace.SRGBColorSpace);

    static bool HasTint(CheckBox checkBox, double red, double green, double blue) => Tint(checkBox) is { } tint &&
        Math.Abs(tint.RedComponent - red) < 0.05 && Math.Abs(tint.GreenComponent - green) < 0.05 &&
        Math.Abs(tint.BlueComponent - blue) < 0.05;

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
        context.Assert(_checkedOnConnect.IsChecked && HasTint(_checkedOnConnect, 0.5, 0, 1),
            $"A Color callback that checks the CheckBox on connect lets IsChecked remap Foreground ({Tint(_checkedOnConnect)}).");
        context.Assert(HasTint(_replaced, 1, 0.5, 0),
            $"A stock Color replacement that skips the redirect keeps the native tint it set on connect ({Tint(_replaced)}).");

        // A CheckBox that is not a BindableObject: its own Color mapping recolors it and asks for Foreground, which
        // must map rather than be taken for Controls' redirect. (A prepended callback can't show this: Controls'
        // redirect runs after it for any ICheckBox and maps the final color anyway.)
        CheckBoxHandler.Mapper.ModifyMapping(nameof(CheckBox.Color), (handler, view, previous) =>
        {
            if (view is PlainCheckBox plain && plain.Foreground is SolidPaint { Color: var color } && Equals(color, Colors.Blue))
            {
                plain.Foreground = new SolidPaint(Colors.Red);
                handler.UpdateValue(nameof(ICheckBox.Foreground));
            }
            else
                previous?.Invoke(handler, view);
        });
        var plainCheckBox = new PlainCheckBox();
        var plainHandler = new AppKitCheckBoxHandler();
        plainHandler.SetMauiContext(_entry.Handler.MauiContext!);
        plainHandler.SetVirtualView(plainCheckBox);
        var plainTint = plainHandler.PlatformView.ContentTintColor?.UsingColorSpace(NSColorSpace.SRGBColorSpace);
        context.Assert(plainTint is { } plainFinal && plainFinal.RedComponent > 0.95 && plainFinal.GreenComponent < 0.05 &&
            plainFinal.BlueComponent < 0.05,
            $"A Color callback that recolors a non-bindable ICheckBox on connect leaves the native tint red ({plainTint}).");
        ((IElementHandler)plainHandler).DisconnectHandler();

        // Last, because it gives every later CheckBox an AppKit Color mapping: the backend then owns the key, so the
        // stock Color mapping (and its Foreground redirect) is not forwarded on connect, as for later updates.
        var green = new CheckBox { Color = Colors.Blue };
        AppKitCheckBoxHandler.Mapper.AppendToMapping(nameof(CheckBox.Color), (handler, view) =>
        {
            if (ReferenceEquals(view, green))
                handler.PlatformView.ContentTintColor = NSColor.FromSrgb(0, 1, 0, 1);
        });
        ((Layout)((ContentPage)window.Page!).Content).Add(green);
        context.Assert(HasTint(green, 0, 1, 0),
            $"An AppKit CheckBox.Color mapping keeps precedence over the stock redirect on connect ({Tint(green)}).");
        context.Pass("standard-maui-mappers");
        return Task.CompletedTask;
    }

    // A minimal ICheckBox outside Controls: no BindableObject, so no property change notifications.
    sealed class PlainCheckBox : ICheckBox
    {
        public bool IsChecked { get; set; }
        public Paint? Foreground { get; set; } = new SolidPaint(Colors.Blue);
        public string AutomationId => string.Empty;
        public FlowDirection FlowDirection => FlowDirection.LeftToRight;
        public Microsoft.Maui.Primitives.LayoutAlignment HorizontalLayoutAlignment => Microsoft.Maui.Primitives.LayoutAlignment.Start;
        public Microsoft.Maui.Primitives.LayoutAlignment VerticalLayoutAlignment => Microsoft.Maui.Primitives.LayoutAlignment.Start;
        public Semantics? Semantics => null;
        public IShape? Clip => null;
        public IShadow? Shadow => null;
        public bool IsEnabled => true;
        public bool IsFocused { get; set; }
        public Visibility Visibility => Visibility.Visible;
        public double Opacity => 1;
        public Paint? Background => null;
        public Rect Frame { get; set; }
        public double Width => -1;
        public double MinimumWidth => -1;
        public double MaximumWidth => double.PositiveInfinity;
        public double Height => -1;
        public double MinimumHeight => -1;
        public double MaximumHeight => double.PositiveInfinity;
        public Thickness Margin => Thickness.Zero;
        public Size DesiredSize { get; set; }
        public int ZIndex => 0;
        public IViewHandler? Handler { get; set; }
        IElementHandler? IElement.Handler { get => Handler; set => Handler = (IViewHandler?)value; }
        public IElement? Parent => null;
        public bool InputTransparent => false;
        public double TranslationX => 0;
        public double TranslationY => 0;
        public double Scale => 1;
        public double ScaleX => 1;
        public double ScaleY => 1;
        public double Rotation => 0;
        public double RotationX => 0;
        public double RotationY => 0;
        public double AnchorX => 0.5;
        public double AnchorY => 0.5;
        public Size Arrange(Rect bounds) => (Frame = bounds).Size;
        public Size Measure(double widthConstraint, double heightConstraint) => DesiredSize = Size.Zero;
        public void InvalidateMeasure() { }
        public void InvalidateArrange() { }
        public bool Focus() => false;
        public void Unfocus() { }
    }
}
