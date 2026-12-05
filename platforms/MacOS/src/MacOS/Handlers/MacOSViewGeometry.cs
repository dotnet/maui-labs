using AppKit;
using CoreGraphics;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.MacOS.Platform;
using System.Runtime.CompilerServices;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

internal static class MacOSViewGeometry
{
    static readonly ConditionalWeakTable<NSView, WeakReference<IViewHandler>> Handlers = new();

    [ThreadStatic]
    static NSView? _physicalFrameView;

    internal static bool IsPhysicalFrame(NSView view) => _physicalFrameView == view;

    internal static void Register(NSView view, IViewHandler handler)
    {
        Handlers.Remove(view);
        Handlers.Add(view, new(handler));
    }

    internal static void Unregister(NSView view, IViewHandler handler)
    {
        if (Handlers.TryGetValue(view, out var reference) &&
            reference.TryGetTarget(out var current) && current == handler)
            Handlers.Remove(view);
    }

    internal static bool TryGetHandler(NSView view, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IViewHandler? handler)
    {
        handler = null;
        return Handlers.TryGetValue(view, out var reference) && reference.TryGetTarget(out handler);
    }

    internal static bool IsRightToLeft(IView view) =>
        view is IVisualElementController controller
            ? controller.EffectiveFlowDirection.HasFlag(EffectiveFlowDirection.RightToLeft)
            : view.FlowDirection == FlowDirection.RightToLeft;

    internal static CGRect AdjustForFlowDirection(this NSView view, IView virtualView, CGRect frame)
    {
        if (view.Superview is { } parent &&
            (virtualView as IElement)?.Parent is IView parentView &&
            parentView is not (ISwipeView or IScrollView) &&
            parentView is ILayout or IContentView or IBorderView &&
            IsRightToLeft(parentView))
        {
            // MAUI's layout managers supply LTR frames even when the child explicitly requests LTR in an RTL parent.
            frame.X = parent.Bounds.Width - frame.GetMaxX();
        }

        return frame;
    }

    // Native layout owners supply physical frames, but still need handler overrides and view transforms.
    internal static void SetLayoutFrame(this NSView view, CGRect frame)
    {
        if (view is not MacOSContainerView { ExternalFrameManagement: true } &&
            TryGetHandler(view, out var handler))
        {
            var previous = _physicalFrameView;
            _physicalFrameView = view;
            try
            {
                handler.PlatformArrange(new Rect(frame.X, frame.Y, frame.Width, frame.Height));
            }
            finally
            {
                _physicalFrameView = previous;
            }
        }
        else
            view.Frame = frame;
    }
}
