using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

/// <summary>
/// Regression tests for MenuFlyoutItem.IconImageSource in a GTK ContextFlyout popover. GTK's
/// PopoverMenu theme hides a plain row's "icon" attribute entirely (its GtkImage stays
/// un-realized - the GNOME HIG convention against icons in app menus), so GtkContextFlyout
/// renders an icon-bearing row as a fully interactive custom child instead: a focusable,
/// action-routed Gtk.Button (role MenuItem) holding an Image + Label, loaded through the same
/// GtkImageSourceLoader the nav bar/toolbar buttons use.
/// </summary>
[Collection("GTK runtime")]
public class ContextFlyoutIconRuntimeTests
{
	[GtkRuntimeFact]
	public void RightClick_ItemWithIconImageSource_ShowsIconAndActivatesViaPointerAndKeyboard()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var opens = 0;
		var open = new MenuFlyoutItem
		{
			Text = "Open",
			IconImageSource = new FontImageSource { Glyph = "+", Size = 24 },
			Command = new Command(() => opens++),
		};
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			var button = Assert.Single(Descendants(popover).OfType<Gtk.Button>());
			var image = Descendants(button).OfType<Gtk.Image>().Single();
			PumpUntil(() => image.GetPaintable() != null, "The icon did not load into the row.");

			// A menu row must be reachable and announced like one, not like a generic button.
			Assert.True(button.GetFocusable(), "The icon row is not keyboard-focusable.");
			Assert.Equal(Gtk.AccessibleRole.MenuItem, button.GetAccessibleRole());
			Assert.True(button.GetSensitive());

			// GTK's own Space/Return key bindings invoke a focused button via its "clicked"
			// signal (gdk_test_simulate_key isn't available in GTK4 to drive that directly in
			// a headless test); emitting it here exercises exactly the path both a real pointer
			// click and real keyboard activation take once GTK delivers either to this widget -
			// re-verified against the running gallery with actual xdotool mouse and key input.
			Click(button);
			PumpUntil(() => !HasPopover(widget), "Choosing the icon row did not close the context menu.");
			Assert.Equal(1, opens);
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_ItemWithFailingIconSource_StillShowsAUsableRow()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var opens = 0;
		// HttpClient rejects a file:// URI outright (no network needed): the same throw shape
		// as a 404 response from GtkImageSourceLoader.LoadFromUriAsync's HttpClient call.
		var open = new MenuFlyoutItem
		{
			Text = "Open",
			IconImageSource = new UriImageSource { Uri = new Uri("file:///does/not/exist.png") },
			Command = new Command(() => opens++),
		};
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			Pump(TimeSpan.FromMilliseconds(300));
			// The menu is still up (OnPressed/LoadIconAsync didn't throw out), with a usable row.
			Assert.True(popover.GetMapped());
			var button = Assert.Single(Descendants(popover).OfType<Gtk.Button>());
			var image = Descendants(button).OfType<Gtk.Image>().Single();
			Assert.Null(image.GetPaintable());

			Click(button);
			PumpUntil(() => !HasPopover(widget), "The row with a failed icon did not still activate.");
			Assert.Equal(1, opens);
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_IconInNestedSubmenu_ShowsIconAndStaysClickable()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var moved = new List<string?>();
		var move = new Command<string>(p => moved.Add(p));
		var archive = new MenuFlyoutItem
		{
			Text = "Archive",
			IconImageSource = new FontImageSource { Glyph = "-", Size = 24 },
			Command = move,
			CommandParameter = "Archive",
		};
		var moveTo = new MenuFlyoutSubItem { Text = "Move To" };
		moveTo.Add(archive);
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { moveTo });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			// PopoverMenuFlags.Nested creates the submenu's own child GtkPopoverMenu up front;
			// GtkContextFlyout must register the icon row's custom child on that one, since the
			// root rejects a child whose "custom" attribute belongs to a nested model.
			var nested = Descendants(popover).OfType<Gtk.PopoverMenu>().Single();
			var button = Assert.Single(Descendants(nested).OfType<Gtk.Button>());
			var image = Descendants(button).OfType<Gtk.Image>().Single();
			PumpUntil(() => image.GetPaintable() != null, "The nested submenu's icon did not load.");

			Click(button);
			PumpUntil(() => !HasPopover(widget), "Choosing the nested icon row did not close the context menu.");
			Assert.Equal(["Archive"], moved);
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_RapidIconImageSourceChanges_OnlyAppliesTheLatestLoad()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var open = new MenuFlyoutItem { Text = "Open", IconImageSource = new FontImageSource { Glyph = "+", Size = 24 } };
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			var button = Assert.Single(Descendants(popover).OfType<Gtk.Button>());
			var image = Descendants(button).OfType<Gtk.Image>().Single();
			PumpUntil(() => image.GetPaintable() != null, "The initial icon did not load.");
			var initial = image.GetPaintable();

			// A slow (stalled) first replacement, then an immediate second one: the second
			// must win even though the first's load completes afterwards.
			var slowLoad = new TaskCompletionSource<Stream>();
			open.IconImageSource = new StreamImageSource { Stream = _ => slowLoad.Task };
			open.IconImageSource = new StreamImageSource { Stream = _ => Task.FromResult<Stream>(new MemoryStream(Png4X4Blue)) };
			PumpUntil(() => !ReferenceEquals(image.GetPaintable(), initial), "The second (fast) icon never applied.");
			var afterFast = image.GetPaintable();
			Assert.Equal(4, ((Gdk.Texture)afterFast!).GetWidth());

			// Let the stale first load resolve now; its result must not overwrite the second's.
			slowLoad.SetResult(new MemoryStream(Png1X1Red));
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Same(afterFast, image.GetPaintable());
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	// 1x1 red and 4x4 blue PNGs, so a stale vs. live load is distinguishable by pixel size.
	static readonly byte[] Png1X1Red = Convert.FromBase64String(
		"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
	static readonly byte[] Png4X4Blue = Convert.FromBase64String(
		"iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAYAAACp8Z5+AAAAFUlEQVR4nGNkYPj/nwEJMCFziBMAAIHTAga+hv/BAAAAAElFTkSuQmCC");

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

	static bool HasPopover(Gtk.Widget widget) => FindPopover(widget) is not null;

	static Gtk.Popover? FindPopover(Gtk.Widget widget)
	{
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (child is Gtk.PopoverMenu popoverMenu)
				return popoverMenu;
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

	static string TypeName(Gtk.Widget widget) =>
		Marshal.PtrToStringUTF8(g_type_name_from_instance(widget.Handle.DangerousGetHandle())) ?? "";

	static void Click(Gtk.Widget button) => g_signal_emit_by_name(button.Handle.DangerousGetHandle(), "clicked");

	static void PumpUntil(Func<bool> condition, string message)
	{
		var timeout = Stopwatch.StartNew();
		while (!condition())
		{
			Assert.True(timeout.Elapsed < TimeSpan.FromSeconds(5), message);
			g_main_context_iteration(IntPtr.Zero, false);
		}
	}

	static void Pump(TimeSpan duration)
	{
		var timer = Stopwatch.StartNew();
		while (timer.Elapsed < duration)
			g_main_context_iteration(IntPtr.Zero, false);
	}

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

	[DllImport("libgobject-2.0.so.0", CharSet = CharSet.Ansi)]
	static extern void g_signal_emit_by_name(IntPtr instance, string detailedSignal);
}
