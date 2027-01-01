using Windows.UI.Xaml.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class LabelHandler : UWPViewHandler<ILabel, TextBlock>
{
    public static readonly IPropertyMapper<ILabel, LabelHandler> Mapper =
        new PropertyMapper<ILabel, LabelHandler>(UWPViewMappers.Properties)
        {
            [nameof(ILabel.Text)] = MapText,
            [nameof(ITextStyle.TextColor)] = MapTextStyle,
            [nameof(ITextStyle.Font)] = MapTextStyle,
        };

    public LabelHandler() : base(Mapper)
    {
    }

    protected override TextBlock CreatePlatformView() => new() { TextWrapping = global::Windows.UI.Xaml.TextWrapping.WrapWholeWords };

    static void MapText(LabelHandler handler, ILabel label) =>
        handler.PlatformView.Text = label.Text ?? string.Empty;

    static void MapTextStyle(LabelHandler handler, ILabel label)
    {
        UWPViewMappers.SetBrush(handler.PlatformView, TextBlock.ForegroundProperty, label.TextColor);
        UWPViewMappers.SetFontSize(handler.PlatformView, TextBlock.FontSizeProperty, label.Font.Size);
        UWPViewMappers.SetFont(handler, handler.PlatformView, label.Font, TextBlock.FontFamilyProperty, TextBlock.FontWeightProperty, TextBlock.FontStyleProperty);
    }
}
