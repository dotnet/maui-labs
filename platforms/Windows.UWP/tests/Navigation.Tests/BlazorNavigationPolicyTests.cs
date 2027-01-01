using Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class BlazorNavigationPolicyTests
{
    [Fact]
    public void IsExternal_AppLocalAsset_ReturnsFalse()
    {
        var appBaseUri = new Uri("https://app.maui.local/");
        var uri = new Uri("https://app.maui.local/_framework/blazor.webview.js");

        Assert.False(UWPBlazorNavigationPolicy.IsExternal(uri, appBaseUri));
    }

    [Fact]
    public void IsExternal_ExternalSite_ReturnsTrue()
    {
        var appBaseUri = new Uri("https://app.maui.local/");
        var uri = new Uri("https://example.com/");

        Assert.True(UWPBlazorNavigationPolicy.IsExternal(uri, appBaseUri));
    }

    [Fact]
    public void IsExternal_RelativeUri_ReturnsFalse()
    {
        var appBaseUri = new Uri("https://app.maui.local/");
        var uri = new Uri("page", UriKind.Relative);

        Assert.False(UWPBlazorNavigationPolicy.IsExternal(uri, appBaseUri));
    }

    [Theory]
    [InlineData("http://app.maui.local/")]
    [InlineData("https://app.maui.local.example.com/")]
    [InlineData("https://app.maui.local:444/")]
    public void IsExternal_DifferentOrigin_ReturnsTrue(string value)
    {
        Assert.True(UWPBlazorNavigationPolicy.IsExternal(
            new Uri(value), new Uri("https://app.maui.local/")));
    }
}
