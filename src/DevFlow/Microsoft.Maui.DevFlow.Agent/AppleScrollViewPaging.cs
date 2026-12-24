#if IOS || MACCATALYST
using System.Runtime.InteropServices;
using CoreGraphics;
using ObjCRuntime;
using UIKit;

namespace Microsoft.Maui.DevFlow.Agent;

/// <summary>
/// Pages a <see cref="UIScrollView"/> with <c>PagingEnabled</c> the way a finger drag does.
/// A scroll view's built-in pan cannot be driven from outside (it tracks touches itself), and a
/// programmatic <c>setContentOffset:animated:</c> ends in <c>scrollViewDidEndScrollingAnimation:</c>,
/// which paging controls treat as their own request rather than a page change. So the drag is
/// replayed through the delegate's public user-drag sequence instead: <c>willBeginDragging</c>,
/// the offset following the finger (each step raising <c>scrollViewDidScroll:</c>),
/// <c>willEndDragging:withVelocity:targetContentOffset:</c> (which may retarget),
/// <c>didEndDragging:willDecelerate:</c>, and — when the release leaves somewhere to settle —
/// <c>willBeginDecelerating</c>, the settle onto the page and <c>didEndDecelerating</c>.
/// <c>isDragging</c> and <c>isDecelerating</c> stay false throughout; UIKit does not let them be set.
/// </summary>
internal static class AppleScrollViewPaging
{
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendObject(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendObjectBool(
        IntPtr receiver, IntPtr selector, IntPtr argument, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendWillEndDragging(
        IntPtr receiver, IntPtr selector, IntPtr scrollView, CGPoint velocity, ref CGPoint targetContentOffset);

    // A release faster than this (points per millisecond, the unit UIKit documents for
    // scrollViewWillEndDragging:withVelocity:targetContentOffset:) carries on to the next page
    // even when less than half of one was dragged.
    private const double FlickVelocity = 0.3;
    private const int SettleDurationMs = 250;
    private const int SettleSteps = 12;

    /// <summary>
    /// Drags <paramref name="pager"/>'s content with a finger moving by
    /// (<paramref name="deltaX"/>, <paramref name="deltaY"/>), releases, and lets it settle on a
    /// page. Moved is false when the drag could not change the page, for instance at the last page.
    /// </summary>
    internal static async Task<(bool Moved, string Message)> DragAsync(
        UIScrollView pager, double deltaX, double deltaY, int durationMs, int steps)
    {
        var name = pager.GetType().Name;
        var start = pager.ContentOffset;
        var bounds = pager.Bounds.Size;
        var insets = pager.AdjustedContentInset;
        var minX = -(double)insets.Left;
        var minY = -(double)insets.Top;
        var maxX = Math.Max(minX, (double)(pager.ContentSize.Width + insets.Right - bounds.Width));
        var maxY = Math.Max(minY, (double)(pager.ContentSize.Height + insets.Bottom - bounds.Height));

        // Only the axes the pager actually scrolls follow the finger.
        var moveX = maxX - minX > 0.5 ? -deltaX : 0;
        var moveY = maxY - minY > 0.5 ? -deltaY : 0;
        var startX = (double)start.X;
        var startY = (double)start.Y;
        var releaseX = Math.Clamp(startX + moveX, minX, maxX);
        var releaseY = Math.Clamp(startY + moveY, minY, maxY);
        var duration = Math.Max(1, durationMs);
        var velocity = new CGPoint(moveX / duration, moveY / duration);

        // An axis the finger could not move (not dragged, or already at its edge) stays where it was.
        var targetX = Math.Abs(releaseX - startX) < 0.5
            ? startX
            : PageTarget(releaseX, (double)velocity.X, (double)bounds.Width, minX, maxX);
        var targetY = Math.Abs(releaseY - startY) < 0.5
            ? startY
            : PageTarget(releaseY, (double)velocity.Y, (double)bounds.Height, minY, maxY);
        if (Math.Abs(targetX - startX) < 0.5 && Math.Abs(targetY - startY) < 0.5
            && Math.Abs(releaseX - startX) < 0.5 && Math.Abs(releaseY - startY) < 0.5)
            return (false,
                $"{name} is a paging UIScrollView already at its last page in that direction "
                + $"(offset {startX:0.#}, {startY:0.#}); a finger drag there would not page it");

        var scrollDelegate = pager.WeakDelegate;
        Send(scrollDelegate, "scrollViewWillBeginDragging:", pager);

        steps = Math.Max(1, steps);
        var stepDelay = durationMs > 0 ? Math.Max(1, durationMs / steps) : 0;
        for (var i = 1; i <= steps; i++)
        {
            var t = (double)i / steps;
            pager.ContentOffset = new CGPoint(
                startX + (releaseX - startX) * t,
                startY + (releaseY - startY) * t);
            if (stepDelay > 0)
                await Task.Delay(stepDelay);
        }

        var target = new CGPoint(targetX, targetY);
        if (scrollDelegate != null
            && scrollDelegate.RespondsToSelector(new Selector("scrollViewWillEndDragging:withVelocity:targetContentOffset:")))
        {
            SendWillEndDragging(
                scrollDelegate.Handle,
                Selector.GetHandle("scrollViewWillEndDragging:withVelocity:targetContentOffset:"),
                pager.Handle,
                velocity,
                ref target);

            // A delegate may retarget anywhere; settle only within the scrollable range, as UIKit does.
            target = new CGPoint(
                Bounded((double)target.X, targetX, minX, maxX),
                Bounded((double)target.Y, targetY, minY, maxY));
        }

        var released = pager.ContentOffset;
        var decelerate = Math.Abs((double)(target.X - released.X)) > 0.5
            || Math.Abs((double)(target.Y - released.Y)) > 0.5;

        // Released on the page itself: land exactly on it, as UIKit does, before reporting the end.
        if (!decelerate && (target.X != released.X || target.Y != released.Y))
            pager.ContentOffset = target;
        if (scrollDelegate != null
            && scrollDelegate.RespondsToSelector(new Selector("scrollViewDidEndDragging:willDecelerate:")))
        {
            SendObjectBool(
                scrollDelegate.Handle,
                Selector.GetHandle("scrollViewDidEndDragging:willDecelerate:"),
                pager.Handle,
                decelerate);
        }

        if (decelerate)
        {
            Send(scrollDelegate, "scrollViewWillBeginDecelerating:", pager);
            for (var i = 1; i <= SettleSteps; i++)
            {
                // Ease out, as a deceleration does.
                var t = 1 - Math.Pow(1 - (double)i / SettleSteps, 3);
                pager.ContentOffset = new CGPoint(
                    (double)released.X + (double)(target.X - released.X) * t,
                    (double)released.Y + (double)(target.Y - released.Y) * t);
                await Task.Delay(SettleDurationMs / SettleSteps);
            }

            Send(scrollDelegate, "scrollViewDidEndDecelerating:", pager);
        }

        if (Math.Abs((double)target.X - startX) < 0.5 && Math.Abs((double)target.Y - startY) < 0.5)
            return (false,
                $"{name} (paging UIScrollView) was dragged ({deltaX:0.#}, {deltaY:0.#}) but settled back on the "
                + "page it started on; drag further or faster to turn the page");

        return (true,
            $"Paged {name} (paging UIScrollView) by a drag ({deltaX:0.#}, {deltaY:0.#}) from offset "
            + $"({startX:0.#}, {startY:0.#}) to ({(double)target.X:0.#}, {(double)target.Y:0.#}) through its user-drag "
            + "delegate callbacks");
    }

    /// <summary>
    /// The page a release settles on: the nearest one, or the next one in the direction of a flick.
    /// </summary>
    private static double PageTarget(double release, double velocity, double page, double min, double max)
    {
        if (page <= 0 || max - min <= 0.5)
            return Math.Clamp(release, min, max);

        // Pages start at the inset-adjusted minimum offset, not at zero.
        var index = (release - min) / page;
        var settled = Math.Abs(velocity) < FlickVelocity ? Math.Round(index)
            : velocity > 0 ? Math.Ceiling(index - 0.001) : Math.Floor(index + 0.001);
        return Math.Clamp(min + settled * page, min, max);
    }

    private static double Bounded(double value, double fallback, double min, double max)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static void Send(Foundation.NSObject? target, string selector, UIScrollView scrollView)
    {
        var sel = new Selector(selector);
        if (target != null && target.RespondsToSelector(sel))
            SendObject(target.Handle, sel.Handle, scrollView.Handle);
    }
}
#endif
