using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

/// <summary>
/// Single-line input. UWP masks text only in a separate <see cref="PasswordBox"/>,
/// so a container swaps between it and a <see cref="TextBox"/>.
/// </summary>
public class EntryHandler : UWPViewHandler<IEntry, ContentControl>
{
    public static readonly IPropertyMapper<IEntry, EntryHandler> Mapper =
        new PropertyMapper<IEntry, EntryHandler>(UWPViewMappers.Properties)
        {
            [nameof(IEntry.IsPassword)] = MapIsPassword,
            [nameof(ITextInput.Text)] = MapText,
            [nameof(IPlaceholder.Placeholder)] = MapPlaceholder,
            [nameof(ITextInput.IsReadOnly)] = MapIsReadOnly,
            [nameof(ITextInput.MaxLength)] = MapMaxLength,
            [nameof(ITextStyle.TextColor)] = MapTextStyle,
            [nameof(ITextStyle.Font)] = MapTextStyle,
            [nameof(IView.Background)] = MapBackground,
            [nameof(IView.AutomationId)] = MapAutomationId,
        };

    readonly TextBox _textBox = new();
    readonly PasswordBox _passwordBox = new();

    public EntryHandler() : base(Mapper)
    {
    }

    protected override ContentControl CreatePlatformView() => new()
    {
        Content = _textBox,
        IsTabStop = false,
        HorizontalContentAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Stretch,
        VerticalContentAlignment = global::Windows.UI.Xaml.VerticalAlignment.Stretch,
    };

    protected override void ConnectHandler(ContentControl platformView)
    {
        base.ConnectHandler(platformView);
        _textBox.TextChanged += OnTextChanged;
        _textBox.KeyDown += OnKeyDown;
        _passwordBox.PasswordChanged += OnPasswordChanged;
        _passwordBox.KeyDown += OnKeyDown;
    }

    protected override void DisconnectHandler(ContentControl platformView)
    {
        _textBox.TextChanged -= OnTextChanged;
        _textBox.KeyDown -= OnKeyDown;
        _passwordBox.PasswordChanged -= OnPasswordChanged;
        _passwordBox.KeyDown -= OnKeyDown;
        base.DisconnectHandler(platformView);
    }

    void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (VirtualView is { IsPassword: false } entry && (entry.Text ?? string.Empty) != _textBox.Text)
            entry.Text = _textBox.Text;
    }

    void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (VirtualView is not { IsPassword: true } entry || (entry.Text ?? string.Empty) == _passwordBox.Password)
            return;

        // PasswordBox has no read-only mode, so undo the edit instead.
        if (entry.IsReadOnly)
            _passwordBox.Password = entry.Text ?? string.Empty;
        else
            entry.Text = _passwordBox.Password;
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == global::Windows.System.VirtualKey.Enter)
            VirtualView?.Completed();
    }

    static void MapIsPassword(EntryHandler handler, IEntry entry)
    {
        MapText(handler, entry);
        handler.PlatformView.Content = entry.IsPassword ? handler._passwordBox : handler._textBox;
    }

    static void MapText(EntryHandler handler, IEntry entry)
    {
        var text = entry.Text ?? string.Empty;
        if (entry.IsPassword)
        {
            if (handler._passwordBox.Password != text)
                handler._passwordBox.Password = text;
        }
        else if (handler._textBox.Text != text)
        {
            handler._textBox.Text = text;
        }
    }

    static void MapPlaceholder(EntryHandler handler, IEntry entry)
    {
        handler._textBox.PlaceholderText = entry.Placeholder ?? string.Empty;
        handler._passwordBox.PlaceholderText = entry.Placeholder ?? string.Empty;
    }

    static void MapIsReadOnly(EntryHandler handler, IEntry entry) =>
        handler._textBox.IsReadOnly = entry.IsReadOnly;

    // XAML treats 0 as unlimited.
    static void MapMaxLength(EntryHandler handler, IEntry entry)
    {
        var length = entry.MaxLength is > 0 and < int.MaxValue ? entry.MaxLength : 0;
        handler._textBox.MaxLength = length;
        handler._passwordBox.MaxLength = length;
    }

    static void MapTextStyle(EntryHandler handler, IEntry entry)
    {
        UWPViewMappers.ApplyTextStyle(handler, handler._textBox, entry);
        UWPViewMappers.ApplyTextStyle(handler, handler._passwordBox, entry);
    }

    static void MapBackground(EntryHandler handler, IEntry entry)
    {
        UWPViewMappers.SetBrush(handler._textBox, Control.BackgroundProperty, entry.Background);
        UWPViewMappers.SetBrush(handler._passwordBox, Control.BackgroundProperty, entry.Background);
    }

    static void MapAutomationId(EntryHandler handler, IEntry entry)
    {
        if (string.IsNullOrEmpty(entry.AutomationId))
            return;

        global::Windows.UI.Xaml.Automation.AutomationProperties.SetAutomationId(handler._textBox, entry.AutomationId);
        global::Windows.UI.Xaml.Automation.AutomationProperties.SetAutomationId(handler._passwordBox, entry.AutomationId);
    }
}
