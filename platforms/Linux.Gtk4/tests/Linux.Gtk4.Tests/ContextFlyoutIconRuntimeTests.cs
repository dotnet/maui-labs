using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

/// <summary>
/// Regression tests for MenuFlyoutItem.IconImageSource in a GTK ContextFlyout popover: GTK's
/// PopoverMenu theme hides a plain row's "icon" attribute (the GNOME HIG convention against icons
/// in app menus), so GtkContextFlyout renders an icon-bearing row as a custom Image + Label child
/// instead, loaded through the same GtkImageSourceLoader the nav bar/toolbar buttons use.
/// </summary>
[Collection("GTK runtime")]
public class ContextFlyoutIconRuntimeTests
{
	[GtkRuntimeFact]
	public void RightClick_ItemWithIconImageSource_ShowsIconAndRespectsEnabledAndLiveUpdates()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var open = new MenuFlyoutItem
		{
			Text = "Open",
			IconImageSource = new FontImageSource { Glyph = "+", Size = 24 },
		};
		var plain = new MenuFlyoutItem { Text = "Copy Link", IsEnabled = false };
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open, plain });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);

			var image = Assert.Single(Descendants(popover).OfType<Gtk.Image>(), i => i.GetPaintable() != null);
			Assert.True(image.GetSensitive(), "The enabled item's icon row should not be dimmed.");

			// "Copy Link" has no icon, so only "Open"'s Image carries a paintable; its row
			// should follow MenuFlyoutItem.IsEnabled.
			var rows = Descendants(popover).OfType<Gtk.Box>().Where(b => b.GetFirstChild() is Gtk.Image).ToArray();
			var openRow = Assert.Single(rows, row => ((Gtk.Image)row.GetFirstChild()!).GetPaintable() != null);
			Assert.True(openRow.GetSensitive());

			// Changing IconImageSource while the popover is still open replaces the loaded texture.
			var first = image.GetPaintable();
			open.IconImageSource = new FontImageSource { Glyph = "-", Size = 24 };
			PumpUntil(() => !ReferenceEquals(image.GetPaintable(), first), "IconImageSource change did not refresh the open popover's icon.");

			open.IsEnabled = false;
			PumpUntil(() => !openRow.GetSensitive(), "IsEnabled = false did not dim the icon row's custom child.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	static Gtk.Popover RightClick(Gtk.Widget widget, double x, double y)
	{
		PumpUntil(widget.GetMapped, "The context menu target was not mapped.");
		using var controllers = widget.ObserveControllers();
		var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
			.Select(index => controllers.GetObject((uint)index))
			.OfType<Gtk.GestureClick>(), controller => controller.GetButton() == 3);
		EmitPressed(gesture, 1, x, y);

		Gtk.Popover? popover = null;
		PumpUntil(() => (popover = FindPopover(widget)) is { } p && p.GetMapped(), "Right-click did not open a mapped context menu.");
		return popover!;
	}

	static Gtk.Popover? FindPopover(Gtk.Widget widget)
	{
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (TypeName(child) == "GtkPopoverMenu")
				return (Gtk.Popover)child;
		}
		return null;
	}

	static IEnumerable<Gtk.Widget> Descendants(Gtk.Widget widget)
	{
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			yield return child;
			foreach (var descendant in Descendants(child))
				yield return descendant;
		}
	}

	static void PumpUntil(Func<bool> condition, string message)
	{
		var timeout = Stopwatch.StartNew();
		while (!condition())
		{
			Assert.True(timeout.Elapsed < TimeSpan.FromSeconds(5), message);
			g_main_context_iteration(IntPtr.Zero, false);
		}
	}

	static string TypeName(Gtk.Widget widget) =>
		Marshal.PtrToStringUTF8(g_type_name_from_instance(widget.Handle.DangerousGetHandle())) ?? "";

	// GtkGestureClick::pressed(n_press, x, y), emitted with g_signal_emitv: variadic P/Invoke
	// (g_signal_emit_by_name) cannot pass doubles reliably on x64.
	static void EmitPressed(Gtk.GestureClick gesture, int nPress, double x, double y)
	{
		const int GValueSize = 24;
		var instance = gesture.Handle.DangerousGetHandle();
		var values = Marshal.AllocHGlobal(GValueSize * 4);
		try
		{
			for (var i = 0; i < GValueSize * 4; i++)
				Marshal.WriteByte(values, i, 0);
			g_value_init(values, g_type_from_instance(instance));
			g_value_set_object(values, instance);
			g_value_init(values + GValueSize, (nuint)(6 << 2)); // G_TYPE_INT
			g_value_set_int(values + GValueSize, nPress);
			g_value_init(values + GValueSize * 2, (nuint)(15 << 2)); // G_TYPE_DOUBLE
			g_value_set_double(values + GValueSize * 2, x);
			g_value_init(values + GValueSize * 3, (nuint)(15 << 2));
			g_value_set_double(values + GValueSize * 3, y);
			var signal = g_signal_lookup("pressed", g_type_from_instance(instance));
			Assert.NotEqual(0u, signal);
			g_signal_emitv(values, signal, 0, IntPtr.Zero);
			for (var i = 0; i < 4; i++)
				g_value_unset(values + GValueSize * i);
		}
		finally
		{
			Marshal.FreeHGlobal(values);
		}
	}

	static nuint g_type_from_instance(IntPtr instance) => (nuint)Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance));

	[DllImport("libglib-2.0.so.0")]
	static extern bool g_main_context_iteration(IntPtr context, bool mayBlock);

	[DllImport("libgobject-2.0.so.0")]
	static extern IntPtr g_type_name_from_instance(IntPtr instance);

	[DllImport("libgobject-2.0.so.0")]
	static extern IntPtr g_value_init(IntPtr value, nuint type);

	[DllImport("libgobject-2.0.so.0")]
	static extern void g_value_set_object(IntPtr value, IntPtr instance);

	[DllImport("libgobject-2.0.so.0")]
	static extern void g_value_set_int(IntPtr value, int number);

	[DllImport("libgobject-2.0.so.0")]
	static extern void g_value_set_double(IntPtr value, double number);

	[DllImport("libgobject-2.0.so.0")]
	static extern void g_value_unset(IntPtr value);

	[DllImport("libgobject-2.0.so.0", CharSet = CharSet.Ansi)]
	static extern uint g_signal_lookup(string name, nuint type);

	[DllImport("libgobject-2.0.so.0")]
	static extern void g_signal_emitv(IntPtr instanceAndParams, uint signalId, uint detail, IntPtr returnValue);
}
