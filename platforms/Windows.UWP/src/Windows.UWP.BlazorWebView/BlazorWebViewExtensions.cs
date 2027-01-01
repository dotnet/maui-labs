using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using MauiBlazorWebView = Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView;

namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

public static class BlazorWebViewExtensions
{
    // Blazor's IPC constructs these converters dynamically, including for object-typed values.
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(BlazorWebViewJsonContext))]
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
