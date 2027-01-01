#if DEBUG
using System.Text;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Maui = Microsoft.Maui.Controls;
using XAutomationProperties = global::Windows.UI.Xaml.Automation.AutomationProperties;

using UwpSample.Pages;

namespace UwpSample.TestScenarios;

/// <summary>Opt-in checks of Shell routes, native section selection, back, and page hosting.</summary>
static class ShellChecks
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
        var dispatcher = global::Windows.System.DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("The UI dispatcher is unavailable.");
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new CheckSynchronizationContext(dispatcher));
        try { Run(); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    sealed class CheckSynchronizationContext(global::Windows.System.DispatcherQueue dispatcher) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (!dispatcher.TryEnqueue(() =>
            {
                var previous = Current;
                SetSynchronizationContext(this);
                try { callback(state); }
                finally { SetSynchronizationContext(previous); }
            }))
                throw new InvalidOperationException("The UI dispatcher rejected a Shell check.");
        }
    }

    static async void Run()
    {
        var report = new StringBuilder();
        var app = (Maui.Application)((MauiUWPApplication)global::Windows.UI.Xaml.Application.Current).Application;
        var window = app.Windows[0];
        var previousPage = window.Page;
        var shell = new ShellDemo();

        try
        {
            window.Page = shell;
            await Until(() => NativeHost()?.Content is not null, "Shell displays its selected page");
            CheckHostedPage(shell, "Initial page is hosted");

            var tabs = Find<Pivot>("ShellTabs")
                ?? throw new InvalidOperationException("The native Shell Pivot is missing.");
            Check(tabs.Items.Count == 2, "Workspace sections appear as native tabs");

            tabs.SelectedIndex = 1;
            await Until(() => shell.CurrentItem?.CurrentItem?.Route == ShellDemo.SettingsRoute,
                "Native Pivot selection updates the Shell section");
            CheckHostedPage(shell, "Selected section page is hosted");

            tabs.SelectedIndex = 0;
            await Until(() => shell.CurrentItem?.CurrentItem?.Route == ShellDemo.HomeRoute,
                "Native Pivot can return to the first section");

            await shell.GoToAsync($"//{ShellDemo.ReportsRoute}");
            await Until(() => shell.CurrentItem?.Route == ShellDemo.ReportsRoute,
                "Absolute item route selects the reports flyout item");
            CheckHostedPage(shell, "Reports page is hosted");

            await shell.GoToAsync($"//{ShellDemo.WorkspaceRoute}/{ShellDemo.HomeRoute}");
            await Until(() => shell.CurrentItem?.Route == ShellDemo.WorkspaceRoute,
                "Absolute section route returns to workspace");
            await shell.GoToAsync($"{ShellDemo.DetailRoute}?message=Shell%20query%20passed");
            await Until(() => shell.CurrentPage is ShellDemo.ShellDetailPage { MessageText: "Shell query passed" },
                "Registered route receives its query value");
            CheckHostedPage(shell, "Routed page is hosted");

            Check(shell.SendBackButtonPressed(), "Shell handles back from a routed page");
            await Until(() => shell.CurrentPage?.Title == "Shell home", "Shell back returns to the selected section");
            CheckHostedPage(shell, "Back restores the selected page host");

            var splitView = Find<SplitView>();
            shell.FlyoutIsPresented = true;
            await Until(() => splitView?.IsPaneOpen == true, "Shell flyout opens");
            splitView!.IsPaneOpen = false;
            await Until(() => !shell.FlyoutIsPresented, "Native pane dismissal updates Shell state");

            var failedRoute = false;
            try
            {
                await shell.GoToAsync("//uwp-shell-route-that-does-not-exist");
            }
            catch (Exception)
            {
                failedRoute = true;
            }
            Check(failedRoute, "Unknown absolute route fails instead of being ignored");

            for (var i = 0; i < 3; i++)
            {
                await shell.GoToAsync($"{ShellDemo.DetailRoute}?message=Repeat%20{i}");
                await Until(() => shell.CurrentPage is ShellDemo.ShellDetailPage, $"Repeated navigation {i + 1} opens detail");
                CheckHostedPage(shell, $"Repeated navigation {i + 1} hosts the active page");
                Check(shell.SendBackButtonPressed(), $"Repeated navigation {i + 1} handles back");
                await Until(() => shell.CurrentPage?.Title == "Shell home", $"Repeated navigation {i + 1} returns home");
            }

            report.AppendLine("PASS");
        }
        catch (Exception exception)
        {
            report.AppendLine($"FAIL: {exception}");
        }
        finally
        {
            window.Page = previousPage;
            File.WriteAllText(
                Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path, "shell-checks.log"),
                report.ToString());
        }

        void Check(bool condition, string name)
        {
            report.AppendLine($"{(condition ? "PASS" : "FAIL")}: {name}");
            if (!condition)
                throw new InvalidOperationException(name);
        }

        void CheckHostedPage(Shell currentShell, string name)
        {
            var host = NativeHost();
            var page = currentShell.CurrentPage;
            Check(host is not null && page?.Handler?.PlatformView is UIElement pageView
                && ReferenceEquals(host.Content, pageView), name);
        }

        ContentControl? NativeHost() => Find<ContentControl>("ShellPageHost");

        async Task Until(Func<bool> condition, string name)
        {
            for (var attempt = 0; attempt < 100 && !condition(); attempt++)
                await Task.Delay(20);
            Check(condition(), name);
        }
    }

    static T? Find<T>(string? automationId = null) where T : DependencyObject =>
        FocusNavigationChecks.Descendants(global::Windows.UI.Xaml.Window.Current.Content)
            .OfType<T>()
            .FirstOrDefault(element => automationId is null
                || XAutomationProperties.GetAutomationId(element) == automationId);
}
#endif
