using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace UwpSample.Pages;

public class ControlsPage : ContentPage
{
    internal VerticalStackLayout ControlsLayout { get; }
    internal Border Card { get; }
    internal Image Picture { get; }

    public ControlsPage()
    {
        Title = "Controls and gestures";
        var status = new Label { Text = "Interact with a control", AutomationId = "Status" };
        void Report(string message) => status.Text = message;

        var button = new Button { Text = "Click me", AutomationId = "ControlsButton" };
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

        Picture = new Image
        {
            Source = "Picture.png", HeightRequest = 120, Aspect = Aspect.AspectFit, AutomationId = "ControlsPicture",
        };
        var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        doubleTap.Tapped += (_, _) => Report("Picture double tapped");
        Picture.GestureRecognizers.Add(doubleTap);

        var taps = 0;
        Card = new Border
        {
            AutomationId = "ControlsCard",
            Stroke = Colors.CornflowerBlue,
            StrokeThickness = 3,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = 16,
            Content = new Label { Text = "Tap or click this card (gamepad: focus it and press A)" },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Report($"Card tapped {++taps} time(s)");
        Card.GestureRecognizers.Add(tap);

        ControlsLayout = new VerticalStackLayout
        {
            Padding = new Thickness(48, 27),
            Spacing = 12,
            Children =
            {
                new Label { Text = "Hello from .NET MAUI on UWP", FontSize = 28, TextColor = Colors.CornflowerBlue },
                status,
                new Label { Text = "Custom font: Open Sans", FontFamily = "OpenSans", FontSize = 20 },
                Picture,
                Card,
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
            },
        };
        for (var i = 1; i <= 10; i++)
            ControlsLayout.Children.Add(new Label { Text = $"Scroll row {i}" });
        Content = new ScrollView { Content = ControlsLayout };
    }
}
