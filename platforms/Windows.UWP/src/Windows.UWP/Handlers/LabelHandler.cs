using Windows.UI.Xaml.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class LabelHandler : UWPViewHandler<ILabel, TextBlock>
{
    public static readonly IPropertyMapper<ILabel, LabelHandler> Mapper =
        new PropertyMapper<ILabel, LabelHandler>(ViewMapper)
        {
            [nameof(ILabel.Text)] = MapText,
        };

    public LabelHandler() : base(Mapper)
    {
    }

    protected override TextBlock CreatePlatformView() => new() { TextWrapping = global::Windows.UI.Xaml.TextWrapping.WrapWholeWords };

    static void MapText(LabelHandler handler, ILabel label) =>
        handler.PlatformView.Text = label.Text ?? string.Empty;
}
