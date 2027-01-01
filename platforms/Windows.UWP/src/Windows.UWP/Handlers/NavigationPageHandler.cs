using System.ComponentModel;
using Microsoft.Maui.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using MauiPage = Microsoft.Maui.Controls.Page;
using NavigationPage = Microsoft.Maui.Controls.NavigationPage;
using XButton = global::Windows.UI.Xaml.Controls.Button;
using XGrid = global::Windows.UI.Xaml.Controls.Grid;
using XThickness = global::Windows.UI.Xaml.Thickness;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>A navigation bar with a back button and title above the current page.</summary>
public class NavigationPageHandler : UWPViewHandler<NavigationPage, XGrid>
{
    public static readonly IPropertyMapper<NavigationPage, NavigationPageHandler> Mapper =
        new PropertyMapper<NavigationPage, NavigationPageHandler>(UWPViewMappers.Properties)
        {
            [nameof(NavigationPage.BarBackground)] = MapBarColors,
            [nameof(NavigationPage.BarBackgroundColor)] = MapBarColors,
            [nameof(NavigationPage.BarTextColor)] = MapBarColors,
        };

    public static readonly CommandMapper<NavigationPage, NavigationPageHandler> CommandMapper =
        new(UWPViewMappers.Commands)
        {
            [nameof(IStackNavigation.RequestNavigation)] = MapRequestNavigation,
        };

    XGrid _header = null!;
    XButton _back = null!;
    TextBlock _title = null!;
    Border _content = null!;
    MauiPage? _page;
    readonly FadeTransition _transition = new();
    bool _disconnecting;

    public NavigationPageHandler() : base(Mapper, CommandMapper)
    {
    }

    protected override XGrid CreatePlatformView()
    {
        _back = new XButton
        {
            Content = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = "\uE72B" },
            Margin = new XThickness(0, 0, 12, 0),
        };
        AutomationProperties.SetName(_back, "Back");
        AutomationProperties.SetAutomationId(_back, "NavigationBack");
        _back.Click += OnBackClick;

        _title = new TextBlock
        {
            FontSize = 20,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = global::Windows.UI.Xaml.VerticalAlignment.Center,
        };

        _header = new XGrid { Padding = new XThickness(48, 8, 48, 8), MinHeight = 48 };
        _header.ColumnDefinitions.Add(new ColumnDefinition { Width = PageLayout.Auto });
        _header.ColumnDefinitions.Add(new ColumnDefinition());
        XGrid.SetColumn(_title, 1);
        _header.Children.Add(_back);
        _header.Children.Add(_title);

        _content = new Border();
        XGrid.SetRow(_content, 1);

        var root = new XGrid();
        root.RowDefinitions.Add(new RowDefinition { Height = PageLayout.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.Children.Add(_header);
        root.Children.Add(_content);
        return root;
    }

    protected override void ConnectHandler(XGrid platformView)
    {
        _disconnecting = false;
        base.ConnectHandler(platformView);
    }

    protected override void DisconnectHandler(XGrid platformView)
    {
        _disconnecting = true;
        _transition.Finish();
        _back.Click -= OnBackClick;
        Observe(null);
        _content.Child = null;
        base.DisconnectHandler(platformView);
    }

    void OnBackClick(object sender, RoutedEventArgs e) => VirtualView?.SendBackButtonPressed();

    void Show(IReadOnlyList<IView> stack, bool animated, Action completed)
    {
        if (_disconnecting || stack.Count == 0 || stack[stack.Count - 1] is not MauiPage page)
        {
            completed();
            return;
        }

        _transition.Finish();
        var previous = _page;
        var native = (UIElement)page.ToPlatform(MauiContext!);
        Observe(page);
        _content.Child = native;
        UpdateHeader(stack.Count);

        var changed = previous is not null && !ReferenceEquals(previous, page);
        _transition.Start(_content, animated && changed, () =>
        {
            try
            {
                if (changed)
                    PageFocus.MoveInto(native, _back);
            }
            finally
            {
                completed();
            }
        });
    }

    void Observe(MauiPage? page)
    {
        if (_page is not null)
            _page.PropertyChanged -= OnPagePropertyChanged;
        _page = page;
        if (_page is not null)
            _page.PropertyChanged += OnPagePropertyChanged;
    }

    void OnPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == MauiPage.TitleProperty.PropertyName
            || e.PropertyName == NavigationPage.HasNavigationBarProperty.PropertyName
            || e.PropertyName == NavigationPage.HasBackButtonProperty.PropertyName)
            UpdateHeader(VirtualView.Navigation.NavigationStack.Count);
    }

    void UpdateHeader(int depth)
    {
        if (_page is null)
            return;

        _title.Text = _page.Title ?? string.Empty;
        _header.Visibility = NavigationPage.GetHasNavigationBar(_page)
            ? global::Windows.UI.Xaml.Visibility.Visible
            : global::Windows.UI.Xaml.Visibility.Collapsed;
        _back.Visibility = depth > 1 && NavigationPage.GetHasBackButton(_page)
            ? global::Windows.UI.Xaml.Visibility.Visible
            : global::Windows.UI.Xaml.Visibility.Collapsed;
    }

    static void MapBarColors(NavigationPageHandler handler, NavigationPage page)
    {
        var background = (page.BarBackground as Microsoft.Maui.Controls.SolidColorBrush)?.Color ?? page.BarBackgroundColor;
        UWPViewMappers.SetBrush(handler._header, Panel.BackgroundProperty, background);
        UWPViewMappers.SetBrush(handler._title, TextBlock.ForegroundProperty, page.BarTextColor);
        UWPViewMappers.SetBrush(handler._back, Control.ForegroundProperty, page.BarTextColor);
    }

    static void MapRequestNavigation(NavigationPageHandler handler, NavigationPage page, object? args)
    {
        if (args is not NavigationRequest request)
            return;

        var stack = request.NavigationStack.ToArray();
        handler.Show(stack, request.Animated, () => ((IStackNavigation)page).NavigationFinished(stack));
    }
}
