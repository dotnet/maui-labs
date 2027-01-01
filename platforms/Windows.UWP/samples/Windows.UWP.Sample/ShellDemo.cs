using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace UwpSample;

/// <summary>Exercises Shell hierarchy selection, route navigation, query values, and back.</summary>
public sealed class ShellDemo : Shell
{
    internal const string DetailRoute = "uwp-shell-detail";
    internal const string WorkspaceRoute = "workspace";
    internal const string HomeRoute = "home";
    internal const string SettingsRoute = "settings";
    internal const string ReportsRoute = "reports";
    internal const string OverviewRoute = "overview";

    static ShellDemo()
    {
        Routing.RegisterRoute(DetailRoute, typeof(ShellDetailPage));
    }

    public ShellDemo()
    {
        Title = "Shell demo";
        FlyoutBehavior = Microsoft.Maui.FlyoutBehavior.Flyout;
        Items.Add(new FlyoutItem
        {
            Title = "Workspace",
            Route = WorkspaceRoute,
            Items =
            {
                CreateSection("Home", HomeRoute, HomePage),
                CreateSection("Settings", SettingsRoute, () => MessagePage("Settings tab")),
            },
        });
        Items.Add(new FlyoutItem
        {
            Title = "Reports",
            Route = ReportsRoute,
            Items =
            {
                CreateSection("Overview", OverviewRoute, () => MessagePage("Reports overview")),
                CreateSection("History", "history", () => MessagePage("Reports history")),
            },
        });
    }

    ShellSection CreateSection(string title, string route, Func<Page> createPage) => new()
    {
        Title = title,
        Route = route,
        Items =
        {
            new ShellContent
            {
                Title = title,
                Route = $"{route}-content",
                ContentTemplate = new DataTemplate(createPage),
            },
        },
    };

    Page HomePage()
    {
        var page = new ContentPage { Title = "Shell home" };
        var detail = new Button { Text = "Open routed page with query value" };
        detail.Clicked += async (_, _) =>
            await GoToAsync($"{DetailRoute}?message=Route%20and%20query%20work");
        var close = new Button { Text = "Return to controls" };
        close.Clicked += (_, _) => Window!.Page = new NavigationPage(new ControlsPage());
        page.Content = new VerticalStackLayout
        {
            Padding = new Thickness(48, 24),
            Spacing = 16,
            Children =
            {
                new Label { Text = "Shell flyout items and sections are selectable." },
                new Label { Text = "Use the tabs above to switch sections." },
                detail,
                close,
            },
        };
        return page;
    }

    static Page MessagePage(string message) => new ContentPage
    {
        Title = message,
        Content = new VerticalStackLayout
        {
            Padding = new Thickness(48, 24),
            Children = { new Label { Text = message } },
        },
    };

    public sealed class ShellDetailPage : ContentPage, IQueryAttributable
    {
        readonly Label _message = new();

        public ShellDetailPage()
        {
            Title = "Routed detail";
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(48, 24),
                Spacing = 16,
                Children =
                {
                    _message,
                    new Label { Text = "Use the back button or system back to return." },
                },
            };
        }

        internal string MessageText => _message.Text;

        public void ApplyQueryAttributes(IDictionary<string, object> query)
        {
            _message.Text = query.TryGetValue("message", out var value)
                ? value?.ToString() ?? string.Empty
                : "No query value received";
        }
    }
}
