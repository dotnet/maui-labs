using XBorder = global::Windows.UI.Xaml.Controls.Border;
using WRect = global::Windows.Foundation.Rect;
using WSize = global::Windows.Foundation.Size;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>
/// Draws the outline behind the content. XAML's Border is sealed and would inset the content a second
/// time, because MAUI's layout already allows for the stroke thickness.
/// </summary>
public partial class BorderPanel : LayoutPanel
{
    internal XBorder Chrome { get; } = new();

    public BorderPanel() => Children.Add(Chrome);

    protected override WSize MeasureOverride(WSize availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        Chrome.Measure(size);
        return size;
    }

    protected override WSize ArrangeOverride(WSize finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        Chrome.Arrange(new WRect(0, 0, size.Width, size.Height));
        return size;
    }
}
