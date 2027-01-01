using Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class BlazorHostPageTests
{
    [Fact]
    public void InjectBridge_AddsScriptInsideHead()
    {
        var result = UWPBlazorHostPage.InjectBridge("<html><head></head><body></body></html>");

        Assert.Contains("<head><script>", result);
        Assert.Contains("window.external.receiveMessage", result);
        Assert.Contains("window.chrome.webview.postMessage(message)", result);
        Assert.Contains("window.chrome.webview.addEventListener", result);
        Assert.DoesNotContain("window.external.notify", result);
    }

    [Fact]
    public void InjectBridge_DoesNotAddDuplicateScript()
    {
        const string html = "<html><head><script>window.__dispatchMessageCallback</script></head></html>";

        Assert.Equal(html, UWPBlazorHostPage.InjectBridge(html));
    }

    [Fact]
    public void InjectBridge_WithoutHeadPrependsScript()
    {
        var result = UWPBlazorHostPage.InjectBridge("<body></body>");

        Assert.StartsWith("<script>", result);
        Assert.EndsWith("<body></body>", result);
    }
}
