using System.Runtime.InteropServices;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

internal static class GtkSignalAssertions
{
	internal static bool HasVisualStateSignals(Gtk.EventController controller) => controller switch
	{
		Gtk.EventControllerMotion motion => HasSignal(motion, Gtk.EventControllerMotion.GetGType(), "enter") ||
			HasSignal(motion, Gtk.EventControllerMotion.GetGType(), "leave"),
		Gtk.GestureClick click => HasSignal(click, Gtk.GestureClick.GetGType(), "pressed") ||
			HasSignal(click, Gtk.GestureClick.GetGType(), "released"),
		Gtk.EventControllerFocus focus => HasSignal(focus, Gtk.EventControllerFocus.GetGType(), "enter") ||
			HasSignal(focus, Gtk.EventControllerFocus.GetGType(), "leave"),
		_ => false,
	};

	internal static bool HasSignal(GObject.Object instance, GObject.Type type, string signal)
	{
		var id = GObject.Functions.SignalLookup(signal, type);
		Assert.NotEqual(0u, id);
		return GObject.Functions.SignalHasHandlerPending(instance, id, new GLib.Quark(0), true);
	}

	internal static void EmitPointerSignal(GObject.Object instance, GObject.Type type, string signal,
		double x, double y, int? pressCount = null)
	{
		var id = GObject.Functions.SignalLookup(signal, type);
		Assert.NotEqual(0u, id);

		// Pass GValues rather than variadic floating-point arguments across the native ABI.
		var values = new NativeValue[pressCount.HasValue ? 4 : 3];
		try
		{
			g_value_init(ref values[0], type);
			g_value_set_object(ref values[0], instance.Handle.DangerousGetHandle());
			if (pressCount is { } count)
			{
				g_value_init(ref values[1], GObject.Functions.TypeFromName("gint"));
				g_value_set_int(ref values[1], count);
			}
			var doubleType = GObject.Functions.TypeFromName("gdouble");
			g_value_init(ref values[^2], doubleType);
			g_value_set_double(ref values[^2], x);
			g_value_init(ref values[^1], doubleType);
			g_value_set_double(ref values[^1], y);
			g_signal_emitv(values, id, 0, IntPtr.Zero);
		}
		finally
		{
			foreach (ref var value in values.AsSpan())
				if (value.Type != 0)
					g_value_unset(ref value);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	struct NativeValue
	{
		public nuint Type;
		ulong _data1;
		ulong _data2;
	}

	const string GObjectLibrary = "libgobject-2.0.so.0";

	[DllImport(GObjectLibrary)]
	static extern void g_value_init(ref NativeValue value, GObject.Type type);

	[DllImport(GObjectLibrary)]
	static extern void g_value_set_object(ref NativeValue value, IntPtr instance);

	[DllImport(GObjectLibrary)]
	static extern void g_value_set_int(ref NativeValue value, int data);

	[DllImport(GObjectLibrary)]
	static extern void g_value_set_double(ref NativeValue value, double data);

	[DllImport(GObjectLibrary)]
	static extern void g_value_unset(ref NativeValue value);

	[DllImport(GObjectLibrary)]
	static extern void g_signal_emitv([In] NativeValue[] values, uint signalId, uint detail, IntPtr returnValue);
}
