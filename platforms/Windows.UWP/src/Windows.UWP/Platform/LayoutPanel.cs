using Microsoft.Maui.Graphics;
using Windows.UI.Xaml.Controls;
using WSize = global::Windows.Foundation.Size;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>A panel that delegates measure and arrange to MAUI.</summary>
public partial class LayoutPanel : Panel
{
    internal ICrossPlatformLayout? CrossPlatformLayout { get; set; }

    protected override WSize MeasureOverride(WSize availableSize)
    {
        if (CrossPlatformLayout is null)
            return base.MeasureOverride(availableSize);

        var size = CrossPlatformLayout.CrossPlatformMeasure(availableSize.Width, availableSize.Height);
        return new WSize(size.Width, size.Height);
    }

    protected override WSize ArrangeOverride(WSize finalSize)
    {
        if (CrossPlatformLayout is null)
            return base.ArrangeOverride(finalSize);

        CrossPlatformLayout.CrossPlatformArrange(new Rect(0, 0, finalSize.Width, finalSize.Height));

        // MAUI doesn't know about the focus proxy, so it's arranged here.
        foreach (var child in Children)
        {
            if (child is FocusProxy proxy)
            {
                proxy.Measure(finalSize);
                proxy.Arrange(new global::Windows.Foundation.Rect(0, 0, finalSize.Width, finalSize.Height));
            }
        }

        return finalSize;
    }
}

/// <summary>Gives a tappable panel keyboard and gamepad focus, which UWP only allows for controls.</summary>
internal sealed partial class FocusProxy : ContentControl
{
    public FocusProxy()
    {
        // UWP directional focus excludes controls with IsHitTestVisible=false.
        // Leave Background unset so the proxy doesn't intercept the content's pointer input.
        IsHitTestVisible = true;
        XYFocusKeyboardNavigation = global::Windows.UI.Xaml.Input.XYFocusKeyboardNavigationMode.Enabled;
    }
}
