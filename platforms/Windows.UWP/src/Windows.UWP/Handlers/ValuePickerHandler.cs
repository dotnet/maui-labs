using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls.Primitives;
using XButton = global::Windows.UI.Xaml.Controls.Button;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public abstract class ValuePickerHandler<TPicker, TFlyout> : UWPViewHandler<TPicker, XButton>
    where TPicker : class, IView, ITextStyle
    where TFlyout : PickerFlyoutBase
{
    protected readonly TFlyout Flyout;
    bool _shown;
    bool _closing;
    bool _reopenAfterClose;
    bool _restoreFocus;
    bool _refreshing;

    protected ValuePickerHandler(IPropertyMapper mapper, TFlyout flyout) : base(mapper) => Flyout = flyout;

    protected abstract bool IsOpen(TPicker picker);
    protected abstract void SetIsOpen(TPicker picker, bool value);
    protected abstract void PrepareFlyout(TPicker picker);

    protected bool IsShown => _shown;

    protected override XButton CreatePlatformView() => new()
    {
        HorizontalAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Stretch,
        VerticalAlignment = global::Windows.UI.Xaml.VerticalAlignment.Stretch,
        HorizontalContentAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Left,
    };

    protected override void ConnectHandler(XButton platformView)
    {
        base.ConnectHandler(platformView);
        platformView.Click += OnClick;
        platformView.Loaded += OnLoaded;
        Flyout.Opened += OnOpened;
        Flyout.Closed += OnClosed;
    }

    protected override void DisconnectHandler(XButton platformView)
    {
        PickerDismissal.Unregister(this);
        _refreshing = false;
        _reopenAfterClose = false;
        if (_shown)
            Flyout.Hide();
        if (VirtualView is { } picker)
            SetIsOpen(picker, false);
        platformView.Click -= OnClick;
        platformView.Loaded -= OnLoaded;
        Flyout.Opened -= OnOpened;
        Flyout.Closed -= OnClosed;
        _shown = false;
        _closing = false;
        _restoreFocus = false;
        base.DisconnectHandler(platformView);
    }

    protected void UpdateIsOpen(TPicker picker)
    {
        if (IsOpen(picker))
        {
            if (_shown && _closing)
            {
                _reopenAfterClose = true;
                return;
            }
            if (!_shown && PlatformView.IsLoaded)
            {
                PrepareFlyout(picker);
                _shown = true;
                var opened = false;
                try
                {
                    Flyout.ShowAt(PlatformView);
                    opened = true;
                }
                finally
                {
                    if (!opened)
                        _shown = false;
                }
            }
        }
        else if (_shown)
        {
            _refreshing = false;
            _reopenAfterClose = false;
            if (!_closing)
            {
                _closing = true;
                Flyout.Hide();
            }
        }
    }

    protected void UpdateTextStyle(TPicker picker) =>
        UWPViewMappers.ApplyTextStyle(this, PlatformView, picker);

    protected void RefreshFlyout()
    {
        if (_shown && !_closing)
        {
            _refreshing = true;
            _closing = true;
            Flyout.Hide();
        }
    }

    void OnClick(object sender, RoutedEventArgs e)
    {
        if (VirtualView is { } picker)
            SetIsOpen(picker, true);
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (VirtualView is { } picker)
            UpdateIsOpen(picker);
    }

    void OnOpened(object? sender, object e)
    {
        PickerDismissal.Register(this, Dismiss);
        if (!_closing && VirtualView is { } picker)
            SetIsOpen(picker, true);
    }

    void OnClosed(object? sender, object e)
    {
        _shown = false;
        _closing = false;
        PickerDismissal.Unregister(this);
        var reopen = _refreshing || _reopenAfterClose;
        _refreshing = false;
        _reopenAfterClose = false;
        if (reopen && VirtualView is { } current && IsOpen(current))
        {
            _restoreFocus = false;
            _ = PlatformView.Dispatcher.RunAsync(global::Windows.UI.Core.CoreDispatcherPriority.Low, () =>
            {
                if (ReferenceEquals(VirtualView, current) && IsOpen(current))
                    UpdateIsOpen(current);
            });
            return;
        }
        if (VirtualView is { } picker)
            SetIsOpen(picker, false);
        if (_restoreFocus)
        {
            _restoreFocus = false;
            PlatformView.Focus(FocusState.Programmatic);
        }
    }

    void Dismiss()
    {
        _refreshing = false;
        _reopenAfterClose = false;
        _restoreFocus = true;
        _closing = true;
        Flyout.Hide();
    }
}
