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
        return finalSize;
    }
}
