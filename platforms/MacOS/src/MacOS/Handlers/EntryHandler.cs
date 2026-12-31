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
            [nameof(IView.FlowDirection)] = MapFlowDirection,
        };

    bool _updating;
    bool _rightToLeft;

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
    }

    protected override void DisconnectHandler(NSTextField platformView)
    {
        platformView.Changed -= OnTextChanged;
        platformView.EditingEnded -= OnEditingEnded;
        platformView.EditingBegan -= OnEditingBegan;
        base.DisconnectHandler(platformView);
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        if (_rightToLeft != TextFlowDirection.IsRightToLeft(VirtualView))
            UpdateTextStyle(this, VirtualView);
    }

    public override void UpdateValue(string property)
    {
        if (property != nameof(IEntry.IsPassword))
        {
            base.UpdateValue(property);
            return;
        }

        var handler = (IElementHandler)this;
        var previous = handler.PlatformView;
        base.UpdateValue(property);
        if (previous is null || handler.PlatformView is null || ReferenceEquals(previous, handler.PlatformView)
            || handler.VirtualView is not IEntry entry)
            return;

        // Bulk mapping already applies these to the final field on connect. Only the single IsPassword
        // update needs to reapply the Entry mappings, with their customizations, to the replacement field.
        // IsPassword itself, app callbacks included, has just run; keys only the shared ViewMapper maps are not replayed.
        foreach (var key in Mapper.GetKeys().Where(key => key != nameof(IEntry.IsPassword) &&
            Mapper.GetProperty(key) != ViewMapper.GetProperty(key)).Distinct().ToArray())
            Mapper.UpdateProperty(this, entry, key);
        MauiMapperBridge<IEntry>.ReplayForwardedProperties(Mapper, this, entry);
    }

    void OnEditingBegan(object? sender, EventArgs e) => UpdateTextStyle(this, VirtualView);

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
        if (VirtualView is not { } entry)
            return;
        // Committing the field editor copies plain text back; restore styles applied during the edit
        // once the field editor has detached. Return can start a new edit in the same turn, which
        // UpdateTextStyle restyles in place.
        if (PlatformView.CurrentEditor is null)
            UpdateTextStyle(this, entry);
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (((IElementHandler)this).VirtualView is IEntry current && ((IElementHandler)this).PlatformView is not null)
                    UpdateTextStyle(this, current);
            });
        entry.Completed();
    }

    public static void MapText(EntryHandler handler, IEntry entry)
    {
        if (handler._updating)
            return;

        // Setting even an identical value ends an active edit and moves the caret.
        var text = entry.Text ?? string.Empty;
        if (handler.PlatformView.StringValue != text)
            handler.PlatformView.StringValue = text;
        UpdateTextStyle(handler, entry);
    }

    public static void MapTextColor(EntryHandler handler, IEntry entry) => UpdateTextStyle(handler, entry);

    public static void MapFont(EntryHandler handler, IEntry entry)
    {
        UpdateTextStyle(handler, entry);
        handler.PlatformView.InvalidateIntrinsicContentSize();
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
        UpdateTextStyle(handler, entry);
    }

    public static void MapIsReadOnly(EntryHandler handler, IEntry entry)
    {
        if (entry is ITextInput textInput)
            handler.PlatformView.Editable = !textInput.IsReadOnly;
    }

    public static void MapHorizontalTextAlignment(EntryHandler handler, IEntry entry) => UpdateTextStyle(handler, entry);

    // Controls raises FlowDirection on descendants whose effective direction changes, so Start/End follow ancestors.
    public static void MapFlowDirection(EntryHandler handler, IEntry entry)
    {
        ViewMapper.UpdateProperty(handler, entry, nameof(IView.FlowDirection));
        UpdateTextStyle(handler, entry);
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

    public static void MapCharacterSpacing(EntryHandler handler, IEntry entry) => UpdateTextStyle(handler, entry);

    // Every style mapping reads the complete virtual style.
    static void UpdateTextStyle(EntryHandler handler, IEntry entry)
    {
        handler._rightToLeft = TextFlowDirection.IsRightToLeft(entry);
        var field = handler.PlatformView;
        var font = entry.Font.ToNSFont();
        var color = entry.TextColor?.ToPlatformColor() ?? NSColor.ControlText;
        var alignment = TextFlowDirection.Alignment(entry, entry.HorizontalTextAlignment);
        var attributes = new NSStringAttributes
        {
            Font = font,
            ForegroundColor = color,
            // Layout direction controls alignment; the text's first strong character controls bidi ordering.
            ParagraphStyle = new NSMutableParagraphStyle { Alignment = alignment, BaseWritingDirection = NSWritingDirection.Natural },
        };
        if (entry.CharacterSpacing != 0)
            attributes.KerningAdjustment = (float)entry.CharacterSpacing;

        // Setting the field's value or alignment while its field editor is active ends the edit and
        // loses the caret and selection. Restyle the text being edited in place; OnEditingEnded applies
        // the rest of the style to the field. The field's font is safe to set and keeps its measure current.
        if (field.CurrentEditor is NSTextView editor)
        {
            if (!font.IsEqual(field.Font))
                field.Font = font;
            if (editor.TextStorage is { Length: > 0 } storage)
            {
                storage.BeginEditing();
                storage.SetAttributes(attributes.Dictionary, new NSRange(0, storage.Length));
                // Keep the input method's composition styling on marked text.
                if (editor.HasMarkedText && editor.MarkedTextAttributes is { } marked)
                    storage.AddAttributes(marked, editor.MarkedRange);
                storage.EndEditing();
            }
            editor.TypingAttributes = attributes.Dictionary;
            editor.Alignment = alignment;
            editor.BaseWritingDirection = NSWritingDirection.Natural;
            return;
        }

        field.Font = font;
        field.TextColor = color;
        field.BaseWritingDirection = NSWritingDirection.Natural;
        field.Alignment = alignment;
        field.AttributedStringValue = new NSAttributedString(field.StringValue ?? string.Empty, attributes);
        field.NeedsDisplay = true;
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
