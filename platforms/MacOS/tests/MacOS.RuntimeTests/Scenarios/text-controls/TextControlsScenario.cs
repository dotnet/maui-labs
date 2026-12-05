using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace MacOS.RuntimeTests.Scenarios.TextControls;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(
        new("text-controls", 10, context => new TextControlsScenario().CreateDelegate(context), ExpectedAssertions: 60));
}

sealed class TextControlsScenario : MauiRuntimeScenario
{
    readonly List<object> _states = [];
    Label _constrained = null!;
    Label _maximum = null!;
    Label[] _vertical = null!;
    Label _truncated = null!;
    Label _formatted = null!;
    Label _directional = null!;
    Entry _entry = null!;
    VerticalStackLayout _rtl = null!;
    Editor _editor = null!;
    Button _button = null!;
    ImageButton _imageButton = null!;
    Slider _slider = null!;

    static LabelHandler Handler(Label label) => (LabelHandler)label.Handler!;
    static NSTextField Field(Label label) => Handler(label).PlatformView;
    static NSObject? Attribute(NSAttributedString text, NSString key) => text.GetAttribute(key, 0, out _);
    static NSParagraphStyle Paragraph(Label label) =>
        (NSParagraphStyle)Attribute(Field(label).AttributedStringValue, NSStringAttributeKey.ParagraphStyle)!;
    static bool HasMonochromeTitle(NSButton button, double component) =>
        ((NSColor)Attribute(button.AttributedTitle, NSStringAttributeKey.ForegroundColor)!).CGColor.Components
            .SkipLast(1).All(value => Math.Abs((double)value - component) < 0.01);

    static (int top, int bottom, int pixels) RedRows(RuntimeBitmap bitmap)
    {
        int top = bitmap.Height, bottom = -1, pixels = 0;
        for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var i = y * bitmap.BytesPerRow + x * bitmap.SamplesPerPixel;
                if (bitmap.Pixels[i] > 150 && bitmap.Pixels[i + 1] < 100 && bitmap.Pixels[i + 2] < 100)
                {
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                    pixels++;
                }
            }
        return (top, bottom, pixels);
    }

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        await RuntimeTestContext.FlushMainQueueAsync();
        var constrained = Handler(_constrained).GetDesiredSize(600, 1000);
        _constrained.WidthRequest = -1;
        var reference = Handler(_constrained).GetDesiredSize(140, 1000);
        _constrained.WidthRequest = 140;
        _states.Add(new { step = "width-request", constrained, reference });
        context.WriteJson("states.json", _states);
        if (constrained.Height + 1 < reference.Height)
        {
            context.Assert(constrained.Width == 140 && constrained.Height < reference.Height,
                "The pre-fix label measured at the parent's width before clamping WidthRequest.");
            context.BaselineFailure("text-controls.unwrapped-width-request",
                "BASELINE_TEXT: WidthRequest clamped the width but retained the unwrapped height.");
            return;
        }
        context.Assert(Math.Abs(constrained.Height - reference.Height) < 1,
            "WidthRequest wraps at the requested width before reporting height.");
        var maximum = Handler(_maximum).GetDesiredSize(600, 1000);
        context.Assert(maximum.Width <= 140 && maximum.Height == reference.Height,
            "MaximumWidthRequest also constrains text before measurement.");
        _constrained.MinimumWidthRequest = 180;
        context.Assert(Handler(_constrained).GetDesiredSize(600, 1000).Width == 180,
            "MinimumWidthRequest can enlarge WidthRequest.");
        _constrained.MaximumWidthRequest = 160;
        context.Assert(Handler(_constrained).GetDesiredSize(600, 1000).Width == 160,
            "MaximumWidthRequest clamps contradictory minimum/request dimensions.");
        context.Pass("label-measure");

        await RuntimeTestContext.FlushMainQueueAsync();
        var rows = new List<(int top, int bottom, int pixels)>();
        for (var i = 0; i < _vertical.Length; i++)
        {
            var bitmap = context.CaptureBitmap(Field(_vertical[i]), $"vertical-{i}.png");
            var glyphs = RedRows(bitmap);
            rows.Add(glyphs);
            context.Assert(glyphs.pixels > 100, "The label has visible red glyphs.");
        }
        var centers = rows.Select(r => (r.top + r.bottom) / 2.0).ToArray();
        context.Assert(centers[1] > centers[0] + 20 && centers[2] > centers[1] + 20,
            "Start, Center and End place the same glyphs at three different vertical positions.");
        context.Assert(Math.Abs((centers[0] + centers[2]) / 2 - centers[1]) <= 2,
            "Centered text is halfway between Start and End to within two backing pixels.");
        _states.Add(new { step = "vertical-pixels", rows = rows.Select(r => new { r.top, r.bottom, r.pixels }), centers });
        context.Pass("label-vertical-alignment");

        var oneLine = Handler(_truncated).GetDesiredSize(140, 1000);
        _truncated.MaxLines = 2;
        var twoLines = Handler(_truncated).GetDesiredSize(140, 1000);
        context.Assert(twoLines.Height > oneLine.Height * 1.5,
            "TailTruncation with MaxLines=2 measures two lines rather than one.");
        context.Assert(Field(_truncated).Cell.Wraps && Field(_truncated).Cell.TruncatesLastVisibleLine,
            "The native cell wraps and truncates the last visible line.");
        foreach (var mode in new[] { LineBreakMode.WordWrap, LineBreakMode.CharacterWrap, LineBreakMode.NoWrap,
                     LineBreakMode.HeadTruncation, LineBreakMode.MiddleTruncation, LineBreakMode.TailTruncation })
        {
            _truncated.LineBreakMode = mode;
            var wraps = mode is LineBreakMode.WordWrap or LineBreakMode.CharacterWrap or LineBreakMode.TailTruncation;
            context.Assert(Field(_truncated).Cell.Wraps == wraps &&
                Field(_truncated).MaximumNumberOfLines == 2,
                $"Changing to {mode} restores its native wrapping state and preserves MaxLines.");
        }
        _truncated.MaxLines = -1;
        context.Assert(Field(_truncated).MaximumNumberOfLines == 1 && !Field(_truncated).Cell.Wraps,
            "TailTruncation without MaxLines returns to a single line.");
        _states.Add(new { step = "truncation", oneLine, twoLines });
        context.Pass("label-line-breaks");

        var inherited = (NSFont)Attribute(Field(_formatted).AttributedStringValue, NSStringAttributeKey.Font)!;
        context.Assert(inherited.PointSize == 19 && inherited.FamilyName!.Contains("Menlo"),
            "Unstyled spans inherit the label's size and font family.");
        context.Assert(NSFontManager.SharedFontManager.TraitsOfFont(inherited).HasFlag(NSFontTraitMask.Italic),
            "Unstyled spans inherit the label's italic font attributes.");
        var color = (NSColor)Attribute(Field(_formatted).AttributedStringValue, NSStringAttributeKey.ForegroundColor)!;
        context.Assert(color.IsEqual(NSColor.Red), "Unstyled spans inherit label TextColor.");
        context.Assert(Paragraph(_formatted).Alignment == NSTextAlignment.Right &&
            Math.Abs((double)Paragraph(_formatted).LineHeightMultiple - 1.4) < 0.01,
            "Spans inherit label paragraph alignment and line height.");
        _formatted.FormattedText!.Spans[0].FontSize = 23;
        context.Assert(((NSFont)Attribute(Field(_formatted).AttributedStringValue, NSStringAttributeKey.Font)!).PointSize == 23,
            "Changing an explicit span font size overrides inheritance.");
        context.Pass("label-span-inheritance");

        foreach (var key in new[] { nameof(ITextStyle.Font), nameof(ILabel.Text), nameof(Label.LineBreakMode),
                     nameof(ITextStyle.TextColor), nameof(Label.FormattedText) })
        {
            _formatted.Handler!.UpdateValue(key);
            context.Assert(Paragraph(_formatted).Alignment == NSTextAlignment.Right &&
                Math.Abs((double)Paragraph(_formatted).LineHeightMultiple - 1.4) < 0.01,
                $"{key} preserves alignment and line height.");
            context.Assert(Attribute(Field(_formatted).AttributedStringValue, NSStringAttributeKey.KerningAdjustment) is NSNumber spacing &&
                spacing.DoubleValue == 2, $"{key} preserves inherited character spacing.");
            context.Assert(Attribute(Field(_formatted).AttributedStringValue, NSStringAttributeKey.UnderlineStyle) is NSNumber decoration &&
                decoration.Int32Value == (int)NSUnderlineStyle.Single, $"{key} preserves inherited decorations.");
        }
        context.Pass("label-mapping-order");

        var entryField = ((EntryHandler)_entry.Handler!).PlatformView;
        _directional.Text = "שלום עולם. English 123";
        _entry.Text = "שלום עולם. English 123";
        context.Assert(Field(_directional).BaseWritingDirection == NSWritingDirection.Natural &&
            Paragraph(_directional).BaseWritingDirection == NSWritingDirection.Natural,
            "Mixed Hebrew/Latin text in an LTR Label retains Natural paragraph writing direction.",
            "text-controls.natural-label");
        context.Assert(entryField.BaseWritingDirection == NSWritingDirection.Natural &&
            Attribute(entryField.AttributedStringValue, NSStringAttributeKey.ParagraphStyle) is NSParagraphStyle
                { BaseWritingDirection: NSWritingDirection.Natural },
            "Mixed Hebrew/Latin text in an LTR Entry retains Natural field and paragraph writing direction.");
        _entry.Focus();
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(entryField.CurrentEditor is NSTextView { BaseWritingDirection: NSWritingDirection.Natural },
            "The Entry field editor retains Natural writing direction.");
        _entry.Unfocus();
        await RuntimeTestContext.FlushMainQueueAsync();
        _states.Add(new
        {
            step = "mixed-direction-ltr",
            text = _directional.Text,
            labelWritingDirection = Field(_directional).BaseWritingDirection.ToString(),
            paragraphWritingDirection = Paragraph(_directional).BaseWritingDirection.ToString(),
            entryWritingDirection = entryField.BaseWritingDirection.ToString(),
        });
        _rtl.FlowDirection = FlowDirection.RightToLeft;
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(Field(_directional).Alignment == NSTextAlignment.Right &&
            Paragraph(_directional).BaseWritingDirection == NSWritingDirection.Natural,
            "A parent RTL direction change mirrors Start alignment without overriding natural bidi ordering.");
        _states.Add(new
        {
            step = "mixed-direction-rtl",
            entryAlignment = entryField.Alignment.ToString(),
            entryWritingDirection = entryField.BaseWritingDirection.ToString(),
            editorWritingDirection = (entryField.CurrentEditor as NSTextView)?.BaseWritingDirection.ToString(),
            entryFlowDirection = _entry.FlowDirection.ToString(),
            entryEffectiveFlowDirection = ((IVisualElementController)_entry).EffectiveFlowDirection.ToString(),
            entryParent = _entry.Parent?.GetType().Name,
            entryParagraphAlignment = (Attribute(entryField.AttributedStringValue, NSStringAttributeKey.ParagraphStyle) as NSParagraphStyle)?.Alignment.ToString(),
        });
        context.WriteJson("states.json", _states);
        context.Assert(entryField.Alignment == NSTextAlignment.Right && entryField.BaseWritingDirection == NSWritingDirection.Natural,
            "Entry mirrors Start alignment in RTL while preserving Natural writing direction.");
        _directional.HorizontalTextAlignment = TextAlignment.End;
        _entry.HorizontalTextAlignment = TextAlignment.End;
        context.Assert(Field(_directional).Alignment == NSTextAlignment.Left && entryField.Alignment == NSTextAlignment.Left,
            "End alignment mirrors to the left in RTL.");
        _entry.IsPassword = true;
        entryField = ((EntryHandler)_entry.Handler!).PlatformView;
        context.Assert(entryField is NSSecureTextField && entryField.Alignment == NSTextAlignment.Left &&
            entryField.BaseWritingDirection == NSWritingDirection.Natural, "Password replacement preserves Natural text direction.");
        _rtl.FlowDirection = FlowDirection.LeftToRight;
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(Field(_directional).Alignment == NSTextAlignment.Right && entryField.Alignment == NSTextAlignment.Right &&
            entryField.BaseWritingDirection == NSWritingDirection.Natural, "Returning the parent to LTR restores End alignment without forcing bidi ordering.");
        context.Pass("text-direction");

        var editorHandler = (EditorHandler)_editor.Handler!;
        var empty = editorHandler.GetDesiredSize(180, 1000);
        _editor.Text = "One\nTwo\nThree\n";
        var grown = editorHandler.GetDesiredSize(180, 1000);
        _states.Add(new { step = "editor-measure", empty, grown });
        context.WriteJson("states.json", _states);
        context.Assert(empty.Height > 12 && grown.Height > empty.Height * 2,
            "Editor has a minimum text line and grows for multiline text, including a trailing newline.");
        _editor.Text = "One\nTwo\nThree";
        context.Assert(grown.Height > editorHandler.GetDesiredSize(180, 1000).Height,
            "A trailing newline measures an additional empty text line.");
        context.Assert(editorHandler.PlatformView.TextView.TextContainerInset.Height == 6,
            "Editor uses a six-point vertical text inset.");
        _editor.Text = new string('W', 120);
        context.Assert(editorHandler.GetDesiredSize(100, 1000).Height > editorHandler.GetDesiredSize(200, 1000).Height,
            "Editor measures wrapped text against the offered width.");
        context.Pass("editor-measure");

        var nativeButton = ((ButtonHandler)_button.Handler!).PlatformView;
        _button.SetAppThemeColor(Button.TextColorProperty, Colors.Black, Colors.White);
        Application.Current!.UserAppTheme = AppTheme.Light;
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(HasMonochromeTitle(nativeButton, 0),
            "The light theme color is stored in the button's attributed title.");
        context.Capture(nativeButton.Window!, "button-light.png");
        Application.Current.UserAppTheme = AppTheme.Dark;
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(HasMonochromeTitle(nativeButton, 1),
            "A live theme switch updates the attributed button title.");
        context.Capture(nativeButton.Window!, "button-dark.png");
        _button.Text = "Changed";
        _button.FontSize = 22;
        context.Assert(nativeButton.AttributedTitle.Value == "Changed" &&
            ((NSFont)Attribute(nativeButton.AttributedTitle, NSStringAttributeKey.Font)!).PointSize == 22,
            "Text and font mappings preserve the styled attributed title.");
        _button.RemoveBinding(Button.TextColorProperty);
        _button.TextColor = null;
        context.Assert(((NSColor)Attribute(nativeButton.AttributedTitle, NSStringAttributeKey.ForegroundColor)!).IsEqual(NSColor.ControlText),
            "Clearing TextColor restores the native dynamic system color.");
        context.Pass("button-theme");

        var nativeImage = ((ImageButtonHandler)_imageButton.Handler!).PlatformView;
        context.Assert(!nativeImage.Bordered && nativeImage.ImageScaling == NSImageScale.ProportionallyDown,
            "An unstyled ImageButton has no native bezel and scales down to fit.");
        _imageButton.BackgroundColor = Colors.Teal;
        _imageButton.BorderColor = Colors.Red;
        _imageButton.BorderWidth = 2;
        _imageButton.CornerRadius = 8;
        context.Assert(!nativeImage.Bordered && nativeImage.Layer!.BorderWidth == 2 && nativeImage.Layer.CornerRadius == 8,
            "MAUI background and border properties don't restore a bezel.");
        _imageButton.BackgroundColor = null;
        context.Assert(!nativeImage.Bordered && nativeImage.Layer!.BackgroundColor is null,
            "Clearing the background leaves the ImageButton borderless.");
        _imageButton.Padding = new Thickness(10, 8);
        var padded = nativeImage.IntrinsicContentSize;
        _imageButton.Padding = 0;
        var unpadded = nativeImage.IntrinsicContentSize;
        context.Assert(padded.Width >= unpadded.Width + 20 && padded.Height >= unpadded.Height + 16,
            "ImageButton padding participates in native content measurement and resets to zero.");
        context.Pass("imagebutton-chrome");

        var nativeSlider = ((SliderHandler)_slider.Handler!).PlatformView;
        _slider.MinimumTrackColor = Colors.Red;
        context.Assert(nativeSlider.TrackFillColor!.IsEqual(NSColor.Red), "MinimumTrackColor maps to NSSlider.TrackFillColor.");
        _slider.MinimumTrackColor = null;
        context.Assert(nativeSlider.TrackFillColor is null, "Clearing MinimumTrackColor restores the native default.");
        context.Pass("slider-track");
        _states.Add(new { step = "complete", editorEmpty = empty, editorGrown = grown, imagePadded = padded, imageUnpadded = unpadded });
        context.WriteJson("states.json", _states);
        context.Capture((NSView)((IViewHandler)window.Page!.Handler!).PlatformView!, "controls.png");
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        const string text = "A long wrapping label must measure within the requested width before reporting its wrapped height.";
        _constrained = new Label { Text = text, FontSize = 16, WidthRequest = 140 };
        _maximum = new Label { Text = text, FontSize = 16, MaximumWidthRequest = 140 };
        _vertical = new[] { TextAlignment.Start, TextAlignment.Center, TextAlignment.End }.Select(alignment =>
            new Label { Text = "MMMM", FontSize = 20, TextColor = Colors.Red, BackgroundColor = Colors.White,
                WidthRequest = 180, HeightRequest = 80, Padding = new Thickness(8),
                VerticalTextAlignment = alignment }).ToArray();
        var row = new HorizontalStackLayout { Spacing = 8 };
        foreach (var label in _vertical)
            row.Add(label);
        _truncated = new Label { Text = text, FontSize = 16, WidthRequest = 140, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
        _formatted = new Label
        {
            FontFamily = "Menlo", FontSize = 19, FontAttributes = FontAttributes.Italic, TextColor = Colors.Red,
            CharacterSpacing = 2, TextDecorations = TextDecorations.Underline, LineHeight = 1.4,
            HorizontalTextAlignment = TextAlignment.End, FormattedText = new FormattedString { Spans = { new Span { Text = "Inherited style" } } }
        };
        _directional = new Label { Text = "Start label", HorizontalTextAlignment = TextAlignment.Start };
        _entry = new Entry { Text = "Start entry", HorizontalTextAlignment = TextAlignment.Start };
        _rtl = new VerticalStackLayout { Children = { _directional, _entry } };
        _editor = new Editor { AutoSize = EditorAutoSizeOption.TextChanges, FontSize = 16 };
        _button = new Button { Text = "Theme", CharacterSpacing = 1 };
        _imageButton = new ImageButton
        {
            Source = new FontImageSource { Glyph = "★", FontFamily = "Helvetica", Size = 20, Color = Colors.Blue },
            WidthRequest = 60, HeightRequest = 60,
        };
        _slider = new Slider { Minimum = 0, Maximum = 1, Value = 0.5 };
        return new Window(new ContentPage
        {
            Content = new VerticalStackLayout
            {
                Padding = 16, Spacing = 8,
                Children = { row, _constrained, _maximum, _truncated, _formatted, _rtl, _editor, _button, _imageButton, _slider }
            }
        }) { Width = 640, Height = 900, Title = "Text controls regression" };
    }
}
