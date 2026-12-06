using System.Runtime.CompilerServices;
using System.Reflection;
using AppKit;
using CoreAnimation;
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
        new("text-controls", 14, context => new TextControlsScenario().CreateDelegate(context), ExpectedAssertions: 77));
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
        await VerifyRenderCachingAsync(context, window);
        await VerifyHandlerRebindingAsync(context);
        VerifyFontKerning(context);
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
        // Backing pixels per point: 2 on Retina, 1 on CI's non-Retina displays.
        var scale = 1.0;
        for (var i = 0; i < _vertical.Length; i++)
        {
            var bitmap = context.CaptureBitmap(Field(_vertical[i]), $"vertical-{i}.png");
            scale = bitmap.Width / (double)Field(_vertical[i]).Bounds.Width;
            var glyphs = RedRows(bitmap);
            rows.Add(glyphs);
            context.Assert(glyphs.pixels > 100, "The label has visible red glyphs.");
        }
        var centers = rows.Select(r => (r.top + r.bottom) / 2.0).ToArray();
        context.Assert(centers[1] > centers[0] + 10 * scale && centers[2] > centers[1] + 10 * scale,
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
        await VerifyRoundedImageButtonShadowAsync(context, window);
    }

    static int Counter(LabelHandler handler, string property) =>
        (int)typeof(LabelHandler).GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(handler)!;

    async Task VerifyRenderCachingAsync(RuntimeTestContext context, Window window)
    {
        var root = (VerticalStackLayout)((ContentPage)window.Page!).Content!;
        var plain = new Label { Text = "Initial attach" };
        var html = new Label { Text = "<b>Cached HTML</b>", TextType = TextType.Html };
        root.Add(plain);
        root.Add(html);
        await RuntimeTestContext.FlushMainQueueAsync();
        var plainHandler = Handler(plain);
        var htmlHandler = Handler(html);
        context.Assert(Counter(plainHandler, "AttributedTextBuildCount") == 1 &&
            Counter(htmlHandler, "AttributedTextBuildCount") == 1 && Counter(htmlHandler, "HtmlImportCount") == 1,
            "Initial plain and HTML attachment build once, with one HTML import.");
        foreach (var key in new[] { nameof(ILabel.Text), nameof(ITextStyle.Font), nameof(ITextStyle.TextColor),
                     nameof(Label.LineHeight), nameof(Label.FormattedText), nameof(Label.MaxLines) })
        {
            plainHandler.UpdateValue(key);
            htmlHandler.UpdateValue(key);
        }
        context.Assert(Counter(plainHandler, "AttributedTextBuildCount") == 1 &&
            Counter(htmlHandler, "AttributedTextBuildCount") == 1,
            "Replaying initial mappings with identical inputs performs no extra text builds.");
        var recycledParent = new VerticalStackLayout { FlowDirection = FlowDirection.LeftToRight };
        // Collection cells can change their virtual parent without disconnecting their native handler.
        html.Parent = null;
        html.Parent = recycledParent;
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(Counter(htmlHandler, "AttributedTextBuildCount") == 1 && Counter(htmlHandler, "HtmlImportCount") == 1,
            "Same-direction detach/reparent recycling neither builds text nor imports HTML.");
        html.HorizontalTextAlignment = TextAlignment.End;
        html.CharacterSpacing = 2;
        context.Assert(Counter(htmlHandler, "AttributedTextBuildCount") == 3 && Counter(htmlHandler, "HtmlImportCount") == 1,
            $"Paragraph/spacing changes rebuild formatting while reusing the HTML import (builds={Counter(htmlHandler, "AttributedTextBuildCount")}, imports={Counter(htmlHandler, "HtmlImportCount")}).");
        html.Text = "<i>Changed HTML</i>";
        context.Assert(Counter(htmlHandler, "AttributedTextBuildCount") == 4 && Counter(htmlHandler, "HtmlImportCount") == 2,
            "Changed HTML content performs exactly one new import and build.");
        _states.Add(new { step = "render-cache", plainBuilds = Counter(plainHandler, "AttributedTextBuildCount"),
            htmlBuilds = Counter(htmlHandler, "AttributedTextBuildCount"), htmlImports = Counter(htmlHandler, "HtmlImportCount") });
        root.Remove(plain);
        html.Parent = root;
        root.Remove(html);
        context.Pass("label-render-cache");
    }

    async Task VerifyHandlerRebindingAsync(RuntimeTestContext context)
    {
        var oldParent = new VerticalStackLayout();
        var newParent = new VerticalStackLayout();
        var oldLabel = new Label { Text = "Old label" };
        var oldEntry = new Entry { Text = "Old entry" };
        var newLabel = new Label { Text = "New label" };
        var newEntry = new Entry { Text = "New entry" };
        oldParent.Add(oldLabel);
        oldParent.Add(oldEntry);
        newParent.Add(newLabel);
        newParent.Add(newEntry);
        var labelHandler = new LabelHandler();
        var entryHandler = new EntryHandler();
        labelHandler.SetMauiContext(_directional.Handler!.MauiContext!);
        entryHandler.SetMauiContext(_entry.Handler!.MauiContext!);
        labelHandler.SetVirtualView(oldLabel);
        entryHandler.SetVirtualView(oldEntry);
        var labelField = labelHandler.PlatformView;
        var entryField = entryHandler.PlatformView;
        labelHandler.SetVirtualView(newLabel);
        entryHandler.SetVirtualView(newEntry);
        context.Assert(ReferenceEquals(labelField, labelHandler.PlatformView) &&
            ReferenceEquals(entryField, entryHandler.PlatformView),
            "SetVirtualView rebinds the existing native Label and Entry without reconnecting.");
        var builds = Counter(labelHandler, "AttributedTextBuildCount");
        oldParent.FlowDirection = FlowDirection.RightToLeft;
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(labelField.Alignment == NSTextAlignment.Left && entryField.Alignment == NSTextAlignment.Left &&
            Counter(labelHandler, "AttributedTextBuildCount") == builds,
            "The former virtual view's parent no longer controls the rebound handlers.");
        newParent.FlowDirection = FlowDirection.RightToLeft;
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(labelField.Alignment == NSTextAlignment.Right && entryField.Alignment == NSTextAlignment.Right &&
            labelField.BaseWritingDirection == NSWritingDirection.Natural && entryField.BaseWritingDirection == NSWritingDirection.Natural,
            "The new virtual view's parent controls alignment after rebinding, preserving natural bidi.");
        builds = Counter(labelHandler, "AttributedTextBuildCount");
        ((IElementHandler)labelHandler).DisconnectHandler();
        ((IElementHandler)entryHandler).DisconnectHandler();
        newParent.FlowDirection = FlowDirection.LeftToRight;
        await RuntimeTestContext.FlushMainQueueAsync();
        context.Assert(Counter(labelHandler, "AttributedTextBuildCount") == builds,
            "Disconnect removes the stored publisher subscriptions and cancels queued direction work.");
        context.Pass("text-handler-rebind");
    }

    async Task VerifyRoundedImageButtonShadowAsync(RuntimeTestContext context, Window window)
    {
        var image = new ImageButton
        {
            WidthRequest = 80, HeightRequest = 80, BackgroundColor = Colors.Lime, CornerRadius = 24,
            Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Red), Opacity = 1, Radius = 0, Offset = new Point(0, 14) },
        };
        var host = new AbsoluteLayout { BackgroundColor = Colors.White };
        AbsoluteLayout.SetLayoutBounds(image, new Rect(60, 80, 80, 80));
        host.Add(image);
        var page = (ContentPage)window.Page!;
        page.Content = host;
        var nativePage = (NSView)page.Handler!.PlatformView!;
        nativePage.NeedsLayout = true;
        nativePage.LayoutSubtreeIfNeeded();
        var nativeWindow = (NSWindow)window.Handler!.PlatformView!;
        var nativeImage = (NSView)image.Handler!.PlatformView!;
        async Task<RuntimeBitmap> Capture(string name)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(50);
            nativeWindow.ContentView!.LayoutSubtreeIfNeeded();
            CATransaction.Flush();
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(50);
            await RuntimeTestContext.FlushMainQueueAsync();
            return context.CaptureWindowBitmap(nativeWindow, name);
        }
        (byte R, byte G, byte B) Pixel(RuntimeBitmap bitmap, double x, double y)
        {
            var point = nativeImage.ConvertPointToView(new CGPoint(x, nativeImage.IsFlipped ? y : nativeImage.Bounds.Height - y), null);
            var scale = bitmap.Width / nativeWindow.Frame.Width;
            var index = (int)((nativeWindow.Frame.Height - point.Y) * scale) * bitmap.BytesPerRow +
                (int)(point.X * scale) * bitmap.SamplesPerPixel;
            return (bitmap.Pixels[index], bitmap.Pixels[index + 1], bitmap.Pixels[index + 2]);
        }
        static bool Red((byte R, byte G, byte B) p) => p.R > 180 && p.G < 60 && p.B < 60;
        static bool White((byte R, byte G, byte B) p) => p.R > 235 && p.G > 235 && p.B > 235;
        var rounded = await Capture("imagebutton-rounded-shadow.png");
        context.Assert(Red(Pixel(rounded, 40, 88)) && White(Pixel(rounded, 3, 88)) && White(Pixel(rounded, 3, 3)),
            "Rounded ImageButton clips its corners while its rounded shadow remains visible outside the bounds.",
            "text-controls.imagebutton-rounded-shadow");
        image.CornerRadius = 0;
        var square = await Capture("imagebutton-square-shadow.png");
        context.Assert(Red(Pixel(square, 40, 88)) && Red(Pixel(square, 3, 88)),
            "Removing the corner radius releases the bounds clip and restores the square external shadow.");
        context.Pass("imagebutton-rounded-shadow");
        context.WriteJson("states.json", _states);
    }

    void VerifyFontKerning(RuntimeTestContext context)
    {
        const string text = "AVATAR Tokyo";
        var label = new Label { Text = text, FontFamily = "Helvetica", FontSize = 32 };
        var labelHandler = new LabelHandler();
        labelHandler.SetMauiContext(_directional.Handler!.MauiContext!);
        labelHandler.SetVirtualView(label);
        var nativeText = labelHandler.PlatformView.AttributedStringValue;
        var font = (NSFont)Attribute(nativeText, NSStringAttributeKey.Font)!;
        using var reference = new NSAttributedString(text, new NSStringAttributes { Font = font });
        var naturalWidth = reference.Size.Width;
        context.Assert(Attribute(nativeText, NSStringAttributeKey.KerningAdjustment) is null &&
            Math.Abs((double)(nativeText.Size.Width - naturalWidth)) < 0.01,
            "Zero CharacterSpacing preserves the measured font-kerning width of AVATAR Tokyo.");
        label.CharacterSpacing = 2;
        var spacedWidth = labelHandler.PlatformView.AttributedStringValue.Size.Width;
        label.CharacterSpacing = 0;
        nativeText = labelHandler.PlatformView.AttributedStringValue;
        context.Assert(spacedWidth > naturalWidth && Attribute(nativeText, NSStringAttributeKey.KerningAdjustment) is null &&
            Math.Abs((double)(nativeText.Size.Width - naturalWidth)) < 0.01,
            "Resetting CharacterSpacing removes NSKern instead of disabling built-in pair kerning.");
        label.FormattedText = new FormattedString { Spans = { new Span { Text = text } } };
        nativeText = labelHandler.PlatformView.AttributedStringValue;
        context.Assert(Attribute(nativeText, NSStringAttributeKey.KerningAdjustment) is null &&
            Math.Abs((double)(nativeText.Size.Width - naturalWidth)) < 0.01,
            "Unspaced formatted spans retain built-in font kerning.");
        label.FormattedText = null;
        label.Text = $"<span>{text}</span>";
        label.TextType = TextType.Html;
        context.Assert(Attribute(labelHandler.PlatformView.AttributedStringValue, NSStringAttributeKey.KerningAdjustment) is null,
            "The unspaced HTML formatting path does not add an explicit zero NSKern.");
        var entry = new Entry { Text = text };
        var entryHandler = new EntryHandler();
        entryHandler.SetMauiContext(_entry.Handler!.MauiContext!);
        entryHandler.SetVirtualView(entry);
        var button = new Button { Text = text };
        var buttonHandler = new ButtonHandler();
        buttonHandler.SetMauiContext(_button.Handler!.MauiContext!);
        buttonHandler.SetVirtualView(button);
        context.Assert(Attribute(entryHandler.PlatformView.AttributedStringValue, NSStringAttributeKey.KerningAdjustment) is null &&
            Attribute(buttonHandler.PlatformView.AttributedTitle, NSStringAttributeKey.KerningAdjustment) is null,
            "Default Entry and Button titles do not disable font kerning with NSKern=0.");
        var editor = new Editor { Text = text, CharacterSpacing = 2 };
        var editorHandler = new EditorHandler();
        editorHandler.SetMauiContext(_editor.Handler!.MauiContext!);
        editorHandler.SetVirtualView(editor);
        editor.CharacterSpacing = 0;
        context.Assert(Attribute(editorHandler.PlatformView.TextView.TextStorage!, NSStringAttributeKey.KerningAdjustment) is null,
            "Editor clears an explicit kerning attribute when CharacterSpacing returns to zero.");
        _states.Add(new { step = "font-kerning", text, naturalWidth = (double)naturalWidth, spacedWidth = (double)spacedWidth });
        ((IElementHandler)labelHandler).DisconnectHandler();
        ((IElementHandler)entryHandler).DisconnectHandler();
        ((IElementHandler)buttonHandler).DisconnectHandler();
        ((IElementHandler)editorHandler).DisconnectHandler();
        context.Pass("built-in-font-kerning");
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
