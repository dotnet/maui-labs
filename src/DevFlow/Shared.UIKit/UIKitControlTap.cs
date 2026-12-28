#if IOS || MACCATALYST || TVOS
using UIKit;

namespace Microsoft.Maui.DevFlow.Agent.Core;

/// <summary>
/// Fires what a finger's tap fires on a UIKit control. A tap raises TouchUpInside and
/// PrimaryActionTriggered (a Siri Remote select press only the latter), so those events are sent
/// only to a control with an action registered for them; sending them to any other control
/// does nothing and would report a tap that never happened.
/// </summary>
/// <remarks>
/// Composite controls take the tap on a private subview. <c>UIColorWell</c> registers nothing
/// for a tap on itself: its picker opens from the primary action of an inner <c>UIButton</c>,
/// which has no element id of its own. When the control itself has no tap action, the one
/// visible, enabled control inside it that has one receives the tap instead. With none, or
/// with several to choose from, nothing is sent.
/// </remarks>
internal static class UIKitControlTap
{
#if TVOS
    const UIControlEvent TapEvents = UIControlEvent.PrimaryActionTriggered;
#else
    const UIControlEvent TapEvents = UIControlEvent.TouchUpInside | UIControlEvent.PrimaryActionTriggered;
#endif

    /// <summary>
    /// Sends the tap to <paramref name="control"/>, or to the sole control inside it that acts on
    /// a tap. Returns the control that received it, or null when no control there acts on a tap.
    /// </summary>
    internal static UIControl? Send(UIControl control)
    {
        var target = HasTapAction(control) ? control : FindSoleInnerTapControl(control);
        if (target is null)
            return null;

        SendTo(target);
        return target;
    }

    /// <summary>Sends the tap events <paramref name="control"/> has actions for, if any.</summary>
    internal static bool TrySendTo(UIControl control)
    {
        if (!HasTapAction(control))
            return false;

        SendTo(control);
        return true;
    }

    internal static bool HasTapAction(UIControl control) => (control.AllControlEvents & TapEvents) != 0;

    static void SendTo(UIControl control) =>
        control.SendActionForControlEvents(control.AllControlEvents & TapEvents);

    static UIControl? FindSoleInnerTapControl(UIView root)
    {
        UIControl? found = null;
        var pending = new Stack<UIView>(root.Subviews);
        while (pending.Count > 0)
        {
            var view = pending.Pop();
            if (view.Hidden || view.Alpha < 0.01f || !view.UserInteractionEnabled)
                continue;

            if (view is UIControl { Enabled: true } inner && HasTapAction(inner))
            {
                if (found is not null)
                    return null;
                found = inner;
                continue;
            }

            foreach (var child in view.Subviews)
                pending.Push(child);
        }

        return found;
    }
}
#endif
