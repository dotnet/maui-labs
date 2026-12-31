using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class ContextFlyoutRuntimeTests
{
	[GtkRuntimeFact]
	public void RightClick_BorderWithContent_OpensAndClosesPopoverRepeatedly()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		// Border.MapContent runs after the ContextFlyout mapper and removes every native child.
		var border = new Border { Content = new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(border, new MenuFlyout { new MenuFlyoutItem { Text = "Open" } });
		using var widget = (GtkLayoutPanel)border.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			for (var i = 0; i < 3; i++)
			{
				var popover = RightClick(widget, 20, 20);
				Assert.Equal(widget.Handle.DangerousGetHandle(), popover.GetParent()?.Handle.DangerousGetHandle());
				Assert.NotNull(popover.GetNative()?.GetSurface());

				popover.Popdown();
				PumpUntil(() => !HasPopover(widget), "The closed context menu was not removed from its target.");
			}
		}
		finally
		{
			border.Handler?.DisconnectHandler();
			border.Content.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_ShowsMenuFlyoutItems_AndInvokesChosenItemOnce()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var openCommands = 0;
		var openClicks = 0;
		var moved = new List<object?>();
		var open = new MenuFlyoutItem { Text = "Open", Command = new Command(() => openCommands++) };
		open.Clicked += (_, _) => openClicks++;
		var canDelete = false;
		var deleteCommand = new Command(() => { }, () => canDelete);
		var delete = new MenuFlyoutItem { Text = "Delete", Command = deleteCommand };
		var move = new Command<string>(moved.Add);
		var moveTo = new MenuFlyoutSubItem { Text = "Move To" };
		moveTo.Add(new MenuFlyoutItem { Text = "Documents", Command = move, CommandParameter = "Documents" });
		moveTo.Add(new MenuFlyoutItem { Text = "Archive", Command = move, CommandParameter = "Archive" });
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open, moveTo, new MenuFlyoutSeparator(), delete });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			// GTK sizes a popover to its own surface; the target's layout must not re-allocate it.
			Pump(TimeSpan.FromMilliseconds(200));
			widget.QueueAllocate();
			Pump(TimeSpan.FromMilliseconds(200));
			Assert.Equal(popover.GetSurface()!.GetWidth(), popover.GetWidth());
			Assert.Equal(popover.GetSurface()!.GetHeight(), popover.GetHeight());

			var items = ModelButtons(popover, includeSubmenus: false);
			Assert.Equal(["Open", "Move To", "Delete"], items.Select(Text));
			Assert.Equal([true, true, false], items.Select(item => item.GetSensitive()));
			Assert.Equal([2, 1], items.GroupBy(Section).Select(section => section.Count()));
			Assert.Equal(["Documents", "Archive"], ModelButtons(popover, includeSubmenus: true).Except(items).Select(Text));

			// Enabled state follows the items while the menu is open.
			canDelete = true;
			deleteCommand.ChangeCanExecute();
			PumpUntil(items[2].GetSensitive, "Command.CanExecuteChanged did not enable the open menu's item.");
			open.IsEnabled = false;
			PumpUntil(() => !items[0].GetSensitive(), "IsEnabled = false did not disable the open menu's item.");
			open.IsEnabled = true;
			PumpUntil(items[0].GetSensitive, "IsEnabled = true did not enable the open menu's item.");

			Click(items[0]);
			PumpUntil(() => !HasPopover(widget), "Choosing an item did not close the context menu.");
			Assert.Equal(1, openCommands);
			Assert.Equal(1, openClicks);

			popover = RightClick(widget, 40, 30);
			Click(ModelButtons(popover, includeSubmenus: false)[1]);
			var archive = Assert.Single(ModelButtons(popover, includeSubmenus: true), item => Text(item) == "Archive");
			PumpUntil(archive.GetMapped, "Choosing a submenu did not open it.");
			Click(archive);
			PumpUntil(() => !HasPopover(widget), "Choosing a submenu item did not close the context menu.");
			Assert.Equal(["Archive"], moved);
			Assert.Equal(1, openCommands);
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_ShowsKeyboardAcceleratorsAndRunsTheirItemOnceWhileOpen()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var commands = 0;
		var rename = new MenuFlyoutItem { Text = "Rename", Command = new Command(() => commands++) };
		rename.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = "R", Modifiers = KeyboardAcceleratorModifiers.Ctrl });
		var plain = new MenuFlyoutItem { Text = "Plain" };
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { rename, plain });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			var accelLabels = Descendants(popover, includeSubmenus: false).OfType<Gtk.Label>().Select(label => label.GetText()).ToArray();
			Assert.Contains("Ctrl+R", accelLabels);

			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, 'r');
			PumpUntil(() => commands == 1, "Ctrl+R did not run the open menu's item.");
			PumpUntil(() => !HasPopover(widget), "Running the item with its shortcut did not close the context menu.");
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(1, commands);
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_SubmenuItemRunsEveryKeyboardAcceleratorOnce()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var commands = 0;
		var refresh = new MenuFlyoutItem { Text = "Refresh", Command = new Command(() => commands++) };
		refresh.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = "F5" });
		refresh.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = "R", Modifiers = KeyboardAcceleratorModifiers.Ctrl });
		var view = new MenuFlyoutSubItem { Text = "View" };
		view.Add(refresh);
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { view });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			foreach (var (name, keys) in new (string, uint[])[] { ("F5", [0xffc2]), ("Ctrl+R", [GtkFakeKeyboard.Control, 'r']) })
			{
				commands = 0;
				var popover = RightClick(widget, 20, 20);
				Click(ModelButtons(popover, includeSubmenus: false)[0]);
				var item = Assert.Single(ModelButtons(popover, includeSubmenus: true), button => Text(button) == "Refresh");
				PumpUntil(item.GetMapped, "Choosing the submenu did not open it.");

				GtkFakeKeyboard.Press(window, keys);
				PumpUntil(() => commands > 0, $"{name} did not run the submenu item.");
				PumpUntil(() => !HasPopover(widget), $"{name} left the context menu open.");
				Pump(TimeSpan.FromMilliseconds(300));
				Assert.Equal(1, commands);
			}
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_DisabledSubmenuBlocksItsItemsKeyboardAccelerators()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var commands = 0;
		var refresh = new MenuFlyoutItem { Text = "Refresh", Command = new Command(() => commands++) };
		refresh.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = "F5" });
		var view = new MenuFlyoutSubItem { Text = "View", IsEnabled = false };
		view.Add(refresh);
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { view });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			RightClick(widget, 20, 20);
			GtkFakeKeyboard.Press(window, 0xffc2);
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(0, commands);
			Assert.True(HasPopover(widget), "A blocked shortcut must leave the menu as it was.");

			view.IsEnabled = true;
			GtkFakeKeyboard.Press(window, 0xffc2);
			PumpUntil(() => commands == 1, "F5 did not run the item once its submenu was enabled again.");
			PumpUntil(() => !HasPopover(widget), "The shortcut left the context menu open.");

			// MAUI also disables the items of a disabled submenu while a menu is open.
			RightClick(widget, 20, 20);
			view.IsEnabled = false;
			GtkFakeKeyboard.Press(window, 0xffc2);
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(1, commands);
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

	static bool HasPopover(Gtk.Widget widget) => FindPopover(widget) is not null;

	static Gtk.Popover? FindPopover(Gtk.Widget widget)
	{
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (TypeName(child) == "GtkPopoverMenu")
				return (Gtk.Popover)child;
		}
		return null;
	}

	static Gtk.Widget[] ModelButtons(Gtk.Widget popover, bool includeSubmenus) =>
		Descendants(popover, includeSubmenus).Where(w => TypeName(w) == "GtkModelButton" && w.GetVisible()).ToArray();

	// Nested submenus are child popovers of their model button; stop there unless asked.
	static IEnumerable<Gtk.Widget> Descendants(Gtk.Widget widget, bool includeSubmenus)
	{
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (!includeSubmenus && TypeName(child) == "GtkPopoverMenu")
				continue;
			yield return child;
			foreach (var descendant in Descendants(child, includeSubmenus))
				yield return descendant;
		}
	}

	static IntPtr Section(Gtk.Widget item)
	{
		var parent = item.GetParent();
		while (parent != null && TypeName(parent) != "GtkMenuSectionBox")
			parent = parent.GetParent();
		return parent?.Handle.DangerousGetHandle() ?? IntPtr.Zero;
	}

	static string Text(Gtk.Widget modelButton) =>
		Descendants(modelButton, includeSubmenus: false).OfType<Gtk.Label>().Select(label => label.GetLabel()).First(text => text.Length > 0);

	static void Click(Gtk.Widget modelButton) => g_signal_emit_by_name(modelButton.Handle.DangerousGetHandle(), "clicked");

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

	[DllImport("libgobject-2.0.so.0", CharSet = CharSet.Ansi)]
	static extern void g_signal_emit_by_name(IntPtr instance, string detailedSignal);
}
