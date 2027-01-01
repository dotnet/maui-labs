using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using FlyoutBehavior = Microsoft.Maui.FlyoutBehavior;
using ShellItem = Microsoft.Maui.Controls.ShellItem;
using ShellSection = Microsoft.Maui.Controls.ShellSection;
using XGridLength = global::Windows.UI.Xaml.GridLength;
using XGridUnitType = global::Windows.UI.Xaml.GridUnitType;
using XThickness = global::Windows.UI.Xaml.Thickness;
using XVisibility = global::Windows.UI.Xaml.Visibility;
using XButton = global::Windows.UI.Xaml.Controls.Button;
using XContentControl = global::Windows.UI.Xaml.Controls.ContentControl;
using XGrid = global::Windows.UI.Xaml.Controls.Grid;
using XListView = global::Windows.UI.Xaml.Controls.ListView;
using XPivot = global::Windows.UI.Xaml.Controls.Pivot;
using XPivotItem = global::Windows.UI.Xaml.Controls.PivotItem;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>Native UWP host for Shell flyout, section tabs, and the selected page.</summary>
public sealed partial class ShellContainerView : XGrid
{
    readonly SplitView _splitView;
    readonly XListView _flyoutItems;
    readonly XPivot _tabs;
    readonly XContentControl _pageHost;
    readonly XButton _menuButton;
    readonly XButton _backButton;
    readonly TextBlock _title;
    IReadOnlyList<ShellItem> _items = Array.Empty<ShellItem>();
    IReadOnlyList<ShellSection> _sections = Array.Empty<ShellSection>();
    bool _updatingItems;
    bool _updatingTabs;
    bool _isPaneOpen;

    public Action<bool>? MenuRequested { get; set; }
    public Action? BackRequested { get; set; }
    public Action<ShellItem>? FlyoutItemInvoked { get; set; }
    public Action<ShellSection>? SectionSelected { get; set; }

    public ShellContainerView()
    {
        _flyoutItems = new XListView
        {
            DisplayMemberPath = nameof(ShellItem.Title),
            IsItemClickEnabled = true,
            SelectionMode = ListViewSelectionMode.Single,
        };
        AutomationProperties.SetAutomationId(_flyoutItems, "ShellFlyoutItems");
        _flyoutItems.ItemClick += OnFlyoutItemClick;

        _menuButton = new XButton
        {
            Content = "\u2630",
            Width = 48,
            Visibility = XVisibility.Collapsed,
        };
        AutomationProperties.SetName(_menuButton, "Open navigation menu");
        _menuButton.Click += (_, _) => MenuRequested?.Invoke(!_isPaneOpen);

        _backButton = new XButton
        {
            Content = "\u2190",
            Width = 48,
            Visibility = XVisibility.Collapsed,
        };
        AutomationProperties.SetName(_backButton, "Back");
        _backButton.Click += (_, _) => BackRequested?.Invoke();

        _title = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 20,
            Margin = new XThickness(8, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var toolbar = new XGrid { MinHeight = 48 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = XGridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = XGridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new XGridLength(1, XGridUnitType.Star) });
        toolbar.Children.Add(_menuButton);
        Grid.SetColumn(_backButton, 1);
        toolbar.Children.Add(_backButton);
        Grid.SetColumn(_title, 2);
        toolbar.Children.Add(_title);

        _tabs = new XPivot
        {
            Visibility = XVisibility.Collapsed,
        };
        AutomationProperties.SetAutomationId(_tabs, "ShellTabs");
        _tabs.SelectionChanged += OnTabSelectionChanged;

        _pageHost = new XContentControl();
        AutomationProperties.SetAutomationId(_pageHost, "ShellPageHost");
        var shellContent = new XGrid();
        shellContent.RowDefinitions.Add(new RowDefinition { Height = XGridLength.Auto });
        shellContent.RowDefinitions.Add(new RowDefinition { Height = XGridLength.Auto });
        shellContent.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(_tabs, 1);
        Grid.SetRow(_pageHost, 2);
        shellContent.Children.Add(toolbar);
        shellContent.Children.Add(_tabs);
        shellContent.Children.Add(_pageHost);

        _splitView = new SplitView
        {
            DisplayMode = SplitViewDisplayMode.Overlay,
            PanePlacement = SplitViewPanePlacement.Left,
            Pane = _flyoutItems,
            Content = shellContent,
        };
        _splitView.PaneClosed += OnPaneClosed;
        Children.Add(_splitView);
    }

    public void UpdateFlyout(
        IReadOnlyList<ShellItem> items,
        ShellItem? selectedItem,
        FlyoutBehavior behavior,
        bool isPresented,
        double width,
        Microsoft.Maui.Graphics.Color? background)
    {
        _updatingItems = true;
        try
        {
            if (!_items.SequenceEqual(items))
            {
                _items = items.ToArray();
                _flyoutItems.ItemsSource = _items;
            }
            _flyoutItems.SelectedItem = selectedItem;
        }
        finally
        {
            _updatingItems = false;
        }

        _splitView.OpenPaneLength = width > 0 ? width : 320;
        _splitView.DisplayMode = behavior == FlyoutBehavior.Locked
            ? SplitViewDisplayMode.Inline
            : SplitViewDisplayMode.Overlay;
        _isPaneOpen = behavior == FlyoutBehavior.Locked
            || behavior == FlyoutBehavior.Flyout && isPresented;
        _splitView.IsPaneOpen = _isPaneOpen;
        _menuButton.Visibility = behavior == FlyoutBehavior.Flyout && _items.Count > 0
            ? XVisibility.Visible
            : XVisibility.Collapsed;

        _flyoutItems.Background = background is { } color
            ? new SolidColorBrush(global::Windows.UI.Color.FromArgb(
                (byte)(color.Alpha * 255),
                (byte)(color.Red * 255),
                (byte)(color.Green * 255),
                (byte)(color.Blue * 255)))
            : null;
    }

    public void UpdateSections(IReadOnlyList<ShellSection> sections, ShellSection? selectedSection)
    {
        _updatingTabs = true;
        try
        {
            if (!_sections.SequenceEqual(sections))
            {
                _sections = sections.ToArray();
                _tabs.Items.Clear();
                foreach (var section in _sections)
                {
                    _tabs.Items.Add(new XPivotItem
                    {
                        Header = section.Title ?? section.Route ?? "Tab",
                        Content = new XGrid { Height = 0 },
                        IsEnabled = section.IsEnabled,
                    });
                }
            }

            for (var index = 0; index < _sections.Count; index++)
            {
                ((XPivotItem)_tabs.Items[index]).Header = _sections[index].Title ?? _sections[index].Route ?? "Tab";
                ((XPivotItem)_tabs.Items[index]).IsEnabled = _sections[index].IsEnabled;
            }

            var selectedIndex = selectedSection is null
                ? -1
                : Array.FindIndex(_sections.ToArray(), section => ReferenceEquals(section, selectedSection));
            _tabs.Visibility = _sections.Count > 1 ? XVisibility.Visible : XVisibility.Collapsed;
            if (selectedIndex >= 0 && _tabs.SelectedIndex != selectedIndex)
                _tabs.SelectedIndex = selectedIndex;
        }
        finally
        {
            _updatingTabs = false;
        }
    }

    public void ShowPage(UIElement? page, string title, bool showBack)
    {
        _pageHost.Content = page;
        _title.Text = title;
        _backButton.Visibility = showBack ? XVisibility.Visible : XVisibility.Collapsed;
    }

    public void SetShellBackground(Microsoft.Maui.Graphics.Color? background)
    {
        _pageHost.Background = background is { } color
            ? new SolidColorBrush(global::Windows.UI.Color.FromArgb(
                (byte)(color.Alpha * 255),
                (byte)(color.Red * 255),
                (byte)(color.Green * 255),
                (byte)(color.Blue * 255)))
            : null;
    }

    public void Clear()
    {
        _updatingItems = true;
        _updatingTabs = true;
        _pageHost.Content = null;
        _flyoutItems.ItemsSource = null;
        _flyoutItems.SelectedItem = null;
        _tabs.Items.Clear();
        _items = Array.Empty<ShellItem>();
        _sections = Array.Empty<ShellSection>();
        _isPaneOpen = false;
        MenuRequested = null;
        BackRequested = null;
        FlyoutItemInvoked = null;
        SectionSelected = null;
        _updatingItems = false;
        _updatingTabs = false;
    }

    void OnFlyoutItemClick(object sender, ItemClickEventArgs e)
    {
        if (!_updatingItems && e.ClickedItem is ShellItem item)
            FlyoutItemInvoked?.Invoke(item);
    }

    void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingTabs && _tabs.SelectedIndex is var index && index >= 0 && index < _sections.Count)
            SectionSelected?.Invoke(_sections[index]);
    }

    void OnPaneClosed(SplitView sender, object args)
    {
        if (!_updatingItems && sender.DisplayMode == SplitViewDisplayMode.Overlay)
        {
            _isPaneOpen = false;
            MenuRequested?.Invoke(false);
        }
    }
}
