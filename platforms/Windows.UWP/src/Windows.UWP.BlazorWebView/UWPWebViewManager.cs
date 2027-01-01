using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using BlazorDispatcher = Microsoft.AspNetCore.Components.Dispatcher;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.Web;
using NativeWebView = global::Windows.UI.Xaml.Controls.WebView;

namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

internal sealed partial class UWPWebViewManager : WebViewManager
{
    readonly NativeWebView _platformView;
    readonly BlazorDispatcher _dispatcher;
    readonly ILogger<UWPWebViewManager>? _logger;
    readonly string _contentIdentifier;
    readonly string _hostPageRelativePath;
    readonly Uri _appBaseUri;
    readonly UWPStreamResolver _streamResolver;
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
        _dispatcher = dispatcher;
        _logger = services.GetService<ILogger<UWPWebViewManager>>();
        _contentIdentifier = new Uri(appBaseUri.GetLeftPart(UriPartial.Authority)).Host;
        _appBaseUri = appBaseUri;
        _hostPageRelativePath = hostPageRelativePath;
        _streamResolver = new UWPStreamResolver(this);
    }

    protected override void NavigateCore(Uri absoluteUri)
    {
        var relativePath = _appBaseUri.MakeRelativeUri(absoluteUri).ToString();
        var localUri = _platformView.BuildLocalStreamUri(_contentIdentifier, relativePath);
        _platformView.NavigateToLocalStreamUri(localUri, _streamResolver);
    }

    protected override void SendMessage(string message)
    {
        var serializedMessage = "\"" + JsonEncodedText.Encode(message).ToString() + "\"";
        _ = SendMessageAsync($"window.__dispatchMessageCallback({serializedMessage});");
    }

    internal void ReceiveMessage(Uri sourceUri, string message)
        => MessageReceived(sourceUri, message);

    internal Stream ResolveContent(Uri requestUri)
    {
        var allowHostPageFallback = !Path.HasExtension(requestUri.AbsolutePath);
        if (!TryGetResponseContent(
                requestUri.AbsoluteUri,
                allowHostPageFallback,
                out _,
                out _,
                out var content,
                out var headers))
        {
            return new MemoryStream(Encoding.UTF8.GetBytes("No Blazor content was found for this URI."));
        }

        if (!headers.TryGetValue("Content-Type", out var contentType)
            || !contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
        {
            return content;
        }

        using (content)
        using (var reader = new StreamReader(content))
        {
            var html = reader.ReadToEnd();
            html = UWPBlazorHostPage.InjectBridge(html);
            return new MemoryStream(Encoding.UTF8.GetBytes(html));
        }
    }

    async Task SendMessageAsync(string script)
    {
        try
        {
            await _dispatcher.InvokeAsync(
                () => _platformView.InvokeScriptAsync("eval", new[] { script }));
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Sending a message to the UWP Blazor WebView failed.");
        }
    }

    sealed partial class UWPStreamResolver(UWPWebViewManager manager) : IUriToStreamResolver
    {
        public IAsyncOperation<IInputStream> UriToStreamAsync(Uri uri)
            => Task.FromResult(manager.ResolveContent(new Uri(uri.AbsoluteUri)).AsInputStream())
                .AsAsyncOperation();
    }
}
