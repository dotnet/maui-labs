using AppKit;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

/// <summary>
/// Draws the obsolete <see cref="Microsoft.Maui.Controls.Frame"/> like .NET MAUI's iOS FrameRenderer: a rounded
/// rectangle (5 points unless CornerRadius is set) filled with its background, a 1-point BorderColor stroke, its
/// content clipped to the corners, and with HasShadow a shadow of radius 5 and opacity 0.8.
/// </summary>
#pragma warning disable CS0618 // Frame is obsolete, but MAUI still exposes it.
public partial class FrameHandler : MacOSViewHandler<IContentView, BorderNSView>
{
    const float DefaultCornerRadius = 5;

    bool? _hasBorder;

    public static readonly IPropertyMapper<IContentView, FrameHandler> Mapper =
        new PropertyMapper<IContentView, FrameHandler>(ViewMapper)
        {
            [nameof(IContentView.Content)] = MapContent,
            [nameof(IView.Background)] = MapBackground,
            [nameof(IView.Shadow)] = MapShadow,
            [nameof(Microsoft.Maui.Controls.Frame.HasShadow)] = MapShadow,
            [nameof(Microsoft.Maui.Controls.Frame.BorderColor)] = MapBorderColor,
            [nameof(Microsoft.Maui.Controls.Frame.CornerRadius)] = MapCornerRadius,
            [nameof(Microsoft.Maui.Controls.Compatibility.Layout.IsClippedToBounds)] = MapIsClippedToBounds,
        };

    public FrameHandler() : base(Mapper) { }

    protected override BorderNSView CreatePlatformView() => new()
    {
        CrossPlatformMeasure = VirtualViewMeasure,
        CrossPlatformArrange = VirtualViewArrange,
    };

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
        _hasBorder = null;
        base.DisconnectHandler(platformView);
    }

    Size VirtualViewMeasure(double w, double h) =>
        (this as IViewHandler).VirtualView is IContentView view ? view.CrossPlatformMeasure(w, h) : Size.Zero;

    Size VirtualViewArrange(Rect bounds) =>
        (this as IViewHandler).VirtualView is IContentView view ? view.CrossPlatformArrange(bounds) : Size.Zero;

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        if ((this as IViewHandler).VirtualView is IView view)
        {
            widthConstraint = MacOSBorderGeometry.NarrowConstraint(widthConstraint, view.Width, view.MaximumWidth);
            heightConstraint = MacOSBorderGeometry.NarrowConstraint(heightConstraint, view.Height, view.MaximumHeight);
        }

        return base.GetDesiredSize(widthConstraint, heightConstraint);
    }

    MacOSBorderAppearance? GetAppearance()
    {
        if ((this as IViewHandler).VirtualView is not Microsoft.Maui.Controls.Frame frame ||
            (this as IViewHandler).PlatformView is not BorderNSView platformView)
            return null;

        var bounds = platformView.Bounds;
        var width = (float)bounds.Width;
        var height = (float)bounds.Height;
        var radius = frame.CornerRadius < 0 ? DefaultCornerRadius : frame.CornerRadius;
        var strokeThickness = frame.BorderColor is null ? 0f : 1f;

        var outline = new PathF();
        outline.AppendRoundedRectangle(0, 0, width, height, radius);

        PathF? clip = null;
        var clipsToBounds = !frame.IsSet(Microsoft.Maui.Controls.Compatibility.Layout.IsClippedToBoundsProperty) || frame.IsClippedToBounds;
        if (clipsToBounds)
        {
            // Unless IsClippedToBounds is turned off, iOS clips the content to the rounded corners; this clips it
            // inside the border, as Border does.
            clip = new PathF();
            clip.AppendRoundedRectangle(strokeThickness, strokeThickness,
                Math.Max(0, width - 2 * strokeThickness), Math.Max(0, height - 2 * strokeThickness),
                Math.Max(0, radius - strokeThickness));
        }

        return new MacOSBorderAppearance
        {
            Outline = outline,
            ContentClip = clip,
            Background = ((IView)frame).Background,
            // Without a background, iOS fills a Frame with the system background colour.
            DefaultBackgroundColor = NSColor.ControlBackground,
            Stroke = frame.BorderColor is { } borderColor ? new SolidPaint(borderColor) : null,
            StrokeThickness = strokeThickness,
            StrokeLineJoin = LineJoin.Round,
        };
    }

    void UpdateFrame()
    {
        if ((this as IViewHandler).PlatformView is BorderNSView platformView)
            platformView.UpdateAppearance(force: true);
    }

    public static void MapContent(FrameHandler handler, IContentView frame)
    {
        if (handler.PlatformView is null || handler.MauiContext is null)
            return;

        var host = handler.PlatformView.ContentHost;
        foreach (var subview in host.Subviews)
            subview.RemoveFromSuperview();

        if (frame.PresentedContent is IView content)
            host.AddSubview(content.ToMacOSPlatform(handler.MauiContext));

        handler.PlatformView.InvalidateIntrinsicContentSize();
        handler.PlatformView.NeedsLayout = true;
        handler.UpdateFrame();
    }

    public static void MapBackground(FrameHandler handler, IContentView frame) => handler.UpdateFrame();

    public static void MapBorderColor(FrameHandler handler, IContentView frame)
    {
        // MAUI insets a Frame's content by 1 point only while it has a BorderColor, but doesn't measure it again.
        var hasBorder = frame is Microsoft.Maui.Controls.Frame { BorderColor: not null };
        if (handler._hasBorder is { } hadBorder && hadBorder != hasBorder)
        {
            frame.InvalidateMeasure();
            if (handler.PlatformView is { } platformView)
                platformView.NeedsLayout = true;
        }

        handler._hasBorder = hasBorder;
        handler.UpdateFrame();
    }

    public static void MapCornerRadius(FrameHandler handler, IContentView frame) => handler.UpdateFrame();

    public static void MapIsClippedToBounds(FrameHandler handler, IContentView frame) => handler.UpdateFrame();

    public static void MapShadow(FrameHandler handler, IContentView frame)
    {
        if (handler.PlatformView is not { } platformView)
            return;

        // MAUI only supplies HasShadow's shadow in its iOS build; the AppKit backend runs on the platform-neutral one.
        var shadow = frame is Microsoft.Maui.Controls.Frame { HasShadow: true } mauiFrame
            ? mauiFrame.Shadow ?? new Microsoft.Maui.Controls.Shadow
            {
                Radius = 5,
                Opacity = 0.8f,
                Offset = new Point(0, 0),
                Brush = Microsoft.Maui.Controls.Brush.Black,
            }
            : null;
        MacOSViewShadow.Set(platformView, shadow, handler);
    }
}
#pragma warning restore CS0618
