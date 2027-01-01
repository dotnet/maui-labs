using XProgressBar = global::Windows.UI.Xaml.Controls.ProgressBar;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class ProgressBarHandler : UWPViewHandler<IProgress, XProgressBar>
{
    public static readonly IPropertyMapper<IProgress, ProgressBarHandler> Mapper =
        new PropertyMapper<IProgress, ProgressBarHandler>(UWPViewMappers.Properties)
        {
            [nameof(IProgress.Progress)] = MapProgress,
        };

    public ProgressBarHandler() : base(Mapper)
    {
    }

    protected override XProgressBar CreatePlatformView() => new() { Minimum = 0, Maximum = 1 };

    static void MapProgress(ProgressBarHandler handler, IProgress progress) =>
        handler.PlatformView.Value = progress.Progress;
}
