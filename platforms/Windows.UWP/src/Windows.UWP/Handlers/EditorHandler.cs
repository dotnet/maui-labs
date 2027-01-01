using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

public class EditorHandler : UWPViewHandler<IEditor, TextBox>
{
    public static readonly IPropertyMapper<IEditor, EditorHandler> Mapper =
        new PropertyMapper<IEditor, EditorHandler>(UWPViewMappers.Properties)
        {
            [nameof(ITextInput.Text)] = MapText,
            [nameof(IPlaceholder.Placeholder)] = MapPlaceholder,
            [nameof(ITextInput.IsReadOnly)] = MapIsReadOnly,
            [nameof(ITextInput.MaxLength)] = MapMaxLength,
            [nameof(ITextStyle.TextColor)] = MapTextStyle,
            [nameof(ITextStyle.Font)] = MapTextStyle,
        };

    public EditorHandler() : base(Mapper)
    {
    }

    protected override TextBox CreatePlatformView() => new()
    {
        AcceptsReturn = true,
        TextWrapping = global::Windows.UI.Xaml.TextWrapping.Wrap,
    };

    protected override void ConnectHandler(TextBox platformView)
    {
        base.ConnectHandler(platformView);
        platformView.TextChanged += OnTextChanged;
        platformView.LostFocus += OnLostFocus;
    }

    protected override void DisconnectHandler(TextBox platformView)
    {
        platformView.TextChanged -= OnTextChanged;
        platformView.LostFocus -= OnLostFocus;
        base.DisconnectHandler(platformView);
    }

    // TextBox stores line breaks as '\r'; compare normalized text to avoid rewriting it.
    static string Normalize(string? text) => (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');

    void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        var text = Normalize(PlatformView.Text);
        if (VirtualView is { } editor && Normalize(editor.Text) != text)
            editor.Text = text;
    }

    void OnLostFocus(object sender, RoutedEventArgs e) => VirtualView?.Completed();

    static void MapText(EditorHandler handler, IEditor editor)
    {
        if (Normalize(handler.PlatformView.Text) != Normalize(editor.Text))
            handler.PlatformView.Text = editor.Text ?? string.Empty;
    }

    static void MapPlaceholder(EditorHandler handler, IEditor editor) =>
        handler.PlatformView.PlaceholderText = editor.Placeholder ?? string.Empty;

    static void MapIsReadOnly(EditorHandler handler, IEditor editor) =>
        handler.PlatformView.IsReadOnly = editor.IsReadOnly;

    static void MapMaxLength(EditorHandler handler, IEditor editor) =>
        handler.PlatformView.MaxLength = editor.MaxLength is > 0 and < int.MaxValue ? editor.MaxLength : 0;

    static void MapTextStyle(EditorHandler handler, IEditor editor) =>
        UWPViewMappers.ApplyTextStyle(handler, handler.PlatformView, editor);
}
