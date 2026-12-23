using Microsoft.Maui.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class EntryHandler : IEntryHandler
{
    object IEntryHandler.PlatformView => PlatformView;
}

public partial class SliderHandler : ISliderHandler
{
    object ISliderHandler.PlatformView => PlatformView;
}

public partial class LabelHandler : ILabelHandler
{
    object ILabelHandler.PlatformView => PlatformView;
}

public partial class SwitchHandler : ISwitchHandler
{
    object ISwitchHandler.PlatformView => PlatformView;
}

public partial class ActivityIndicatorHandler : IActivityIndicatorHandler
{
    object IActivityIndicatorHandler.PlatformView => PlatformView;
}

public partial class EditorHandler : IEditorHandler
{
    object IEditorHandler.PlatformView => PlatformView;
}
