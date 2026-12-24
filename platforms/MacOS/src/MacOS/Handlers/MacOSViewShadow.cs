using System.Runtime.CompilerServices;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

internal sealed class MacOSViewShadow(NSView view) : IDisposable
{
    static readonly ConditionalWeakTable<NSView, MacOSViewShadow> States = new();
    const string BoundsMaskName = "MauiShadowBoundsClip";
    static readonly string[] PlacementKeys = ["superview", "window", "layer"];
    static readonly string[] GeometryKeys = ["bounds", "position", "anchorPoint", "transform", "zPosition", "opacity", "hidden", "cornerRadius"];
    readonly NSView _view = view;
    // The handler that last mapped this view's shadow. A handler whose view was taken over must not clear it.
    WeakReference<IViewHandler>? _owner;
    ShadowObserver? _placementObserver;
    ShadowObserver? _geometryObserver;
    IShadow? _shadow;
    CALayer? _caster;
    CALayer? _backingLayer;
    bool _clipsBounds;
    bool _queued;

    internal static void SetBoundsClip(NSView view, bool clips)
    {
        if (view.Layer is not { } layer)
            return;

        layer.MasksToBounds = clips;
        if (!States.TryGetValue(view, out var state) && !clips)
            return;

        state ??= States.GetValue(view, static view => new(view));
        state._clipsBounds = clips;
        if (state._shadow is not null)
            state.Apply();
        else if (!clips)
            States.Remove(view);
    }

    internal static void Set(NSView view, IShadow? shadow, IViewHandler owner)
    {
        if (IsTakenOver(view, owner))
            return;

        if (shadow is null)
        {
            if (States.TryGetValue(view, out var existing))
            {
                existing._owner = new(owner);
                existing.Dispose();
                if (!existing._clipsBounds)
                    States.Remove(view);
            }
            return;
        }

        view.WantsLayer = true;
        var state = States.GetValue(view, static view => new(view)
        {
            _clipsBounds = view.Layer?.MasksToBounds == true,
        });
        state._owner = new(owner);
        state._shadow = shadow;
        state.Apply();
    }

    internal static void Clear(NSView view, IViewHandler owner)
    {
        if (States.TryGetValue(view, out var state) && !IsOwnedByOther(state, owner))
        {
            States.Remove(view);
            state.Dispose();
        }
    }

    // A handler whose native view another AppKit view handler has connected to since must not change its shadow.
    // A plain ViewHandler using the shared mapper doesn't register on connect, so its writes are always accepted.
    static bool IsTakenOver(NSView view, IViewHandler handler) =>
        handler is IMacOSViewTransformHandler && MacOSViewGeometry.TryGetHandler(view, out var connected) && connected != handler;

    // Only the handler that last mapped the shadow clears it on disconnect.
    static bool IsOwnedByOther(MacOSViewShadow state, IViewHandler handler) =>
        state._owner is { } owner && owner.TryGetTarget(out var current) && current != handler;

    internal static void UpdateClip(NSView view)
    {
        if (States.TryGetValue(view, out var state))
            state.Apply();
    }

    internal static void EnsureAttached(NSView view)
    {
        if (States.TryGetValue(view, out var state) && state._caster is not null)
            state.Attach();
    }

    internal static void EnsureChildrenAttached(NSView parent)
    {
        foreach (var child in parent.Subviews)
            EnsureAttached(child);
    }

    void Apply()
    {
        if (_shadow is not { } shadow || _view.Layer is not { } layer)
            return;

        var color = (shadow.Paint as SolidPaint)?.Color ?? Colors.Black;
        using var nativeColor = NSColor.FromSrgb(color.Red, color.Green, color.Blue, color.Alpha * shadow.Opacity);
        // The flip is intentional despite NSShadow's "positive height is up": AppKit applies the offset in the view's
        // own coordinates, so a flipped view needs a positive height (covered by window-view's shadow-direction case).
        var offset = new CGSize(shadow.Offset.X, _view.IsFlipped ? shadow.Offset.Y : -shadow.Offset.Y);
        if (!_clipsBounds && layer.Mask is CAShapeLayer { Name: BoundsMaskName })
            layer.Mask = null;

        if (layer.Mask is null && !_clipsBounds)
        {
            RemoveCaster();
            // AppKit owns the ordinary backing-layer shadow.
            using var nativeShadow = new NSShadow
            {
                ShadowColor = nativeColor,
                ShadowBlurRadius = shadow.Radius,
                ShadowOffset = offset,
            };
            _view.Shadow = nativeShadow;
            return;
        }

        if (_view.Shadow is not null)
            _view.Shadow = null;

        // Keep AppKit's view hierarchy and clip intact. Only the independent shadow path
        // lives outside the clipped layer, so it never draws a duplicate fill or intercepts input.
        if (_caster is null)
        {
            _caster = new CALayer { Name = "MauiClippedShadow" };
            _placementObserver = new(this, _view, placement: true, PlacementKeys);
        }

        _caster.ShadowColor = nativeColor.CGColor;
        _caster.ShadowOpacity = 1;
        _caster.ShadowRadius = shadow.Radius;
        _caster.ShadowOffset = offset;
        Attach();
    }

    void PlacementChanged()
    {
        Attach();
    }

    void QueueAttach()
    {
        if (_queued)
            return;

        _queued = true;
        // AppKit builds the backing-layer hierarchy after notifying about the new superview/window.
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _queued = false;
            Attach(queueIfUnattached: false);
        });
    }

    void Attach(bool queueIfUnattached = true)
    {
        if (_caster is not { } caster || _view.Layer is not { } layer)
            return;

        if (_view.Superview is null)
        {
            StopTrackingLayer();
            return;
        }

        if (layer != _backingLayer)
        {
            _geometryObserver?.Dispose();
            _backingLayer = layer;
            _geometryObserver = new(this, layer, placement: false, GeometryKeys);
        }

        var ownerLayer = _view.Superview.Layer;
        var parent = layer.SuperLayer;
        if (parent is not null && (ownerLayer is null || IsWithin(parent, ownerLayer)))
        {
            if (caster.SuperLayer != parent)
                parent.InsertSublayerBelow(caster, layer);
        }
        else if (parent is null && ownerLayer is not null)
        {
            // DidAddSubview may precede AppKit inserting the child's backing layer.
            // Attach now; the arrange/layout hooks reconcile AppKit's final layer hierarchy.
            if (caster.SuperLayer != ownerLayer)
                ownerLayer.AddSublayer(caster);
            if (queueIfUnattached)
                QueueAttach();
        }
        else
        {
            caster.RemoveFromSuperLayer();
            if (queueIfUnattached)
                QueueAttach();
        }

        UpdateGeometry();
    }

    static bool IsWithin(CALayer layer, CALayer owner)
    {
        for (CALayer? current = layer; current is not null; current = current.SuperLayer)
        {
            if (current == owner)
                return true;
        }
        return false;
    }

    void UpdateGeometry()
    {
        if (_caster is not { } caster || _backingLayer is not { } layer)
            return;

        CATransaction.Begin();
        CATransaction.DisableActions = true;
        try
        {
            caster.Bounds = layer.Bounds;
            caster.Position = layer.Position;
            caster.AnchorPoint = layer.AnchorPoint;
            caster.Transform = layer.Transform;
            caster.ZPosition = layer.ZPosition;
            caster.Opacity = layer.Opacity;
            caster.Hidden = layer.Hidden;
            caster.GeometryFlipped = layer.GeometryFlipped;
            // AppKit can reset masksToBounds; keep an explicit rectangle mask on the clipped content.
            if (_clipsBounds && layer.Mask is null)
                layer.Mask = new CAShapeLayer { Name = BoundsMaskName };
            using var rectangle = layer.Mask is not CAShapeLayer || layer.Mask.Name == BoundsMaskName
                ? CGPath.FromRect(layer.Bounds) : null;
            var radius = layer.Mask is CAShapeLayer { Name: BoundsMaskName }
                ? (nfloat)Math.Min((double)layer.CornerRadius,
                    Math.Min((double)layer.Bounds.Width, (double)layer.Bounds.Height) / 2)
                : 0;
            using var rounded = radius > 0 ? CGPath.FromRoundedRect(layer.Bounds, radius, radius) : null;
            if (layer.Mask is CAShapeLayer { Name: BoundsMaskName } boundsMask)
            {
                boundsMask.Frame = layer.Bounds;
                boundsMask.Path = rounded ?? rectangle;
                caster.ShadowPath = rounded ?? rectangle;
            }
            else
                caster.ShadowPath = (layer.Mask as CAShapeLayer)?.Path ?? rectangle;
        }
        finally
        {
            CATransaction.Commit();
        }
    }

    void RemoveCaster()
    {
        StopTrackingLayer();
        _placementObserver?.Dispose();
        _placementObserver = null;
        _caster?.Dispose();
        _caster = null;
    }

    void StopTrackingLayer()
    {
        _geometryObserver?.Dispose();
        _geometryObserver = null;
        _backingLayer = null;
        _caster?.RemoveFromSuperLayer();
    }

    sealed class ShadowObserver : NSObject
    {
        readonly WeakReference<MacOSViewShadow> _state;
        readonly WeakReference<NSObject> _source;
        readonly bool _placement;
        readonly NSString[] _keys;
        bool _observing;

        public ShadowObserver(MacOSViewShadow state, NSObject source, bool placement, string[] keys)
        {
            _state = new(state);
            _source = new(source);
            _placement = placement;
            _keys = keys.Select(key => new NSString(key)).ToArray();
            foreach (var key in _keys)
                source.AddObserver(this, key, NSKeyValueObservingOptions.New, IntPtr.Zero);
            _observing = true;
        }

        public override void ObserveValue(NSString keyPath, NSObject ofObject, NSDictionary change, IntPtr context)
        {
            if (!_state.TryGetTarget(out var state))
                return;

            if (_placement)
                state.PlacementChanged();
            else
                state.UpdateGeometry();
        }

        // Registrations are removed only on an explicit Dispose: AppKit objects are main-thread-only and the source
        // may already be finalized. MacOSViewShadow disposes the layer observer when the view leaves its superview,
        // and both observers when the shadow is cleared, the handler disconnects, or the view stops clipping and
        // returns to AppKit's own shadow. Otherwise its ConditionalWeakTable entry keeps them alive for as long as
        // the view's managed wrapper, which a connected handler holds.
        protected override void Dispose(bool disposing)
        {
            if (disposing && _observing)
            {
                _observing = false;
                foreach (var key in _keys)
                {
                    if (_source.TryGetTarget(out var source) && source.Handle != IntPtr.Zero)
                        source.RemoveObserver(this, key);
                    key.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }

    public void Dispose()
    {
        _shadow = null;
        RemoveCaster();
        if (_view.Shadow is not null)
            _view.Shadow = null;
        if (_view.Layer is { } layer && _clipsBounds)
        {
            if (layer.Mask is CAShapeLayer { Name: BoundsMaskName })
                layer.Mask = null;
            layer.MasksToBounds = true;
        }
    }
}
