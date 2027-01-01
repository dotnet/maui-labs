using Microsoft.Maui.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>A native <see cref="ScrollViewer"/> around a panel that runs MAUI's scroll layout.</summary>
public class ScrollViewHandler : UWPViewHandler<IScrollView, ScrollViewer>
{
    public static readonly IPropertyMapper<IScrollView, ScrollViewHandler> Mapper =
        new PropertyMapper<IScrollView, ScrollViewHandler>(UWPViewMappers.Properties)
        {
            [nameof(IScrollView.Content)] = MapContent,
            [nameof(IScrollView.Orientation)] = MapScrolling,
            [nameof(IScrollView.HorizontalScrollBarVisibility)] = MapScrolling,
            [nameof(IScrollView.VerticalScrollBarVisibility)] = MapScrolling,
        };

    public static readonly CommandMapper<IScrollView, ScrollViewHandler> CommandMapper =
        new(UWPViewMappers.Commands)
        {
            [nameof(IScrollView.RequestScrollTo)] = MapRequestScrollTo,
        };

    readonly LayoutPanel _panel = new();

    public ScrollViewHandler() : base(Mapper, CommandMapper)
    {
    }

    protected override ScrollViewer CreatePlatformView() => new() { Content = _panel };

    public override void SetVirtualView(IView view)
    {
        base.SetVirtualView(view);
        _panel.CrossPlatformLayout = VirtualView;
        _panel.InvalidateMeasure();
    }

    protected override void ConnectHandler(ScrollViewer platformView)
    {
        base.ConnectHandler(platformView);
        platformView.ViewChanged += OnViewChanged;
    }

    protected override void DisconnectHandler(ScrollViewer platformView)
    {
        platformView.ViewChanged -= OnViewChanged;
        _panel.Children.Clear();
        _panel.CrossPlatformLayout = null;
        base.DisconnectHandler(platformView);
    }

    void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (VirtualView is not { } scrollView)
            return;

        scrollView.HorizontalOffset = PlatformView.HorizontalOffset;
        scrollView.VerticalOffset = PlatformView.VerticalOffset;
        if (!e.IsIntermediate)
            scrollView.ScrollFinished();
    }

    static void MapContent(ScrollViewHandler handler, IScrollView scrollView)
    {
        handler._panel.Children.Clear();
        if (scrollView.PresentedContent is { } content)
            handler._panel.Children.Add((UIElement)content.ToPlatform(handler.MauiContext!));
        handler._panel.InvalidateMeasure();
    }

    // A disabled direction makes XAML constrain the content instead of measuring it unbounded.
    static void MapScrolling(ScrollViewHandler handler, IScrollView scrollView)
    {
        var native = handler.PlatformView;
        var horizontal = scrollView.Orientation is ScrollOrientation.Horizontal or ScrollOrientation.Both;
        var vertical = scrollView.Orientation is ScrollOrientation.Vertical or ScrollOrientation.Both;

        native.HorizontalScrollMode = horizontal ? ScrollMode.Enabled : ScrollMode.Disabled;
        native.VerticalScrollMode = vertical ? ScrollMode.Enabled : ScrollMode.Disabled;
        native.HorizontalScrollBarVisibility = ToNative(horizontal, scrollView.HorizontalScrollBarVisibility);
        native.VerticalScrollBarVisibility = ToNative(vertical, scrollView.VerticalScrollBarVisibility);
        handler._panel.InvalidateMeasure();
    }

    static global::Windows.UI.Xaml.Controls.ScrollBarVisibility ToNative(bool enabled, global::Microsoft.Maui.ScrollBarVisibility visibility) =>
        !enabled ? global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Disabled : visibility switch
        {
            global::Microsoft.Maui.ScrollBarVisibility.Always => global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Visible,
            global::Microsoft.Maui.ScrollBarVisibility.Never => global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Hidden,
            _ => global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Auto,
        };

    static void MapRequestScrollTo(ScrollViewHandler handler, IScrollView scrollView, object? args)
    {
        // No ViewChanged is raised when nothing moves, but MAUI still awaits completion.
        if (args is ScrollToRequest request &&
            !handler.PlatformView.ChangeView(request.HorizontalOffset, request.VerticalOffset, null, request.Instant))
            scrollView.ScrollFinished();
    }
}
