using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using System.Collections.ObjectModel;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;

namespace UwpSample;

/// <summary>One of each supported control; the status line shows that input reaches MAUI.</summary>
public class ControlsPage : ContentPage
{
    public ControlsPage()
    {
        var status = new Label { Text = "Interact with a control", AutomationId = "Status" };
        void Report(string message) => status.Text = message;

        var button = new Button { Text = "Click me" };
        var clicks = 0;
        button.Clicked += (_, _) => Report($"Button clicked {++clicks} time(s)");

        var entry = new Entry { Placeholder = "Entry: type and press Enter", MaxLength = 40 };
        entry.TextChanged += (_, e) => Report($"Entry: {e.NewTextValue}");
        entry.Completed += (_, _) => Report($"Entry completed: {entry.Text}");

        var password = new Entry { Placeholder = "Password", IsPassword = true };
        password.TextChanged += (_, e) => Report($"Password length: {e.NewTextValue?.Length ?? 0}");

        var editor = new Editor { Placeholder = "Editor: multiple lines", HeightRequest = 100 };
        editor.TextChanged += (_, e) => Report($"Editor length: {e.NewTextValue?.Length ?? 0}");

        var toggle = new Switch();
        toggle.Toggled += (_, e) => Report($"Switch: {e.Value}");

        var checkBox = new CheckBox();
        checkBox.CheckedChanged += (_, e) => Report($"CheckBox: {e.Value}");

        var progress = new ProgressBar { Progress = 0.25 };
        var slider = new Slider { Maximum = 100, Value = 25 };
        slider.ValueChanged += (_, e) =>
        {
            progress.Progress = e.NewValue / 100;
            Report($"Slider: {e.NewValue:F0}");
        };

        var indicator = new ActivityIndicator { IsRunning = true };
        var indicatorButton = new Button { Text = "Start or stop the activity indicator" };
        indicatorButton.Clicked += (_, _) => indicator.IsRunning = !indicator.IsRunning;

        var choices = new ObservableCollection<string> { "First", "Second", "Third" };
        var picker = new Picker { Title = "Choose an item", ItemsSource = choices };
        picker.SelectedIndexChanged += (_, _) => Report($"Picker: {picker.SelectedItem ?? "none"}");
        var addChoice = new Button { Text = "Add a picker item" };
        addChoice.Clicked += (_, _) => choices.Add($"Item {choices.Count + 1}");
        var datePicker = new DatePicker
        {
            Date = null, MinimumDate = new DateTime(2020, 1, 15),
            MaximumDate = new DateTime(2030, 11, 20), Format = "dddd, d MMMM yyyy",
        };
        datePicker.DateSelected += (_, e) => Report($"Date: {e.NewDate:d}");
        var timePicker = new TimePicker { Time = null, Format = "HH:mm:ss" };
        timePicker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TimePicker.Time))
                Report($"Time: {timePicker.Time}");
        };
        var resetPickers = new Button { Text = "Clear date and time" };
        resetPickers.Clicked += (_, _) => { datePicker.Date = null; timePicker.Time = null; };

        const string preferencesContainer = "UwpSample.Essentials";
        const string preferenceKey = "sample-text";
        var essentialsInfo = new Label { Text = "Show app, device and display information" };
        var showEssentials = new Button { Text = "Show Essentials information" };
        showEssentials.Clicked += (_, _) =>
        {
            try
            {
                var display = DeviceDisplay.Current.MainDisplayInfo;
                essentialsInfo.Text = $"{AppInfo.Current.Name} {AppInfo.Current.VersionString}\n" +
                    $"{DeviceInfo.Current.Platform} / {DeviceInfo.Current.Idiom} / {DeviceInfo.Current.VersionString}\n" +
                    $"{display.Width} x {display.Height}, density {display.Density:F2}\n" +
                    $"App data: {FileSystem.Current.AppDataDirectory}";
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException
                or UnauthorizedAccessException or InvalidOperationException)
            {
                essentialsInfo.Text = $"Essentials error: {exception.Message}";
            }
        };
        var preference = new Entry
        {
            Placeholder = "Preference (persists across restarts)",
            Text = Preferences.Default.Get(preferenceKey, string.Empty, preferencesContainer),
        };
        var savePreference = new Button { Text = "Save preference" };
        savePreference.Clicked += (_, _) =>
        {
            Preferences.Default.Set(preferenceKey, preference.Text, preferencesContainer);
            essentialsInfo.Text = "Preference saved. Restart the app to check persistence.";
        };
        var clearPreference = new Button { Text = "Remove preference" };
        clearPreference.Clicked += (_, _) =>
        {
            Preferences.Default.Remove(preferenceKey, preferencesContainer);
            preference.Text = string.Empty;
            essentialsInfo.Text = "Preference removed.";
        };

        var picture = new Image { Source = "Picture.png", HeightRequest = 120, Aspect = Aspect.AspectFit };

        var taps = 0;
        var card = new Border
        {
            Stroke = Colors.CornflowerBlue,
            StrokeThickness = 3,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = 16,
            Content = new Label { Text = "Tap or click this card (gamepad: focus it and press A)" },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Report($"Card tapped {++taps} time(s)");
        card.GestureRecognizers.Add(tap);

        var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        doubleTap.Tapped += (_, _) => Report("Picture double tapped");
        picture.GestureRecognizers.Add(doubleTap);

        var push = new Button { Text = "Push a details page" };
        push.Clicked += async (_, _) => await Navigation.PushAsync(NavigationDemos.Details(1));
        var tabs = new Button { Text = "Open the tabbed page" };
        tabs.Clicked += async (_, _) => await Navigation.PushAsync(NavigationDemos.Tabs());
        var flyout = new Button { Text = "Open the flyout page" };
        flyout.Clicked += (_, _) => Window!.Page = NavigationDemos.Flyout();
        var shell = new Button { Text = "Open the Shell demo" };
        shell.Clicked += (_, _) => Window!.Page = new ShellDemo();
        var webView = new Button { Text = "Open the WebView demo" };
        webView.Clicked += (_, _) => Window!.Page = new WebViewDemoPage();
        var blazorWebView = new Button { Text = "Open the BlazorWebView demo" };
        blazorWebView.Clicked += (_, _) => Window!.Page = new BlazorWebViewDemoPage();
        var collection = new Button { Text = "Open CollectionView demo" };
        collection.Clicked += async (_, _) => await Navigation.PushAsync(new CollectionDemoPage());
        var shapes = new Button { Text = "Open shapes demo" };
        shapes.Clicked += async (_, _) => await Navigation.PushAsync(new ShapesDemoPage());

        var alert = new Button { Text = "Show an alert" };
        alert.Clicked += async (_, _) =>
            Report($"Alert returned {await DisplayAlertAsync("Alert", "Accept or cancel?", "Accept", "Cancel")}");
        var actionSheet = new Button { Text = "Show an action sheet" };
        actionSheet.Clicked += async (_, _) =>
            Report($"Action sheet returned {await DisplayActionSheetAsync("Pick one", "Cancel", "Delete", "Copy", "Share")}");
        var prompt = new Button { Text = "Show a prompt" };
        prompt.Clicked += async (_, _) =>
            Report($"Prompt returned {await DisplayPromptAsync("Prompt", "Enter a number", keyboard: Keyboard.Numeric) ?? "nothing"}");
        var modal = new Button { Text = "Push a modal page" };
        modal.Clicked += async (_, _) => await Navigation.PushModalAsync(NavigationDemos.Modal(1));
        var animation = new Button { Text = "Animate this button" };
        animation.Clicked += async (_, _) =>
        {
            await animation.TranslateToAsync(40, 0, 300);
            await animation.RotateToAsync(15, 200);
            await animation.FadeToAsync(0.5, 200);
            await animation.FadeToAsync(1, 200);
            await Task.WhenAll(animation.TranslateToAsync(0, 0, 300), animation.RotateToAsync(0, 300));
        };

        var layout = new VerticalStackLayout
        {
            // Stay inside the TV-safe area on Xbox.
            Padding = new Thickness(48, 27),
            Spacing = 12,
            Children =
            {
                new Label { Text = "Hello from .NET MAUI on UWP", FontSize = 28, TextColor = Colors.CornflowerBlue },
                status,
                new Label { Text = "Custom font: Open Sans", FontFamily = "OpenSans", FontSize = 20 },
                picture,
                card,
                button,
                entry,
                password,
                editor,
                toggle,
                checkBox,
                slider,
                progress,
                indicator,
                indicatorButton,
                picker,
                addChoice,
                new Label { Text = "Date (empty until confirmed)" },
                datePicker,
                new Label { Text = "Time (empty until confirmed)" },
                timePicker,
                resetPickers,
                showEssentials,
                essentialsInfo,
                preference,
                savePreference,
                clearPreference,
                push,
                tabs,
                flyout,
                shell,
                webView,
                blazorWebView,
                collection,
                shapes,
                alert,
                actionSheet,
                prompt,
                modal,
                animation,
            },
        };

#if DEBUG
        var collectionChecks = new Button { Text = "Run CollectionView checks (Debug)" };
        collectionChecks.Clicked += (_, _) =>
        {
            Report("CollectionView checks write collection-checks.log to LocalState.");
            CollectionChecks.RunWhenLoaded();
        };
        layout.Children.Add(collectionChecks);

        var shellChecks = new Button { Text = "Run Shell checks (Debug)" };
        shellChecks.Clicked += (_, _) =>
        {
            Report("Shell checks write shell-checks.log to LocalState.");
            ShellChecks.RunWhenLoaded();
        };
        layout.Children.Add(shellChecks);

        var webViewChecks = new Button { Text = "Run WebView checks (Debug)" };
        webViewChecks.Clicked += (_, _) =>
        {
            Report("WebView checks write webview-checks.log to LocalState.");
            WebViewChecks.RunWhenLoaded();
        };
        layout.Children.Add(webViewChecks);
#endif
        for (var i = 1; i <= 10; i++)
            layout.Children.Add(new Label { Text = $"Scroll row {i}" });

        Title = "Controls";
        Content = new ScrollView { Content = layout };
    }
}
