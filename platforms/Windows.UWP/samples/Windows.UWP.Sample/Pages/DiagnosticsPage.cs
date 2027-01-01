#if DEBUG
using Microsoft.Maui.Controls;
using UwpSample.TestScenarios;

namespace UwpSample.Pages;

public sealed class DiagnosticsPage : ContentPage
{
    public DiagnosticsPage()
    {
        Title = "Debug checks";
        var status = new Label { Text = "Check results are written to LocalState." };
        var collection = new Button { Text = "Run CollectionView checks (Debug)" };
        collection.Clicked += (_, _) =>
        {
            status.Text = "CollectionView checks write collection-checks.log to LocalState.";
            CollectionChecks.RunWhenLoaded();
        };
        var shell = new Button { Text = "Run Shell checks (Debug)" };
        shell.Clicked += (_, _) =>
        {
            status.Text = "Shell checks write shell-checks.log to LocalState.";
            ShellChecks.RunWhenLoaded();
        };
        var webView = new Button { Text = "Run WebView checks (Debug)" };
        webView.Clicked += (_, _) =>
        {
            status.Text = "WebView checks write webview-checks.log to LocalState.";
            WebViewChecks.RunWhenLoaded();
        };
        var gallery = new Button { Text = "Run gallery checks (Debug)" };
        gallery.Clicked += (_, _) =>
        {
            status.Text = "Gallery checks write gallery-checks.log to LocalState.";
            GalleryChecks.RunWhenLoaded();
        };
        Content = SamplePageLayout.Scroll(status, collection, shell, webView, gallery);
    }
}
#endif
