using AppKit;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

static class IntrinsicSizeArrangement
{
    /// <summary>
    /// Controls such as NSSwitch and NSStepper draw centered in any extra width they are given, unlike UISwitch and
    /// UIStepper. When such a control fills its slot without a WidthRequest, keep its intrinsic width at the leading edge.
    /// </summary>
    public static Rect KeepIntrinsicWidth(IView view, NSView platformView, Rect rect)
    {
        var width = (double)platformView.IntrinsicContentSize.Width;
        if (width <= 0 || rect.Width <= width ||
            view.HorizontalLayoutAlignment != Primitives.LayoutAlignment.Fill ||
            (view.Width >= 0 && double.IsFinite(view.Width)))
        {
            return rect;
        }

        return new Rect(rect.X, rect.Y, width, rect.Height);
    }
}
