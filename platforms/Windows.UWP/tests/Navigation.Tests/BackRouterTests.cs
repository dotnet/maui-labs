using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class BackRouterTests
{
    public BackRouterTests() => DispatcherProvider.SetCurrent(new InlineDispatcherProvider());

    static ContentPage Page(string title = "page") => new() { Title = title };

    // Stands in for the native handler, which reports completion the same way.
    static void Finish(NavigationPage navigation) =>
        ((IStackNavigation)navigation).NavigationFinished(navigation.Navigation.NavigationStack.ToList<IView>());

    static async Task<NavigationPage> PushedAsync()
    {
        var navigation = new NavigationPage(Page("root"));
        var push = navigation.PushAsync(Page("details"));
        Finish(navigation);
        await push;
        return navigation;
    }

    [Fact]
    public void GoBack_AtRoot_IsLeftToTheSystem()
    {
        Assert.False(BackRouter.GoBack(null));
        Assert.False(BackRouter.GoBack(Page()));
        Assert.False(BackRouter.GoBack(new NavigationPage(Page())));
    }

    [Fact]
    public void GoBack_WithPresentedShellFlyout_ClosesFlyout()
    {
        var shell = new Shell { FlyoutIsPresented = true };

        Assert.True(BackRouter.GoBack(shell));

        Assert.False(shell.FlyoutIsPresented);
    }

    [Fact]
    public async Task GoBack_WithPushedPage_PopsIt()
    {
        var navigation = await PushedAsync();

        Assert.True(BackRouter.GoBack(navigation));
        Finish(navigation);

        Assert.Equal("root", navigation.CurrentPage.Title);
        Assert.Single(navigation.Navigation.NavigationStack);
    }

    [Fact]
    public async Task GoBack_WithOpenFlyout_ClosesItBeforePopping()
    {
        var navigation = await PushedAsync();
        var flyout = new FlyoutPage { Flyout = Page("menu"), Detail = navigation, IsPresented = true };

        Assert.True(BackRouter.GoBack(flyout));
        Assert.False(flyout.IsPresented);
        Assert.Equal(2, navigation.Navigation.NavigationStack.Count);

        Assert.True(BackRouter.GoBack(flyout));
        Finish(navigation);
        Assert.Single(navigation.Navigation.NavigationStack);
    }

    [Fact]
    public async Task GoBack_InTab_PopsThatTabsStack()
    {
        var navigation = await PushedAsync();
        var tabs = new TabbedPage { Children = { Page("first"), navigation } };
        tabs.CurrentPage = navigation;

        Assert.True(BackRouter.GoBack(tabs));
        Finish(navigation);

        Assert.Single(navigation.Navigation.NavigationStack);
        Assert.Same(navigation, tabs.CurrentPage);
    }

    internal sealed class InlineDispatcherProvider : IDispatcherProvider
    {
        public IDispatcher GetForCurrentThread() => new InlineDispatcher();
    }

    sealed class InlineDispatcher : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => Dispatch(action);

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}
