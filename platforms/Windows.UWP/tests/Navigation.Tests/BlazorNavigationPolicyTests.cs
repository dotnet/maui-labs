using Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class BlazorNavigationPolicyTests
{
    [Fact]
    public void IsExternal_AppLocalAsset_ReturnsFalse()
    {
        var appBaseUri = new Uri("ms-local-stream://maui-blazor/wwwroot/");
        var uri = new Uri("ms-local-stream://maui-blazor/wwwroot/_framework/blazor.webview.js");

        Assert.False(UWPBlazorNavigationPolicy.IsExternal(uri, appBaseUri));
    }

    [Fact]
    public void IsExternal_ExternalSite_ReturnsTrue()
    {
        var appBaseUri = new Uri("ms-local-stream://maui-blazor/wwwroot/");
        var uri = new Uri("https://example.com/");

        Assert.True(UWPBlazorNavigationPolicy.IsExternal(uri, appBaseUri));
    }

    [Fact]
    public void IsExternal_RelativeUri_ReturnsFalse()
    {
        var appBaseUri = new Uri("ms-local-stream://maui-blazor/wwwroot/");
        var uri = new Uri("page", UriKind.Relative);

        Assert.False(UWPBlazorNavigationPolicy.IsExternal(uri, appBaseUri));
    }
}
