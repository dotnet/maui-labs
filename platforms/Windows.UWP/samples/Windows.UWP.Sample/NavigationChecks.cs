#if DEBUG
using System.Text;
using Microsoft.Maui.Platforms.Windows.UWP;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Maui = Microsoft.Maui.Controls;

namespace UwpSample;

/// <summary>Opt-in checks of the navigation handlers against the deployed sample's native tree.</summary>
static class NavigationChecks
{
    public static void RunWhenLoaded()
    {
        var root = (FrameworkElement)global::Windows.UI.Xaml.Window.Current.Content;
        if (root.IsLoaded)
            Run();
        else
            root.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            root.Loaded -= OnLoaded;
            Run();
        }
    }

    static async void Run()
    {
        var report = new StringBuilder();
        try
        {
            var app = (Maui.Application)((MauiUWPApplication)global::Windows.UI.Xaml.Application.Current).Application;
            var window = app.Windows[0];

            var rootPage = Page("Root");
            var navigation = new Maui.NavigationPage(rootPage);
            window.Page = navigation;
            await Until(() => Find<Button>("NavigationBack") is not null, "Navigation bar is shown");
            Check(!BackShown(), "Back button is hidden at root");
            Check(!navigation.SendBackButtonPressed(), "Back at root is left to the system");

            var details = Page("Details");
            await navigation.PushAsync(details).WaitAsync(TimeSpan.FromSeconds(5));
            Check(ReferenceEquals(navigation.CurrentPage, details), "PushAsync completes");
            await Until(BackShown, "Back button is shown after push");
            await Until(() => HasFocus(details), "Focus moves into the pushed page");

            await navigation.PopAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check(ReferenceEquals(navigation.CurrentPage, rootPage), "PopAsync completes");
            await Until(() => !BackShown(), "Back button is hidden after pop");
            await Until(() => HasFocus(rootPage), "Focus returns to the previous page");

            await navigation.PushAsync(Page("Again")).WaitAsync(TimeSpan.FromSeconds(5));
            await Until(BackShown, "Back button is shown again");
            new ButtonAutomationPeer(Find<Button>("NavigationBack")!).Invoke();
            await Until(() => ReferenceEquals(navigation.CurrentPage, rootPage), "Back button pops");

            var first = Page("First");
            var second = Page("Second");
            var tabs = new Maui.TabbedPage { Children = { first, second } };
            window.Page = tabs;
            await Until(() => Find<Pivot>() is { SelectedIndex: 0 }, "First tab is selected");
            var pivot = Find<Pivot>()!;
            tabs.CurrentPage = second;
            await Until(() => pivot.SelectedIndex == 1, "CurrentPage selects the native tab");
            await Until(() => HasFocus(second), "Focus moves into the selected tab");
            pivot.SelectedIndex = 0;
            await Until(() => ReferenceEquals(tabs.CurrentPage, first), "Native selection updates CurrentPage");

            var flyout = new Maui.FlyoutPage
            {
                FlyoutLayoutBehavior = Maui.FlyoutLayoutBehavior.Popover,
                Flyout = Page("Menu"),
                Detail = Page("Detail"),
            };
            window.Page = flyout;
            await Until(() => Find<SplitView>() is not null, "Flyout page is shown");
            var split = Find<SplitView>()!;
            flyout.IsPresented = true;
            await Until(() => split.IsPaneOpen, "IsPresented opens the pane");
            split.IsPaneOpen = false;
            await Until(() => !flyout.IsPresented, "Native dismissal updates IsPresented");
            flyout.IsPresented = true;
            await Until(() => split.IsPaneOpen, "Pane reopens");
            Check(flyout.SendBackButtonPressed(), "Back is handled while the flyout is open");
            await Until(() => !split.IsPaneOpen, "Back closes the pane");

            report.AppendLine("PASS");
        }
        catch (Exception exception)
        {
            report.AppendLine($"FAIL: {exception}");
        }

        File.WriteAllText(Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path,
            "navigation-checks.log"), report.ToString());

        void Check(bool condition, string name)
        {
            report.AppendLine($"{(condition ? "PASS" : "FAIL")}: {name}");
            if (!condition)
                throw new InvalidOperationException(name);
        }

        // Native transitions and focus moves finish on later dispatcher turns.
        async Task Until(Func<bool> condition, string name)
        {
            for (var attempt = 0; attempt < 100 && !condition(); attempt++)
                await Task.Delay(20);
            Check(condition(), name);
        }
    }

    static Maui.ContentPage Page(string title) => new()
    {
        Title = title,
        Content = new Maui.Button { Text = $"{title} button" },
    };

    static T? Find<T>(string? automationId = null) where T : DependencyObject =>
        FocusNavigationChecks.Descendants(global::Windows.UI.Xaml.Window.Current.Content)
            .OfType<T>()
            .FirstOrDefault(e => automationId is null || AutomationProperties.GetAutomationId(e) == automationId);

    static bool BackShown() => Find<Button>("NavigationBack")?.Visibility == Visibility.Visible;

    static bool HasFocus(Maui.Page page)
    {
        var native = page.Handler?.PlatformView;
        for (var element = FocusManager.GetFocusedElement() as DependencyObject; element is not null;
            element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, native))
                return true;
        }
        return false;
    }
}
#endif
