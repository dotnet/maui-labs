using Foundation;
using Microsoft.Maui.Handlers;
using AppKit;
using CoreGraphics;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class EntryHandler : MacOSViewHandler<IEntry, NSTextField>
{
    public static readonly IPropertyMapper<IEntry, EntryHandler> Mapper =
        new PropertyMapper<IEntry, EntryHandler>(ViewMapper)
        {
            [nameof(ITextInput.Text)] = MapText,
            [nameof(ITextStyle.TextColor)] = MapTextColor,
            [nameof(ITextStyle.Font)] = MapFont,
            [nameof(IEntry.IsPassword)] = MapIsPassword,
            [nameof(ITextStyle.CharacterSpacing)] = MapCharacterSpacing,
            [nameof(IPlaceholder.Placeholder)] = MapPlaceholder,
            [nameof(IPlaceholder.PlaceholderColor)] = MapPlaceholderColor,
            [nameof(IEntry.ReturnType)] = MapReturnType,
            [nameof(ITextInput.IsReadOnly)] = MapIsReadOnly,
            [nameof(ITextAlignment.HorizontalTextAlignment)] = MapHorizontalTextAlignment,
            [nameof(ITextInput.MaxLength)] = MapMaxLength,
            [nameof(IEntry.CursorPosition)] = MapCursorPosition,
            [nameof(IEntry.SelectionLength)] = MapSelectionLength,
            [nameof(IEntry.IsTextPredictionEnabled)] = MapIsTextPredictionEnabled,
        };

    bool _updating;
    bool _rightToLeft;
    TextFlowDirectionObserver? _directionObserver;
    IView? _directionView;

    public EntryHandler() : base(Mapper)
    {
    }

    protected override NSTextField CreatePlatformView()
    {
        return new NSTextField
        {
            Bordered = true,
            Bezeled = true,
            BezelStyle = NSTextFieldBezelStyle.Rounded,
        };
    }

    protected override void ConnectHandler(NSTextField platformView)
    {
        base.ConnectHandler(platformView);
        platformView.Changed += OnTextChanged;
        platformView.EditingEnded += OnEditingEnded;
        platformView.EditingBegan += OnEditingBegan;
        ObserveDirection();
    }

    void ObserveDirection()
    {
        _directionView = VirtualView;
        _directionObserver = new(VirtualView, () => MapHorizontalTextAlignment(this, VirtualView));
        _directionObserver.Observe();
    }

    public override void SetVirtualView(IView view)
    {
        if (!ReferenceEquals(_directionView, view))
        {
            _directionObserver?.Dispose();
            _directionObserver = null;
            _directionView = null;
        }
        base.SetVirtualView(view);
        if (_directionObserver is null)
            ObserveDirection();
    }

    protected override void DisconnectHandler(NSTextField platformView)
    {
        platformView.Changed -= OnTextChanged;
        platformView.EditingEnded -= OnEditingEnded;
        platformView.EditingBegan -= OnEditingBegan;
        _directionObserver?.Dispose();
        _directionObserver = null;
        _directionView = null;
        base.DisconnectHandler(platformView);
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        if (_rightToLeft != TextFlowDirection.IsRightToLeft(VirtualView))
            MapHorizontalTextAlignment(this, VirtualView);
    }

    void OnEditingBegan(object? sender, EventArgs e) => MapHorizontalTextAlignment(this, VirtualView);

    internal void SetPlatformView(NSTextField newView)
    {
        // Use reflection to update the handler's PlatformView reference
        // since ViewHandler doesn't expose a public setter
        var prop = typeof(ViewHandler).GetProperty("PlatformView");
        if (prop == null)
            throw new InvalidOperationException("ViewHandler.PlatformView was not found.");
        prop.SetValue(this, newView);
    }

    internal void OnTextChanged(object? sender, EventArgs e)
    {
        if (_updating || VirtualView == null)
            return;

        _updating = true;
        try
        {
            if (VirtualView is ITextInput textInput)
                textInput.Text = PlatformView.StringValue ?? string.Empty;
        }
        finally
        {
            _updating = false;
        }
    }

    internal void OnEditingEnded(object? sender, EventArgs e)
    {
        VirtualView?.Completed();
    }

    public static void MapText(EntryHandler handler, IEntry entry)
    {
        if (handler._updating)
            return;

        if (entry is ITextInput textInput)
            handler.PlatformView.StringValue = textInput.Text ?? string.Empty;
        MapCharacterSpacing(handler, entry);
    }

    public static void MapTextColor(EntryHandler handler, IEntry entry)
    {
        handler.PlatformView.TextColor = entry.TextColor?.ToPlatformColor() ?? NSColor.ControlText;
        MapCharacterSpacing(handler, entry);
    }

    public static void MapFont(EntryHandler handler, IEntry entry)
    {
        if (entry is ITextStyle textStyle)
        {
            handler.PlatformView.Font = textStyle.Font.ToNSFont();
            handler.PlatformView.InvalidateIntrinsicContentSize();
        }
        MapCharacterSpacing(handler, entry);
    }

    public static void MapPlaceholder(EntryHandler handler, IEntry entry)
    {
        if (entry is IPlaceholder placeholder)
            handler.PlatformView.PlaceholderString = placeholder.Placeholder ?? string.Empty;
    }

    public static void MapPlaceholderColor(EntryHandler handler, IEntry entry)
    {
        if (entry is IPlaceholder placeholder && placeholder.PlaceholderColor != null)
        {
            var attributes = new NSDictionary(
                NSStringAttributeKey.ForegroundColor,
                placeholder.PlaceholderColor.ToPlatformColor());

            handler.PlatformView.PlaceholderAttributedString = new NSAttributedString(
                placeholder.Placeholder ?? string.Empty,
                attributes);
        }
    }

    public static void MapIsPassword(EntryHandler handler, IEntry entry)
    {
        // NSSecureTextField is a separate class on macOS.
        // We swap between NSTextField and NSSecureTextField by rebuilding the platform view.
        var currentView = handler.PlatformView;
        bool isCurrentlySecure = currentView is NSSecureTextField;

        if (entry.IsPassword == isCurrentlySecure)
            return;

        // Preserve state before swap
        var text = currentView.StringValue;
        var frame = currentView.Frame;

        // Disconnect old view
        currentView.Changed -= handler.OnTextChanged;
        currentView.EditingEnded -= handler.OnEditingEnded;
        currentView.EditingBegan -= handler.OnEditingBegan;

        NSTextField newView;
        if (entry.IsPassword)
        {
            newView = new NSSecureTextField
            {
                Bordered = true,
                Bezeled = true,
                BezelStyle = NSTextFieldBezelStyle.Rounded,
                Frame = frame,
                Bounds = currentView.Bounds,
                Font = currentView.Font,
                TextColor = currentView.TextColor,
                StringValue = text ?? string.Empty,
            };
        }
        else
        {
            newView = new NSTextField
            {
                Bordered = true,
                Bezeled = true,
                BezelStyle = NSTextFieldBezelStyle.Rounded,
                Frame = frame,
                Bounds = currentView.Bounds,
                Font = currentView.Font,
                TextColor = currentView.TextColor,
                StringValue = text ?? string.Empty,
            };
        }

        // Replace in view hierarchy
        var superview = currentView.Superview;
        if (superview != null)
        {
            superview.ReplaceSubviewWith(currentView, newView);
        }

        // Connect new view
        newView.Changed += handler.OnTextChanged;
        newView.EditingEnded += handler.OnEditingEnded;
        newView.EditingBegan += handler.OnEditingBegan;

        // Update handler's platform view reference
        handler.SetPlatformView(newView);
        MacOSViewGeometry.Unregister(currentView, handler);
        MacOSViewGeometry.Register(newView, handler);
        handler.UpdateValue(nameof(IView.Scale));
        MapHorizontalTextAlignment(handler, entry);
    }

    public static void MapIsReadOnly(EntryHandler handler, IEntry entry)
    {
        if (entry is ITextInput textInput)
            handler.PlatformView.Editable = !textInput.IsReadOnly;
    }

    public static void MapHorizontalTextAlignment(EntryHandler handler, IEntry entry)
    {
        handler._rightToLeft = TextFlowDirection.IsRightToLeft(entry);
        var field = handler.PlatformView;
        field.BaseWritingDirection = NSWritingDirection.Natural;
        MapCharacterSpacing(handler, entry);
        field.Alignment = TextFlowDirection.Alignment(entry, entry.HorizontalTextAlignment);
        if (field.CurrentEditor is NSTextView editor)
        {
            editor.Alignment = field.Alignment;
            editor.BaseWritingDirection = field.BaseWritingDirection;
        }
        field.NeedsDisplay = true;
    }

    public static void MapMaxLength(EntryHandler handler, IEntry entry)
    {
        if (entry is ITextInput textInput && textInput.MaxLength >= 0)
        {
            var currentText = handler.PlatformView.StringValue ?? string.Empty;
            if (currentText.Length > textInput.MaxLength)
                handler.PlatformView.StringValue = currentText[..textInput.MaxLength];
        }
    }

    public static void MapCharacterSpacing(EntryHandler handler, IEntry entry)
    {
        if (entry is ITextStyle textStyle)
        {
            var text = handler.PlatformView.StringValue ?? string.Empty;
            var attributes = new NSStringAttributes
            {
                Font = textStyle.Font.ToNSFont(),
                ForegroundColor = textStyle.TextColor?.ToPlatformColor() ?? NSColor.ControlText,
                ParagraphStyle = new NSMutableParagraphStyle
                {
                    Alignment = TextFlowDirection.Alignment(entry, entry.HorizontalTextAlignment),
                    BaseWritingDirection = NSWritingDirection.Natural,
                },
            };
            if (textStyle.CharacterSpacing != 0)
                attributes.KerningAdjustment = (float)textStyle.CharacterSpacing;
            var attrStr = new NSAttributedString(text, attributes);
            handler.PlatformView.AttributedStringValue = attrStr;
        }
    }

    public static void MapReturnType(EntryHandler handler, IEntry entry)
    {
        // macOS NSTextField doesn't have a ReturnType concept like iOS keyboard return key.
        // The return key always submits the field on macOS.
    }

    public static void MapCursorPosition(EntryHandler handler, IEntry entry)
    {
        if (handler.PlatformView.CurrentEditor is NSTextView editor)
        {
            var position = Math.Min(entry.CursorPosition, (handler.PlatformView.StringValue ?? string.Empty).Length);
            editor.SetSelectedRange(new NSRange(position, 0));
        }
    }

    public static void MapSelectionLength(EntryHandler handler, IEntry entry)
    {
        if (handler.PlatformView.CurrentEditor is NSTextView editor)
        {
            var text = handler.PlatformView.StringValue ?? string.Empty;
            var start = Math.Min(entry.CursorPosition, text.Length);
            var length = Math.Min(entry.SelectionLength, text.Length - start);
            editor.SetSelectedRange(new NSRange(start, length));
        }
    }

    public static void MapIsTextPredictionEnabled(EntryHandler handler, IEntry entry)
    {
        // macOS text prediction/autocomplete can be controlled via NSTextView settings
        if (handler.PlatformView.CurrentEditor is NSTextView editor)
        {
            editor.AutomaticTextCompletionEnabled = entry.IsTextPredictionEnabled;
        }
    }
}
