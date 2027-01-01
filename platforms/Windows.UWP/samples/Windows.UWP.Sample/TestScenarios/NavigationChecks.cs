#if DEBUG
using System.Collections.ObjectModel;
using System.Text;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.UWP;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Maui = Microsoft.Maui.Controls;
using Button = global::Windows.UI.Xaml.Controls.Button;
using AutomationProperties = global::Windows.UI.Xaml.Automation.AutomationProperties;

namespace UwpSample.TestScenarios;

/// <summary>Opt-in checks of the navigation handlers against the deployed sample's native tree.</summary>
static class NavigationChecks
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
        var previous = SynchronizationContext.Current;
        var dispatcher = global::Windows.System.DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("The UI dispatcher is unavailable.");
        SynchronizationContext.SetSynchronizationContext(new CheckSynchronizationContext(dispatcher));
        try
        {
            Run();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    sealed class CheckSynchronizationContext(global::Windows.System.DispatcherQueue dispatcher) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (!dispatcher.TryEnqueue(() =>
            {
                var previous = Current;
                SetSynchronizationContext(this);
                try
                {
                    callback(state);
                }
                finally
                {
                    SetSynchronizationContext(previous);
                }
            }))
                throw new InvalidOperationException("The UI dispatcher rejected a navigation check.");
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
            var animationsEnabled = new global::Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
            var push = navigation.PushAsync(details, true);
            if (animationsEnabled)
                Check(!push.IsCompleted, "Animated push waits for the transition");
            await push.WaitAsync(TimeSpan.FromSeconds(5));
            Check(ReferenceEquals(navigation.CurrentPage, details), "PushAsync completes");
            await Until(BackShown, "Back button is shown after push");
            await Until(() => HasFocus(details), "Focus moves into the pushed page");

            await navigation.PopAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check(ReferenceEquals(navigation.CurrentPage, rootPage), "PopAsync completes");
            await Until(() => !BackShown(), "Back button is hidden after pop");
            await Until(() => HasFocus(rootPage), "Focus returns to the previous page");

            var immediate = Page("Immediate");
            await navigation.PushAsync(immediate, false).WaitAsync(TimeSpan.FromSeconds(5));
            Check(ReferenceEquals(navigation.CurrentPage, immediate), "Non-animated push completes");
            await navigation.PopAsync(false).WaitAsync(TimeSpan.FromSeconds(5));
            Check(ReferenceEquals(navigation.CurrentPage, rootPage), "Non-animated pop completes");

            var concurrentFirst = Page("Concurrent first");
            var concurrentSecond = Page("Concurrent second");
            var firstPush = navigation.PushAsync(concurrentFirst, true);
            var secondPush = navigation.PushAsync(concurrentSecond, true);
            await Task.WhenAll(firstPush, secondPush).WaitAsync(TimeSpan.FromSeconds(5));
            Check(ReferenceEquals(navigation.CurrentPage, concurrentSecond), "Overlapping pushes complete in order");
            await navigation.PopToRootAsync(false).WaitAsync(TimeSpan.FromSeconds(5));

            await navigation.PushAsync(Page("Again")).WaitAsync(TimeSpan.FromSeconds(5));
            await Until(BackShown, "Back button is shown again");
            new ButtonAutomationPeer(Find<Button>("NavigationBack")!).Invoke();
            await Until(() => ReferenceEquals(navigation.CurrentPage, rootPage), "Back button pops");

            var interruptedPush = navigation.PushAsync(Page("Interrupted"), true);
            window.Page = Page("Replacement after interrupted push");
            await interruptedPush.WaitAsync(TimeSpan.FromSeconds(5));
            Check(interruptedPush.IsCompletedSuccessfully, "Replacing the root completes an interrupted push");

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
            Check(SendBack(window), "Back is handled while the flyout is open");
            await Until(() => !split.IsPaneOpen, "Back closes the pane");

            var host = Page("Host");
            window.Page = host;
            await Until(() => HasFocus(host), "Host page has focus");

            var modal = Page("Modal");
            var modalPush = host.Navigation.PushModalAsync(modal, true);
            if (animationsEnabled)
                Check(!modalPush.IsCompleted, "Animated modal push waits for the transition");
            await modalPush.WaitAsync(TimeSpan.FromSeconds(5));
            await Until(() => HasFocus(modal), "Focus moves into the modal page");
            Check(!IsShown(host), "Modal page covers the window's page");
            var stacked = Page("Stacked");
            await host.Navigation.PushModalAsync(stacked).WaitAsync(TimeSpan.FromSeconds(5));
            await Until(() => HasFocus(stacked) && !IsShown(modal), "Second modal covers the first");
            await host.Navigation.PopModalAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Until(() => HasFocus(modal), "Focus returns to the first modal");
            await host.Navigation.PopModalAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Until(() => HasFocus(host), "Focus returns to the window's page");

            var immediateModal = Page("Immediate modal");
            await host.Navigation.PushModalAsync(immediateModal, false).WaitAsync(TimeSpan.FromSeconds(5));
            Check(IsShown(immediateModal), "Non-animated modal is shown");
            await host.Navigation.PopModalAsync(false).WaitAsync(TimeSpan.FromSeconds(5));
            Check(IsShown(host), "Non-animated modal pop restores page");

            await host.Navigation.PushModalAsync(Page("Discarded")).WaitAsync(TimeSpan.FromSeconds(5));
            var replacement = Page("Replacement");
            window.Page = replacement;
            await Until(() => IsShown(replacement), "Replacing the window's page removes modals");

            var interruptedHost = Page("Interrupted modal host");
            window.Page = interruptedHost;
            await Until(() => HasFocus(interruptedHost), "Interrupted modal host has focus");
            var interruptedModal = interruptedHost.Navigation.PushModalAsync(Page("Interrupted modal"), true);
            window.Page = replacement;
            await interruptedModal.WaitAsync(TimeSpan.FromSeconds(5));
            await Until(() => IsShown(replacement), "Replacing the page during a modal transition completes");

            var alert = replacement.DisplayAlertAsync("First", "Message", "Yes", "No");
            var queued = replacement.DisplayAlertAsync("Second", "Message", "OK");
            var sheet = replacement.DisplayActionSheetAsync("Sheet", "Cancel", null, "Copy");
            var prompt = replacement.DisplayPromptAsync("Prompt", "Message", initialValue: "value");
            await Until(() => Dialog()?.Title as string == "First", "Alert is shown");
            Dialog()!.Hide();
            Check(!await alert.WaitAsync(TimeSpan.FromSeconds(5)), "Dismissed alert returns false");
            await Until(() => Dialog()?.Title as string == "Second", "Queued alert is shown next");
            Dialog()!.Hide();
            await queued.WaitAsync(TimeSpan.FromSeconds(5));

            await Until(() => Dialog()?.Title as string == "Sheet", "Queued action sheet is shown");
            var option = FocusNavigationChecks.Descendants(Dialog()!).OfType<Button>()
                .First(b => b.Content as string == "Copy");
            new ButtonAutomationPeer(option).Invoke();
            Check(await sheet.WaitAsync(TimeSpan.FromSeconds(5)) == "Copy", "Action sheet returns the chosen option");

            await Until(() => Dialog()?.Title as string == "Prompt", "Queued prompt is shown");
            Dialog()!.Hide();
            Check(await prompt.WaitAsync(TimeSpan.FromSeconds(5)) is null, "Cancelled prompt returns null");

            var choices = new ObservableCollection<PickerOption> { new("One"), new("Two") };
            var picker = new Maui.Picker
            {
                Title = "Choose",
                ItemsSource = choices,
                ItemDisplayBinding = new Maui.Internals.TypedBinding<PickerOption, string>(
                    option => (option.Name, true), null, null),
            };
            var date = new Maui.DatePicker { Date = null, MinimumDate = new DateTime(2020, 1, 1), MaximumDate = new DateTime(2030, 12, 31), Format = "yyyy-MM-dd" };
            var time = new Maui.TimePicker { Time = null, Format = "HH:mm:ss" };
            replacement.Content = new Maui.VerticalStackLayout { Children = { picker, date, time } };
            await Until(() => picker.Handler?.PlatformView is ComboBox { IsLoaded: true }
                && date.Handler?.PlatformView is Button { IsLoaded: true }
                && time.Handler?.PlatformView is Button { IsLoaded: true }, "Picker controls are loaded");
            var combo = (ComboBox)picker.Handler!.PlatformView!;
            var dateButton = (Button)date.Handler!.PlatformView!;
            var timeButton = (Button)time.Handler!.PlatformView!;
            Check(combo.Items.Count == 2 && combo.Items[0] as string == "One", "Picker displays bound items");
            picker.SelectedIndex = 1;
            Check(combo.SelectedIndex == 1, "Picker selection updates native control");
            choices.Add(new PickerOption("Three"));
            Check(combo.Items.Count == 3 && combo.SelectedIndex == 1, "Adding an item preserves selection");
            combo.SelectedIndex = 2;
            Check(ReferenceEquals(picker.SelectedItem, choices[2]), "Native selection updates SelectedItem");
            picker.IsOpen = true;
            await Until(() => combo.IsDropDownOpen, "Picker opens programmatically");
            combo.IsDropDownOpen = false;
            await Until(() => !picker.IsOpen, "Native picker close updates IsOpen");

            date.IsOpen = true;
            await Until(() => PopupButton("AcceptButton") is not null, "Date flyout opens");
            date.IsOpen = false;
            await Until(() => PopupButton("AcceptButton") is null, "Date flyout closes");
            Check(date.Date is null, "Cancelling a date preserves null");
            date.IsOpen = true;
            await Until(() => PopupButton("AcceptButton") is not null, "Date flyout reopens");
            new ButtonAutomationPeer(PopupButton("AcceptButton")!).Invoke();
            await Until(() => !date.IsOpen, "Confirming date closes the flyout");
            Check(date.Date is not null, "Confirming provisional date sets a value");
            date.Date = new DateTime(2024, 3, 14);
            Check(dateButton.Content as string == "2024-03-14", "Date format and value update");

            time.IsOpen = true;
            await Until(() => PopupButton("AcceptButton") is not null, "Time flyout opens");
            time.IsOpen = false;
            await Until(() => PopupButton("AcceptButton") is null, "Time flyout closes");
            Check(time.Time is null, "Cancelling a time preserves null");
            time.Time = new TimeSpan(0, 13, 24, 45, 600);
            time.IsOpen = true;
            await Until(() => PopupButton("AcceptButton") is not null, "Time flyout reopens");
            new ButtonAutomationPeer(PopupButton("AcceptButton")!).Invoke();
            await Until(() => !time.IsOpen, "Confirming time closes the flyout");
            Check(time.Time == new TimeSpan(0, 13, 24, 45, 600), "Confirming time preserves seconds and fractions");
            Check(timeButton.Content as string == "13:24:45", "Time format and value update");
            date.IsOpen = true;
            await Until(() => PopupButton("AcceptButton") is not null, "Date flyout opens before disconnect");
            date.Handler!.DisconnectHandler();
            await Until(() => PopupButton("AcceptButton") is null, "Disconnect dismisses date flyout");

            var animated = new Maui.Button { Text = "Animation" };
            replacement.Content = animated;
            await Until(() => animated.Handler?.PlatformView is FrameworkElement, "Animated control is loaded");
            animated.AnchorX = 0.25;
            animated.AnchorY = 0.75;
            animated.RotationX = 12;
            animated.RotationY = 18;
            animated.Scale = 1.5;
            animated.ScaleX = 2;
            var native = (FrameworkElement)animated.Handler!.PlatformView!;
            var transform = (CompositeTransform)native.RenderTransform;
            var projection = (PlaneProjection)native.Projection;
            Check(transform.ScaleX == 3 && transform.ScaleY == 1.5, "Scale mappings multiply");
            Check(native.RenderTransformOrigin.X == 0.25 && native.RenderTransformOrigin.Y == 0.75,
                "Transform anchors are mapped");
            Check(projection.RotationX == 12 && projection.RotationY == 18, "3D rotations are mapped");
            if (animationsEnabled)
            {
                var ticker = (Microsoft.Maui.Animations.ITicker)animated.Handler.MauiContext!.Services
                    .GetService(typeof(Microsoft.Maui.Animations.ITicker))!;
                var ticked = new TaskCompletionSource<int>();
                var fire = ticker.Fire;
                var uiThread = Environment.CurrentManagedThreadId;
                try
                {
                    ticker.Fire = () => ticked.TrySetResult(Environment.CurrentManagedThreadId);
                    ticker.Start();
                    ticker.Start();
                    Check(ticker.IsRunning, "Animation ticker starts");
                    Check(await ticked.Task.WaitAsync(TimeSpan.FromSeconds(5)) == uiThread, "Animation ticks on UI thread");
                    ticker.Stop();
                    ticker.Stop();
                    Check(!ticker.IsRunning, "Animation ticker stops");
                }
                finally
                {
                    ticker.Stop();
                    ticker.Fire = fire;
                }
                await animated.TranslateToAsync(30, 20, 200).WaitAsync(TimeSpan.FromSeconds(5));
                Check(transform.TranslateX == 30 && transform.TranslateY == 20, "Translation animation reaches native view");
                await animated.FadeToAsync(0.5, 200).WaitAsync(TimeSpan.FromSeconds(5));
                Check(Math.Abs(native.Opacity - 0.5) < 0.001, "Fade animation reaches native view");
            }
            else
                report.AppendLine("SKIP: View animation checks (Windows animations are disabled)");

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

    static bool SendBack(Maui.Window window)
    {
        var type = typeof(MauiUWPApplication).Assembly.GetType("Microsoft.Maui.Platforms.Windows.UWP.BackRouter")
            ?? throw new InvalidOperationException("The UWP back router is unavailable.");
        var method = type.GetMethod("GoBackInWindow")
            ?? throw new InvalidOperationException("The UWP window back route is unavailable.");
        return (bool)method.Invoke(null, [window])!;
    }

    static Maui.ContentPage Page(string title) => new()
    {
        Title = title,
        Content = new Maui.Button { Text = $"{title} button" },
    };

    sealed record PickerOption(string Name);

    static T? Find<T>(string? automationId = null) where T : DependencyObject =>
        FocusNavigationChecks.Descendants(global::Windows.UI.Xaml.Window.Current.Content)
            .OfType<T>()
            .FirstOrDefault(e => automationId is null || AutomationProperties.GetAutomationId(e) == automationId);

    static bool BackShown() => Find<Button>("NavigationBack")?.Visibility == Visibility.Visible;

    static ContentDialog? Dialog() =>
        VisualTreeHelper.GetOpenPopups(global::Windows.UI.Xaml.Window.Current)
            .Select(popup => popup.Child)
            .Where(child => child is not null)
            .SelectMany(child => new[] { child }.Concat(FocusNavigationChecks.Descendants(child)))
            .OfType<ContentDialog>()
            .FirstOrDefault();

    static Button? PopupButton(string name) =>
        VisualTreeHelper.GetOpenPopups(global::Windows.UI.Xaml.Window.Current)
            .Select(popup => popup.Child)
            .Where(child => child is not null)
            .SelectMany(child => new[] { child }.Concat(FocusNavigationChecks.Descendants(child)))
            .OfType<Button>()
            .FirstOrDefault(button => button.Name == name);

    static bool IsShown(Maui.Page page)
    {
        if (page.Handler?.PlatformView is not FrameworkElement { IsLoaded: true } native)
            return false;
        for (DependencyObject? element = native; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is UIElement { Visibility: Visibility.Collapsed })
                return false;
        }
        return true;
    }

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
