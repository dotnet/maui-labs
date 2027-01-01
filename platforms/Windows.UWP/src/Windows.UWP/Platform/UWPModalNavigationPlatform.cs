#if !NET10_0
using Microsoft.Maui.Controls.Platform;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;
using Windows.UI.Xaml;
using MauiPage = Microsoft.Maui.Controls.Page;

namespace Microsoft.Maui.Platforms.Windows.UWP;

internal sealed class UWPModalNavigationPlatformFactory : IModalNavigationPlatformFactory
{
    public IModalNavigationPlatform CreateModalNavigationPlatform(IModalNavigationHost host) =>
        new UWPModalNavigationPlatform(host);
}

/// <summary>Presents MAUI 11 modal pages in the window's <see cref="ModalHost"/>. No transitions.</summary>
internal sealed class UWPModalNavigationPlatform : IModalNavigationPlatform, IDisposable
{
    readonly IModalNavigationHost _host;

    public UWPModalNavigationPlatform(IModalNavigationHost host) => _host = host;

    ModalHost? Modals => (_host.Window.Handler as WindowHandler)?.Modals;

    public bool IsReady => _host.IsWindowReady && Modals is not null;

    public Task PushModalAsync(MauiPage modal, bool animated)
    {
        var modals = Modals ?? throw new InvalidOperationException("The window handler has not been created.");
        modals.Push(modal, () => (UIElement)modal.ToPlatform(_host.MauiContext));
        return Task.CompletedTask;
    }

    public Task PopModalAsync(MauiPage modal, bool animated)
    {
        Modals?.Pop(modal);
        return Task.CompletedTask;
    }

    public void PageAttached()
    {
    }

    public void Dispose() => Modals?.Clear();
}
#endif
