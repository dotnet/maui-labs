using Microsoft.Maui.Handlers;
using Windows.UI.Xaml.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class LabelHandler : ViewHandler<ILabel, TextBlock>
{
    public static readonly IPropertyMapper<ILabel, LabelHandler> Mapper =
        new PropertyMapper<ILabel, LabelHandler>(ViewMapper)
        {
            [nameof(ILabel.Text)] = MapText,
        };

    public LabelHandler() : base(Mapper)
    {
    }

    protected override TextBlock CreatePlatformView() => new();

    static void MapText(LabelHandler handler, ILabel label) =>
        handler.PlatformView.Text = label.Text ?? string.Empty;
}
