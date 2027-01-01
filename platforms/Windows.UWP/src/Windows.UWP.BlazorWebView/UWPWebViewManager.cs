using System.Text;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.Extensions.FileProviders;
using Microsoft.Web.WebView2.Core;
using BlazorDispatcher = Microsoft.AspNetCore.Components.Dispatcher;
using NativeWebView = Microsoft.UI.Xaml.Controls.WebView2;

namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

internal sealed class UWPWebViewManager : WebViewManager
{
    readonly NativeWebView _platformView;
    readonly Uri _appBaseUri;
    internal Uri AppBaseUri => _appBaseUri;

    public UWPWebViewManager(
        NativeWebView platformView,
        IServiceProvider services,
        BlazorDispatcher dispatcher,
        Uri appBaseUri,
        IFileProvider fileProvider,
        JSComponentConfigurationStore jsComponents,
        string hostPageRelativePath)
        : base(services, dispatcher, appBaseUri, fileProvider, jsComponents, hostPageRelativePath)
    {
        _platformView = platformView;
        _appBaseUri = appBaseUri;
        platformView.CoreWebView2.AddWebResourceRequestedFilter(
            appBaseUri.AbsoluteUri + "*", CoreWebView2WebResourceContext.All);
        platformView.CoreWebView2.WebResourceRequested += OnWebResourceRequested;
    }

    protected override void NavigateCore(Uri absoluteUri) => _platformView.Source = absoluteUri;

    protected override void SendMessage(string message) =>
        _platformView.CoreWebView2.PostWebMessageAsString(message);

    internal void ReceiveMessage(Uri sourceUri, string message) => MessageReceived(sourceUri, message);

    void OnWebResourceRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var uri = new Uri(args.Request.Uri);
        if (!_appBaseUri.IsBaseOf(uri))
            return;

        var found = TryGetResponseContent(
            uri.AbsoluteUri,
            !Path.HasExtension(uri.AbsolutePath),
            out var statusCode,
            out var statusMessage,
            out var content,
            out var headers);

        if (!found)
        {
            statusCode = 404;
            statusMessage = "Not Found";
            content = new MemoryStream(Encoding.UTF8.GetBytes("No Blazor content was found for this URI."));
            headers = new Dictionary<string, string> { ["Content-Type"] = "text/plain; charset=utf-8" };
        }
        else if (headers.TryGetValue("Content-Type", out var contentType)
            && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
        {
            string html;
            using (var reader = new StreamReader(content))
                html = reader.ReadToEnd();
            content = new MemoryStream(Encoding.UTF8.GetBytes(UWPBlazorHostPage.InjectBridge(html)));
        }

        var responseHeaders = string.Join("\r\n", headers.Select(header => $"{header.Key}: {header.Value}"));
        args.Response = sender.Environment.CreateWebResourceResponse(
            content.AsRandomAccessStream(), statusCode, statusMessage, responseHeaders);
    }

    internal void Detach() => _platformView.CoreWebView2.WebResourceRequested -= OnWebResourceRequested;
}
