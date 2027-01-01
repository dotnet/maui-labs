namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class ShellHandler
{
    /// A window TitleBar's reservation changed: the tab strip and the page move below it.
    internal void RelayoutForTitleBar()
    {
        if (_contentContainer != null)
            _contentContainer.NeedsLayout = true;
    }
}
