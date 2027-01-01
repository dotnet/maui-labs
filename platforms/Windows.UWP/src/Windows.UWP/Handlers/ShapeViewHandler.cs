using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using NativePath = global::Windows.UI.Xaml.Shapes.Path;
using NativeStretch = global::Windows.UI.Xaml.Media.Stretch;
using NativeFillRule = global::Windows.UI.Xaml.Media.FillRule;
using MauiFillRule = Microsoft.Maui.Controls.Shapes.FillRule;
using MauiPathGeometry = Microsoft.Maui.Controls.Shapes.PathGeometry;
using NativePathGeometry = global::Windows.UI.Xaml.Media.PathGeometry;
using NativePathFigure = global::Windows.UI.Xaml.Media.PathFigure;
using NativePoint = global::Windows.Foundation.Point;
using NativeSize = global::Windows.Foundation.Size;
using NativeArcSegment = global::Windows.UI.Xaml.Media.ArcSegment;
using NativeBezierSegment = global::Windows.UI.Xaml.Media.BezierSegment;
using NativeLineSegment = global::Windows.UI.Xaml.Media.LineSegment;
using NativeQuadraticBezierSegment = global::Windows.UI.Xaml.Media.QuadraticBezierSegment;
using NativePenLineCap = global::Windows.UI.Xaml.Media.PenLineCap;
using NativePenLineJoin = global::Windows.UI.Xaml.Media.PenLineJoin;
using NativeSweepDirection = global::Windows.UI.Xaml.Media.SweepDirection;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Renders MAUI shape paths with the native UWP XAML Path shape.</summary>
public class ShapeViewHandler : UWPViewHandler<IShapeView, NativePath>
{
    public static readonly IPropertyMapper<IShapeView, ShapeViewHandler> Mapper =
        new PropertyMapper<IShapeView, ShapeViewHandler>(UWPViewMappers.Properties)
        {
            [nameof(IShapeView.Shape)] = MapShape,
            [nameof(IShapeView.Aspect)] = MapAspect,
            [nameof(IShapeView.Fill)] = MapFill,
            ["Points"] = MapShape,
            ["Data"] = MapShape,
            ["X1"] = MapShape,
            ["Y1"] = MapShape,
            ["X2"] = MapShape,
            ["Y2"] = MapShape,
            ["CornerRadius"] = MapShape,
            ["StrokeDashArray"] = MapStrokeDashPattern,
            [nameof(IStroke.Stroke)] = MapStroke,
            [nameof(IStroke.StrokeThickness)] = MapStroke,
            [nameof(IStroke.StrokeDashPattern)] = MapStrokeDashPattern,
            [nameof(IStroke.StrokeDashOffset)] = MapStrokeDashOffset,
            [nameof(IStroke.StrokeLineCap)] = MapStrokeLineCap,
            [nameof(IStroke.StrokeLineJoin)] = MapStrokeLineJoin,
            [nameof(IStroke.StrokeMiterLimit)] = MapStrokeMiterLimit,
        };

    public ShapeViewHandler() : base(Mapper)
    {
    }

    protected override NativePath CreatePlatformView() => new();

    public override void SetVirtualView(IView view)
    {
        var platformView = ShapeViewHandlerLifecycle.SetVirtualView(
            () => base.SetVirtualView(view),
            () => PlatformView);
        platformView.SizeChanged -= OnSizeChanged;
        platformView.SizeChanged += OnSizeChanged;
        UpdateGeometry(VirtualView);
    }

    protected override void DisconnectHandler(NativePath platformView)
    {
        platformView.SizeChanged -= OnSizeChanged;
        platformView.Data = null;
        base.DisconnectHandler(platformView);
    }

    void OnSizeChanged(object sender, SizeChangedEventArgs args) => UpdateGeometry(VirtualView);

    void UpdateGeometry(IShapeView shapeView)
    {
        var width = PlatformView.ActualWidth;
        var height = PlatformView.ActualHeight;
        if (shapeView.Shape is null || width <= 0 || height <= 0 ||
            double.IsNaN(width) || double.IsNaN(height) ||
            double.IsInfinity(width) || double.IsInfinity(height))
        {
            PlatformView.Data = null;
            return;
        }

        MauiFillRule? fillRule = shapeView.Shape is Microsoft.Maui.Controls.Shapes.Path path &&
            path.Data is MauiPathGeometry pathGeometry
                ? pathGeometry.FillRule
                : null;
        PlatformView.Data = UWPShapeGeometry.Create(
            shapeView.Shape.PathForBounds(new Rect(0, 0, width, height)),
            fillRule);
    }

    static void MapShape(ShapeViewHandler handler, IShapeView shapeView) => handler.UpdateGeometry(shapeView);

    static void MapAspect(ShapeViewHandler handler, IShapeView shapeView)
    {
        // PathForBounds has already applied MAUI's aspect to coordinates in the view's bounds.
        handler.PlatformView.Stretch = NativeStretch.None;
        handler.UpdateGeometry(shapeView);
    }

    static void MapFill(ShapeViewHandler handler, IShapeView shapeView) =>
        SetPaint(handler.PlatformView, NativePath.FillProperty, shapeView.Fill);

    static void MapStroke(ShapeViewHandler handler, IShapeView shapeView)
    {
        SetPaint(handler.PlatformView, NativePath.StrokeProperty, shapeView.Stroke);
        handler.PlatformView.StrokeThickness = Math.Max(0, shapeView.StrokeThickness);
        handler.UpdateGeometry(shapeView);
    }

    static void MapStrokeDashPattern(ShapeViewHandler handler, IShapeView shapeView)
    {
        var pattern = shapeView.StrokeDashPattern;
        if (pattern is null || pattern.Length == 0)
        {
            handler.PlatformView.ClearValue(NativePath.StrokeDashArrayProperty);
            return;
        }

        var dashArray = new DoubleCollection();
        foreach (var value in pattern)
            dashArray.Add(Math.Max(0, value));
        handler.PlatformView.StrokeDashArray = dashArray;
    }

    static void MapStrokeDashOffset(ShapeViewHandler handler, IShapeView shapeView) =>
        handler.PlatformView.StrokeDashOffset = shapeView.StrokeDashOffset;

    static void MapStrokeLineCap(ShapeViewHandler handler, IShapeView shapeView) =>
        handler.PlatformView.StrokeStartLineCap =
            handler.PlatformView.StrokeEndLineCap =
                handler.PlatformView.StrokeDashCap = shapeView.StrokeLineCap switch
                {
                    LineCap.Round => NativePenLineCap.Round,
                    LineCap.Square => NativePenLineCap.Square,
                    _ => NativePenLineCap.Flat,
                };

    static void MapStrokeLineJoin(ShapeViewHandler handler, IShapeView shapeView) =>
        handler.PlatformView.StrokeLineJoin = shapeView.StrokeLineJoin switch
        {
            LineJoin.Round => NativePenLineJoin.Round,
            LineJoin.Bevel => NativePenLineJoin.Bevel,
            _ => NativePenLineJoin.Miter,
        };

    static void MapStrokeMiterLimit(ShapeViewHandler handler, IShapeView shapeView) =>
        handler.PlatformView.StrokeMiterLimit = Math.Max(0, shapeView.StrokeMiterLimit);

    static void SetPaint(NativePath path, DependencyProperty property, Paint? paint)
    {
        if (paint is not null and not SolidPaint)
            throw new NotSupportedException($"UWP shape rendering does not support {paint.GetType().Name}.");

        UWPViewMappers.SetBrush(path, property, paint);
    }
}

internal static class UWPShapeGeometry
{
    public static NativePathGeometry Create(PathF path, MauiFillRule? fillRule)
    {
        var geometry = new NativePathGeometry
        {
            FillRule = fillRule == MauiFillRule.Nonzero
                ? NativeFillRule.Nonzero
                : NativeFillRule.EvenOdd,
        };

        NativePathFigure? figure = null;
        for (var index = 0; index < path.OperationCount; index++)
        {
            var operation = path.GetSegmentInfo(index, out _, out var arcAngleIndex, out var arcClockwiseIndex);
            var points = path.GetPointsForSegment(index);
            switch (operation)
            {
                case PathOperation.Move:
                    figure = new NativePathFigure { StartPoint = ToNative(points[0]) };
                    geometry.Figures.Add(figure);
                    break;
                case PathOperation.Line:
                    CurrentFigure(figure).Segments.Add(new NativeLineSegment { Point = ToNative(points[0]) });
                    break;
                case PathOperation.Quad:
                    CurrentFigure(figure).Segments.Add(new NativeQuadraticBezierSegment
                    {
                        Point1 = ToNative(points[0]),
                        Point2 = ToNative(points[1]),
                    });
                    break;
                case PathOperation.Cubic:
                    CurrentFigure(figure).Segments.Add(new NativeBezierSegment
                    {
                        Point1 = ToNative(points[0]),
                        Point2 = ToNative(points[1]),
                        Point3 = ToNative(points[2]),
                    });
                    break;
                case PathOperation.Arc:
                    AddArc(CurrentFigure(figure), path, points, arcAngleIndex, arcClockwiseIndex);
                    break;
                case PathOperation.Close:
                    CurrentFigure(figure).IsClosed = true;
                    figure = null;
                    break;
                default:
                    throw new NotSupportedException($"UWP shape rendering does not support {operation} path segments.");
            }
        }

        return geometry;
    }

    static void AddArc(NativePathFigure figure, PathF path, PointF[] points, int arcAngleIndex, int arcClockwiseIndex)
    {
        var left = Math.Min(points[0].X, points[1].X);
        var top = Math.Min(points[0].Y, points[1].Y);
        var radiusX = Math.Abs(points[1].X - points[0].X) / 2;
        var radiusY = Math.Abs(points[1].Y - points[0].Y) / 2;
        if (radiusX == 0 || radiusY == 0)
        {
            figure.Segments.Add(new NativeLineSegment
            {
                Point = ToNative(points[1]),
            });
            return;
        }

        var startAngle = path.GetArcAngle(arcAngleIndex);
        var endAngle = path.GetArcAngle(arcAngleIndex + 1);
        var clockwise = path.GetArcClockwise(arcClockwiseIndex);
        var sweep = clockwise
            ? NormalizeDegrees(endAngle - startAngle)
            : NormalizeDegrees(startAngle - endAngle);
        var radians = endAngle * Math.PI / 180;
        var endPoint = new NativePoint(
            left + radiusX + radiusX * Math.Cos(radians),
            top + radiusY + radiusY * Math.Sin(radians));

        figure.Segments.Add(new NativeArcSegment
        {
            Point = endPoint,
            Size = new NativeSize(radiusX, radiusY),
            RotationAngle = 0,
            IsLargeArc = sweep > 180,
            SweepDirection = clockwise ? NativeSweepDirection.Clockwise : NativeSweepDirection.Counterclockwise,
        });
    }

    static double NormalizeDegrees(double angle)
    {
        angle %= 360;
        return angle < 0 ? angle + 360 : angle;
    }

    static NativePathFigure CurrentFigure(NativePathFigure? figure) =>
        figure ?? throw new InvalidOperationException("Path segments must follow a move operation.");

    static NativePoint ToNative(PointF point) => new(point.X, point.Y);
}
