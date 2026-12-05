#nullable enable
using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Maui.Graphics;
using WBrush = System.Windows.Media.Brush;
using WPoint = System.Windows.Point;
using WRect = System.Windows.Rect;
using WSize = System.Windows.Size;

namespace Microsoft.Maui.Platforms.Windows.WPF
{
	/// <summary>
	/// Native view used by <c>BorderHandler</c>. MAUI's <see cref="IBorderView"/> layout already
	/// accounts for Padding and StrokeThickness, so this element never insets its content.
	/// Like WinUI, it draws the background and stroke from the border shape behind the content
	/// and clips the content to the area inside the stroke (#963).
	/// </summary>
	internal sealed class MauiBorderView : System.Windows.Controls.Border
	{
		IBorderView? _border;
		Geometry? _shapeGeometry;
		WBrush? _fill;
		Pen? _pen;
		WSize _chromeSize = new(double.NaN, double.NaN);
		bool _chromeDirty = true;

		public MauiBorderView()
		{
			BorderThickness = new System.Windows.Thickness(0);
			Padding = new System.Windows.Thickness(0);
			ContentPanel = new ContentPanel();
			Child = ContentPanel;
		}

		internal ContentPanel ContentPanel { get; }

		internal IBorderView? VirtualBorder
		{
			get => _border;
			set
			{
				_border = value;
				InvalidateBorder();
			}
		}

		internal void InvalidateBorder()
		{
			if (!Dispatcher.CheckAccess())
			{
				Dispatcher.BeginInvoke(InvalidateBorder);
				return;
			}

			_chromeDirty = true;
			UpdateChrome(RenderSize);
		}

		protected override WSize ArrangeOverride(WSize finalSize)
		{
			var result = base.ArrangeOverride(finalSize);
			UpdateChrome(result);
			return result;
		}

		protected override void OnRender(DrawingContext drawingContext)
		{
			// Background/BorderBrush of the base Border are never used; the chrome comes from the
			// MAUI shape so it matches the cross-platform layout exactly.
			if (_shapeGeometry == null)
				return;

			if (_fill != null)
				drawingContext.DrawGeometry(_fill, null, _shapeGeometry);
			if (_pen != null)
				drawingContext.DrawGeometry(null, _pen, _shapeGeometry);
		}

		void UpdateChrome(WSize size)
		{
			if (!_chromeDirty && size == _chromeSize)
				return;

			_chromeDirty = false;
			_chromeSize = size;

			var border = _border;
			var width = size.Width;
			var height = size.Height;

			if (border == null || !(width > 0) || !(height > 0))
			{
				_shapeGeometry = null;
				_fill = null;
				_pen = null;
				ContentPanel.Clip = null;
			}
			else
			{
				var strokeThickness = Math.Max(0, border.StrokeThickness);
				var strokeBrush = ToBrush(border.Stroke);

				// The stroke is centered on the shape path, which is inset by half the stroke
				// so the outer edge of the stroke is the edge of the border.
				_shapeGeometry = CreateShapeGeometry(border.Shape, width, height, strokeThickness);
				_fill = ToBrush(border.Background);
				_pen = strokeBrush != null && strokeThickness > 0
					? CreatePen(border, strokeBrush, strokeThickness)
					: null;
				ContentPanel.Clip = CreateContentClip(border.Shape, width, height, strokeThickness);
			}

			InvalidateVisual();
		}

		static Geometry CreateShapeGeometry(IShape? shape, double width, double height, double strokeThickness)
		{
			var pathWidth = Math.Max(0, width - strokeThickness);
			var pathHeight = Math.Max(0, height - strokeThickness);
			var offset = strokeThickness / 2;

			var path = GetPath(shape, pathWidth, pathHeight);
			if (path == null)
				return Freeze(new RectangleGeometry(new WRect(offset, offset, pathWidth, pathHeight)));

			return ToGeometry(path, offset, offset);
		}

		// Mirrors WinUI's ContentPanel content clip: the shape laid out in the area inside the
		// stroke (bounds deflated by the full stroke thickness on each side).
		internal static Geometry? CreateContentClip(IShape? shape, double width, double height, double strokeThickness)
		{
			var innerWidth = Math.Max(0, width - 2 * strokeThickness);
			var innerHeight = Math.Max(0, height - 2 * strokeThickness);

			if (innerWidth == 0 || innerHeight == 0)
				return Geometry.Empty;

			PathF? path;
			if (shape is Microsoft.Maui.Controls.Shapes.RoundRectangle)
			{
				// WinUI uses the (internal) IRoundRectangle.InnerPathForBounds, which shrinks the
				// corner radii by half the stroke so the clip follows the inner edge of the stroke.
				// Removing the stroke band from the outer geometry gives exactly that inner edge,
				// whatever the shape's Aspect or size.
				var outer = CreateShapeGeometry(shape, width, height, strokeThickness);
				if (strokeThickness <= 0)
					return outer.GetArea() > 0 ? outer : null;

				var band = outer.GetWidenedPathGeometry(new Pen(System.Windows.Media.Brushes.Black, strokeThickness) { LineJoin = PenLineJoin.Round });
				var inner = Geometry.Combine(outer, band, GeometryCombineMode.Exclude, null);
				return inner.GetArea() > 0 ? Freeze(inner) : Geometry.Empty;
			}
			else
			{
				path = GetPath(shape, innerWidth, innerHeight);
			}

			if (path == null)
				return Freeze(new RectangleGeometry(new WRect(strokeThickness, strokeThickness, innerWidth, innerHeight)));

			var geometry = ToGeometry(path, strokeThickness, strokeThickness);

			// Open shapes such as Line/Polyline have no fill area; clipping to them would hide the
			// content entirely, so leave the content unclipped instead.
			if (!(geometry.GetArea() > 0))
				return null;

			return geometry;
		}

		static PathF? GetPath(IShape? shape, double width, double height)
		{
			if (shape == null)
				return null;

			try
			{
				var path = shape.PathForBounds(new Graphics.Rect(0, 0, width, height));
				return path != null && path.OperationCount > 0 ? path : null;
			}
			catch (Exception)
			{
				// Fall back to the rectangle bounds for shapes that cannot produce a path.
				return null;
			}
		}

		internal static Geometry ToGeometry(PathF path, double offsetX, double offsetY)
		{
			var geometry = new PathGeometry { FillRule = FillRule.Nonzero };
			PathFigure? figure = null;
			var lastPoint = new WPoint(offsetX, offsetY);

			WPoint P(PointF p) => new(p.X + offsetX, p.Y + offsetY);

			// A drawing operation after Close continues from the closed figure's start point
			// in a new contour instead of extending the closed one.
			PathFigure CurrentFigure()
			{
				if (figure == null || figure.IsClosed)
				{
					var start = figure?.IsClosed == true ? figure.StartPoint : lastPoint;
					figure = new PathFigure { StartPoint = start, IsFilled = true };
					geometry.Figures.Add(figure);
				}
				return figure;
			}

			for (var i = 0; i < path.OperationCount; i++)
			{
				var points = path.GetPointsForSegment(i);
				switch (path.GetSegmentInfo(i, out _, out var arcAngleIndex, out var arcClockwiseIndex))
				{
					case PathOperation.Move:
						lastPoint = P(points[0]);
						figure = new PathFigure { StartPoint = lastPoint, IsFilled = true };
						geometry.Figures.Add(figure);
						break;
					case PathOperation.Line when points.Length > 0:
						lastPoint = P(points[points.Length - 1]);
						CurrentFigure().Segments.Add(new LineSegment(lastPoint, true));
						break;
					case PathOperation.Quad when points.Length > 1:
						lastPoint = P(points[1]);
						CurrentFigure().Segments.Add(new QuadraticBezierSegment(P(points[0]), lastPoint, true));
						break;
					case PathOperation.Cubic when points.Length > 2:
						lastPoint = P(points[2]);
						CurrentFigure().Segments.Add(new BezierSegment(P(points[0]), P(points[1]), lastPoint, true));
						break;
					case PathOperation.Arc when points.Length > 1:
						// Flatten each arc on its own so it can start a new contour at its first
						// point (flattening the whole path turns that point into a connecting line).
						var arc = new PathF().AddArc(points[0], points[1],
							path.GetArcAngle(arcAngleIndex), path.GetArcAngle(arcAngleIndex + 1),
							path.GetArcClockwise(arcClockwiseIndex)).GetFlattenedPath(0.25f);
						var first = true;
						foreach (var arcPoint in arc.Points)
						{
							lastPoint = P(arcPoint);
							if (first && (figure == null || figure.IsClosed))
							{
								figure = new PathFigure { StartPoint = lastPoint, IsFilled = true };
								geometry.Figures.Add(figure);
							}
							else
							{
								figure!.Segments.Add(new LineSegment(lastPoint, true));
							}
							first = false;
						}
						break;
					case PathOperation.Close when figure != null:
						figure.IsClosed = true;
						break;
				}
			}

			geometry.Freeze();
			return geometry;
		}

		static Pen CreatePen(IBorderStroke border, WBrush brush, double thickness)
		{
			var cap = border.StrokeLineCap switch
			{
				LineCap.Round => PenLineCap.Round,
				LineCap.Square => PenLineCap.Square,
				_ => PenLineCap.Flat,
			};

			var pen = new Pen(brush, thickness)
			{
				StartLineCap = cap,
				EndLineCap = cap,
				DashCap = cap,
				LineJoin = border.StrokeLineJoin switch
				{
					LineJoin.Round => PenLineJoin.Round,
					LineJoin.Bevel => PenLineJoin.Bevel,
					_ => PenLineJoin.Miter,
				},
				MiterLimit = double.IsFinite(border.StrokeMiterLimit) && border.StrokeMiterLimit > 0
					? Math.Max(1, border.StrokeMiterLimit)
					: 10,
			};

			if (border.StrokeDashPattern is { Length: > 0 } dashes)
			{
				var values = new System.Windows.Media.DoubleCollection(dashes.Length);
				foreach (var dash in dashes)
					values.Add(dash);
				pen.DashStyle = new DashStyle(values, border.StrokeDashOffset);
			}

			pen.Freeze();
			return pen;
		}

		static WBrush? ToBrush(Paint? paint)
		{
			if (paint is not SolidPaint { Color: { } color })
				return null;

			var brush = new System.Windows.Media.SolidColorBrush(global::System.Windows.Media.Color.FromArgb(
				(byte)(color.Alpha * 255), (byte)(color.Red * 255),
				(byte)(color.Green * 255), (byte)(color.Blue * 255)));
			return Freeze(brush);
		}

		static T Freeze<T>(T freezable) where T : Freezable
		{
			freezable.Freeze();
			return freezable;
		}
	}
}
