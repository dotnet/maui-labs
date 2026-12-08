using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

public class BorderHandler : GtkViewHandler<IBorderView, Platform.GtkLayoutPanel>
{
	public static IPropertyMapper<IBorderView, BorderHandler> Mapper =
		new PropertyMapper<IBorderView, BorderHandler>(ViewMapper)
		{
			[nameof(IBorderView.Content)] = MapContent,
			[nameof(IBorderView.Background)] = MapBorderBackground,
			[nameof(IBorderView.Stroke)] = MapStroke,
			[nameof(IBorderView.StrokeThickness)] = MapStroke,
			[nameof(IBorderView.Shape)] = MapShape,
			[nameof(IBorderView.StrokeDashOffset)] = MapStrokeDash,
			[nameof(IBorderView.StrokeDashPattern)] = MapStrokeDash,
			[nameof(IBorderView.StrokeLineCap)] = MapStrokeLineCap,
			[nameof(IBorderView.StrokeLineJoin)] = MapStrokeLineJoin,
			[nameof(IBorderView.StrokeMiterLimit)] = MapStrokeMiterLimit,
		};

	public BorderHandler() : base(Mapper)
	{
	}

	protected override Platform.GtkLayoutPanel CreatePlatformView()
	{
		return Platform.GtkLayoutPanel.NewWithProperties([]);
	}

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		if (VirtualView is not { } border)
			return Size.Zero;
		var width = LayoutManager.ResolveConstraints(widthConstraint, border.Width, widthConstraint, border.MinimumWidth, border.MaximumWidth);
		var height = LayoutManager.ResolveConstraints(heightConstraint, border.Height, heightConstraint, border.MinimumHeight, border.MaximumHeight);
		var inset = border.Padding + border.StrokeThickness;
		var contentSize = Size.Zero;
		// Border.CrossPlatformMeasure replaces the resolved constraints with the original
		// Width/Height requests, so measure content here to preserve parent/max constraints.
		if (border.PresentedContent is { Visibility: not Visibility.Collapsed } content)
		{
			contentSize = content.Measure(Math.Max(0, width - inset.HorizontalThickness),
				Math.Max(0, height - inset.VerticalThickness));
		}
		return new Size(
			LayoutManager.ResolveConstraints(widthConstraint, border.Width, contentSize.Width + inset.HorizontalThickness, border.MinimumWidth, border.MaximumWidth),
			LayoutManager.ResolveConstraints(heightConstraint, border.Height, contentSize.Height + inset.VerticalThickness, border.MinimumHeight, border.MaximumHeight));
	}

	public override void PlatformArrange(Rect rect)
	{
		base.PlatformArrange(rect);
		if (VirtualView is ICrossPlatformLayout crossPlatform)
			crossPlatform.CrossPlatformArrange(new Rect(0, 0, rect.Width, rect.Height));
	}

	public static void MapContent(BorderHandler handler, IBorderView border)
	{
		_ = handler.MauiContext ?? throw new InvalidOperationException("MauiContext not set.");

		if (border.PresentedContent != null)
		{
			var platformContent = (Gtk.Widget)border.PresentedContent.ToPlatform(handler.MauiContext);
			// Remove existing children
			while (handler.PlatformView.GetFirstChild() is Gtk.Widget child)
				handler.PlatformView.RemoveChild(child);
			handler.PlatformView.AddChild(platformContent);
			handler.PlatformView.LayoutDirty = true;
		}
	}

	static void MapBorderBackground(BorderHandler handler, IBorderView border)
	{
		ApplyBorderCss(handler);
	}

	static void MapStroke(BorderHandler handler, IBorderView border)
	{
		ApplyBorderCss(handler);
	}

	static void MapShape(BorderHandler handler, IBorderView border)
	{
		ApplyBorderCss(handler);
	}

	static void ApplyBorderCss(BorderHandler handler)
	{
		var border = handler.VirtualView;
		var css = string.Empty;

		if (border.Background is SolidPaint solidPaint && solidPaint.Color != null)
			css += $"background-color: {ToGtkColor(solidPaint.Color)}; background-image: none; ";
		else if (border.Background is LinearGradientPaint linearPaint)
			css += BuildLinearGradientCss(linearPaint) + " ";
		else if (border.Background is RadialGradientPaint radialPaint)
			css += BuildRadialGradientCss(radialPaint) + " ";

		if (border.StrokeThickness > 0 && border.Stroke is SolidPaint strokePaint && strokePaint.Color != null)
		{
			css += FormattableString.Invariant($"border: {border.StrokeThickness}px solid {ToGtkColor(strokePaint.Color)}; ");
		}
		else if (border.StrokeThickness <= 0)
		{
			css += "border: none; ";
		}

		// Round corners from StrokeShape
		if (border.Shape is Microsoft.Maui.Controls.Shapes.RoundRectangle rr)
		{
			var cr = rr.CornerRadius;
			css += $"border-radius: {(int)cr.TopLeft}px {(int)cr.TopRight}px {(int)cr.BottomRight}px {(int)cr.BottomLeft}px; ";
		}
		else if (border.Shape is Microsoft.Maui.Controls.Shapes.Ellipse)
		{
			css += "border-radius: 50%; ";
		}

		handler.PlatformView.SetOverflow(!string.IsNullOrEmpty(css) || border.Clip != null
			? Gtk.Overflow.Hidden : Gtk.Overflow.Visible);
		handler.UpdateCss(handler.PlatformView, css);
	}

	static void MapStrokeDash(BorderHandler handler, IBorderView border)
	{
		// GTK CSS supports border-style:dashed but not custom dash patterns; trigger redraw.
		ApplyBorderCss(handler);
	}

	static void MapStrokeLineCap(BorderHandler handler, IBorderView border)
	{
		// CSS does not support stroke-linecap on borders; intentional no-op.
	}

	static void MapStrokeLineJoin(BorderHandler handler, IBorderView border)
	{
		// CSS does not support stroke-linejoin on borders; intentional no-op.
	}

	static void MapStrokeMiterLimit(BorderHandler handler, IBorderView border)
	{
		// CSS does not support miter-limit on borders; intentional no-op.
	}
}
