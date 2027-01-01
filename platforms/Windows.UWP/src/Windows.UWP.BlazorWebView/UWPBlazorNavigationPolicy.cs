namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

internal static class UWPBlazorNavigationPolicy
{
    internal static bool IsExternal(Uri uri, Uri appBaseUri)
        => uri.IsAbsoluteUri && !appBaseUri.IsBaseOf(uri);
}
