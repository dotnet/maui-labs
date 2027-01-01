using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;
using UwpSample.BlazorComponents;

namespace UwpSample.Pages;

public sealed class BlazorWebViewDemoPage : ContentPage
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties, typeof(BlazorCounter))]
    public BlazorWebViewDemoPage()
    {
        Title = "BlazorWebView";
        var blazorWebView = new UWPBlazorWebView
        {
            HostPage = "wwwroot/index.html",
            HeightRequest = 520,
        };
        blazorWebView.RootComponents.Add(new RootComponent
        {
            Selector = "#app",
            ComponentType = typeof(BlazorCounter),
        });

        Content = new VerticalStackLayout
        {
            Padding = new Thickness(24, 16),
            Children =
            {
                new Label { Text = "MAUI BlazorWebView on UWP WebView2" },
                blazorWebView,
            },
        };
    }
}
