#if DEBUG
using System.Text;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP;
using Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation.Peers;
using AutomationProperties = Windows.UI.Xaml.Automation.AutomationProperties;
using ContentControl = Windows.UI.Xaml.Controls.ContentControl;
using NativeButton = Windows.UI.Xaml.Controls.Button;

using UwpSample.Pages;

namespace UwpSample.TestScenarios;

static class GalleryChecks
{
    public static void RunWhenLoaded()
    {
        var root = (FrameworkElement)global::Windows.UI.Xaml.Window.Current.Content;
        if (root.IsLoaded)
            Start();
        else
            root.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            root.Loaded -= OnLoaded;
            Start();
        }
    }

    static void Start()
    {
        var queue = global::Windows.System.DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("The UI dispatcher is unavailable.");
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new CheckSynchronizationContext(queue));
        try { Run(); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    sealed class CheckSynchronizationContext(global::Windows.System.DispatcherQueue queue) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (!queue.TryEnqueue(() =>
            {
                var previous = Current;
                SetSynchronizationContext(this);
                try { callback(state); }
                finally { SetSynchronizationContext(previous); }
            }))
                throw new InvalidOperationException("The UI dispatcher rejected a gallery check.");
        }
    }

    static async void Run()
    {
        var report = new StringBuilder();
        var app = (Microsoft.Maui.Controls.Application)((MauiUWPApplication)global::Windows.UI.Xaml.Application.Current).Application;
        var window = app.Windows[0];
        var previousPage = window.Page;
        var gallery = new GalleryShell();
        try
        {
            window.Page = gallery;
            await Until(() => gallery.CurrentPage is HomePage { Handler.PlatformView: UIElement },
                "Home opens at startup");
            var controlsContent = gallery.Items.Single(item => item.Route == "gallery-controls")
                .Items.Single().Items.Single();
            if (((IShellContentController)controlsContent).Page is not null)
                throw new InvalidOperationException("Unselected gallery pages must not be realized eagerly.");
            report.AppendLine("PASS: Unselected gallery pages are lazy");

            foreach (var (title, route, _) in GalleryShell.Pages)
            {
                await gallery.GoToAsync($"//{route}");
                await Until(() => gallery.CurrentItem?.Route == route
                    && gallery.CurrentPage?.Handler?.PlatformView is UIElement pageView
                    && ReferenceEquals(NativeHost()?.Content, pageView), $"{title} opens");
            }

            await gallery.GoToAsync("//gallery-controls");
            await Until(() => gallery.CurrentPage is ControlsPage, "Controls page reopens");
            var controls = (ControlsPage)gallery.CurrentPage;
            var button = controls.ControlsLayout.Children.OfType<Button>()
                .Single(item => item.AutomationId == "ControlsButton");
            await Invoke(button);
            if (controls.ControlsLayout.Children.OfType<Label>().Single(item => item.AutomationId == "Status").Text
                != "Button clicked 1 time(s)")
                throw new InvalidOperationException("The controls button did not update its status.");
            report.AppendLine("PASS: Controls button updates status");

            await gallery.GoToAsync("//gallery-pickers");
            await Until(() => gallery.CurrentPage is PickersPage, "Pickers page reopens");
            var pickers = (VerticalStackLayout)((ScrollView)((PickersPage)gallery.CurrentPage).Content).Content;
            pickers.Children.OfType<Picker>().Single().SelectedIndex = 1;
            if (pickers.Children.OfType<Label>().First().Text != "Picker: Second")
                throw new InvalidOperationException("Picker selection did not update its status.");
            report.AppendLine("PASS: Picker updates status");

            await gallery.GoToAsync("//gallery-essentials");
            await Until(() => gallery.CurrentPage is EssentialsPage, "Essentials page reopens");
            var essentials = (EssentialsPage)gallery.CurrentPage;
            await Invoke(FindButton(essentials, "Show Essentials information"));
            var essentialsLayout = (VerticalStackLayout)((ScrollView)essentials.Content).Content;
            if (!essentialsLayout.Children.OfType<Label>().Single().Text.Contains("App data:", StringComparison.Ordinal))
                throw new InvalidOperationException("Essentials information failed.");
            report.AppendLine("PASS: Essentials information is shown");

            await gallery.GoToAsync("//gallery-navigation");
            await Until(() => gallery.CurrentPage is NavigationDemoPage { Handler.PlatformView: UIElement },
                "Navigation page opens");
            var navigation = (NavigationDemoPage)gallery.CurrentPage;
            await Invoke(FindButton(navigation, "Push a details page"));
            await Until(() => gallery.CurrentPage?.Title == "Details 1", "Details page opens in Shell");
            if (!gallery.SendBackButtonPressed())
                throw new InvalidOperationException("Shell did not handle back from the details page.");
            await Until(() => ReferenceEquals(gallery.CurrentPage, navigation), "Shell back returns to navigation");
            await Invoke(FindButton(navigation, "Push a modal page"));
            await Until(() => window.Navigation.ModalStack.LastOrDefault() is ContentPage,
                "Modal page opens from Shell");
            await Invoke(FindButton((ContentPage)window.Navigation.ModalStack.Last(), "Close"));
            await Until(() => window.Navigation.ModalStack.Count == 0 && ReferenceEquals(gallery.CurrentPage, navigation),
                "Modal page closes to navigation");

            await CheckStandalone("Open the tabbed page", () =>
            {
                var page = (TabbedPage)window.Page;
                return FindButton((ContentPage)page.CurrentPage, "Close demo");
            }, () => window.Page is TabbedPage);
            await CheckStandalone("Open the flyout page", () =>
                FindButton((ContentPage)((FlyoutPage)window.Page).Flyout, "Close demo"),
                () => window.Page is FlyoutPage);
            await CheckStandalone("Open the Shell demo", () =>
                FindButton((ContentPage)((ShellDemo)window.Page).CurrentPage, "Return to gallery"),
                () => window.Page is ShellDemo);

            await gallery.GoToAsync("//gallery-blazor");
            await Until(() => gallery.CurrentPage is BlazorWebViewDemoPage { Handler.PlatformView: UIElement },
                "Blazor page reopens");
            var blazorPage = (BlazorWebViewDemoPage)gallery.CurrentPage;
            var blazor = ((VerticalStackLayout)blazorPage.Content).Children.OfType<UWPBlazorWebView>().Single();
            await Until(() => blazor.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 { CoreWebView2: not null },
                "Blazor WebView2 initializes");
            var nativeWebView = (Microsoft.UI.Xaml.Controls.WebView2)blazor.Handler!.PlatformView!;
            var clicked = false;
            for (var i = 0; i < 100; i++)
            {
                var result = await nativeWebView.ExecuteScriptAsync(clicked
                    ? "document.body.innerText"
                    : "document.querySelector('button') ? (document.querySelector('button').click(), 'clicked') : ''");
                if (clicked && result.Contains("Button clicked 1 times", StringComparison.Ordinal))
                    break;
                if (result == "\"clicked\"")
                    clicked = true;
                await Task.Delay(50);
                if (i == 99)
                    throw new TimeoutException("Blazor counter does not respond in the gallery");
            }
            report.AppendLine("PASS: Blazor counter responds in the gallery");

            report.AppendLine("PASS");

            async Task CheckStandalone(string openText, Func<Button> closeButton, Func<bool> isOpen)
            {
                await Invoke(FindButton(navigation, openText));
                await Until(isOpen, $"{openText} opens");
                await Invoke(closeButton());
                await Until(() => ReferenceEquals(window.Page, gallery)
                    && gallery.CurrentPage is NavigationDemoPage, $"{openText} returns to gallery");
            }
        }
        catch (Exception exception)
        {
            report.AppendLine($"FAIL: {exception}");
        }
        finally
        {
            window.Page = previousPage;
            File.WriteAllText(
                Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path, "gallery-checks.log"),
                report.ToString());
        }

        async Task Invoke(Button button)
        {
            await Until(() => button.Handler?.PlatformView is NativeButton, $"{button.Text} is ready");
            new ButtonAutomationPeer((NativeButton)button.Handler!.PlatformView!).Invoke();
        }

        ContentControl? NativeHost() =>
            FocusNavigationChecks.Descendants(global::Windows.UI.Xaml.Window.Current.Content)
                .OfType<ContentControl>()
                .SingleOrDefault(element => AutomationProperties.GetAutomationId(element) == "ShellPageHost");

        async Task Until(Func<bool> condition, string name)
        {
            for (var i = 0; i < 100; i++)
            {
                if (condition())
                {
                    report.AppendLine($"PASS: {name}");
                    return;
                }
                await Task.Delay(50);
            }
            throw new TimeoutException($"{name}; item={gallery.CurrentItem?.Route}, section={gallery.CurrentItem?.CurrentItem?.Route}, content={gallery.CurrentItem?.CurrentItem?.CurrentItem?.Route}, page={gallery.CurrentPage?.GetType().Name}, handler={gallery.CurrentPage?.Handler?.GetType().Name}, root={window.Page?.GetType().Name}, shellHandler={gallery.Handler?.GetType().Name}");
        }
    }

    static Button FindButton(ContentPage page, string text)
    {
        var content = page.Content is ScrollView scroll ? scroll.Content : page.Content;
        return ((VerticalStackLayout)content).Children.OfType<Button>().Single(button => button.Text == text);
    }
}
#endif
