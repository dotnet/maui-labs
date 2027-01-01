using Microsoft.Extensions.FileProviders;
using MauiBlazorWebView = Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView;

namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

public sealed class UWPBlazorWebView : MauiBlazorWebView
{
    public override IFileProvider CreateFileProvider(string contentRootDir)
        => ((BlazorWebViewHandler)Handler!).CreateFileProvider(contentRootDir);
}
