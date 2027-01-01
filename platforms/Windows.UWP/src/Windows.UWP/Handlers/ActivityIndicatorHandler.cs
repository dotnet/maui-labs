using Windows.UI.Xaml.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class ActivityIndicatorHandler : UWPViewHandler<IActivityIndicator, ProgressRing>
{
    public static readonly IPropertyMapper<IActivityIndicator, ActivityIndicatorHandler> Mapper =
        new PropertyMapper<IActivityIndicator, ActivityIndicatorHandler>(UWPViewMappers.Properties)
        {
            [nameof(IActivityIndicator.IsRunning)] = MapIsRunning,
            [nameof(IActivityIndicator.Color)] = MapColor,
        };

    public ActivityIndicatorHandler() : base(Mapper)
    {
    }

    protected override ProgressRing CreatePlatformView() => new()
    {
        HorizontalAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Center,
    };

    static void MapIsRunning(ActivityIndicatorHandler handler, IActivityIndicator indicator) =>
        handler.PlatformView.IsActive = indicator.IsRunning;

    static void MapColor(ActivityIndicatorHandler handler, IActivityIndicator indicator) =>
        UWPViewMappers.SetBrush(handler.PlatformView, Control.ForegroundProperty, indicator.Color);
}
