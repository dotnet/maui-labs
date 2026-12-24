namespace Microsoft.Maui.Platforms.MacOS.Handlers;

internal static class MenuBarRefresh
{
    internal static Action? Schedule { get; set; }

    internal static void Request() => Schedule?.Invoke();
}
