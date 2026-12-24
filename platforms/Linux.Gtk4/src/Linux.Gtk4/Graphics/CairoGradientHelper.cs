using Cairo;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Graphics;

internal static class CairoGradientHelper
{
	public static bool TrySetSource(Context context, GradientPaint paint, RectF bounds, double alpha = 1)
	{
		Gradient? pattern;
		if (paint is RadialGradientPaint radial)
		{
			double radius = Math.Max(bounds.Width, bounds.Height) * radial.Radius;
			if (radius == 0)
			{
				SetTerminalStopColor(context, radial.GradientStops, alpha);
				return true;
			}

			if (radius < 0 || !double.IsFinite(radius))
			{
				context.SetSourceRgba(0, 0, 0, 0);
				return true;
			}

			double cx = bounds.X + radial.Center.X * bounds.Width;
			double cy = bounds.Y + radial.Center.Y * bounds.Height;
			pattern = new RadialGradient(cx, cy, 0, cx, cy, radius);
		}
		else if (paint is LinearGradientPaint linear)
		{
			pattern = new LinearGradient(
				bounds.X + linear.StartPoint.X * bounds.Width, bounds.Y + linear.StartPoint.Y * bounds.Height,
				bounds.X + linear.EndPoint.X * bounds.Width, bounds.Y + linear.EndPoint.Y * bounds.Height);
		}
		else
		{
			return false;
		}

		if (pattern == null)
			return false;

		using (pattern)
		{
			pattern.Extend = Extend.Pad;
			AddGradientStops(pattern, paint.GradientStops, alpha);
			context.SetSource(pattern);
		}

		return true;
	}

	static void AddGradientStops(Gradient pattern, PaintGradientStop[]? stops, double alpha)
	{
		if (stops == null)
			return;

		foreach (var stop in stops)
		{
			var color = stop.Color;
			pattern.AddColorStopRgba(stop.Offset,
				color.Red, color.Green, color.Blue, color.Alpha * alpha);
		}
	}

	static void SetTerminalStopColor(Context context, PaintGradientStop[]? stops, double alpha)
	{
		if (stops is not { Length: > 0 })
		{
			context.SetSourceRgba(0, 0, 0, 0);
			return;
		}

		var terminalStop = stops[0];
		for (int i = 1; i < stops.Length; i++)
		{
			if (stops[i].Offset >= terminalStop.Offset)
				terminalStop = stops[i];
		}

		var color = terminalStop.Color;
		context.SetSourceRgba(color.Red, color.Green, color.Blue, color.Alpha * alpha);
	}
}
