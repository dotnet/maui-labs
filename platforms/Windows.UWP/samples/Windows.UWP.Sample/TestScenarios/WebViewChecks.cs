#if DEBUG
using System.Text;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP;
using Windows.UI.Xaml;

namespace UwpSample.TestScenarios;

static class WebViewChecks
{
    public static void RunWhenLoaded()
    {
        var root = (FrameworkElement)global::Windows.UI.Xaml.Window.Current.Content;
        if (root.IsLoaded)
            Start();
        else
            root.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            root.Loaded -= OnLoaded;
            Start();
        }
    }

    static async void Start()
    {
        var report = new StringBuilder();
        var app = (Microsoft.Maui.Controls.Application)((MauiUWPApplication)global::Windows.UI.Xaml.Application.Current).Application;
        var window = app.Windows[0];
        var previousPage = window.Page;
        var webView = new Microsoft.Maui.Controls.WebView
        {
            AutomationId = "WebViewCheck",
            Source = new HtmlWebViewSource
            {
                Html = "<html><head><title>check</title></head><body><p id='result'>first page</p></body></html>",
            },
        };
        var page = new ContentPage { Content = webView };
        var firstNavigation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        webView.Navigated += (_, args) =>
        {
            if (args.Result == WebNavigationResult.Success)
                firstNavigation.TrySetResult();
            else
                firstNavigation.TrySetException(new InvalidOperationException($"WebView load failed: {args.Url}"));
        };

        try
        {
            window.Page = page;
            await firstNavigation.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Check(webView.Handler?.PlatformView is global::Microsoft.UI.Xaml.Controls.WebView2,
                "MAUI WebView is backed by native UWP WebView2");

            var result = await webView.EvaluateJavaScriptAsync("document.getElementById('result').textContent");
            Check(result.Contains("first page", StringComparison.Ordinal),
                "JavaScript evaluation returns content from the loaded document");
            result = await webView.EvaluateJavaScriptAsync("40 + 2");
            Check(result == "42", "JavaScript evaluation returns non-string values");

            var secondNavigation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            webView.Navigated += (_, args) =>
            {
                if (args.Result == WebNavigationResult.Success && args.Url == "about:blank")
                    secondNavigation.TrySetResult();
            };
            webView.Source = new HtmlWebViewSource
            {
                Html = "<html><body><p id='result'>replacement page</p></body></html>",
            };
            await secondNavigation.Task.WaitAsync(TimeSpan.FromSeconds(20));
            result = await webView.EvaluateJavaScriptAsync("document.getElementById('result').textContent");
            Check(result.Contains("replacement page", StringComparison.Ordinal),
                "Changing the MAUI source replaces hosted HTML");

            report.AppendLine("PASS");
        }
        catch (Exception exception)
        {
            report.AppendLine($"FAIL: {exception}");
        }
        finally
        {
            window.Page = previousPage;
            File.WriteAllText(
                Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path, "webview-checks.log"),
                report.ToString());
        }

        void Check(bool condition, string name)
        {
            report.AppendLine($"{(condition ? "PASS" : "FAIL")}: {name}");
            if (!condition)
                throw new InvalidOperationException(name);
        }
    }
}
#endif
