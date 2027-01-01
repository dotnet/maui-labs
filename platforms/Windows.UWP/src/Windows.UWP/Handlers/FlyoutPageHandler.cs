using Microsoft.Maui.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using FlyoutPage = Microsoft.Maui.Controls.FlyoutPage;
using XButton = global::Windows.UI.Xaml.Controls.Button;
using XGrid = global::Windows.UI.Xaml.Controls.Grid;
using XThickness = global::Windows.UI.Xaml.Thickness;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>A <see cref="SplitView"/> with a menu button above the detail page. No swipe gesture.</summary>
public class FlyoutPageHandler : UWPViewHandler<FlyoutPage, SplitView>
{
    const double DefaultFlyoutWidth = 320;

    public static readonly IPropertyMapper<FlyoutPage, FlyoutPageHandler> Mapper =
        new PropertyMapper<FlyoutPage, FlyoutPageHandler>(UWPViewMappers.Properties)
        {
            [nameof(IFlyoutView.Flyout)] = MapFlyout,
            [nameof(IFlyoutView.Detail)] = MapDetail,
            [nameof(IFlyoutView.IsPresented)] = MapPresentation,
            [nameof(IFlyoutView.FlyoutBehavior)] = MapPresentation,
            [nameof(FlyoutPage.FlyoutLayoutBehavior)] = MapPresentation,
            [nameof(IFlyoutView.FlyoutWidth)] = MapPresentation,
        };

    XButton _toggle = null!;
    Border _detail = null!;
    Border _flyout = null!;

    public FlyoutPageHandler() : base(Mapper)
    {
    }

    protected override SplitView CreatePlatformView()
    {
        _toggle = new XButton
        {
            Content = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = "\uE700" },
            Margin = new XThickness(48, 8, 48, 0),
        };
        AutomationProperties.SetName(_toggle, "Menu");
        AutomationProperties.SetAutomationId(_toggle, "FlyoutToggle");
        _toggle.Click += OnToggleClick;

        _detail = new Border();
        XGrid.SetRow(_detail, 1);
        var content = new XGrid();
        content.RowDefinitions.Add(new RowDefinition { Height = PageLayout.Auto });
        content.RowDefinitions.Add(new RowDefinition());
        content.Children.Add(_toggle);
        content.Children.Add(_detail);

        _flyout = new Border();
        return new SplitView { Pane = _flyout, Content = content };
    }

    protected override void ConnectHandler(SplitView platformView)
    {
        base.ConnectHandler(platformView);
        platformView.PaneClosed += OnPaneClosed;
    }

    protected override void DisconnectHandler(SplitView platformView)
    {
        platformView.PaneClosed -= OnPaneClosed;
        _toggle.Click -= OnToggleClick;
        _flyout.Child = null;
        _detail.Child = null;
        base.DisconnectHandler(platformView);
    }

    IFlyoutView Flyout => VirtualView;

    void OnToggleClick(object sender, RoutedEventArgs e) => Flyout.IsPresented = !Flyout.IsPresented;

    // Light dismiss closes the pane natively, so MAUI has to be told.
    void OnPaneClosed(SplitView sender, object args)
    {
        if (VirtualView is not null && !sender.IsPaneOpen
            && Flyout.FlyoutBehavior == FlyoutBehavior.Flyout && Flyout.IsPresented)
            Flyout.IsPresented = false;
    }

    static void MapFlyout(FlyoutPageHandler handler, FlyoutPage page) =>
        handler._flyout.Child = (UIElement?)page.Flyout?.ToPlatform(handler.MauiContext!);

    static void MapDetail(FlyoutPageHandler handler, FlyoutPage page)
    {
        var previous = handler._detail.Child;
        var detail = (UIElement?)page.Detail?.ToPlatform(handler.MauiContext!);
        handler._detail.Child = detail;
        if (previous is not null && detail is not null && !ReferenceEquals(previous, detail) && !handler.PlatformView.IsPaneOpen)
            PageFocus.MoveInto(detail, handler._toggle);
    }

    static void MapPresentation(FlyoutPageHandler handler, FlyoutPage page)
    {
        var view = handler.Flyout;
        var native = handler.PlatformView;
        var behavior = view.FlyoutBehavior;
        var wasOpen = native.IsPaneOpen;
        var open = behavior == FlyoutBehavior.Locked || (behavior == FlyoutBehavior.Flyout && view.IsPresented);

        native.OpenPaneLength = view.FlyoutWidth > 0 ? view.FlyoutWidth : DefaultFlyoutWidth;
        native.DisplayMode = behavior == FlyoutBehavior.Locked ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
        native.IsPaneOpen = open;
        handler._toggle.Visibility = behavior == FlyoutBehavior.Flyout
            ? global::Windows.UI.Xaml.Visibility.Visible
            : global::Windows.UI.Xaml.Visibility.Collapsed;

        if (behavior != FlyoutBehavior.Flyout || open == wasOpen)
            return;

        if (open)
            PageFocus.MoveInto(handler._flyout);
        else
            PageFocus.MoveInto(handler._toggle, handler._toggle);
    }
}
