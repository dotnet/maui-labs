namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal static class ShellRoutePath
{
    public static string? Create(params string?[] segments)
    {
        if (segments.Length == 0 || segments.Any(string.IsNullOrWhiteSpace))
            return null;

        return "//" + string.Join("/", segments);
    }
}
