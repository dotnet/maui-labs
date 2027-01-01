using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace UwpSample;

public class SampleApplication : Application
{
    protected override Window CreateWindow(IActivationState? activationState) => new(new NavigationPage(new ControlsPage()));
}
