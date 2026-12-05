using System.Collections.Specialized;
using System.Numerics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using AppKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// Graphics view that draws a shape (layer-backed, flipped), like .NET MAUI's MauiShapeView on iOS.
/// Overrides mouse event methods to ensure gesture recognizers receive events.
/// </summary>
internal class ShapeNSView : MacOSGraphicsView
{
    public override bool AcceptsFirstResponder() => true;

    public override void MouseDown(NSEvent theEvent) => base.MouseDown(theEvent);
    public override void MouseDragged(NSEvent theEvent) => base.MouseDragged(theEvent);
    public override void MouseUp(NSEvent theEvent) => base.MouseUp(theEvent);

    public override void MouseEntered(NSEvent theEvent)
    {
        foreach (var area in TrackingAreas())
        {
            if (area is MacOSPointerTrackingArea pointerArea)
            {
                pointerArea.FireEntered(null, theEvent);
            }
        }
        base.MouseEntered(theEvent);
    }

    public override void MouseExited(NSEvent theEvent)
    {
        foreach (var area in TrackingAreas())
        {
            if (area is MacOSPointerTrackingArea pointerArea)
            {
                pointerArea.FireExited(null, theEvent);
            }
        }
        base.MouseExited(theEvent);
    }

    public override void MouseMoved(NSEvent theEvent)
    {
        foreach (var area in TrackingAreas())
        {
            if (area is MacOSPointerTrackingArea pointerArea)
            {
                pointerArea.FireMoved(null, theEvent);
            }
        }
        base.MouseMoved(theEvent);
    }
}

public partial class ShapeViewHandler : MacOSViewHandler<IShapeView, NSView>
{
    public static readonly IPropertyMapper<IShapeView, ShapeViewHandler> Mapper =
        new PropertyMapper<IShapeView, ShapeViewHandler>(ViewMapper)
        {
            [nameof(IShapeView.Shape)] = MapShape,
            [nameof(IShapeView.Fill)] = MapFill,
            [nameof(IShapeView.Aspect)] = MapAspect,
            [nameof(IShapeView.Stroke)] = MapStroke,
            [nameof(IShapeView.StrokeThickness)] = MapStrokeThickness,
            [nameof(IShapeView.StrokeDashPattern)] = MapStrokeDashPattern,
            [nameof(IShapeView.StrokeDashOffset)] = MapStrokeDashOffset,
            [nameof(IShapeView.StrokeLineCap)] = MapStrokeLineCap,
            [nameof(IShapeView.StrokeLineJoin)] = MapStrokeLineJoin,
            [nameof(IShapeView.StrokeMiterLimit)] = MapStrokeMiterLimit,
            [nameof(IView.Background)] = MapBackground,
            [nameof(IView.Shadow)] = MapShadow,
            // Properties of the concrete shapes that change their geometry or fill rule.
            [nameof(Microsoft.Maui.Controls.Shapes.Polygon.Points)] = MapPoints,
            [nameof(Microsoft.Maui.Controls.Shapes.Polygon.FillRule)] = MapShape,
            [nameof(Microsoft.Maui.Controls.Shapes.Path.RenderTransform)] = MapShape,
            [nameof(BoxView.Color)] = MapShape,
            [nameof(BoxView.CornerRadius)] = MapShape,
        };

    readonly ShapeDrawable _drawable = new();
    PointCollection? _subscribedPoints;

    public ShapeViewHandler() : base(Mapper)
    {
    }

    protected override NSView CreatePlatformView()
    {
        return new ShapeNSView { Drawable = new ShapeViewDrawable(this) };
    }

    protected override void ConnectHandler(NSView platformView)
    {
        base.ConnectHandler(platformView);
        UpdatePointsSubscription();
    }

    protected override void DisconnectHandler(NSView platformView)
    {
        SubscribeToPoints(null);
        base.DisconnectHandler(platformView);
    }

    /// <summary>Redraws the shape.</summary>
    void Invalidate()
    {
        if ((this as IViewHandler).PlatformView is MacOSGraphicsView view)
            view.Invalidate();
    }

    public static void MapShape(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapFill(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapAspect(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapStroke(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapStrokeThickness(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapStrokeDashPattern(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapStrokeDashOffset(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapStrokeLineCap(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapStrokeLineJoin(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();
    public static void MapStrokeMiterLimit(ShapeViewHandler handler, IShapeView shapeView) => handler.Invalidate();

    public static void MapPoints(ShapeViewHandler handler, IShapeView shapeView)
    {
        handler.UpdatePointsSubscription();
        handler.Invalidate();
    }

    /// <summary>
    /// Like iOS: a shape fills with its Background when it has no Fill; only with both does the Background paint the
    /// view behind the shape.
    /// </summary>
    public static void MapBackground(ShapeViewHandler handler, IShapeView shapeView)
    {
        if (shapeView.Background is not null && shapeView.Fill is not null)
        {
            MacOSViewHandler<IShapeView, NSView>.MapBackground(handler, shapeView);
        }
        else if (handler.PlatformView.Layer is { } layer)
        {
            layer.BackgroundColor = null;
            foreach (var sublayer in layer.Sublayers?.Where(sublayer => sublayer.Name == "MauiGradientLayer").ToArray() ?? [])
                sublayer.RemoveFromSuperLayer();
        }

        handler.Invalidate();
    }

    public static void MapShadow(ShapeViewHandler handler, IShapeView shapeView) =>
        MacOSShadows.Apply(handler.PlatformView, shapeView.Shadow);

    void UpdatePointsSubscription() => SubscribeToPoints((this as IViewHandler).VirtualView switch
    {
        Microsoft.Maui.Controls.Shapes.Polygon polygon => polygon.Points,
        Microsoft.Maui.Controls.Shapes.Polyline polyline => polyline.Points,
        _ => null,
    });

    void SubscribeToPoints(PointCollection? points)
    {
        if (ReferenceEquals(_subscribedPoints, points))
            return;

        if (_subscribedPoints is not null)
            _subscribedPoints.CollectionChanged -= OnPointsChanged;
        _subscribedPoints = points;
        if (points is not null)
            points.CollectionChanged += OnPointsChanged;
    }

    void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Invalidate();

    /// <summary>
    /// Draws the shape with .NET MAUI's own <see cref="ShapeDrawable"/>, as .NET MAUI's iOS backend does, first fitting
    /// it to the view as its Aspect asks (MAUI only applies Aspect in its platform builds; see
    /// <see cref="MacOSShapePaths.GetAspectTransform"/>).
    /// </summary>
    sealed class ShapeViewDrawable(ShapeViewHandler handler) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if ((handler as IViewHandler).VirtualView is not IShapeView shapeView)
                return;

            var drawable = handler._drawable;
            drawable.UpdateShapeView(shapeView);
            drawable.UpdateWindingMode(GetWindingMode(shapeView));
            drawable.UpdateRenderTransform(GetTransform(shapeView, dirtyRect));
            drawable.Draw(canvas, dirtyRect);
        }

        static Matrix3x2? GetTransform(IShapeView shapeView, RectF bounds)
        {
            Matrix3x2? transform = null;
            if (shapeView.Shape is { } shape && shape.PathForBounds(bounds) is { } path)
                transform = MacOSShapePaths.GetAspectTransform(shape, path, bounds);

            if (shapeView is Microsoft.Maui.Controls.Shapes.Path { RenderTransform.Value: var matrix })
            {
                var render = new Matrix3x2(
                    (float)matrix.M11, (float)matrix.M12,
                    (float)matrix.M21, (float)matrix.M22,
                    (float)matrix.OffsetX, (float)matrix.OffsetY);
                transform = transform is { } aspect ? aspect * render : render;
            }

            return transform;
        }

        // As MAUI's platform handlers: Polygon and Polyline use their FillRule and a Path its geometry's (EvenOdd unless
        // a PathGeometry or GeometryGroup says otherwise).
        static WindingMode GetWindingMode(IShapeView shapeView)
        {
            var fillRule = shapeView switch
            {
                Microsoft.Maui.Controls.Shapes.Polygon polygon => polygon.FillRule,
                Microsoft.Maui.Controls.Shapes.Polyline polyline => polyline.FillRule,
                Microsoft.Maui.Controls.Shapes.Path { Data: Microsoft.Maui.Controls.Shapes.GeometryGroup group } => group.FillRule,
                Microsoft.Maui.Controls.Shapes.Path { Data: Microsoft.Maui.Controls.Shapes.PathGeometry geometry } => geometry.FillRule,
                Microsoft.Maui.Controls.Shapes.Path => Microsoft.Maui.Controls.Shapes.FillRule.EvenOdd,
                _ => Microsoft.Maui.Controls.Shapes.FillRule.Nonzero,
            };
            return fillRule == Microsoft.Maui.Controls.Shapes.FillRule.EvenOdd ? WindingMode.EvenOdd : WindingMode.NonZero;
        }
    }
}
