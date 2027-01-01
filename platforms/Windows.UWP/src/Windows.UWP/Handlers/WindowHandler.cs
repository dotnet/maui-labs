using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using Windows.Graphics.Display;
using Windows.UI.Xaml;
using XWindow = global::Windows.UI.Xaml.Window;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Shows the MAUI window's page in the current UWP window. Xbox has a single window.</summary>
public class WindowHandler : ElementHandler<IWindow, XWindow>
{
    public static readonly IPropertyMapper<IWindow, WindowHandler> Mapper =
        new PropertyMapper<IWindow, WindowHandler>(ElementMapper)
        {
            [nameof(IWindow.Content)] = MapContent,
        };

    public static readonly CommandMapper<IWindow, WindowHandler> CommandMapper = new(ElementCommandMapper)
    {
        [nameof(IWindow.RequestDisplayDensity)] = MapRequestDisplayDensity,
    };

    public WindowHandler() : base(Mapper, CommandMapper)
    {
    }

    protected override XWindow CreatePlatformElement() => XWindow.Current;

    static void MapRequestDisplayDensity(WindowHandler handler, IWindow window, object? args)
    {
        if (args is DisplayDensityRequest request)
            request.SetResult((float)DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel);
    }

    static void MapContent(WindowHandler handler, IWindow window) =>
        handler.PlatformView.Content = (UIElement?)window.Content?.ToPlatform(handler.MauiContext!);
}
