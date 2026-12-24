using System.Runtime.InteropServices;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

/// <summary>Key input through the X server's XTest extension, so GTK delivers it like real typing.</summary>
internal static class GtkFakeKeyboard
{
	public const uint Control = 0xffe3, Shift = 0xffe1, Alt = 0xffe9;

	/// <summary>Presses the keys in order and releases them in reverse, after moving the X focus to the window.</summary>
	public static void Press(Gtk.Window window, params uint[] keysyms)
	{
		var gdkDisplay = Gdk.Display.GetDefault()!;
		Assert.True(gdkDisplay.GetName().StartsWith(':'), "Keyboard input needs the X11 backend (GDK_BACKEND=x11).");
		var display = gdk_x11_display_get_xdisplay(gdkDisplay.Handle.DangerousGetHandle());
		var surface = window.GetNative()!.GetSurface()!;
		XSetInputFocus(display, gdk_x11_surface_get_xid(surface.Handle.DangerousGetHandle()), 2 /* RevertToParent */, 0);
		var keycodes = keysyms.Select(keysym => XKeysymToKeycode(display, keysym)).ToArray();
		foreach (var keycode in keycodes)
			XTestFakeKeyEvent(display, keycode, true, 0);
		foreach (var keycode in keycodes.Reverse())
			XTestFakeKeyEvent(display, keycode, false, 0);
		XFlush(display);
	}

	[DllImport("libgtk-4.so.1")]
	static extern IntPtr gdk_x11_display_get_xdisplay(IntPtr display);

	[DllImport("libgtk-4.so.1")]
	static extern nuint gdk_x11_surface_get_xid(IntPtr surface);

	[DllImport("libX11.so.6")]
	static extern int XSetInputFocus(IntPtr display, nuint window, int revertTo, nuint time);

	[DllImport("libX11.so.6")]
	static extern byte XKeysymToKeycode(IntPtr display, nuint keysym);

	[DllImport("libX11.so.6")]
	static extern int XFlush(IntPtr display);

	[DllImport("libXtst.so.6")]
	static extern int XTestFakeKeyEvent(IntPtr display, uint keycode, [MarshalAs(UnmanagedType.Bool)] bool isPress, nuint delay);
}
