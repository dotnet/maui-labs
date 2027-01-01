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
        // XY navigation needs a rendered hit-test surface, not just IsTabStop.
        Content = new Border
        {
            Background = new global::Windows.UI.Xaml.Media.SolidColorBrush(global::Windows.UI.Colors.Transparent),
        };
        HorizontalContentAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Stretch;
        VerticalContentAlignment = global::Windows.UI.Xaml.VerticalAlignment.Stretch;
        XYFocusKeyboardNavigation = global::Windows.UI.Xaml.Input.XYFocusKeyboardNavigationMode.Enabled;
    }
}
