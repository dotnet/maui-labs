using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;

using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>
/// Custom NSTextField subclass that supports text insets (padding).
/// Mirrors the iOS MauiLabel pattern of overriding DrawText/SizeThatFits,
/// but uses AppKit's NSTextFieldCell approach for inset drawing.
/// </summary>
public class MauiNSTextField : NSTextField
{
    NSEdgeInsets _textInsets;
    internal TextAlignment VerticalTextAlignment { get; set; }

    public NSEdgeInsets TextInsets
    {
        get => _textInsets;
        set
        {
            _textInsets = value;
            SyncInsets();
            NeedsDisplay = true;
        }
    }

    public MauiNSTextField()
    {
        Cell = new MauiNSTextFieldCell();
    }

    public override bool IsFlipped => true;

    /// <summary>
    /// Propagates insets to the cell before drawing/measuring.
    /// </summary>
    void SyncInsets()
    {
        if (Cell is MauiNSTextFieldCell cell)
            cell.TextInsets = TextInsets;
    }

    public override void DrawRect(CGRect dirtyRect)
    {
        try
        {
            SyncInsets();
            var width = Bounds.Width - TextInsets.Left - TextInsets.Right;
            var offset = (nfloat)0;
            if (VerticalTextAlignment != TextAlignment.Start && width > 0 && Cell is { } cell)
            {
                var height = cell.CellSizeForBounds(new CGRect(0, 0, width, 100_000)).Height;
                var free = Bounds.Height - height - TextInsets.Top - TextInsets.Bottom;
                if (free > 0)
                    offset = VerticalTextAlignment == TextAlignment.End ? free : (nfloat)Math.Floor((double)free / 2);
            }

            if (offset <= 0 || NSGraphicsContext.CurrentContext?.CGContext is not { } context)
            {
                base.DrawRect(dirtyRect);
                return;
            }

            context.SaveState();
            try
            {
                context.TranslateCTM(0, offset);
                base.DrawRect(new CGRect(dirtyRect.X, dirtyRect.Y - offset, dirtyRect.Width, dirtyRect.Height));
            }
            finally
            {
                context.RestoreState();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    public override CGSize IntrinsicContentSize
    {
        get
        {
            try
            {
                SyncInsets();
                var size = base.IntrinsicContentSize;
                if (nfloat.IsNaN(size.Width) || nfloat.IsNaN(size.Height))
                    return new CGSize(NoIntrinsicMetric, NoIntrinsicMetric);
                if (size.Width >= 0)
                    size.Width += (nfloat)TextInsets.Left + (nfloat)TextInsets.Right;
                if (size.Height >= 0)
                    size.Height += (nfloat)TextInsets.Top + (nfloat)TextInsets.Bottom;
                return size;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                return new CGSize(NoIntrinsicMetric, NoIntrinsicMetric);
            }
        }
    }
}

/// <summary>
/// Custom NSTextFieldCell that draws text inset by TextInsets.
/// This is the canonical AppKit approach for adding padding to NSTextField.
/// </summary>
internal class MauiNSTextFieldCell : NSTextFieldCell
{
    public NSEdgeInsets TextInsets { get; set; }

    public MauiNSTextFieldCell() : base(string.Empty)
    {
        Wraps = true;
    }

    CGRect InsetRect(CGRect rect)
    {
        return new CGRect(
            rect.X + (nfloat)TextInsets.Left,
            rect.Y + (nfloat)TextInsets.Top,
            rect.Width - (nfloat)TextInsets.Left - (nfloat)TextInsets.Right,
            rect.Height - (nfloat)TextInsets.Top - (nfloat)TextInsets.Bottom);
    }

    public override CGRect TitleRectForBounds(CGRect theRect)
    {
        return InsetRect(base.TitleRectForBounds(theRect));
    }

    public override void DrawInteriorWithFrame(CGRect cellFrame, NSView? inView)
    {
        if (inView == null)
            return;

        base.DrawInteriorWithFrame(InsetRect(cellFrame), inView);
    }

    public override void EditWithFrame(CGRect aRect, NSView? inView, NSText? editor, NSObject? delegateObject, NSEvent theEvent)
    {
        base.EditWithFrame(InsetRect(aRect), inView, editor, delegateObject, theEvent);
    }

    public override void SelectWithFrame(CGRect aRect, NSView? inView, NSText? editor, NSObject? delegateObject, nint selStart, nint selLength)
    {
        base.SelectWithFrame(InsetRect(aRect), inView, editor, delegateObject, selStart, selLength);
    }
}
