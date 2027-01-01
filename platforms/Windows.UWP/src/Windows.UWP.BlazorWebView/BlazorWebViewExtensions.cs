using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using MauiBlazorWebView = Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView;

namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

public static class BlazorWebViewExtensions
{
    public static MauiAppBuilder UseUwpBlazorWebView(this MauiAppBuilder builder)
    {
        builder.Services.AddMauiBlazorWebView();
        builder.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<MauiBlazorWebView, BlazorWebViewHandler>();
            handlers.AddHandler<UWPBlazorWebView, BlazorWebViewHandler>();
        });
        return builder;
    }
}
