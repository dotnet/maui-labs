using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Maui.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using MauiPage = Microsoft.Maui.Controls.Page;
using TabbedPage = Microsoft.Maui.Controls.TabbedPage;
using XThickness = global::Windows.UI.Xaml.Thickness;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Shows tabs in a <see cref="Pivot"/>, which a gamepad switches with the bumper buttons.</summary>
public class TabbedPageHandler : UWPViewHandler<TabbedPage, Pivot>
{
    public static readonly IPropertyMapper<TabbedPage, TabbedPageHandler> Mapper =
        new PropertyMapper<TabbedPage, TabbedPageHandler>(UWPViewMappers.Properties)
        {
            [nameof(TabbedPage.CurrentPage)] = MapCurrentPage,
            [nameof(TabbedPage.BarTextColor)] = MapTabColors,
            [nameof(TabbedPage.SelectedTabColor)] = MapTabColors,
            [nameof(TabbedPage.UnselectedTabColor)] = MapTabColors,
        };

    readonly List<MauiPage> _pages = new();
    bool _updating;

    public TabbedPageHandler() : base(Mapper)
    {
    }

    protected override Pivot CreatePlatformView() => new();

    public override void SetVirtualView(IView view)
    {
        base.SetVirtualView(view);
        Rebuild();
    }

    protected override void ConnectHandler(Pivot platformView)
    {
        base.ConnectHandler(platformView);
        platformView.SelectionChanged += OnSelectionChanged;
        platformView.Loaded += OnLoaded;
        VirtualView.PagesChanged += OnPagesChanged;
    }

    protected override void DisconnectHandler(Pivot platformView)
    {
        platformView.SelectionChanged -= OnSelectionChanged;
        platformView.Loaded -= OnLoaded;
        VirtualView.PagesChanged -= OnPagesChanged;
        Clear(platformView);
        base.DisconnectHandler(platformView);
    }

    void OnPagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    // A Pivot can ignore a selection made before it is loaded.
    void OnLoaded(object sender, RoutedEventArgs e) => Select(moveFocus: false);

    void Clear(Pivot platformView)
    {
        _updating = true;
        foreach (var page in _pages)
            page.PropertyChanged -= OnPagePropertyChanged;
        _pages.Clear();
        foreach (PivotItem item in platformView.Items)
            item.Content = null;
        platformView.Items.Clear();
        _updating = false;
    }

    void Rebuild()
    {
        Clear(PlatformView);
        _updating = true;
        foreach (var page in VirtualView.Children)
        {
            _pages.Add(page);
            page.PropertyChanged += OnPagePropertyChanged;
            PlatformView.Items.Add(new PivotItem
            {
                Header = new TextBlock { Text = page.Title ?? string.Empty },
                Margin = new XThickness(0),
            });
        }
        _updating = false;
        Select(moveFocus: false);
    }

    void Select(bool moveFocus)
    {
        var index = _pages.IndexOf(VirtualView.CurrentPage);
        if (index < 0)
            return;

        var item = (PivotItem)PlatformView.Items[index];
        var changed = PlatformView.SelectedIndex != index;

        // Pages are only realized once their tab is shown.
        item.Content ??= (UIElement)_pages[index].ToPlatform(MauiContext!);
        _updating = true;
        PlatformView.SelectedIndex = index;
        _updating = false;
        UpdateTabColors();

        if (moveFocus && changed)
            PageFocus.MoveInto((UIElement)item.Content);
    }

    void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = PlatformView.SelectedIndex;
        if (_updating || index < 0 || index >= _pages.Count)
            return;

        var item = (PivotItem)PlatformView.Items[index];
        item.Content ??= (UIElement)_pages[index].ToPlatform(MauiContext!);
        VirtualView.CurrentPage = _pages[index];
        UpdateTabColors();
        PageFocus.MoveInto((UIElement)item.Content);
    }

    void OnPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is MauiPage page && e.PropertyName == MauiPage.TitleProperty.PropertyName
            && _pages.IndexOf(page) is var index && index >= 0
            && ((PivotItem)PlatformView.Items[index]).Header is TextBlock header)
            header.Text = page.Title ?? string.Empty;
    }

    void UpdateTabColors()
    {
        for (var i = 0; i < PlatformView.Items.Count; i++)
        {
            if (((PivotItem)PlatformView.Items[i]).Header is not TextBlock header)
                continue;

            var color = i == PlatformView.SelectedIndex ? VirtualView.SelectedTabColor : VirtualView.UnselectedTabColor;
            UWPViewMappers.SetBrush(header, TextBlock.ForegroundProperty, color ?? VirtualView.BarTextColor);
        }
    }

    static void MapCurrentPage(TabbedPageHandler handler, TabbedPage page) => handler.Select(moveFocus: true);

    static void MapTabColors(TabbedPageHandler handler, TabbedPage page) => handler.UpdateTabColors();
}
