using CoreGraphics;
using CoreAnimation;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using AppKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

// ViewMapper is shared across all closed generic handler types.
internal interface IMacOSViewTransformHandler
{
    bool UpdateGeometry(NSView platformView, IView view);
}

/// <summary>
/// Base view handler for macOS that provides PlatformArrange and GetDesiredSize implementations.
/// The platform-agnostic ViewHandler has no-op PlatformArrange and returns Size.Zero from
/// GetDesiredSize, which means NSView frames are never set and all views measure as zero.
/// This base class bridges MAUI's layout system to AppKit by setting NSView Frame in
/// PlatformArrange and using IntrinsicContentSize/FittingSize/SizeThatFits in GetDesiredSize.
/// </summary>
public abstract class MacOSViewHandler<TVirtualView, TPlatformView> : ViewHandler<TVirtualView, TPlatformView>, IMacOSViewTransformHandler
    where TVirtualView : class, IView
    where TPlatformView : NSView
{
    CGRect _untransformedFrame;
    CGRect? _lastTransformedFrame;
    CGRect _lastTargetFrame;
    nfloat _lastRotation;
    CGPoint _lastAnchor;
    bool _usesLayerTransform;
    bool _mirrorLayoutFrame;

    bool IMacOSViewTransformHandler.UpdateGeometry(NSView platformView, IView view)
        => UpdateGeometry(platformView, view);

    protected MacOSViewHandler(IPropertyMapper mapper) : this(mapper, null)
    {
    }

    protected MacOSViewHandler(IPropertyMapper mapper, CommandMapper? commandMapper) : base(mapper, commandMapper)
    {
        MacOSViewMappings.Initialize();
    }

    protected override void ConnectHandler(TPlatformView platformView)
    {
        _lastTransformedFrame = null;
        _usesLayerTransform = false;
        _mirrorLayoutFrame = false;
        base.ConnectHandler(platformView);
        MacOSViewGeometry.Register(platformView, this);
#if !NET11_0_OR_GREATER
        SetupGestures(platformView);

        if (VirtualView is Microsoft.Maui.Controls.View mauiView)
        {
            ((System.Collections.Specialized.INotifyCollectionChanged)mauiView.GestureRecognizers)
                .CollectionChanged += OnGestureRecognizersChanged;
        }
#endif
    }

    protected override void DisconnectHandler(TPlatformView platformView)
    {
        MacOSViewShadow.Clear(platformView);
        MacOSViewGeometry.Unregister(platformView, this);
#if !NET11_0_OR_GREATER
        if (VirtualView is Microsoft.Maui.Controls.View mauiView)
        {
            ((System.Collections.Specialized.INotifyCollectionChanged)mauiView.GestureRecognizers)
                .CollectionChanged -= OnGestureRecognizersChanged;
        }
#endif
        base.DisconnectHandler(platformView);
    }

#if !NET11_0_OR_GREATER
    void OnGestureRecognizersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (PlatformView != null)
            SetupGestures(PlatformView);
    }

    void SetupGestures(NSView platformView)
    {
        if (VirtualView is Microsoft.Maui.Controls.View view)
            GestureManager.SetupGestures(platformView, view);
    }
#endif

    public static new void MapShadow(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is NSView platformView)
            MacOSViewShadow.Set(platformView, view.Shadow);
    }

    public static new void MapOpacity(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is NSView platformView)
            platformView.AlphaValue = (nfloat)view.Opacity;
    }

    public static new void MapVisibility(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is NSView platformView)
        {
            var wasHidden = platformView.Hidden;
            platformView.Hidden = view.Visibility != Visibility.Visible;

            // When a view transitions from hidden to visible, AppKit may not
            // trigger layout automatically — invalidate so it gets measured.
            if (wasHidden && !platformView.Hidden)
            {
                platformView.InvalidateIntrinsicContentSize();
                platformView.NeedsLayout = true;

                // Walk up the native view tree to ensure all ancestors re-layout
                var ancestor = platformView.Superview;
                while (ancestor != null)
                {
                    ancestor.NeedsLayout = true;
                    ancestor = ancestor.Superview;
                }

                // Invalidate MAUI measure on the view and all ancestors so the
                // layout engine re-measures the entire chain (e.g. Grid → StackLayout → Button)
                view.InvalidateMeasure();
                if (view is IElement element)
                {
                    var parent = element.Parent;
                    while (parent is IView parentView)
                    {
                        parentView.InvalidateMeasure();
                        parent = (parent as IElement)?.Parent;
                    }
                }
            }
        }
    }

    public static new void MapIsEnabled(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is NSControl control)
            control.Enabled = view.IsEnabled;
    }

    public static new void MapBackground(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is not NSView platformView)
            return;

        platformView.WantsLayer = true;
        if (platformView.Layer == null)
            return;

        // Remove any existing gradient sublayer
        RemoveGradientLayer(platformView);

        switch (view.Background)
        {
            case LinearGradientPaint linear:
                ApplyLinearGradient(platformView, linear);
                break;
            case RadialGradientPaint radial:
                ApplyRadialGradient(platformView, radial);
                break;
            case SolidPaint solidPaint when solidPaint.Color != null:
                platformView.Layer.BackgroundColor = solidPaint.Color.ToPlatformColor().CGColor;
                break;
            default:
                platformView.Layer.BackgroundColor = null;
                break;
        }
    }

    const string GradientLayerName = "MauiGradientLayer";
    // Keep the background below the entire integer ZIndex range after compositor conversion.
    const double BackgroundZPosition = 2d * int.MinValue;

    static void RemoveGradientLayer(NSView view)
    {
        if (view.Layer?.Sublayers != null)
        {
            foreach (var sub in view.Layer.Sublayers)
            {
                if (sub.Name == GradientLayerName)
                {
                    sub.RemoveFromSuperLayer();
                    break;
                }
            }
        }
        view.Layer!.BackgroundColor = null;
    }

    static void ApplyLinearGradient(NSView view, LinearGradientPaint paint)
    {
        var gradient = new CoreAnimation.CAGradientLayer
        {
            Name = GradientLayerName,
            ZPosition = (nfloat)BackgroundZPosition,
            Frame = view.Layer!.Bounds,
            StartPoint = new CGPoint(paint.StartPoint.X, paint.StartPoint.Y),
            EndPoint = new CGPoint(paint.EndPoint.X, paint.EndPoint.Y),
        };
        SetGradientStops(gradient, paint.GradientStops);
        gradient.AutoresizingMask = CoreAnimation.CAAutoresizingMask.WidthSizable
            | CoreAnimation.CAAutoresizingMask.HeightSizable;
        view.Layer.InsertSublayer(gradient, 0);
    }

    static void ApplyRadialGradient(NSView view, RadialGradientPaint paint)
    {
        var gradient = new CoreAnimation.CAGradientLayer
        {
            Name = GradientLayerName,
            ZPosition = (nfloat)BackgroundZPosition,
            Frame = view.Layer!.Bounds,
            LayerType = CAGradientLayerType.Radial,
            StartPoint = new CGPoint(paint.Center.X, paint.Center.Y),
            EndPoint = new CGPoint(paint.Center.X + paint.Radius, paint.Center.Y + paint.Radius),
        };
        SetGradientStops(gradient, paint.GradientStops);
        gradient.AutoresizingMask = CoreAnimation.CAAutoresizingMask.WidthSizable
            | CoreAnimation.CAAutoresizingMask.HeightSizable;
        view.Layer.InsertSublayer(gradient, 0);
    }

    static void SetGradientStops(CoreAnimation.CAGradientLayer gradient, PaintGradientStop[]? stops)
    {
        if (stops == null || stops.Length == 0)
            return;

        var colors = new CGColor[stops.Length];
        var locations = new Foundation.NSNumber[stops.Length];
        for (int i = 0; i < stops.Length; i++)
        {
            colors[i] = stops[i].Color.ToPlatformColor().CGColor;
            locations[i] = new Foundation.NSNumber(stops[i].Offset);
        }
        gradient.Colors = colors;
        gradient.Locations = locations;
    }

    public static new void MapFlowDirection(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is NSView platformView)
        {
            platformView.UserInterfaceLayoutDirection = MacOSViewGeometry.IsRightToLeft(view)
                ? NSUserInterfaceLayoutDirection.RightToLeft
                : NSUserInterfaceLayoutDirection.LeftToRight;
            if (view is ILayout or IContentView or IBorderView)
                MacOSViewMappings.InvalidateNativeLayout(platformView);
        }
    }

    public static new void MapAutomationId(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is NSView platformView)
            platformView.AccessibilityIdentifier = view.AutomationId;
    }

    public static new void MapSemantics(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is not NSView platformView)
            return;

        var semantics = view.Semantics;
        if (semantics == null)
            return;

        if (!string.IsNullOrEmpty(semantics.Description))
            platformView.AccessibilityLabel = semantics.Description;

        if (!string.IsNullOrEmpty(semantics.Hint))
            platformView.AccessibilityHelp = semantics.Hint;

        if (semantics.HeadingLevel != SemanticHeadingLevel.None)
        {
            // Mark as heading for VoiceOver
            platformView.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        }
    }

    public static new void MapClip(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is not NSView platformView)
            return;

        platformView.WantsLayer = true;
        if (platformView.Layer == null)
            return;

        if (view.Clip == null)
        {
            platformView.Layer.Mask = null;
            MacOSViewShadow.UpdateClip(platformView);
            return;
        }

        var bounds = platformView.Bounds;
        var pathF = view.Clip.PathForBounds(new Rect(0, 0, bounds.Width, bounds.Height));
        if (pathF == null)
        {
            platformView.Layer.Mask = null;
            MacOSViewShadow.UpdateClip(platformView);
            return;
        }

        var maskLayer = new CAShapeLayer();
        maskLayer.Frame = platformView.Bounds;
        maskLayer.Path = PathFToCGPath(pathF);
        platformView.Layer.Mask = maskLayer;
        MacOSViewShadow.UpdateClip(platformView);
    }

    public static void MapTransform(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is not NSView platformView)
            return;

        platformView.WantsLayer = true;
        if (platformView.Layer == null)
            return;

        var externalFrame = HasExternalFrame(platformView);
        if (!externalFrame && handler is IMacOSViewTransformHandler macOSHandler && macOSHandler.UpdateGeometry(platformView, view))
            return;

        ApplyLayerTransform(platformView, view, externalFrame);
    }

    static void ApplyLayerTransform(NSView platformView, IView view, bool externalFrame)
    {
        if (platformView.Layer is not { } layer)
            return;

        // Adjust position when changing anchorPoint to prevent frame from shifting.
        // AppKit flipped views default anchorPoint to (0,0), not (0.5,0.5) like iOS.
        var newAnchor = new CGPoint(view.AnchorX, view.AnchorY);
        var oldAnchor = layer.AnchorPoint;
        if (oldAnchor != newAnchor)
        {
            var bounds = externalFrame ? layer.Bounds : platformView.Frame;
            layer.Position = new CGPoint(
                layer.Position.X + (newAnchor.X - oldAnchor.X) * bounds.Width,
                layer.Position.Y + (newAnchor.Y - oldAnchor.Y) * bounds.Height);
            layer.AnchorPoint = newAnchor;
        }

        var transform = CATransform3D.Identity;

        var scaleX = view.ScaleX * view.Scale;
        var scaleY = view.ScaleY * view.Scale;
        if (scaleX != 1 || scaleY != 1)
            transform = transform.Scale((nfloat)scaleX, (nfloat)scaleY, 1);

        if (view.Rotation != 0)
            transform = transform.Rotate((nfloat)(view.Rotation * Math.PI / 180.0), 0, 0, 1);
        if (view.RotationX != 0)
            transform = transform.Rotate((nfloat)(view.RotationX * Math.PI / 180.0), 1, 0, 0);
        if (view.RotationY != 0)
            transform = transform.Rotate((nfloat)(view.RotationY * Math.PI / 180.0), 0, 1, 0);

        if (externalFrame)
        {
            if (view.TranslationX != 0 || view.TranslationY != 0)
                transform = transform.Translate((nfloat)view.TranslationX, (nfloat)view.TranslationY, 0);
        }
        if (!layer.Transform.Equals(transform))
            layer.Transform = transform;
    }

    public static void MapTranslation(IViewHandler handler, IView view)
    {
        MapTransform(handler, view);
    }

    public static new void MapInputTransparent(IViewHandler handler, IView view)
    {
        // When InputTransparent is true, the view should not receive any hit-testing events.
        // On macOS, we can achieve this by overriding HitTest in a custom NSView subclass,
        // but for native controls, we disable user interaction via alphaValue trick or
        // by simply marking the control as not a mouse target.
        // The simplest approach: use the AccessibilityElement flag to skip hit testing.
        // More robust: NSView doesn't have a direct "user interaction enabled" property.
        // We rely on the container view's HitTest override to skip InputTransparent children.
    }

    public static new void MapToolTip(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is NSView platformView && view is Microsoft.Maui.Controls.View mauiView)
        {
            var tooltip = Microsoft.Maui.Controls.ToolTipProperties.GetText(mauiView);
            platformView.ToolTip = tooltip?.ToString() ?? string.Empty;
        }
    }

    public static void MapZIndex(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is NSView platformView)
        {
            platformView.WantsLayer = true;
            if (platformView.Layer != null)
                platformView.Layer.ZPosition = view.ZIndex;
        }
    }

    public static new void MapContextFlyout(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is not NSView platformView || view is not Microsoft.Maui.Controls.View mauiView)
            return;

        var flyout = Microsoft.Maui.Controls.FlyoutBase.GetContextFlyout(mauiView);
        if (flyout is Microsoft.Maui.Controls.MenuFlyout menuFlyout)
        {
            var menu = new NSMenu();
            foreach (var item in menuFlyout)
            {
                if (item is Microsoft.Maui.Controls.MenuFlyoutItem menuItem)
                {
                    var nsItem = new NSMenuItem(menuItem.Text ?? string.Empty, (s, e) =>
                    {
                        menuItem.Command?.Execute(menuItem.CommandParameter);
                    });
                    nsItem.Enabled = menuItem.IsEnabled;
                    menu.AddItem(nsItem);
                }
                else if (item is Microsoft.Maui.Controls.MenuFlyoutSeparator)
                {
                    menu.AddItem(NSMenuItem.SeparatorItem);
                }
            }
            platformView.Menu = menu;
        }
        else
        {
            platformView.Menu = null;
        }
    }

    internal static new void MapFocus(IViewHandler handler, IView view, object? args)
    {
        if (args is not FocusRequest request)
            return;

        var platformView = handler.PlatformView as NSView;
        if (platformView == null)
        {
            request.TrySetResult(false);
            return;
        }

        var window = platformView.Window;
        if (window == null)
        {
            request.TrySetResult(false);
            return;
        }

        // EditorNSView wraps an NSTextView inside an NSScrollView —
        // focus must go to the inner TextView for keyboard input
        if (platformView is EditorNSView editorView)
            platformView = editorView.TextView;

        var result = window.MakeFirstResponder(platformView);
        request.TrySetResult(result);
    }

    internal static new void MapUnfocus(IViewHandler handler, IView view, object? args)
    {
        // Resign only if this view actually holds focus; the window then becomes first responder and
        // MacOSFocusTracker clears IsFocused.
        if (handler.PlatformView is NSView { Window: { } window } && MacOSFocusTracker.OwnsFirstResponder(window, view))
            window.MakeFirstResponder(null);
    }

    public override void PlatformArrange(Rect rect)
    {
        var platformView = PlatformView;
        if (platformView == null)
            return;

        MacOSViewShadow.EnsureAttached(platformView);

        // Auto Layout and modal owners must retain their resolved native frames.
        if (HasExternalFrame(platformView))
            return;

        SetFrame(platformView, VirtualView, rect);
    }

    void SetFrame(NSView platformView, IView view, Rect rect)
    {
        _mirrorLayoutFrame = !MacOSViewGeometry.IsPhysicalFrame(platformView);
        _untransformedFrame = new CGRect(
            Sanitize(rect.X), Sanitize(rect.Y),
            Math.Max(0, Sanitize(rect.Width)), Math.Max(0, Sanitize(rect.Height)));
        // SetFrame has a fresh logical frame even before the first mapped transform.
        _lastTransformedFrame ??= platformView.Frame;
        MapTransform(this, view);
    }

    static bool HasExternalFrame(NSView view) =>
        !view.TranslatesAutoresizingMaskIntoConstraints ||
        view is MacOSContainerView { ExternalFrameManagement: true };

    bool UpdateGeometry(NSView platformView, IView view)
    {
        if (_lastTransformedFrame is null)
            _untransformedFrame = platformView.Frame;

        var frame = _mirrorLayoutFrame
            ? platformView.AdjustForFlowDirection(view, _untransformedFrame)
            : _untransformedFrame;
        var scaleX = view.Scale * view.ScaleX;
        var scaleY = view.Scale * view.ScaleY;
        // Retain layer-only behavior for collapsed/mirrored transforms.
        var nativeScaleX = double.IsFinite(scaleX) && scaleX > 0 ? scaleX : 1;
        var nativeScaleY = double.IsFinite(scaleY) && scaleY > 0 ? scaleY : 1;
        var useLayerTransform = !double.IsFinite(scaleX) || scaleX <= 0 || !double.IsFinite(scaleY) || scaleY <= 0 ||
            view.RotationX != 0 || view.RotationY != 0;
        var flipped = platformView.Superview?.IsFlipped ?? true;
        var rotation = useLayerTransform || frame.IsEmpty ? 0 :
            (nfloat)(flipped ? Sanitize(view.Rotation) : -Sanitize(view.Rotation));
        var anchor = new CGPoint(view.AnchorX, view.AnchorY);
        var transformed = new CGRect(
            Sanitize(frame.X + view.TranslationX + view.AnchorX * frame.Width * (1 - nativeScaleX)),
            Sanitize(frame.Y + view.TranslationY + view.AnchorY * frame.Height * (1 - nativeScaleY)),
            Math.Max(0, Sanitize(frame.Width * nativeScaleX)),
            Math.Max(0, Sanitize(frame.Height * nativeScaleY)));
        var bounds = new CGRect(platformView.Bounds.X, platformView.Bounds.Y, frame.Width, frame.Height);
        if (platformView.Frame != _lastTransformedFrame || transformed != _lastTargetFrame ||
            platformView.Bounds != bounds || rotation != _lastRotation || (rotation != 0 && anchor != _lastAnchor) ||
            (_usesLayerTransform && !useLayerTransform))
        {
            // AppKit must know the scale to make newly visible descendants drawable.
            var autoresizes = platformView.AutoresizesSubviews;
            var oldSize = platformView.Bounds.Size;
            platformView.AutoresizesSubviews = false;
            try
            {
                if (_usesLayerTransform && platformView.Layer is { } layer)
                    layer.Transform = CATransform3D.Identity;
                if (platformView.FrameRotation != 0)
                    platformView.FrameRotation = 0;

                // Autoresizing stays suspended for the scaled frame so a transform never resizes
                // native children, but a change in the logical size still has to reach them -
                // WKWebView, for one, sizes its content view this way and otherwise renders into a
                // zero-sized view. AppKit autoresizes against the frame, so replay the logical
                // change unscaled first, then apply the scaled geometry.
                if (autoresizes && oldSize != bounds.Size)
                {
                    platformView.Frame = new CGRect(platformView.Frame.Location, oldSize);
                    platformView.Bounds = new CGRect(platformView.Bounds.Location, oldSize);
                    platformView.AutoresizesSubviews = true;
                    platformView.SetFrameSize(bounds.Size);
                    platformView.AutoresizesSubviews = false;
                }

                platformView.Frame = transformed;
                platformView.Bounds = bounds;

                if (rotation != 0)
                {
                    // Let AppKit account for the scaled bounds and flipped coordinate systems,
                    // then translate the frame so the requested anchor does not move.
                    var localAnchor = new CGPoint(
                        bounds.X + Sanitize(anchor.X * bounds.Width),
                        bounds.Y + Sanitize((platformView.IsFlipped ? anchor.Y : 1 - anchor.Y) * bounds.Height));
                    var parent = platformView.Superview;
                    var before = platformView.ConvertPointToView(localAnchor, parent);
                    platformView.FrameCenterRotation = rotation;
                    var after = platformView.ConvertPointToView(localAnchor, parent);
                    platformView.SetFrameOrigin(new CGPoint(
                        platformView.Frame.X + before.X - after.X,
                        platformView.Frame.Y + before.Y - after.Y));
                }

                if (view.Clip is not null && oldSize != bounds.Size)
                    UpdateValue(nameof(IView.Clip));
            }
            finally
            {
                platformView.AutoresizesSubviews = autoresizes;
            }
        }
        _lastTransformedFrame = platformView.Frame;
        _lastTargetFrame = transformed;
        _lastRotation = rotation;
        _lastAnchor = anchor;
        _usesLayerTransform = useLayerTransform;
        return !useLayerTransform;
    }

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        var platformView = PlatformView;
        if (platformView == null)
            return Size.Zero;

        // Sanitize constraints
        if (double.IsNaN(widthConstraint))
            widthConstraint = double.PositiveInfinity;
        if (double.IsNaN(heightConstraint))
            heightConstraint = double.PositiveInfinity;

        var widthConstrained = !double.IsPositiveInfinity(widthConstraint);
        var heightConstrained = !double.IsPositiveInfinity(heightConstraint);

        CGSize sizeThatFits;

        // MacOSContainerView has a custom SizeThatFits method
        // Use infinity (not nfloat.MaxValue) for unconstrained dimensions so
        // MAUI layout engines (especially FlexLayout) treat them as truly
        // unconstrained rather than as a huge finite space.
        if (platformView is MacOSContainerView containerView)
        {
            var minWidth = VirtualView.MinimumWidth;
            var maxWidth = VirtualView.MaximumWidth;
            var minHeight = VirtualView.MinimumHeight;
            var maxHeight = VirtualView.MaximumHeight;
            var hasWidthRequest = IsExplicit(VirtualView.Width);
            var hasHeightRequest = IsExplicit(VirtualView.Height);
            var measureWidth = ClampContainerSize(hasWidthRequest ? VirtualView.Width : widthConstraint, minWidth, maxWidth);
            var measureHeight = ClampContainerSize(hasHeightRequest ? VirtualView.Height : heightConstraint, minHeight, maxHeight);
            sizeThatFits = containerView.SizeThatFits(new CGSize(measureWidth, measureHeight));

            return new Size(
                hasWidthRequest ? measureWidth : ClampContainerSize(Math.Min(sizeThatFits.Width, measureWidth), minWidth, maxWidth),
                hasHeightRequest ? measureHeight : ClampContainerSize(Math.Min(sizeThatFits.Height, measureHeight), minHeight, maxHeight));
        }
        else if (platformView is BorderNSView borderView)
        {
            sizeThatFits = borderView.SizeThatFits(
                new CGSize(
                    widthConstrained ? widthConstraint : (nfloat)double.PositiveInfinity,
                    heightConstrained ? heightConstraint : (nfloat)double.PositiveInfinity));
        }
        else
        {
            // For native AppKit controls, try IntrinsicContentSize first, then FittingSize
            var intrinsic = platformView.IntrinsicContentSize;
            if (intrinsic.Width >= 0 && intrinsic.Height >= 0)
            {
                sizeThatFits = intrinsic;
            }
            else
            {
                sizeThatFits = platformView.FittingSize;
            }
        }

        var width = IsExplicit(VirtualView.Width) ? VirtualView.Width :
                    widthConstrained ? Math.Min((double)sizeThatFits.Width, widthConstraint) :
                    (double)sizeThatFits.Width;

        var height = IsExplicit(VirtualView.Height) ? VirtualView.Height :
                     heightConstrained ? Math.Min((double)sizeThatFits.Height, heightConstraint) :
                     (double)sizeThatFits.Height;

        var minimumWidth = VirtualView.MinimumWidth;
        var minimumHeight = VirtualView.MinimumHeight;
        var maximumWidth = VirtualView.MaximumWidth;
        var maximumHeight = VirtualView.MaximumHeight;

        var finalWidth = Math.Max(IsExplicit(minimumWidth) ? minimumWidth : 0, width);
        var finalHeight = Math.Max(IsExplicit(minimumHeight) ? minimumHeight : 0, height);

        if (IsExplicit(maximumWidth))
            finalWidth = Math.Min(finalWidth, maximumWidth);
        if (IsExplicit(maximumHeight))
            finalHeight = Math.Min(finalHeight, maximumHeight);

        return new Size(finalWidth, finalHeight);
    }

    static double ClampContainerSize(double size, double minimum, double maximum)
    {
        if (IsExplicit(maximum))
            size = Math.Min(size, maximum);
        return Math.Max(IsExplicit(minimum) ? minimum : 0, size);
    }

    static bool IsExplicit(double value)
    {
        return !double.IsNaN(value) && value >= 0;
    }

    static double Sanitize(double value)
    {
        if (double.IsNaN(value) || double.IsNegativeInfinity(value))
            return 0;
        if (double.IsPositiveInfinity(value))
            return 0;
        return value;
    }

    static CGPath PathFToCGPath(PathF pathF)
    {
        var cgPath = new CGPath();
        var points = pathF.Points?.ToArray();
        var segments = pathF.SegmentTypes?.ToArray();
        if (points is null || segments is null)
            return cgPath;

        int index = 0;
        foreach (var op in segments)
        {
            switch (op)
            {
                case PathOperation.Move:
                    if (index < points.Length) { cgPath.MoveToPoint(points[index].X, points[index].Y); index++; }
                    break;
                case PathOperation.Line:
                    if (index < points.Length) { cgPath.AddLineToPoint(points[index].X, points[index].Y); index++; }
                    break;
                case PathOperation.Quad:
                    if (index + 1 < points.Length) { cgPath.AddQuadCurveToPoint(points[index].X, points[index].Y, points[index + 1].X, points[index + 1].Y); index += 2; }
                    break;
                case PathOperation.Cubic:
                    if (index + 2 < points.Length) { cgPath.AddCurveToPoint(points[index].X, points[index].Y, points[index + 1].X, points[index + 1].Y, points[index + 2].X, points[index + 2].Y); index += 3; }
                    break;
                case PathOperation.Close:
                    cgPath.CloseSubpath();
                    break;
            }
        }
        return cgPath;
    }
}
