using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platform;
using Windows.UI.Xaml;
using MauiPage = Microsoft.Maui.Controls.Page;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Connects MAUI Shell routing and selection to the native UWP Shell host.</summary>
public sealed class ShellHandler : UWPViewHandler<Shell, ShellContainerView>
{
    public static readonly IPropertyMapper<Shell, ShellHandler> Mapper =
        new PropertyMapper<Shell, ShellHandler>(UWPViewMappers.Properties)
        {
            [nameof(Shell.Items)] = MapItems,
            [nameof(Shell.CurrentItem)] = MapCurrentItem,
            [nameof(Shell.FlyoutBehavior)] = MapFlyout,
            [nameof(Shell.FlyoutIsPresented)] = MapFlyout,
            [nameof(Shell.FlyoutWidth)] = MapFlyout,
            [nameof(Shell.FlyoutBackgroundColor)] = MapFlyout,
            [nameof(Shell.BackgroundColor)] = MapBackground,
        };

    readonly HashSet<INotifyCollectionChanged> _collections = new();
    readonly HashSet<INotifyPropertyChanged> _itemProperties = new();
    Shell? _observedShell;
    MauiPage? _displayedPage;

    public ShellHandler() : base(Mapper)
    {
    }

    protected override ShellContainerView CreatePlatformView() => new();

    public override void SetVirtualView(IView view)
    {
        if (!ReferenceEquals(_observedShell, view as Shell))
        {
            DisconnectShell();
            SetDisplayedPage(null);
        }
        base.SetVirtualView(view);
        ConnectShell();
        Refresh();
    }

    protected override void ConnectHandler(ShellContainerView platformView)
    {
        base.ConnectHandler(platformView);
        platformView.MenuRequested = OnMenuRequested;
        platformView.BackRequested = OnBackRequested;
        platformView.FlyoutItemInvoked = OnFlyoutItemInvoked;
        platformView.SectionSelected = OnSectionSelected;
        ConnectShell();
        Refresh();
    }

    protected override void DisconnectHandler(ShellContainerView platformView)
    {
        DisconnectShell();
        SetDisplayedPage(null);
        platformView.Clear();
        base.DisconnectHandler(platformView);
    }

    void ConnectShell()
    {
        if (ReferenceEquals(_observedShell, VirtualView))
            return;

        DisconnectShell();
        _observedShell = VirtualView;
        if (_observedShell is null)
            return;

        _observedShell.PropertyChanged += OnShellPropertyChanged;
        _observedShell.Navigated += OnShellNavigated;
        UpdateSubscriptions();
    }

    void DisconnectShell()
    {
        if (_observedShell is not null)
        {
            _observedShell.PropertyChanged -= OnShellPropertyChanged;
            _observedShell.Navigated -= OnShellNavigated;
        }

        foreach (var collection in _collections)
            collection.CollectionChanged -= OnItemsChanged;
        _collections.Clear();
        foreach (var item in _itemProperties)
            item.PropertyChanged -= OnItemPropertyChanged;
        _itemProperties.Clear();
        _observedShell = null;
    }

    void SetDisplayedPage(MauiPage? page)
    {
        if (ReferenceEquals(_displayedPage, page))
            return;

        if (_displayedPage is not null)
            _displayedPage.PropertyChanged -= OnDisplayedPagePropertyChanged;
        _displayedPage = page;
        if (_displayedPage is not null)
            _displayedPage.PropertyChanged += OnDisplayedPagePropertyChanged;
        UpdateSubscriptions();
    }

    void OnDisplayedPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ReferenceEquals(sender, _displayedPage)
            && e.PropertyName is nameof(MauiPage.Title) or "TitleView")
            Refresh();
    }

    void UpdateSubscriptions()
    {
        var collections = new HashSet<INotifyCollectionChanged>();
        var properties = new HashSet<INotifyPropertyChanged>();
        var shell = _observedShell;
        if (shell is not null)
        {
            AddCollection(shell.Items, collections);
            AddCollection(shell.ToolbarItems, collections);
            foreach (var item in shell.Items)
            {
                properties.Add(item);
                AddCollection(item.Items, collections);
                foreach (var section in item.Items)
                {
                    properties.Add(section);
                    AddCollection(section.Items, collections);
                }
            }
            if (_displayedPage is not null)
                AddCollection(_displayedPage.ToolbarItems, collections);
        }

        foreach (var removed in _collections.Except(collections))
            removed.CollectionChanged -= OnItemsChanged;
        foreach (var added in collections.Except(_collections))
            added.CollectionChanged += OnItemsChanged;
        _collections.Clear();
        _collections.UnionWith(collections);

        foreach (var removed in _itemProperties.Except(properties))
            removed.PropertyChanged -= OnItemPropertyChanged;
        foreach (var added in properties.Except(_itemProperties))
            added.PropertyChanged += OnItemPropertyChanged;
        _itemProperties.Clear();
        _itemProperties.UnionWith(properties);
    }

    void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateSubscriptions();
        Refresh();
    }

    void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellItem.Title) or nameof(ShellSection.Title)
            or nameof(ShellItem.CurrentItem) or nameof(ShellSection.CurrentItem)
            or nameof(ShellItem.IsEnabled) or nameof(ShellSection.IsEnabled))
            Refresh();
    }

    void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Shell.Items) or nameof(Shell.CurrentItem)
            or nameof(Shell.CurrentPage) or nameof(Shell.FlyoutIsPresented)
            or nameof(Shell.FlyoutBehavior) or nameof(Shell.FlyoutWidth)
            or nameof(Shell.FlyoutBackgroundColor) or nameof(Shell.BackgroundColor)
            or nameof(Shell.FlyoutHeader) or nameof(Shell.FlyoutFooter)
            or nameof(Shell.FlyoutHeaderTemplate) or nameof(Shell.FlyoutFooterTemplate)
            or nameof(Shell.ItemTemplate) or nameof(Shell.MenuItemTemplate)
            or nameof(Shell.FlyoutBackground) or nameof(Shell.FlyoutBackgroundImage)
            or "TitleView")
            Refresh();
    }

    void OnShellNavigated(object? sender, ShellNavigatedEventArgs e) => Refresh();

    void Refresh()
    {
        if (_observedShell is null)
            return;

        var platformView = PlatformView;
        if (platformView is null)
            return;

        if (!platformView.Dispatcher.HasThreadAccess)
        {
            _ = platformView.Dispatcher.RunAsync(
                global::Windows.UI.Core.CoreDispatcherPriority.Normal,
                () => Refresh());
            return;
        }

        if (!ReferenceEquals(_observedShell, VirtualView))
            return;

        var shell = _observedShell;
        ShellConfiguration.Validate(shell, shell.CurrentPage);
        var flyoutItems = shell.Items
            .Where(item => item is not TabBar && item.IsVisible && Shell.GetFlyoutItemIsVisible(item))
            .ToArray();
        platformView.UpdateFlyout(
            flyoutItems,
            shell.CurrentItem,
            shell.FlyoutBehavior,
            shell.FlyoutIsPresented,
            shell.FlyoutWidth,
            shell.FlyoutBackgroundColor);
        platformView.SetShellBackground(shell.BackgroundColor);

        var currentItem = shell.CurrentItem;
        var sections = currentItem is not null && shell.Items.Contains(currentItem)
            ? currentItem.Items.Where(section => section.IsVisible && Shell.GetFlyoutItemIsVisible(section)).ToArray()
            : Array.Empty<ShellSection>();
        platformView.UpdateSections(sections, currentItem?.CurrentItem);

        if (shell.Navigation.ModalStack.Count == 0
            && currentItem?.CurrentItem?.CurrentItem is IShellContentController content)
            content.GetOrCreateContent();

        var page = shell.Navigation.ModalStack.Count == 0 ? shell.CurrentPage : null;
        if (page is null)
        {
            SetDisplayedPage(null);
            platformView.ShowPage(null, string.Empty, showBack: false);
            return;
        }

        var nativePage = (UIElement)page.ToPlatform(MauiContext!);
        var pageChanged = !ReferenceEquals(_displayedPage, page);
        SetDisplayedPage(page);
        platformView.ShowPage(
            nativePage,
            page.Title ?? shell.CurrentItem?.Title ?? string.Empty,
            shell.CurrentItem?.CurrentItem?.Stack.Count > 1);
        if (pageChanged)
            PageFocus.MoveInto(nativePage);
    }

    void OnMenuRequested(bool isPresented)
    {
        if (VirtualView is not { } shell || shell.FlyoutBehavior != FlyoutBehavior.Flyout)
            return;
        shell.FlyoutIsPresented = isPresented;
    }

    void OnBackRequested() => VirtualView?.SendBackButtonPressed();

    async void OnFlyoutItemInvoked(ShellItem item)
    {
        if (VirtualView is not { } shell || !item.IsEnabled)
            return;

        try
        {
            var route = ShellRoutePath.Create(item.Route);
            if (route is null)
                shell.CurrentItem = item;
            else
                await shell.GoToAsync(route);
            if (shell.FlyoutBehavior == FlyoutBehavior.Flyout)
                shell.FlyoutIsPresented = false;
        }
        catch (Exception ex)
        {
            MauiContext?.Services.GetService<ILogger<ShellHandler>>()?
                .LogError(ex, "Navigating to Shell item '{ShellItem}' failed.", item.Title);
        }
    }

    async void OnSectionSelected(ShellSection section)
    {
        if (VirtualView is not { CurrentItem: { } item } shell || !section.IsEnabled)
            return;

        try
        {
            var route = ShellRoutePath.Create(item.Route, section.Route);
            if (route is null)
                item.CurrentItem = section;
            else
                await shell.GoToAsync(route);
        }
        catch (Exception ex)
        {
            MauiContext?.Services.GetService<ILogger<ShellHandler>>()?
                .LogError(ex, "Navigating to Shell section '{ShellSection}' failed.", section.Title);
        }
    }

    static void MapItems(ShellHandler handler, Shell shell)
    {
        handler.UpdateSubscriptions();
        handler.Refresh();
    }

    static void MapCurrentItem(ShellHandler handler, Shell shell) => handler.Refresh();
    static void MapFlyout(ShellHandler handler, Shell shell) => handler.Refresh();
    static void MapBackground(ShellHandler handler, Shell shell) => handler.Refresh();

    static void AddCollection(
        System.Collections.IEnumerable source,
        HashSet<INotifyCollectionChanged> collections)
    {
        if (source is INotifyCollectionChanged collection)
            collections.Add(collection);
    }
}
