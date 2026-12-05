using AppKit;
using CoreGraphics;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>Maps a .NET MAUI shadow to AppKit.</summary>
internal static class MacOSShadows
{
    /// <summary>
    /// Sets the view's <see cref="NSView.Shadow"/>. AppKit owns the shadow properties of a layer-backed view's layer
    /// and resets them from NSView.Shadow, so setting the layer's directly never shows.
    /// </summary>
    public static void Apply(NSView view, IShadow? shadow)
    {
        if (shadow is null)
        {
            // Only clear a shadow this set: setting NSView.Shadow at all makes AppKit manage the layer's shadow.
            if (view.Shadow is not null)
                view.Shadow = null;
            return;
        }

        // The same NSShadow as MacOSViewHandler's generic shadow mapping.
        var color = (shadow.Paint as SolidPaint)?.Color ?? Colors.Black;
        view.WantsLayer = true;
        using var nativeColor = NSColor.FromSrgb(color.Red, color.Green, color.Blue, color.Alpha * shadow.Opacity);
        using var nativeShadow = new NSShadow
        {
            ShadowColor = nativeColor,
            ShadowBlurRadius = shadow.Radius,
            // NSShadow offsets follow the view's coordinates: y grows downward only in a flipped view.
            ShadowOffset = new CGSize(shadow.Offset.X, view.IsFlipped ? shadow.Offset.Y : -shadow.Offset.Y),
        };
        view.Shadow = nativeShadow;
    }
}
