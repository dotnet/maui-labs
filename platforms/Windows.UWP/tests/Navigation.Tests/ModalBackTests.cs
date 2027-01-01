using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class ModalBackTests
{
    public ModalBackTests() => DispatcherProvider.SetCurrent(new BackRouterTests.InlineDispatcherProvider());

    sealed class BlockingPage : ContentPage
    {
        protected override bool OnBackButtonPressed() => true;
    }

    [Fact]
    public async Task GoBack_WithModal_PopsOnlyTheTopModal()
    {
        var window = new Window(new ContentPage());
        await window.Navigation.PushModalAsync(new ContentPage());
        var first = window.Navigation.ModalStack[0];
        await window.Navigation.PushModalAsync(new ContentPage());

        Assert.True(BackRouter.GoBackInWindow(window));

        Assert.Same(first, Assert.Single(window.Navigation.ModalStack));
    }

    [Fact]
    public async Task GoBack_WhenModalHandlesIt_KeepsTheModal()
    {
        var window = new Window(new ContentPage());
        await window.Navigation.PushModalAsync(new BlockingPage());

        Assert.True(BackRouter.GoBackInWindow(window));

        Assert.Single(window.Navigation.ModalStack);
    }

    [Fact]
    public void GoBack_AtRootWithoutModals_IsLeftToTheSystem() =>
        Assert.False(BackRouter.GoBackInWindow(new Window(new ContentPage())));
}
