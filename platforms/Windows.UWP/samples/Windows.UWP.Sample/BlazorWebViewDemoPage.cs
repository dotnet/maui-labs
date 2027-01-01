using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

namespace UwpSample;

public sealed class BlazorWebViewDemoPage : ContentPage
{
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
                new Label { Text = "MAUI BlazorWebView on UWP" },
                blazorWebView,
            },
        };
    }
}

public sealed class BlazorCounter : ComponentBase
{
    int _count;

    protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "h1");
        builder.AddContent(1, "UWP BlazorWebView");
        builder.CloseElement();
        builder.OpenElement(2, "p");
        builder.AddContent(3, $"Button clicked {_count} times.");
        builder.CloseElement();
        builder.OpenElement(4, "button");
        builder.AddAttribute(5, "onclick", EventCallback.Factory.Create(this, Increment));
        builder.AddContent(6, "Click me");
        builder.CloseElement();
    }

    void Increment() => _count++;
}
