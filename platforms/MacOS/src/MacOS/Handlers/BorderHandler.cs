using CoreGraphics;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using AppKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public class BorderNSView : NSView
{
    readonly MacOSBorderContentView _contentHost;
    CGSize? _parentMeasureConstraint;
    CGSize? _arrangedMeasureConstraint;
    bool _appearanceValid;
    CGRect _appearanceBounds;

    public BorderNSView()
    {
        WantsLayer = true;
        // The content lives in a host view filling the border, so the border's clip is stationary and separate
        // from the content's own mask and transforms, while the border's own layer stays unmasked for its shadow.
        _contentHost = new MacOSBorderContentView { Frame = Bounds };
        AddSubview(_contentHost);
    }

    public override bool IsFlipped => true;

    public Func<double, double, Size>? CrossPlatformMeasure { get; set; }

    public Func<Rect, Size>? CrossPlatformArrange { get; set; }

    /// <summary>The view the content is added to: a host filling the border, clipped to the border's shape.</summary>
    internal NSView ContentHost => _contentHost;

    /// <summary>Supplies what the view draws for its current bounds.</summary>
    internal Func<MacOSBorderAppearance?>? AppearanceProvider { get; set; }

    internal MacOSBorderLayers BorderLayers { get; } = new();

    public CGSize SizeThatFits(CGSize size)
    {
        if (CrossPlatformMeasure is not null)
        {
            var result = CrossPlatformMeasure((double)size.Width, (double)size.Height);
            _parentMeasureConstraint = size;
            // A new measure changes the content's desired size; arrange it again even if the parent keeps our frame.
            // A border whose Layout() measures against its own bounds instead needn't.
            if (_arrangedMeasureConstraint != size && IsMeasuredBySuperView())
                NeedsLayout = true;
            return new CGSize(result.Width, result.Height);
        }
        return new CGSize(size.Width, size.Height);
    }

    public override void Layout()
    {
        base.Layout();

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
            var parentConstraint = IsMeasuredBySuperView() ? _parentMeasureConstraint : null;
            if (parentConstraint is null)
                CrossPlatformMeasure?.Invoke((double)bounds.Width, (double)bounds.Height);
            _arrangedMeasureConstraint = parentConstraint ?? bounds.Size;
            CrossPlatformArrange?.Invoke(new Rect(0, 0, (double)bounds.Width, (double)bounds.Height));
        }
        catch (Exception ex)
        {
            // AppKit retries Layout() infinitely when exceptions propagate
            Console.Error.WriteLine($"[BorderNSView.Layout] {ex}");
        }

        UpdateAppearanceFromAppKit(force: false);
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

    // Only the setter is overridden: AppKit reads -bounds constantly, and the getter needn't go through managed code.
    public override CGRect Bounds
    {
        set
        {
            base.Bounds = value;
            OnBoundsChanged();
        }
    }

    void OnBoundsChanged()
    {
        var bounds = Bounds;
        if (bounds == _appearanceBounds)
            return;

        _contentHost.Frame = bounds;
        NeedsLayout = true;
        UpdateAppearanceFromAppKit(force: false);
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        UpdateAppearanceFromAppKit(force: true);
    }

    /// <summary>Redraws the background, stroke and content clip when they changed or the view was resized.</summary>
    /// <remarks>
    /// When the update fails (e.g. a custom shape's PathForBounds throws), the border draws nothing rather than layers
    /// sized for its previous bounds, the next layout pass tries again, and the exception propagates to the caller.
    /// </remarks>
    internal void UpdateAppearance(bool force)
    {
        var bounds = Bounds;
        if (!force && _appearanceValid && bounds == _appearanceBounds)
            return;

        _appearanceValid = false;
        _appearanceBounds = bounds;
        try
        {
            BorderLayers.Update(this, _contentHost, AppearanceProvider?.Invoke());
        }
        catch
        {
            BorderLayers.Clear(_contentHost);
            throw;
        }

        _appearanceValid = bounds.Width > 0 && bounds.Height > 0;
    }

    // AppKit callbacks (-layout, -setFrameSize:, -setBoundsSize:, -setBounds:, appearance changes) log a failure rather
    // than let the exception cross the Objective-C boundary and terminate the app.
    void UpdateAppearanceFromAppKit(bool force)
    {
        try
        {
            UpdateAppearance(force);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[BorderNSView.UpdateAppearance] {ex}");
        }
    }

    bool IsMeasuredBySuperView() => MacOSContainerView.IsMeasuringParent(Superview);
}

/// <summary>
/// Hosts a border's content, filling the border, clipped to its shape. It neither measures nor draws, and leaves
/// clicks outside the content to the border.
/// </summary>
internal sealed class MacOSBorderContentView : NSView
{
    public MacOSBorderContentView()
    {
        WantsLayer = true;
    }

    public override bool IsFlipped => true;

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
            widthConstraint = MacOSBorderGeometry.NarrowConstraint(widthConstraint, view.Width, view.MaximumWidth);
            heightConstraint = MacOSBorderGeometry.NarrowConstraint(heightConstraint, view.Height, view.MaximumHeight);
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
            ContentClip = shape is null ? null : MacOSBorderGeometry.GetContentClip(shape, rect, thickness),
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
            MacOSViewShadow.Set(platformView, border.Shadow, handler);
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
