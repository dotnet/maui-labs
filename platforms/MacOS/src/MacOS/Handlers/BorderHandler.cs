using CoreGraphics;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using AppKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public class BorderNSView : NSView
{
    readonly MacOSBorderContentView? _contentHost;
    Func<double, double, Size>? _crossPlatformMeasure;
    bool _measuredByParent;
    bool _appearanceValid;
    CGRect _appearanceBounds;

    public BorderNSView() : this(isContentHost: false)
    {
    }

    internal BorderNSView(bool isContentHost)
    {
        WantsLayer = true;
        if (!isContentHost)
        {
            // The content lives in a host view filling the border, so the border's clip is stationary and separate
            // from the content's own mask and transforms, while the border's own layer stays unmasked for its shadow.
            _contentHost = new MacOSBorderContentView { Frame = Bounds };
            AddSubview(_contentHost);
        }
    }

    public override bool IsFlipped => true;

    public Func<double, double, Size>? CrossPlatformMeasure
    {
        get => _crossPlatformMeasure;
        set
        {
            _crossPlatformMeasure = value;
            // The host reports the same .NET MAUI measure, so views inside it know a .NET MAUI parent measures them.
            if (_contentHost is not null)
                _contentHost.CrossPlatformMeasure = value;
        }
    }

    public Func<Rect, Size>? CrossPlatformArrange { get; set; }

    /// <summary>The view the content is added to: a host filling the border, clipped to the border's shape.</summary>
    internal NSView ContentHost => _contentHost ?? this;

    /// <summary>Supplies what the view draws for its current bounds.</summary>
    internal Func<MacOSBorderAppearance?>? AppearanceProvider { get; set; }

    internal MacOSBorderLayers BorderLayers { get; } = new();

    public CGSize SizeThatFits(CGSize size)
    {
        if (CrossPlatformMeasure is not null)
        {
            var result = CrossPlatformMeasure((double)size.Width, (double)size.Height);
            _measuredByParent = true;
            return new CGSize(result.Width, result.Height);
        }
        return new CGSize(size.Width, size.Height);
    }

    public override void Layout()
    {
        base.Layout();
        if (_contentHost is null)
            return;

        var bounds = Bounds;
        if (_contentHost.Frame != bounds)
            _contentHost.Frame = bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        try
        {
            // Like iOS (IsFinalMeasureHandledBySuperView), a view inside a .NET MAUI layout keeps the measure its
            // parent made before arranging it: measuring again against the arranged size can shrink the content,
            // e.g. a FlexLayout takes its children's margins off twice. A root or natively hosted border measures
            // itself.
            if (!_measuredByParent || !IsMeasuredBySuperView())
                CrossPlatformMeasure?.Invoke((double)bounds.Width, (double)bounds.Height);
            CrossPlatformArrange?.Invoke(new Rect(0, 0, (double)bounds.Width, (double)bounds.Height));
            UpdateAppearance(force: false);
        }
        catch (Exception ex)
        {
            // AppKit retries Layout() infinitely when exceptions propagate
            Console.Error.WriteLine($"[BorderNSView.Layout] {ex}");
        }
    }

    // A bounds change with an unchanged frame (a scaled view's logical size) doesn't always lay the view out again.
    public override void SetFrameSize(CGSize newSize)
    {
        base.SetFrameSize(newSize);
        OnBoundsChanged();
    }

    public override void SetBoundsSize(CGSize newSize)
    {
        base.SetBoundsSize(newSize);
        OnBoundsChanged();
    }

    public override CGRect Bounds
    {
        get => base.Bounds;
        set
        {
            base.Bounds = value;
            OnBoundsChanged();
        }
    }

    void OnBoundsChanged()
    {
        if (_contentHost is null || Bounds == _appearanceBounds)
            return;

        _contentHost.Frame = Bounds;
        NeedsLayout = true;
        UpdateAppearance(force: false);
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        if (_contentHost is not null)
            UpdateAppearance(force: true);
    }

    /// <summary>Redraws the background, stroke and content clip when they changed or the view was resized.</summary>
    internal void UpdateAppearance(bool force)
    {
        if (_contentHost is null)
            return;

        var bounds = Bounds;
        if (force || !_appearanceValid || bounds != _appearanceBounds)
        {
            BorderLayers.Update(this, _contentHost, AppearanceProvider?.Invoke());
            _appearanceValid = bounds.Width > 0 && bounds.Height > 0;
            _appearanceBounds = bounds;
        }
    }

    bool IsMeasuredBySuperView() => Superview is
        MacOSContainerView { CrossPlatformMeasure: not null } or
        BorderNSView { CrossPlatformMeasure: not null } or
        FlippedDocumentView;
}

/// <summary>
/// Hosts a border's content, filling the border, clipped to its shape. It is a <see cref="BorderNSView"/> with the
/// border's measure so the content still knows a .NET MAUI parent measured it; it neither measures nor draws, and
/// leaves clicks outside the content to the border.
/// </summary>
internal sealed class MacOSBorderContentView : BorderNSView
{
    public MacOSBorderContentView() : base(isContentHost: true)
    {
    }

    public override NSView? HitTest(CGPoint point)
    {
        var hit = base.HitTest(point);
        return hit == this ? null : hit;
    }
}

public partial class BorderHandler : MacOSViewHandler<IBorderView, BorderNSView>
{
    public static readonly IPropertyMapper<IBorderView, BorderHandler> Mapper =
        new PropertyMapper<IBorderView, BorderHandler>(ViewMapper)
        {
            [nameof(IBorderView.Content)] = MapContent,
            [nameof(IBorderView.Background)] = MapBackground,
            [nameof(IView.Shadow)] = MapShadow,
            [nameof(IBorderView.Shape)] = MapStrokeShape,
            [nameof(IBorderView.Stroke)] = MapStroke,
            [nameof(IBorderView.StrokeThickness)] = MapStrokeThickness,
            [nameof(IBorderView.StrokeLineCap)] = MapStrokeLineCap,
            [nameof(IBorderView.StrokeLineJoin)] = MapStrokeLineJoin,
            [nameof(IBorderView.StrokeDashPattern)] = MapStrokeDashPattern,
            [nameof(IBorderView.StrokeDashOffset)] = MapStrokeDashOffset,
            [nameof(IBorderView.StrokeMiterLimit)] = MapStrokeMiterLimit,
        };

    public BorderHandler() : base(Mapper) { }

    protected override BorderNSView CreatePlatformView()
    {
        var view = new BorderNSView
        {
            CrossPlatformMeasure = VirtualViewMeasure,
            CrossPlatformArrange = VirtualViewArrange
        };
        return view;
    }

    protected override void ConnectHandler(BorderNSView platformView)
    {
        base.ConnectHandler(platformView);
        platformView.CrossPlatformMeasure = VirtualViewMeasure;
        platformView.CrossPlatformArrange = VirtualViewArrange;
        platformView.AppearanceProvider = GetAppearance;
    }

    protected override void DisconnectHandler(BorderNSView platformView)
    {
        platformView.CrossPlatformMeasure = null;
        platformView.CrossPlatformArrange = null;
        platformView.AppearanceProvider = null;
        platformView.BorderLayers.Clear(platformView.ContentHost);
        base.DisconnectHandler(platformView);
    }

    Size VirtualViewMeasure(double w, double h) =>
        (this as IViewHandler).VirtualView is IBorderView view ? view.CrossPlatformMeasure(w, h) : Size.Zero;

    Size VirtualViewArrange(Rect bounds) =>
        (this as IViewHandler).VirtualView is IBorderView view ? view.CrossPlatformArrange(bounds) : Size.Zero;

    public override void PlatformArrange(Rect rect) => base.PlatformArrange(rect);

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        // Like iOS, the content is measured within the border's own size requests, so text wraps inside a
        // WidthRequest or MaximumWidthRequest rather than being measured wider and then cut off.
        if ((this as IViewHandler).VirtualView is IView view)
        {
            widthConstraint = MacOSBorderMeasure.Narrow(widthConstraint, view.Width, view.MaximumWidth);
            heightConstraint = MacOSBorderMeasure.Narrow(heightConstraint, view.Height, view.MaximumHeight);
        }

        return base.GetDesiredSize(widthConstraint, heightConstraint);
    }

    MacOSBorderAppearance? GetAppearance()
    {
        if ((this as IViewHandler).VirtualView is not IBorderView border || (this as IViewHandler).PlatformView is not BorderNSView platformView)
            return null;

        var bounds = platformView.Bounds;
        var rect = new Rect(0, 0, (double)bounds.Width, (double)bounds.Height);
        var shape = border.Shape;
        var thickness = Math.Max(0, border.StrokeThickness);

        return new MacOSBorderAppearance
        {
            Outline = shape is null ? null : MacOSShapePaths.PathForBounds(shape, rect, includeStroke: true),
            ContentClip = shape is null ? null : GetContentClip(shape, rect, thickness),
            Background = border.Background,
            Stroke = border.Stroke,
            StrokeThickness = thickness,
            StrokeLineCap = border.StrokeLineCap,
            StrokeLineJoin = border.StrokeLineJoin,
            StrokeDashPattern = border.StrokeDashPattern,
            StrokeDashOffset = border.StrokeDashOffset,
            StrokeMiterLimit = border.StrokeMiterLimit,
        };
    }

    // The content is clipped inside the stroke, as iOS's ContentView does: to the shape computed for the bounds less
    // the stroke thickness on every side (a RoundRectangle's corners shrunk by it too), then moved inside the stroke.
    static PathF? GetContentClip(IShape shape, Rect bounds, double thickness)
    {
        var clipBounds = new Rect(0, 0, Math.Max(0, bounds.Width - 2 * thickness), Math.Max(0, bounds.Height - 2 * thickness));

        PathF? path;
        if (shape is Microsoft.Maui.Controls.Shapes.RoundRectangle roundRectangle)
        {
            // RoundRectangle.InnerPathForBounds, which MAUI keeps internal.
            var t = (float)thickness;
            var radius = roundRectangle.CornerRadius;
            path = new PathF();
            path.AppendRoundedRectangle(t / 2, t / 2,
                Math.Max(0, (float)clipBounds.Width - t), Math.Max(0, (float)clipBounds.Height - t),
                (float)Math.Max(0, radius.TopLeft - t), (float)Math.Max(0, radius.TopRight - t),
                (float)Math.Max(0, radius.BottomLeft - t), (float)Math.Max(0, radius.BottomRight - t));
            if (MacOSShapePaths.GetAspectTransform(shape, path, clipBounds, includeStroke: true) is { } transform)
                path.Transform(transform);
        }
        else
        {
            path = MacOSShapePaths.PathForBounds(shape, clipBounds, includeStroke: true);
        }

        path?.Transform(System.Numerics.Matrix3x2.CreateTranslation((float)(bounds.X + thickness), (float)(bounds.Y + thickness)));
        return path;
    }

    void UpdateBorder()
    {
        if ((this as IViewHandler).PlatformView is BorderNSView platformView)
            platformView.UpdateAppearance(force: true);
    }

    public static void MapContent(BorderHandler handler, IBorderView border)
    {
        if (handler.PlatformView is null || handler.MauiContext is null)
            return;

        var host = handler.PlatformView.ContentHost;
        foreach (var subview in host.Subviews)
            subview.RemoveFromSuperview();

        if (border.PresentedContent is IView content)
        {
            var platformView = content.ToMacOSPlatform(handler.MauiContext);
            host.AddSubview(platformView);
        }

        handler.PlatformView.InvalidateIntrinsicContentSize();
        handler.PlatformView.NeedsLayout = true;
        handler.UpdateBorder();
    }

    public static void MapBackground(BorderHandler handler, IBorderView border) => handler.UpdateBorder();

    public static void MapShadow(BorderHandler handler, IBorderView border)
    {
        if (handler.PlatformView is { } platformView)
            MacOSViewShadow.Set(platformView, border.Shadow);
    }

    public static void MapStrokeShape(BorderHandler handler, IBorderView border) => handler.UpdateBorder();
    public static void MapStroke(BorderHandler handler, IBorderView border) => handler.UpdateBorder();
    public static void MapStrokeThickness(BorderHandler handler, IBorderView border) => handler.UpdateBorder();
    public static void MapStrokeLineCap(BorderHandler handler, IBorderView border) => handler.UpdateBorder();
    public static void MapStrokeLineJoin(BorderHandler handler, IBorderView border) => handler.UpdateBorder();
    public static void MapStrokeDashPattern(BorderHandler handler, IBorderView border) => handler.UpdateBorder();
    public static void MapStrokeDashOffset(BorderHandler handler, IBorderView border) => handler.UpdateBorder();
    public static void MapStrokeMiterLimit(BorderHandler handler, IBorderView border) => handler.UpdateBorder();
}

internal static class MacOSBorderMeasure
{
    /// <summary>Narrows a measure constraint to the view's explicit size and maximum size.</summary>
    public static double Narrow(double constraint, double request, double maximum)
    {
        if (request >= 0 && double.IsFinite(request))
            constraint = Math.Min(constraint, request);
        return maximum >= 0 && double.IsFinite(maximum) ? Math.Min(constraint, maximum) : constraint;
    }
}
