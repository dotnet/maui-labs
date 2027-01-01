using Microsoft.Maui.Controls;

namespace UwpSample.Pages;

public sealed class NavigationDemoPage : ContentPage
{
    public NavigationDemoPage()
    {
        Title = "Navigation";
        var push = new Button { Text = "Push a details page" };
        push.Clicked += async (_, _) => await Navigation.PushAsync(NavigationDemos.Details(1));
        var tabs = new Button { Text = "Open the tabbed page" };
        tabs.Clicked += (_, _) => OpenStandalone(close => NavigationDemos.Tabs(close));
        var flyout = new Button { Text = "Open the flyout page" };
        flyout.Clicked += (_, _) => OpenStandalone(close => NavigationDemos.Flyout(close));
        var shell = new Button { Text = "Open the Shell demo" };
        shell.Clicked += (_, _) => OpenStandalone(close => new ShellDemo(close));
        var modal = new Button { Text = "Push a modal page" };
        modal.Clicked += async (_, _) => await Navigation.PushModalAsync(NavigationDemos.Modal(1));

        Content = SamplePageLayout.Scroll(
            new Label { Text = "Navigation demos" }, push, tabs, flyout, shell, modal);
    }

    void OpenStandalone(Func<Action, Page> createPage)
    {
        var window = Window ?? throw new InvalidOperationException("The page is not attached to a window.");
        var gallery = window.Page;
        window.Page = createPage(() => window.Page = gallery);
    }
}
