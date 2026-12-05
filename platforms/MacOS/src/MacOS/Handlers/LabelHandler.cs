using Microsoft.Maui.Handlers;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class LabelHandler : MacOSViewHandler<ILabel, MauiNSTextField>
{
    public static readonly IPropertyMapper<ILabel, LabelHandler> Mapper =
        new PropertyMapper<ILabel, LabelHandler>(ViewMapper)
        {
            [nameof(ILabel.Text)] = MapText,
            [nameof(ILabel.TextColor)] = MapTextColor,
            [nameof(ILabel.Font)] = MapFont,
            [nameof(ILabel.HorizontalTextAlignment)] = MapHorizontalTextAlignment,
            [nameof(ILabel.VerticalTextAlignment)] = MapVerticalTextAlignment,
            [nameof(Label.LineBreakMode)] = MapLineBreakMode,
            [nameof(Label.MaxLines)] = MapMaxLines,
            [nameof(ILabel.TextDecorations)] = MapTextDecorations,
            [nameof(ILabel.CharacterSpacing)] = MapCharacterSpacing,
            [nameof(ILabel.Padding)] = MapPadding,
            [nameof(Label.FormattedText)] = MapFormattedText,
            [nameof(Label.LineHeight)] = MapLineHeight,
            [nameof(Label.TextType)] = MapTextType,
            [nameof(Label.TextTransform)] = MapTextTransform,
        };

    TextFlowDirectionObserver? _directionObserver;
    bool _rightToLeft;

    public LabelHandler() : base(Mapper) { }

    protected override MauiNSTextField CreatePlatformView() => new()
    {
        Editable = false,
        Selectable = false,
        Bordered = false,
        DrawsBackground = false,
        TextColor = NSColor.ControlText,
        MaximumNumberOfLines = 0,
    };

    protected override void ConnectHandler(MauiNSTextField platformView)
    {
        base.ConnectHandler(platformView);
        _directionObserver = new(VirtualView, () => UpdateAttributedText(this, VirtualView));
        _directionObserver.Observe();
    }

    protected override void DisconnectHandler(MauiNSTextField platformView)
    {
        _directionObserver?.Dispose();
        _directionObserver = null;
        base.DisconnectHandler(platformView);
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        if (_rightToLeft != TextFlowDirection.IsRightToLeft(VirtualView))
            UpdateAttributedText(this, VirtualView);
    }

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        if (PlatformView?.Cell is not { } cell || VirtualView is not { } label)
            return Size.Zero;

        widthConstraint = Narrow(widthConstraint, label.Width, label.MinimumWidth, label.MaximumWidth);
        heightConstraint = Narrow(heightConstraint, label.Height, label.MinimumHeight, label.MaximumHeight);
        var insets = PlatformView.TextInsets;
        var horizontal = (double)(insets.Left + insets.Right);
        var vertical = (double)(insets.Top + insets.Bottom);
        var textWidth = double.IsFinite(widthConstraint) ? Math.Max(0, widthConstraint - horizontal) : 100_000;
        var size = cell.CellSizeForBounds(new CGRect(0, 0, textWidth, 100_000));
        var width = Math.Ceiling((double)size.Width) + horizontal;
        var height = Math.Ceiling((double)size.Height) + vertical;
        return new Size(
            Resolve(width, widthConstraint, label.Width, label.MinimumWidth, label.MaximumWidth),
            Resolve(height, heightConstraint, label.Height, label.MinimumHeight, label.MaximumHeight));
    }

    internal static double Narrow(double constraint, double request, double minimum, double maximum)
    {
        if (double.IsNaN(constraint))
            constraint = double.PositiveInfinity;
        if (IsExplicitSize(request))
            constraint = Math.Min(constraint, Resolve(request, double.PositiveInfinity, request, minimum, maximum));
        return IsExplicitSize(maximum) ? Math.Min(constraint, maximum) : constraint;
    }

    internal static double Resolve(double measured, double constraint, double request, double minimum, double maximum)
    {
        var size = IsExplicitSize(request) ? request : measured;
        if (IsExplicitSize(minimum))
            size = Math.Max(size, minimum);
        if (IsExplicitSize(maximum))
            size = Math.Min(size, maximum);
        return Math.Max(0, Math.Min(size, constraint));
    }

    static bool IsExplicitSize(double value) => double.IsFinite(value) && value >= 0;

    // Every mapping builds from the virtual view, never from a previous native string.
    static void UpdateAttributedText(LabelHandler handler, ILabel label)
    {
        var field = handler.PlatformView;
        handler._rightToLeft = TextFlowDirection.IsRightToLeft(label);
        field.Alignment = TextFlowDirection.Alignment(label, label.HorizontalTextAlignment);
        // Layout direction controls alignment; the text's first strong character controls bidi ordering.
        field.BaseWritingDirection = NSWritingDirection.Natural;
        var mauiLabel = label as Label;
        var mode = mauiLabel?.LineBreakMode ?? LineBreakMode.WordWrap;
        var maxLines = mauiLabel?.MaxLines ?? -1;
        var multilineTail = mode == LineBreakMode.TailTruncation && maxLines > 1;
        var nativeMode = multilineTail ? NSLineBreakMode.ByWordWrapping : mode switch
        {
            LineBreakMode.NoWrap => NSLineBreakMode.Clipping,
            LineBreakMode.CharacterWrap => NSLineBreakMode.CharWrapping,
            LineBreakMode.HeadTruncation => NSLineBreakMode.TruncatingHead,
            LineBreakMode.TailTruncation => NSLineBreakMode.TruncatingTail,
            LineBreakMode.MiddleTruncation => NSLineBreakMode.TruncatingMiddle,
            _ => NSLineBreakMode.ByWordWrapping,
        };
        var wraps = nativeMode is NSLineBreakMode.ByWordWrapping or NSLineBreakMode.CharWrapping;
        field.LineBreakMode = nativeMode;
        field.MaximumNumberOfLines = maxLines > 0 ? maxLines : wraps ? 0 : 1;
        if (field.Cell is { } cell)
        {
            cell.Wraps = wraps;
            cell.TruncatesLastVisibleLine = multilineTail;
        }

        NSMutableParagraphStyle Paragraph(double lineHeight) => new()
        {
            Alignment = field.Alignment,
            BaseWritingDirection = field.BaseWritingDirection,
            LineBreakMode = nativeMode,
            LineHeightMultiple = (nfloat)(lineHeight >= 0 ? lineHeight : 1),
        };

        NSFont FontFor(Font font) =>
            handler.MauiContext?.Services.GetService(typeof(IFontManager)) is MacOSFontManager fonts
                ? fonts.GetFont(font) : font.ToNSFont();

        NSStringAttributes Attributes(Font font, Color? color, double spacing, TextDecorations decorations, double lineHeight) => new()
        {
            Font = FontFor(font),
            ForegroundColor = color?.ToPlatformColor() ?? NSColor.ControlText,
            KerningAdjustment = (float)spacing,
            UnderlineStyle = decorations.HasFlag(TextDecorations.Underline) ? (int)NSUnderlineStyle.Single : 0,
            StrikethroughStyle = decorations.HasFlag(TextDecorations.Strikethrough) ? (int)NSUnderlineStyle.Single : 0,
            ParagraphStyle = Paragraph(lineHeight),
        };

        var lineHeight = label.LineHeight;
        var result = new NSMutableAttributedString();
        if (mauiLabel?.FormattedText is { Spans.Count: > 0 } formatted)
        {
            foreach (var span in formatted.Spans)
            {
                var ownAttributes = span.IsSet(Span.FontAttributesProperty);
                var attributes = ownAttributes ? span.FontAttributes : mauiLabel.FontAttributes;
                var font = Font.OfSize(span.FontFamily ?? label.Font.Family,
                    span.FontSize > 0 ? span.FontSize : label.Font.Size,
                    attributes.HasFlag(FontAttributes.Bold) ? FontWeight.Bold : ownAttributes ? FontWeight.Regular : label.Font.Weight,
                    attributes.HasFlag(FontAttributes.Italic) ? FontSlant.Italic : ownAttributes ? FontSlant.Default : label.Font.Slant);
                var attrs = Attributes(font, span.TextColor ?? label.TextColor,
                    span.IsSet(Span.CharacterSpacingProperty) ? span.CharacterSpacing : label.CharacterSpacing,
                    span.IsSet(Span.TextDecorationsProperty) ? span.TextDecorations : label.TextDecorations,
                    span.LineHeight >= 0 ? span.LineHeight : lineHeight);
                attrs.BackgroundColor = span.BackgroundColor?.ToPlatformColor();
                result.Append(new NSAttributedString(Transform(span.Text, mauiLabel.TextTransform), attrs));
            }
        }
        else
        {
            var text = Transform(label.Text, mauiLabel?.TextTransform ?? TextTransform.None);
            var attrs = Attributes(label.Font, label.TextColor, label.CharacterSpacing, label.TextDecorations, lineHeight);
            if (mauiLabel?.TextType == TextType.Html)
            {
                var font = FontFor(label.Font);
                var color = label.TextColor;
                var css = color is null ? "" :
                    FormattableString.Invariant($"color: rgba({(int)(color.Red * 255)},{(int)(color.Green * 255)},{(int)(color.Blue * 255)},{color.Alpha});");
                var html = FormattableString.Invariant($"<div style=\"font-family: '{font.FamilyName}', system-ui; font-size: {font.PointSize}px; {css}\">{text}</div>");
                using var data = NSData.FromString(html, NSStringEncoding.UTF8);
                var options = new NSAttributedStringDocumentAttributes
                {
                    DocumentType = NSDocumentType.HTML,
                    CharacterEncoding = NSStringEncoding.UTF8,
                };
#pragma warning disable CA1422
                using var parsed = new NSAttributedString(data, options, out NSDictionary _);
#pragma warning restore CA1422
                if (parsed is not null)
                {
                    result.Append(parsed);
                    var range = new NSRange(0, result.Length);
                    result.AddAttribute(NSStringAttributeKey.ParagraphStyle, Paragraph(lineHeight), range);
                    result.AddAttribute(NSStringAttributeKey.KerningAdjustment, NSNumber.FromDouble(label.CharacterSpacing), range);
                    if (label.TextDecorations.HasFlag(TextDecorations.Underline))
                        result.AddAttribute(NSStringAttributeKey.UnderlineStyle, NSNumber.FromInt32((int)NSUnderlineStyle.Single), range);
                    if (label.TextDecorations.HasFlag(TextDecorations.Strikethrough))
                        result.AddAttribute(NSStringAttributeKey.StrikethroughStyle, NSNumber.FromInt32((int)NSUnderlineStyle.Single), range);
                }
                else
                    result.Append(new NSAttributedString(text, attrs));
            }
            else
                result.Append(new NSAttributedString(text, attrs));
        }
        field.AttributedStringValue = result;
        field.NeedsDisplay = true;
        field.InvalidateIntrinsicContentSize();
    }

    static string Transform(string? text, TextTransform transform) => transform switch
    {
        TextTransform.Uppercase => (text ?? "").ToUpperInvariant(),
        TextTransform.Lowercase => (text ?? "").ToLowerInvariant(),
        _ => text ?? "",
    };

    public static void MapText(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapTextType(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapTextColor(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapFont(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapCharacterSpacing(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapTextDecorations(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapLineHeight(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapTextTransform(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapHorizontalTextAlignment(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapLineBreakMode(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapMaxLines(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);
    public static void MapFormattedText(LabelHandler handler, ILabel label) => UpdateAttributedText(handler, label);

    public static void MapVerticalTextAlignment(LabelHandler handler, ILabel label)
    {
        handler.PlatformView.VerticalTextAlignment = label.VerticalTextAlignment;
        handler.PlatformView.NeedsDisplay = true;
    }

    public static void MapPadding(LabelHandler handler, ILabel label)
    {
        var padding = label.Padding;
        handler.PlatformView.TextInsets = new NSEdgeInsets(
            (nfloat)padding.Top, (nfloat)padding.Left, (nfloat)padding.Bottom, (nfloat)padding.Right);
        handler.PlatformView.InvalidateIntrinsicContentSize();
    }
}

internal static class ColorExtensions
{
    public static NSColor ToPlatformColor(this Graphics.Color color)
    {
        if (color == null)
            return NSColor.White;
        return NSColor.FromRgba(
            (nfloat)color.Red, (nfloat)color.Green, (nfloat)color.Blue, (nfloat)color.Alpha);
    }
}

internal static class FontExtensions
{
    public static NSFont ToNSFont(this Font font)
    {
        var size = font.Size > 0 ? (nfloat)font.Size : (nfloat)13.0;
        NSFont? nsFont = null;
        if (!string.IsNullOrEmpty(font.Family))
        {
            var fontManager = IPlatformApplication.Current?.Services?.GetService(typeof(IFontManager)) as MacOSFontManager;
            nsFont = fontManager?.GetFont(font) ?? NSFont.FromFontName(font.Family, size);
        }
        nsFont ??= NSFont.SystemFontOfSize(size)!;
        var manager = NSFontManager.SharedFontManager;
        if (font.Weight >= FontWeight.Bold)
            nsFont = manager.ConvertFont(nsFont, NSFontTraitMask.Bold) ?? nsFont;
        if (font.Slant == FontSlant.Italic)
            nsFont = manager.ConvertFont(nsFont, NSFontTraitMask.Italic) ?? nsFont;
        return nsFont;
    }
}
