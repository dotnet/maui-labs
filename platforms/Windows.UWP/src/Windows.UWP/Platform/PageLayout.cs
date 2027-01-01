namespace Microsoft.Maui.Platforms.Windows.UWP;

internal static class PageLayout
{
    // MAUI's GridLength members shadow XAML's inside Microsoft.Maui namespaces.
    public static global::Windows.UI.Xaml.GridLength Auto =>
        new(1, global::Windows.UI.Xaml.GridUnitType.Auto);
}
