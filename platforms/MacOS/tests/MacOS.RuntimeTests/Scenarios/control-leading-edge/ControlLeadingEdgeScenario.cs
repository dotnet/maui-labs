using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.ControlLeadingEdge;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("control-leading-edge", 6, context => new ControlLeadingEdgeScenario().CreateDelegate(context),
            ExpectedAssertions: 22));
}

/// <summary>
/// NSSwitch, NSStepper and the NSButton behind a CheckBox draw centered or span the width they are arranged in, so a
/// Switch in a VerticalStackLayout (HorizontalOptions Fill, the default) sat in the middle of the row and the click
/// area of a CheckBox covered the whole row. UISwitch and UIStepper keep their own size at the leading edge.
/// </summary>
sealed class ControlLeadingEdgeScenario : MauiRuntimeScenario
{
    const double StackWidth = 500;

    VerticalStackLayout _stack = null!;
    Switch _fillSwitch = null!;
    Switch _endSwitch = null!;
    Switch _centerSwitch = null!;
    Switch _requestedSwitch = null!;
    Stepper _fillStepper = null!;
    Stepper _endStepper = null!;
    CheckBox _fillCheckBox = null!;
    CheckBox _endCheckBox = null!;
    VerticalStackLayout _rtlStack = null!;
    Switch _rtlSwitch = null!;
    Stepper _rtlStepper = null!;

    static NSView Native(View view) =>
        view.Handler?.PlatformView as NSView ?? throw new InvalidOperationException($"{view.GetType().Name} has no AppKit platform view.");

    static double Intrinsic(NSView view) => view.IntrinsicContentSize.Width;

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(100);
        }

        object Describe(View view) => new
        {
            slot = new { view.Frame.X, view.Frame.Width },
            native = new { X = (double)Native(view).Frame.X, Width = (double)Native(view).Frame.Width, intrinsic = Intrinsic(Native(view)) }
        };
        evidence.WriteJson("frames.json", new
        {
            stack = _stack.Width,
            fillSwitch = Describe(_fillSwitch),
            endSwitch = Describe(_endSwitch),
            centerSwitch = Describe(_centerSwitch),
            requestedSwitch = Describe(_requestedSwitch),
            fillStepper = Describe(_fillStepper),
            endStepper = Describe(_endStepper),
            fillCheckBox = Describe(_fillCheckBox),
            endCheckBox = Describe(_endCheckBox)
        });

        // The layout hands a Fill control the whole row; what matters is how much of it the native view takes.
        evidence.Assert(_fillSwitch.Frame.Width > Intrinsic(Native(_fillSwitch)) + 50,
            $"A Fill Switch is arranged in the whole row; slot {_fillSwitch.Frame.Width}.",
            "control-leading-edge.slot");
        if (Native(_fillSwitch).Frame.Width > Intrinsic(Native(_fillSwitch)) + 1)
        {
            evidence.BaselineFailure("control-leading-edge.switch-stretched",
                "BASELINE_LEADING: a Fill NSSwitch spans its whole slot instead of keeping its own width.");
            return;
        }

        var native = Native(_fillSwitch);
        evidence.Assert(Math.Abs(native.Frame.Width - Intrinsic(native)) < 1 && Intrinsic(native) > 0,
            $"A Fill NSSwitch keeps its intrinsic width {Intrinsic(native)}; actual {native.Frame.Width}.",
            "control-leading-edge.switch-width");
        evidence.Assert(Math.Abs(native.Frame.X - _fillSwitch.Frame.X) < 1,
            $"It sits at the leading edge of its slot; x {native.Frame.X}, slot {_fillSwitch.Frame.X}.",
            "control-leading-edge.switch-x");
        evidence.Assert(native.Frame.Height > 0 && native.Frame.Height <= _fillSwitch.Frame.Height + 1,
            $"It keeps the slot's height; actual {native.Frame.Height}.",
            "control-leading-edge.switch-height");
        evidence.Assert(Math.Abs(Native(_fillSwitch).Frame.Y - _fillSwitch.Frame.Y) < 1,
            $"It stays at the top of its slot; y {Native(_fillSwitch).Frame.Y}.",
            "control-leading-edge.switch-y");
        evidence.Pass("fill-switch");

        var stepper = Native(_fillStepper);
        evidence.Assert(Intrinsic(stepper) > 0 && _fillStepper.Frame.Width > Intrinsic(stepper) + 50,
            $"A Fill Stepper is arranged in the whole row; slot {_fillStepper.Frame.Width}.",
            "control-leading-edge.stepper-slot");
        evidence.Assert(Math.Abs(stepper.Frame.Width - Intrinsic(stepper)) < 1,
            $"A Fill NSStepper keeps its intrinsic width {Intrinsic(stepper)}; actual {stepper.Frame.Width}.",
            "control-leading-edge.stepper-width");
        evidence.Assert(Math.Abs(stepper.Frame.X - _fillStepper.Frame.X) < 1,
            $"It sits at the leading edge of its slot; x {stepper.Frame.X}.",
            "control-leading-edge.stepper-x");
        evidence.Pass("fill-stepper");

        var checkBox = Native(_fillCheckBox);
        evidence.Assert(Intrinsic(checkBox) > 0 && _fillCheckBox.Frame.Width > Intrinsic(checkBox) + 50,
            $"A Fill CheckBox is arranged in the whole row; slot {_fillCheckBox.Frame.Width}.",
            "control-leading-edge.checkbox-slot");
        evidence.Assert(Math.Abs(checkBox.Frame.Width - Intrinsic(checkBox)) < 1,
            $"The CheckBox's NSButton keeps its intrinsic width {Intrinsic(checkBox)}, so only the box is clickable; actual {checkBox.Frame.Width}.",
            "control-leading-edge.checkbox-width");
        evidence.Assert(Math.Abs(checkBox.Frame.X - _fillCheckBox.Frame.X) < 1,
            $"It sits at the leading edge of its slot; x {checkBox.Frame.X}.",
            "control-leading-edge.checkbox-x");
        evidence.Pass("fill-checkbox");

        // Explicit layout options and sizes win over the intrinsic size.
        var end = Native(_endSwitch);
        evidence.Assert(Math.Abs(end.Frame.Width - Intrinsic(end)) < 1 && Math.Abs(end.Frame.Right - StackWidth) < 1,
            $"An End Switch keeps its width and ends at the row's end; x {end.Frame.X}, width {end.Frame.Width}.",
            "control-leading-edge.switch-end");
        var center = Native(_centerSwitch);
        evidence.Assert(Math.Abs(center.Frame.Width - Intrinsic(center)) < 1 && Math.Abs(center.Frame.X + center.Frame.Width / 2 - StackWidth / 2) < 1,
            $"A Center Switch stays centered; x {center.Frame.X}, width {center.Frame.Width}.",
            "control-leading-edge.switch-center");
        var requested = Native(_requestedSwitch);
        evidence.Assert(Math.Abs(requested.Frame.Width - 120) < 1,
            $"A WidthRequest is not overridden by the intrinsic width; actual {requested.Frame.Width}.",
            "control-leading-edge.switch-request");
        var endStepper = Native(_endStepper);
        evidence.Assert(Math.Abs(endStepper.Frame.Width - Intrinsic(endStepper)) < 1 && Math.Abs(endStepper.Frame.Right - StackWidth) < 1,
            $"An End Stepper keeps its width and ends at the row's end; x {endStepper.Frame.X}, width {endStepper.Frame.Width}.",
            "control-leading-edge.stepper-end");
        var endCheckBox = Native(_endCheckBox);
        evidence.Assert(Math.Abs(endCheckBox.Frame.Width - Intrinsic(endCheckBox)) < 1 && Math.Abs(endCheckBox.Frame.Right - StackWidth) < 1,
            $"An End CheckBox keeps its width and ends at the row's end; x {endCheckBox.Frame.X}, width {endCheckBox.Frame.Width}.",
            "control-leading-edge.checkbox-end");
        evidence.Pass("explicit-options");

        // In a right-to-left stack the control still narrows to its own width inside its slot. It lands at the slot's
        // leading edge: the left one before the backend mirrors frames, the right one once it does.
        foreach (var (view, name) in new (View, string)[] { (_rtlSwitch, "Switch"), (_rtlStepper, "Stepper") })
        {
            var rtl = Native(view);
            var right = (double)rtl.Frame.Right;
            evidence.Assert(Math.Abs(rtl.Frame.Width - Intrinsic(rtl)) < 1 && view.Frame.Width > Intrinsic(rtl) + 50,
                $"A Fill {name} in a right-to-left stack keeps its intrinsic width; slot {view.Frame.Width}, native {rtl.Frame.Width}.",
                $"control-leading-edge.rtl-{name.ToLowerInvariant()}-width");
            evidence.Assert(Math.Abs((double)rtl.Frame.X - view.Frame.X) < 1 || Math.Abs(right - StackWidth) < 1,
                $"It sits at one end of its slot, not in the middle; x {rtl.Frame.X}, right {right}.",
                $"control-leading-edge.rtl-{name.ToLowerInvariant()}-edge");
        }

        evidence.Pass("right-to-left");

        evidence.Assert(Math.Abs(_stack.Width - StackWidth) < 1,
            $"The stack is {StackWidth} wide; actual {_stack.Width}.",
            "control-leading-edge.stack");
        _fillSwitch.IsToggled = true;
        _fillStepper.Value = 3;
        _fillCheckBox.IsChecked = true;
        await RuntimeTestContext.FlushMainQueueAsync();
        evidence.Assert(((NSSwitch)Native(_fillSwitch)).State == 1 && ((NSStepper)Native(_fillStepper)).DoubleValue == 3 &&
                ((NSButton)Native(_fillCheckBox)).State == NSCellStateValue.On,
            "The controls still reflect their values after the layout change.",
            "control-leading-edge.values");
        evidence.Pass("values");
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        _fillSwitch = new Switch { AutomationId = "FillSwitch" };
        _endSwitch = new Switch { HorizontalOptions = LayoutOptions.End };
        _centerSwitch = new Switch { HorizontalOptions = LayoutOptions.Center };
        _requestedSwitch = new Switch { WidthRequest = 120 };
        _fillStepper = new Stepper { AutomationId = "FillStepper", Maximum = 10 };
        _endStepper = new Stepper { HorizontalOptions = LayoutOptions.End };
        _fillCheckBox = new CheckBox { AutomationId = "FillCheckBox" };
        _endCheckBox = new CheckBox { HorizontalOptions = LayoutOptions.End };

        _stack = new VerticalStackLayout
        {
            Spacing = 8,
            WidthRequest = StackWidth,
            HorizontalOptions = LayoutOptions.Start,
            Children =
            {
                _fillSwitch, _endSwitch, _centerSwitch, _requestedSwitch, _fillStepper, _endStepper, _fillCheckBox, _endCheckBox
            }
        };
        _rtlSwitch = new Switch();
        _rtlStepper = new Stepper();
        _rtlStack = new VerticalStackLayout
        {
            Spacing = 8,
            WidthRequest = StackWidth,
            HorizontalOptions = LayoutOptions.Start,
            FlowDirection = FlowDirection.RightToLeft,
            Children = { _rtlSwitch, _rtlStepper }
        };

        return new(new ContentPage { Content = new VerticalStackLayout { Spacing = 16, Children = { _stack, _rtlStack } } })
        {
            Title = "AppKit control leading edge",
            Width = 640,
            Height = 560
        };
    }
}
