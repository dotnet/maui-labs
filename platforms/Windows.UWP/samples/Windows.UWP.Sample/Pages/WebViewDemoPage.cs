using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace UwpSample.Pages;

public sealed class WebViewDemoPage : ContentPage
{
    public WebViewDemoPage()
    {
        Title = "WebView";
        var status = new Label { Text = "Ready", AutomationId = "WebViewStatus" };
        var address = new Entry
        {
            Text = "https://example.com/",
            Placeholder = "Absolute URL",
            AutomationId = "WebViewAddress",
        };
        var webView = new Microsoft.Maui.Controls.WebView
        {
            AutomationId = "UwpWebView",
            HeightRequest = 420,
            Source = new HtmlWebViewSource
            {
                Html = """
                    <!doctype html>
                    <html>
                    <head><meta name="viewport" content="width=device-width, initial-scale=1"></head>
                    <body>
                    <h1>UWP WebView2</h1>
                    <p id="message">Local HTML loaded.</p>
                    <button onclick="document.getElementById('message').textContent = 'JavaScript works.'">
                      Run JavaScript
                    </button>
                    <p><a href="https://example.com/">Open example.com</a></p>
                    </body>
                    </html>
                    """,
            },
        };

        webView.Navigating += (_, args) => status.Text = $"Loading {args.Url}";
        webView.Navigated += (_, args) => status.Text = $"{args.Result}: {args.Url}";

        var navigate = new Button { Text = "Go" };
        navigate.Clicked += (_, _) =>
        {
            var url = address.Text?.Trim();
            if (Uri.TryCreate(url, UriKind.Absolute, out _))
                webView.Source = new UrlWebViewSource { Url = url };
            else
                status.Text = "Enter an absolute URI.";
        };

        var back = new Button { Text = "Back" };
        back.Clicked += (_, _) =>
        {
            if (webView.CanGoBack)
                webView.GoBack();
        };
        var forward = new Button { Text = "Forward" };
        forward.Clicked += (_, _) =>
        {
            if (webView.CanGoForward)
                webView.GoForward();
        };
        var reload = new Button { Text = "Reload" };
        reload.Clicked += (_, _) => webView.Reload();
        var evaluate = new Button { Text = "Read HTML with JavaScript" };
        evaluate.Clicked += async (_, _) =>
        {
            try
            {
                status.Text = await webView.EvaluateJavaScriptAsync(
                    "document.getElementById('message')?.textContent ?? document.title");
            }
            catch (Exception exception)
            {
                status.Text = $"JavaScript error: {exception.Message}";
            }
        };

        Content = new VerticalStackLayout
        {
            Padding = new Thickness(32, 20),
            Spacing = 8,
            Children =
            {
                new Label { Text = "MAUI WebView on UWP WebView2" },
                address,
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children = { navigate, back, forward, reload, evaluate },
                },
                status,
                webView,
            },
        };
    }
}
