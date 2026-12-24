using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Graphics;
using System.Text;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

public partial class LabelHandler : GtkViewHandler<ILabel, Gtk.Label>
{
	public static IPropertyMapper<ILabel, LabelHandler> Mapper =
		new PropertyMapper<ILabel, LabelHandler>(ViewMapper)
		{
			[nameof(ILabel.Text)] = MapText,
			[nameof(Label.TextTransform)] = MapText,
			[nameof(ILabel.TextColor)] = MapTextColor,
			[nameof(ILabel.Font)] = MapFont,
			[nameof(ILabel.HorizontalTextAlignment)] = MapHorizontalTextAlignment,
			[nameof(ILabel.Padding)] = MapPadding,
			[nameof(ILabel.TextDecorations)] = MapTextDecorations,
			[nameof(ILabel.CharacterSpacing)] = MapCharacterSpacing,
			[nameof(ILabel.LineHeight)] = MapLineHeight,
			[nameof(ITextAlignment.VerticalTextAlignment)] = MapVerticalTextAlignment,
			["FormattedText"] = MapFormattedText,
		};

	public LabelHandler() : base(Mapper)
	{
	}

	protected override Gtk.Label CreatePlatformView()
	{
		var label = Gtk.Label.New(string.Empty);
		label.SetWrap(true);
		label.SetXalign(0);
		return label;
	}

	public static void MapText(LabelHandler handler, ILabel label)
	{
		if (handler.PlatformView == null) return;

		// If FormattedText is set, prefer that
		if (label is Label mauiLabel && mauiLabel.FormattedText?.Spans.Count > 0)
		{
			MapFormattedText(handler, label);
			return;
		}

		var transform = (label as Label)?.TextTransform ?? TextTransform.Default;
		handler.PlatformView.SetText(TextTransformUtilities.GetTransformedText(label.Text, transform));
	}

	public static void MapTextColor(LabelHandler handler, ILabel label)
	{
		handler.UpdateCss(handler.PlatformView,
			label.TextColor != null ? $"color: {ToGtkColor(label.TextColor)};" : null);
	}

	public static void MapFont(LabelHandler handler, ILabel label)
	{
		var css = handler.BuildFontCss(label.Font);

		handler.UpdateCss(handler.PlatformView, css);
	}

	public static void MapHorizontalTextAlignment(LabelHandler handler, ILabel label)
	{
		handler.PlatformView?.SetXalign(label.HorizontalTextAlignment switch
		{
			TextAlignment.Start => 0f,
			TextAlignment.Center => 0.5f,
			TextAlignment.End => 1f,
			_ => 0f
		});
	}

	public static void MapPadding(LabelHandler handler, ILabel label)
	{
		var padding = label.Padding;
		handler.PlatformView?.SetMarginStart((int)padding.Left);
		handler.PlatformView?.SetMarginEnd((int)padding.Right);
		handler.PlatformView?.SetMarginTop((int)padding.Top);
		handler.PlatformView?.SetMarginBottom((int)padding.Bottom);
	}

	public static void MapTextDecorations(LabelHandler handler, ILabel label)
	{
		var css = "";
		if (label.TextDecorations.HasFlag(TextDecorations.Underline) && label.TextDecorations.HasFlag(TextDecorations.Strikethrough))
			css = "text-decoration: underline line-through;";
		else if (label.TextDecorations.HasFlag(TextDecorations.Underline))
			css = "text-decoration: underline;";
		else if (label.TextDecorations.HasFlag(TextDecorations.Strikethrough))
			css = "text-decoration: line-through;";

		handler.UpdateCss(handler.PlatformView, css);
	}

	public static void MapCharacterSpacing(LabelHandler handler, ILabel label)
	{
		handler.UpdateCss(handler.PlatformView, $"letter-spacing: {CssPx(label.CharacterSpacing)};");
	}

	public static void MapLineHeight(LabelHandler handler, ILabel label)
	{
		handler.UpdateCss(handler.PlatformView,
			label.LineHeight > 0 ? FormattableString.Invariant($"line-height: {label.LineHeight};") : null);
	}

	public static void MapVerticalTextAlignment(LabelHandler handler, ILabel label)
	{
		if (handler.PlatformView == null) return;
		handler.PlatformView.SetYalign(label.VerticalTextAlignment switch
		{
			TextAlignment.Start => 0f,
			TextAlignment.Center => 0.5f,
			TextAlignment.End => 1f,
			_ => 0.5f
		});
	}

	public static void MapFormattedText(LabelHandler handler, ILabel label)
	{
		if (handler.PlatformView == null) return;

		if (label is not Label mauiLabel || mauiLabel.FormattedText == null || mauiLabel.FormattedText.Spans.Count == 0)
		{
			// No formatted text — fall back to plain text
			MapText(handler, label);
			return;
		}

		var markup = BuildPangoMarkup(mauiLabel.FormattedText, mauiLabel.TextTransform);
		handler.PlatformView.SetMarkup(markup);
	}

	static string BuildPangoMarkup(FormattedString formatted, TextTransform defaultTransform)
	{
		var sb = new StringBuilder();

		foreach (var span in formatted.Spans.Where(span => !string.IsNullOrEmpty(span.Text)))
		{
			var attrs = new StringBuilder();

			// Text color
			if (span.TextColor != null)
			{
				var c = span.TextColor;
				attrs.Append($" foreground=\"{ToGtkColorHex(c)}\"");
			}

			// Background color
			if (span.BackgroundColor != null)
			{
				var c = span.BackgroundColor;
				attrs.Append($" background=\"{ToGtkColorHex(c)}\"");
			}

			// Font size (Pango uses points * 1024 for "size" or "XX" units)
			if (span.FontSize > 0)
			{
				var sizeInPangoUnits = (int)(span.FontSize * 1024);
				attrs.Append($" size=\"{sizeInPangoUnits}\"");
			}

			// Font family
			if (!string.IsNullOrEmpty(span.FontFamily))
			{
				attrs.Append($" font_family=\"{GLib.Functions.MarkupEscapeText(span.FontFamily, -1)}\"");
			}

			// Font attributes (bold, italic)
			if (span.FontAttributes.HasFlag(FontAttributes.Bold))
				attrs.Append(" weight=\"bold\"");
			if (span.FontAttributes.HasFlag(FontAttributes.Italic))
				attrs.Append(" style=\"italic\"");

			// Text decorations
			if (span.TextDecorations.HasFlag(TextDecorations.Underline))
				attrs.Append(" underline=\"single\"");
			if (span.TextDecorations.HasFlag(TextDecorations.Strikethrough))
				attrs.Append(" strikethrough=\"true\"");

			// Character spacing (Pango letter_spacing in 1/1024 pt)
			if (span.CharacterSpacing > 0)
			{
				var spacing = (int)(span.CharacterSpacing * 1024);
				attrs.Append($" letter_spacing=\"{spacing}\"");
			}

			var transform = span.TextTransform == TextTransform.Default ? defaultTransform : span.TextTransform;
			var text = TextTransformUtilities.GetTransformedText(span.Text, transform);
			var escapedText = GLib.Functions.MarkupEscapeText(text, -1);

			if (attrs.Length > 0)
				sb.Append($"<span{attrs}>{escapedText}</span>");
			else
				sb.Append(escapedText);
		}

		return sb.ToString();
	}

	static string ToGtkColorHex(Color c)
	{
		return $"#{(int)(c.Red * 255):X2}{(int)(c.Green * 255):X2}{(int)(c.Blue * 255):X2}";
	}
}
