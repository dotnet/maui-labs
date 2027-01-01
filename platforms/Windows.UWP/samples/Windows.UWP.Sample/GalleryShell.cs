using Microsoft.Maui;
using Microsoft.Maui.Controls;
using UwpSample.Pages;

namespace UwpSample;

public sealed class GalleryShell : Shell
{
    internal static readonly (string Title, string Route, Func<Page> CreatePage)[] Pages =
    [
        ("Home", "gallery-home", () => new HomePage()),
        ("Controls and gestures", "gallery-controls", () => new ControlsPage()),
        ("Pickers", "gallery-pickers", () => new PickersPage()),
        ("Essentials", "gallery-essentials", () => new EssentialsPage()),
        ("Navigation", "gallery-navigation", () => new NavigationDemoPage()),
        ("Dialogs and animation", "gallery-dialogs", () => new DialogsPage()),
        ("CollectionView", "gallery-collection", () => new CollectionDemoPage()),
        ("Shapes", "gallery-shapes", () => new ShapesDemoPage()),
        ("WebView", "gallery-webview", () => new WebViewDemoPage()),
        ("BlazorWebView", "gallery-blazor", () => new BlazorWebViewDemoPage()),
#if DEBUG
        ("Debug checks", "gallery-checks", () => new DiagnosticsPage()),
#endif
    ];

    public GalleryShell()
    {
        Title = "MAUI UWP Gallery";
        FlyoutBehavior = Microsoft.Maui.FlyoutBehavior.Flyout;
        foreach (var (title, route, createPage) in Pages)
        {
            Items.Add(new FlyoutItem
            {
                Title = title,
                Route = route,
                Items =
                {
                    new ShellSection
                    {
                        Title = title,
                        Route = $"{route}-section",
                        Items =
                        {
                            new ShellContent
                            {
                                Title = title,
                                Route = $"{route}-content",
                                ContentTemplate = new DataTemplate(createPage),
                            },
                        },
                    },
                },
            });
        }
    }
}

public sealed class HomePage : ContentPage
{
    public HomePage()
    {
        Title = "Home";
        Content = SamplePageLayout.Scroll(
            new Label { Text = ".NET MAUI on UWP", FontSize = 28 },
            new Label { Text = "Use the flyout menu to explore the controls and platform demos." },
            new Label { Text = "Navigation, Shell, and flyout demos can be closed to return to this gallery." });
    }
}

static class SamplePageLayout
{
    internal static ScrollView Scroll(params View[] children)
    {
        var layout = new VerticalStackLayout { Padding = new Thickness(48, 27), Spacing = 12 };
        foreach (var child in children)
            layout.Children.Add(child);
        return new ScrollView { Content = layout };
    }
}
