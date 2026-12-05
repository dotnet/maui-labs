using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Graphics.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>What a border view draws: its shape, background and stroke, and the clip of its content.</summary>
internal sealed class MacOSBorderAppearance
{
    /// <summary>The outline in the view's coordinates; <see langword="null"/> fills the bounds and draws no stroke.</summary>
    public PathF? Outline { get; init; }

    /// <summary>The path the content is clipped to, in the view's coordinates; <see langword="null"/> for none.</summary>
    public PathF? ContentClip { get; init; }

    public Paint? Background { get; init; }

    /// <summary>Used where <see cref="Background"/> is <see langword="null"/>; resolved for the view's appearance.</summary>
    public NSColor? DefaultBackgroundColor { get; init; }

    public Paint? Stroke { get; init; }

    public double StrokeThickness { get; init; }

    public LineCap StrokeLineCap { get; init; }

    public LineJoin StrokeLineJoin { get; init; }

    public float[]? StrokeDashPattern { get; init; }

    public double StrokeDashOffset { get; init; }

    public double StrokeMiterLimit { get; init; } = 10;
}

/// <summary>
/// Draws a border's background and stroke in sublayers beneath its content and clips the content to the border's
/// shape, the way .NET MAUI's iOS backend does (MauiCALayer and ContentView). The view's own layer is never masked,
/// so a shadow on the view (NSView.Shadow) follows the shape instead of being clipped by it.
/// </summary>
internal sealed class MacOSBorderLayers
{
    const string BackgroundLayerName = "MauiBorderBackground";
    const string StrokeLayerName = "MauiBorderStroke";
    const string ContentClipName = "MauiBorderContentClip";

    CALayer? _background;
    CALayer? _stroke;
    CAShapeLayer? _contentClip;
    CGPath? _contentClipPath;
    NSView? _clippedContent;
    CGRect _clippedContentFrame;

    public void Update(NSView view, MacOSBorderAppearance? appearance)
    {
        if (view.Layer is not { } layer)
            return;

        CATransaction.Begin();
        CATransaction.DisableActions = true;
        try
        {
            var bounds = view.Bounds;
            if (appearance is null || bounds.Width <= 0 || bounds.Height <= 0)
            {
                Remove(ref _background);
                Remove(ref _stroke);
                _contentClipPath = null;
                UpdateContentClip(view);
                return;
            }

            var outline = appearance.Outline?.AsCGPath();
            layer.BackgroundColor = null;
            UpdateBackground(view, layer, bounds, outline ?? CGPath.FromRect(bounds), appearance);
            UpdateStroke(layer, bounds, outline, appearance);
            _contentClipPath = appearance.ContentClip?.AsCGPath();
            _clippedContentFrame = CGRect.Empty;
            UpdateContentClip(view);
        }
        finally
        {
            CATransaction.Commit();
        }
    }

    public void Clear(NSView view)
    {
        Remove(ref _background);
        Remove(ref _stroke);
        _contentClipPath = null;
        UpdateContentClip(view);
    }

    void UpdateBackground(NSView view, CALayer layer, CGRect bounds, CGPath outline, MacOSBorderAppearance appearance)
    {
        var paint = appearance.Background;
        CGColor? defaultColor = null;
        if (paint is null or SolidPaint { Color: null } && appearance.DefaultBackgroundColor is { } fallback)
            defaultColor = ResolveColor(view, fallback);

        if (paint is not GradientPaint && paint is not SolidPaint { Color: not null } && defaultColor is null)
        {
            Remove(ref _background);
            return;
        }

        _background ??= new CALayer { Name = BackgroundLayerName };
        if (_background.SuperLayer != layer)
        {
            _background.RemoveFromSuperLayer();
            layer.InsertSublayer(_background, 0);
        }

        _background.Frame = bounds;
        RemoveSublayers(_background);

        if (paint is GradientPaint gradient)
        {
            var gradientLayer = CreateGradientLayer(gradient, bounds);
            gradientLayer.Mask = new CAShapeLayer { Frame = bounds, Path = outline };
            _background.AddSublayer(gradientLayer);
        }
        else
        {
            var color = paint is SolidPaint { Color: { } solid } ? ToCGColor(solid) : defaultColor;
            _background.AddSublayer(new CAShapeLayer { Frame = bounds, Path = outline, FillColor = color });
        }
    }

    void UpdateStroke(CALayer layer, CGRect bounds, CGPath? outline, MacOSBorderAppearance appearance)
    {
        var thickness = appearance.StrokeThickness;
        var paint = appearance.Stroke;
        if (outline is null || thickness <= 0 || paint is not (GradientPaint or SolidPaint { Color: not null }))
        {
            Remove(ref _stroke);
            return;
        }

        _stroke ??= new CALayer { Name = StrokeLayerName };
        if (_stroke.SuperLayer != layer)
        {
            _stroke.RemoveFromSuperLayer();
            if (_background is not null && _background.SuperLayer == layer)
                layer.InsertSublayerAbove(_stroke, _background);
            else
                layer.InsertSublayer(_stroke, 0);
        }

        _stroke.Frame = bounds;
        RemoveSublayers(_stroke);

        // Like iOS, the stroke lies inside the shape: a line twice as wide, centred on the outline and clipped to it.
        _stroke.Mask = new CAShapeLayer { Frame = bounds, Path = outline };

        var line = new CAShapeLayer
        {
            Frame = bounds,
            Path = outline,
            FillColor = null,
            LineWidth = (nfloat)(2 * thickness),
            LineCap = appearance.StrokeLineCap switch
            {
                LineCap.Round => CAShapeLayer.CapRound,
                LineCap.Square => CAShapeLayer.CapSquare,
                _ => CAShapeLayer.CapButt,
            },
            LineJoin = appearance.StrokeLineJoin switch
            {
                LineJoin.Round => CAShapeLayer.JoinRound,
                LineJoin.Bevel => CAShapeLayer.JoinBevel,
                _ => CAShapeLayer.JoinMiter,
            },
            // iOS scales the miter limit by the stroke thickness the same way.
            MiterLimit = (nfloat)(appearance.StrokeMiterLimit * thickness / 4),
        };

        if (GetDashPattern(appearance.StrokeDashPattern, thickness) is { } dashes)
        {
            line.LineDashPattern = dashes;
            line.LineDashPhase = (nfloat)(appearance.StrokeDashOffset * thickness);
        }

        if (paint is GradientPaint gradient)
        {
            line.StrokeColor = NSColor.Black.CGColor;
            var gradientLayer = CreateGradientLayer(gradient, bounds);
            gradientLayer.Mask = line;
            _stroke.AddSublayer(gradientLayer);
        }
        else
        {
            line.StrokeColor = ToCGColor(((SolidPaint)paint).Color!);
            _stroke.AddSublayer(line);
        }
    }

    // Dash and gap lengths are multiples of the stroke thickness, and an odd pattern repeats once, as on iOS.
    static NSNumber[]? GetDashPattern(float[]? pattern, double thickness)
    {
        if (pattern is not { Length: > 0 })
            return null;

        var count = pattern.Length % 2 == 0 ? pattern.Length : 2 * pattern.Length;
        var dashes = new NSNumber[count];
        for (var i = 0; i < count; i++)
            dashes[i] = NSNumber.FromDouble(pattern[i % pattern.Length] * thickness);

        return dashes;
    }

    /// <summary>Clips the view's content to the last clip path, following the content's current frame.</summary>
    public void UpdateContentClip(NSView view)
    {
        var clip = _contentClipPath;
        var content = clip is null ? null : view.Subviews.FirstOrDefault();
        if (_clippedContent is { } previous && previous != content)
        {
            if (previous.Layer is { } previousLayer && previousLayer.Mask == _contentClip)
                previousLayer.Mask = null;
            _clippedContent = null;
        }

        if (clip is null || content is null)
            return;

        content.WantsLayer = true;
        if (content.Layer is not { } contentLayer)
            return;

        // The content's own Clip wins: its handler owns that mask.
        if (contentLayer.Mask is { } mask && mask != _contentClip)
            return;

        if (content == _clippedContent && content.Frame == _clippedContentFrame && contentLayer.Mask == _contentClip)
            return;

        // The mask lies in the content's coordinates, which may be flipped relative to this view's. Views, not layers,
        // are converted: AppKit only updates the layers' geometry from the views' frames later.
        var origin = view.ConvertPointToView(CGPoint.Empty, content);
        var unitX = view.ConvertPointToView(new CGPoint(1, 0), content);
        var unitY = view.ConvertPointToView(new CGPoint(0, 1), content);
        var transform = new CGAffineTransform(
            unitX.X - origin.X, unitX.Y - origin.Y,
            unitY.X - origin.X, unitY.Y - origin.Y,
            origin.X, origin.Y);

        CATransaction.Begin();
        CATransaction.DisableActions = true;
        try
        {
            _contentClip ??= new CAShapeLayer { Name = ContentClipName };
            _contentClip.Frame = content.Bounds;
            _contentClip.Path = clip.CopyByTransformingPath(transform);
            if (contentLayer.Mask != _contentClip)
                contentLayer.Mask = _contentClip;
        }
        finally
        {
            CATransaction.Commit();
        }
        _clippedContent = content;
        _clippedContentFrame = content.Frame;
    }

    static CGColor ResolveColor(NSView view, NSColor color)
    {
        CGColor? resolved = null;
        view.EffectiveAppearance.PerformAsCurrentDrawingAppearance(() => resolved = color.CGColor);
        return resolved ?? color.CGColor;
    }

    static CAGradientLayer CreateGradientLayer(GradientPaint paint, CGRect bounds)
    {
        var stops = paint.GradientStops ?? [];
        var gradient = new CAGradientLayer
        {
            Frame = bounds,
            Colors = stops.Select(stop => ToCGColor(stop.Color)).ToArray(),
            Locations = stops.Select(stop => NSNumber.FromFloat(stop.Offset)).ToArray(),
        };

        switch (paint)
        {
            case LinearGradientPaint linear:
                gradient.StartPoint = new CGPoint(linear.StartPoint.X, linear.StartPoint.Y);
                gradient.EndPoint = new CGPoint(linear.EndPoint.X, linear.EndPoint.Y);
                break;
            case RadialGradientPaint radial:
                // Like iOS, the radius is relative to the larger side, so the gradient stays circular.
                var size = Math.Max(bounds.Width, bounds.Height);
                gradient.LayerType = CAGradientLayerType.Radial;
                gradient.StartPoint = new CGPoint(radial.Center.X, radial.Center.Y);
                gradient.EndPoint = new CGPoint(
                    radial.Center.X + (bounds.Width > 0 ? radial.Radius * size / bounds.Width : 0),
                    radial.Center.Y + (bounds.Height > 0 ? radial.Radius * size / bounds.Height : 0));
                break;
        }

        return gradient;
    }

    static CGColor ToCGColor(Color color) => NSColor.FromSrgb(color.Red, color.Green, color.Blue, color.Alpha).CGColor;

    static void RemoveSublayers(CALayer layer)
    {
        foreach (var sublayer in layer.Sublayers ?? [])
            sublayer.RemoveFromSuperLayer();
    }

    static void Remove(ref CALayer? layer)
    {
        layer?.RemoveFromSuperLayer();
        layer = null;
    }
}
