#if MACCATALYST
using System.Globalization;
using System.Runtime.InteropServices;
using CoreGraphics;
using Microsoft.Maui.Graphics;
using ObjCRuntime;
using UIKit;

namespace Microsoft.Maui.DevFlow.Agent;

/// <summary>
/// A trackpad pinch on Mac Catalyst: AppKit magnify events, built as the trackpad's are and sent to the
/// window that hosts the view. UIKit turns them into the <see cref="UIPinchGestureRecognizer"/>'s scale
/// itself, so the app sees what a user's pinch gives it. That differs from iOS: the scale is the
/// gesture's since it began, and a handler that sets it back to 1 changes nothing. Setting the
/// recognizer's scale and state, as the iOS path does, would hide that.
///
/// AppKit has no public way to make a magnify event: the event is a CoreGraphics gesture event whose
/// fields (type 29, subtype 8 and the phase and magnification fields) are AppKit's private ones, and its
/// place in the window is set with the private <c>CGEventSetWindowLocation</c>, which AppKit reads for
/// gestures. That function is looked up at run time; without it, or without a host window, nothing is
/// sent and the caller falls back to driving the recognizer.
/// </summary>
internal static class CatalystTrackpad
{
    private const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string ObjCLibrary = "/usr/lib/libobjc.dylib";

    // CoreGraphics event fields AppKit reads for a gesture.
    private const uint GestureEventType = 29;             // kCGSEventGesture
    private const uint GestureSubtypeField = 110;
    private const uint MagnificationField = 113;
    private const uint GesturePhaseField = 132;
    private const uint WindowNumberField = 51;            // the event's window (NSEvent.window)
    private const uint WindowUnderPointerField = 91;      // kCGMouseEventWindowUnderMousePointer
    private const uint WindowThatCanHandleField = 92;     // ...ThatCanHandleThisEvent

    private const int MagnifySubtype = 8;
    private const int BeginGestureSubtype = 61;
    private const int EndGestureSubtype = 62;
    private const int PhaseBegan = 1, PhaseChanged = 2, PhaseEnded = 4;

    [DllImport(CoreGraphicsLibrary)] private static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(CoreGraphicsLibrary)] private static extern void CGEventSetType(IntPtr e, uint type);
    [DllImport(CoreGraphicsLibrary)] private static extern void CGEventSetIntegerValueField(IntPtr e, uint field, long value);
    [DllImport(CoreGraphicsLibrary)] private static extern void CGEventSetDoubleValueField(IntPtr e, uint field, double value);
    [DllImport(CoreGraphicsLibrary)] private static extern void CGEventSetLocation(IntPtr e, CGPoint location);
    [DllImport(CoreGraphicsLibrary)] private static extern void CGEventSetWindowLocation(IntPtr e, CGPoint location);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static extern void CFRelease(IntPtr cf);

    // objc_getClass rather than Class.GetHandle: under NativeAOT, Class.GetHandle("NSEvent") becomes a static
    // reference to an AppKit class a Catalyst app does not link.
    [DllImport(ObjCLibrary)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);
    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")] private static extern IntPtr SendIndex(IntPtr receiver, IntPtr selector, nuint index);
    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")] private static extern nuint SendUInt(IntPtr receiver, IntPtr selector);
    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")] private static extern nint SendInt(IntPtr receiver, IntPtr selector);
    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")] private static extern CGRect SendRect(IntPtr receiver, IntPtr selector);
    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")] private static extern CGPoint SendPoint(IntPtr receiver, IntPtr selector, CGPoint point);

    private static readonly Lazy<bool> HasSetWindowLocation = new(() =>
        NativeLibrary.TryLoad(CoreGraphicsLibrary, out var library)
        && NativeLibrary.TryGetExport(library, "CGEventSetWindowLocation", out _));

    private static IntPtr Sel(string name) => Selector.GetHandle(name);

    /// <summary>
    /// Pinches the recognizer's view with the trackpad, at <paramref name="origin"/> (a fraction of the view's
    /// size), until UIKit reports <paramref name="scale"/>. Returns what it did, or null when the events cannot be
    /// sent or do not reach the recognizer (the caller then drives the recognizer itself).
    /// </summary>
    public static async Task<string?> PinchAsync(
        UIView element, UIPinchGestureRecognizer recognizer, double scale, Point origin, int durationMs, int steps)
    {
        if (recognizer.View is not { } recognizerView)
            return null;
        var target = recognizerView.IsDescendantOfView(element) ? recognizerView : element;
        if (target.Window is not { } window)
            return null;

        var bounds = target.Bounds;
        var point = target.ConvertPointToView(
            new CGPoint(bounds.X + bounds.Width * origin.X, bounds.Y + bounds.Height * origin.Y), null);
        // The events go to whatever is under the point, as a real pinch would.
        if (window.HitTest(point, null) is not { } hit || !hit.IsDescendantOfView(recognizerView))
            return null;
        if (Locate(window, point) is not { } pad)
            return null;

        steps = Math.Max(1, steps);
        var delay = durationMs > 0 ? Math.Max(1, durationMs / steps) : 16;
        pad.Send(Gesture(BeginGestureSubtype));
        pad.Send(Magnify(PhaseBegan, 0));
        await Task.Delay(delay);

        // The magnification sent so far, in the model's terms. When the recognizer's scale can be read back (a
        // handler that sets it to 1 hides it), it corrects the model.
        var sent = 0.0;
        var events = 0;
        var measured = false;
        for (var i = 1; i <= steps + 3; i++)
        {
            var wanted = i <= steps ? Math.Pow(scale, (double)i / steps) : scale;
            if (i > steps && (!measured || Math.Abs(ScaleFor(sent) - scale) <= 0.001 * scale))
                break;
            var magnification = MagnificationFor(wanted) - sent;
            pad.Send(Magnify(PhaseChanged, magnification));
            sent += magnification;
            events++;
            await Task.Delay(delay);

            var read = (double)recognizer.Scale;
            measured = Math.Abs(read / ScaleFor(sent) - 1) < 0.15 && Math.Abs(read - 1) > 1e-6;
            if (measured)
                sent = MagnificationFor(read);
        }

        pad.Send(Magnify(PhaseEnded, 0));
        pad.Send(Gesture(EndGestureSubtype));
        return string.Create(CultureInfo.InvariantCulture,
            $"Trackpad magnify ({events} events) x{ScaleFor(sent):0.##} on {recognizerView.GetType().Name}");
    }

    // UIKit's scale for a gesture's total magnification S (measured on macOS 27, any step sizes): 1 + S when
    // zooming in; below 1 it falls faster at first and then slower (-0.1 gives 0.869, -1 gives 0.343, -2 0.197).
    // Pairs of (S, ln scale) for zooming out, interpolated linearly; past the last, 1/scale grows by 2.3 per unit.
    private static readonly (double S, double LnScale)[] ZoomOut =
    [
        (0, 0), (-0.02, -0.0253), (-0.06, -0.0825), (-0.1, -0.1405), (-0.2, -0.2801), (-0.3, -0.4089),
        (-0.4, -0.5264), (-0.52, -0.6549), (-0.72, -0.8428), (-1.02, -1.0785), (-1.52, -1.3887),
        (-2.02, -1.6322), (-2.52, -1.8326), (-2.92, -1.9704),
    ];
    private const double ZoomOutTailSlope = 2.3;

    internal static double ScaleFor(double magnification)
    {
        if (magnification >= 0)
            return 1 + magnification;
        for (var i = 1; i < ZoomOut.Length; i++)
        {
            var (s0, l0) = ZoomOut[i - 1];
            var (s1, l1) = ZoomOut[i];
            if (magnification >= s1)
                return Math.Exp(l0 + (l1 - l0) * (magnification - s0) / (s1 - s0));
        }
        var (lastS, lastLn) = ZoomOut[^1];
        return 1 / (Math.Exp(-lastLn) + ZoomOutTailSlope * (lastS - magnification));
    }

    internal static double MagnificationFor(double scale)
    {
        if (scale >= 1)
            return scale - 1;
        var ln = Math.Log(scale);
        for (var i = 1; i < ZoomOut.Length; i++)
        {
            var (s0, l0) = ZoomOut[i - 1];
            var (s1, l1) = ZoomOut[i];
            if (ln >= l1)
                return s0 + (s1 - s0) * (ln - l0) / (l1 - l0);
        }
        var (lastS, lastLn) = ZoomOut[^1];
        return lastS - (1 / scale - Math.Exp(-lastLn)) / ZoomOutTailSlope;
    }

    private static IntPtr Gesture(int subtype)
    {
        var e = CGEventCreate(IntPtr.Zero);
        CGEventSetType(e, GestureEventType);
        CGEventSetIntegerValueField(e, GestureSubtypeField, subtype);
        return e;
    }

    private static IntPtr Magnify(int phase, double magnification)
    {
        var e = Gesture(MagnifySubtype);
        CGEventSetIntegerValueField(e, GesturePhaseField, phase);
        CGEventSetDoubleValueField(e, MagnificationField, magnification);
        return e;
    }

    /// <summary>The NSWindow hosting <paramref name="window"/> and where a point of it is, or null.</summary>
    private static Pad? Locate(UIWindow window, CGPoint pointInWindow)
    {
        if (!HasSetWindowLocation.Value)
            return null;
        var hostWindow = HostWindow(window);
        if (hostWindow == IntPtr.Zero)
            return null;

        // AppKit's window coordinates start at the bottom left; the event's screen location at the top left of
        // the primary screen.
        var content = SendRect(Send(hostWindow, Sel("contentView")), Sel("frame"));
        var onScreen = SendPoint(hostWindow, Sel("convertPointToScreen:"), new CGPoint(pointInWindow.X, content.Height - pointInWindow.Y));
        var screens = Send(objc_getClass("NSScreen"), Sel("screens"));
        if (SendUInt(screens, Sel("count")) == 0)
            return null;
        var primary = SendRect(SendIndex(screens, Sel("objectAtIndex:"), 0), Sel("frame"));
        return new Pad(
            hostWindow,
            SendInt(hostWindow, Sel("windowNumber")),
            new CGPoint(onScreen.X, primary.Height - onScreen.Y),
            pointInWindow);
    }

    private static IntPtr HostWindow(UIWindow window)
    {
        var windows = Send(Send(objc_getClass("NSApplication"), Sel("sharedApplication")), Sel("windows"));
        for (nuint i = 0; i < SendUInt(windows, Sel("count")); i++)
        {
            var candidate = SendIndex(windows, Sel("objectAtIndex:"), i);
            if (Send(candidate, Sel("respondsToSelector:"), Sel("uiWindows")) == IntPtr.Zero)
                continue;
            var hosted = Send(candidate, Sel("uiWindows"));
            for (nuint j = 0; j < SendUInt(hosted, Sel("count")); j++)
            {
                if (SendIndex(hosted, Sel("objectAtIndex:"), j) == window.Handle)
                    return candidate;
            }
        }
        return IntPtr.Zero;
    }

    private sealed record Pad(IntPtr HostWindow, nint WindowNumber, CGPoint OnScreen, CGPoint InWindow)
    {
        public void Send(IntPtr cgEvent)
        {
            CGEventSetLocation(cgEvent, OnScreen);
            CGEventSetWindowLocation(cgEvent, InWindow);
            CGEventSetIntegerValueField(cgEvent, WindowUnderPointerField, WindowNumber);
            CGEventSetIntegerValueField(cgEvent, WindowThatCanHandleField, WindowNumber);
            CGEventSetIntegerValueField(cgEvent, WindowNumberField, WindowNumber);
            var nsEvent = CatalystTrackpad.Send(objc_getClass("NSEvent"), Sel("eventWithCGEvent:"), cgEvent);
            CFRelease(cgEvent);
            if (nsEvent != IntPtr.Zero)
                CatalystTrackpad.Send(HostWindow, Sel("sendEvent:"), nsEvent);
        }
    }
}
#endif
