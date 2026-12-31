using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace UwpSample;

public class SampleApplication : Application
{
    protected override Window CreateWindow(IActivationState? activationState) => new(new ContentPage
    {
        Content = new VerticalStackLayout
        {
            // Stay inside the TV-safe area on Xbox.
            Padding = new Thickness(48, 27),
            Spacing = 12,
            Children =
            {
                new Label { Text = "Hello from .NET MAUI on UWP" },
                new Label { Text = "If both lines are visible, layout works." },
            },
        },
    });
}
