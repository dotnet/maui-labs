using AppKit;
using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

internal static class TextFlowDirection
{
    internal static bool IsRightToLeft(IElement view)
    {
        if (view is IVisualElementController controller)
            return controller.EffectiveFlowDirection.HasFlag(EffectiveFlowDirection.RightToLeft);

        for (IElement? element = view; element != null; element = element.Parent)
        {
            if (element is IView { FlowDirection: not FlowDirection.MatchParent } candidate)
                return candidate.FlowDirection == FlowDirection.RightToLeft;
        }
        return false;
    }

    internal static NSTextAlignment Alignment(IView view, TextAlignment alignment) => alignment switch
    {
        TextAlignment.Center => NSTextAlignment.Center,
        TextAlignment.End => IsRightToLeft(view) ? NSTextAlignment.Left : NSTextAlignment.Right,
        _ => IsRightToLeft(view) ? NSTextAlignment.Right : NSTextAlignment.Left,
    };
}
