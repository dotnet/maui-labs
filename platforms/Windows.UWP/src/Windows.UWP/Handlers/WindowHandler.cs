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

    internal ModalHost Modals { get; } = new();

#if NET10_0
    // MAUI 10 reports modal navigation only through window events.
    Microsoft.Maui.Controls.Window? _window;

    public override void SetVirtualView(IElement view)
    {
        base.SetVirtualView(view);
        if (view is not Microsoft.Maui.Controls.Window window || ReferenceEquals(window, _window))
            return;

        Unsubscribe();
        _window = window;
        window.ModalPushed += OnModalPushed;
        window.ModalPopped += OnModalPopped;
        foreach (var modal in window.Navigation.ModalStack)
            Push(modal);
    }

    void Unsubscribe()
    {
        if (_window is null)
            return;
        _window.ModalPushed -= OnModalPushed;
        _window.ModalPopped -= OnModalPopped;
        _window = null;
    }

    void Push(Microsoft.Maui.Controls.Page modal) =>
        Modals.Push(modal, () => (UIElement)modal.ToPlatform(MauiContext!));

    void OnModalPushed(object? sender, Microsoft.Maui.Controls.ModalPushedEventArgs e) => Push(e.Modal);

    void OnModalPopped(object? sender, Microsoft.Maui.Controls.ModalPoppedEventArgs e) => Modals.Pop(e.Modal);
#endif

    protected override void DisconnectHandler(XWindow platformView)
    {
#if NET10_0
        Unsubscribe();
#endif
        Modals.Clear();
        Modals.Page = null;
        base.DisconnectHandler(platformView);
    }

    static void MapRequestDisplayDensity(WindowHandler handler, IWindow window, object? args)
    {
        if (args is DisplayDensityRequest request)
            request.SetResult((float)DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel);
    }

    static void MapContent(WindowHandler handler, IWindow window)
    {
        handler.Modals.Page = (UIElement?)window.Content?.ToPlatform(handler.MauiContext!);
        if (!ReferenceEquals(handler.PlatformView.Content, handler.Modals.Root))
            handler.PlatformView.Content = handler.Modals.Root;
#if NET10_0
        // MAUI 10 empties the modal stack on a page change without raising ModalPopped,
        // possibly after this runs.
        handler.RemoveStaleModals();
        _ = handler.PlatformView.Dispatcher.RunAsync(
            global::Windows.UI.Core.CoreDispatcherPriority.Low, handler.RemoveStaleModals);
#endif
    }

#if NET10_0
    void RemoveStaleModals()
    {
        if (_window is not null)
            Modals.RetainOnly(_window.Navigation.ModalStack);
    }
#endif
}
