using Microsoft.Maui.Platforms.Windows.UWP.Handlers;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class WebViewHtmlTests
{
    [Fact]
    public void ApplyBaseUri_InsertsEscapedBaseElementIntoHead()
    {
        var html = WebViewHtml.ApplyBaseUri(
            "<html><head><title>Test</title></head><body>Content</body></html>",
            "https://example.com/app/");

        Assert.Equal(
            "<html><head><base href=\"https://example.com/app/\"><title>Test</title></head><body>Content</body></html>",
            html);
    }

    [Fact]
    public void ApplyBaseUri_AddsHeadWhenMarkupHasNone()
    {
        var html = WebViewHtml.ApplyBaseUri("<p>Content</p>", "https://example.com/app/");

        Assert.Equal("<head><base href=\"https://example.com/app/\"></head><p>Content</p>", html);
    }

    [Fact]
    public void ApplyBaseUri_WithoutBaseUriLeavesMarkupUnchanged()
    {
        Assert.Equal("<p>Content</p>", WebViewHtml.ApplyBaseUri("<p>Content</p>", null));
    }

    [Fact]
    public void ApplyBaseUri_WithRelativeUriThrowsNotSupported()
    {
        Assert.Throws<NotSupportedException>(() => WebViewHtml.ApplyBaseUri("<p>Content</p>", "assets/"));
    }
}
