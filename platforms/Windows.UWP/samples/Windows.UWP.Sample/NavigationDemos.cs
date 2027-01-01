using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace UwpSample;

/// <summary>Pages that exercise push and pop, tabs and a flyout.</summary>
static class NavigationDemos
{
    public static Page Details(int depth)
    {
        var page = new ContentPage { Title = $"Details {depth}" };
        page.Content = Stack(
            new Label { Text = "Go back with the bar button, Alt+Left or gamepad B." },
            Action("Push another page", () => page.Navigation.PushAsync(Details(depth + 1))),
            Action("Go back", () => page.Navigation.PopAsync()),
            Action("Back to the controls", () => page.Navigation.PopToRootAsync()));
        return page;
    }

    public static Page Modal(int depth)
    {
        var page = new ContentPage { Title = $"Modal {depth}" };
        page.Content = Stack(
            new Label { Text = $"Modal page {depth}. Close it with the button, Alt+Left or gamepad B." },
            Action("Push another modal", () => page.Navigation.PushModalAsync(Modal(depth + 1))),
            Action("Show an alert", () => page.DisplayAlertAsync("Modal", "An alert over a modal page.", "OK")),
            Action("Close", () => page.Navigation.PopModalAsync()));
        return page;
    }

    public static Page Tabs() => new TabbedPage
    {
        Title = "Tabs",
        Children =
        {
            Tab("First"),
            Tab("Second"),
            Tab("Third"),
        },
    };

    public static Page Flyout()
    {
        var flyout = new FlyoutPage();

        void Show(string name) => flyout.Detail = new NavigationPage(new ContentPage
        {
            Title = name,
            Content = Stack(new Label { Text = $"This is the {name} detail page." }),
        });

        Button Item(string name) => Action(name, () =>
        {
            Show(name);
            flyout.IsPresented = false;
        });

        flyout.Flyout = new ContentPage
        {
            Title = "Menu",
            Content = Stack(
                Item("Home"),
                Item("Settings"),
                Action("Close demo", () => flyout.Window!.Page = new NavigationPage(new ControlsPage()))),
        };
        Show("Home");
        return flyout;
    }

    static ContentPage Tab(string name)
    {
        var count = 0;
        var label = new Label { Text = $"{name} tab. Switch tabs with LB and RB." };
        return new ContentPage
        {
            Title = name,
            Content = Stack(label, Action("Count", () => label.Text = $"{name} tab: {++count}")),
        };
    }

    static VerticalStackLayout Stack(params View[] views)
    {
        var layout = new VerticalStackLayout { Padding = new Thickness(48, 12), Spacing = 12 };
        foreach (var view in views)
            layout.Children.Add(view);
        return layout;
    }

    static Button Action(string text, System.Action clicked)
    {
        var button = new Button { Text = text };
        button.Clicked += (_, _) => clicked();
        return button;
    }
}
