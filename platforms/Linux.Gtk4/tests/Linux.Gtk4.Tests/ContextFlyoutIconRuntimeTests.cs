using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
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

			// The icon only starts loading once this submenu actually opens (see
			// RightClick_IconInAnUnopenedNestedSubmenu_DoesNotLoadUntilThatSubmenuOpens).
			nested.Popup();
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

	[GtkRuntimeFact]
	public void RightClick_IconImageSourceSetOnAlreadyOpenPlainRow_PromotesItToACustomIconRow()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var opens = 0;
		var open = new MenuFlyoutItem { Text = "Open", Command = new Command(() => opens++) };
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
			// Starts as an ordinary native row: no icon, so no custom Gtk.Button yet.
			Assert.Empty(Descendants(popover).OfType<Gtk.Button>());

			// GTK only accepts AddChild for a "custom" id once the model entry referencing it
			// has actually been inserted (false before, true after, on GTK 4.20.4) - setting
			// IconImageSource on an already-open row has to update the model before attaching
			// the widget, or the promotion silently never happens.
			open.IconImageSource = new FontImageSource { Glyph = "+", Size = 24 };

			Gtk.Button? button = null;
			PumpUntil(() => (button = Descendants(popover).OfType<Gtk.Button>().SingleOrDefault()) != null,
				"Setting IconImageSource on an already-open plain row did not promote it to a custom icon row.");
			var image = Descendants(button!).OfType<Gtk.Image>().Single();
			PumpUntil(() => image.GetPaintable() != null, "The promoted row's icon did not load.");

			Click(button!);
			PumpUntil(() => !HasPopover(widget), "The promoted row did not stay clickable.");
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
	public void RightClick_HoveringAnIconRow_MovesMenuFocusOntoItLikeANativeRowWould()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var open = new MenuFlyoutItem { Text = "Open", Command = new Command(() => { }) };
		var copyLink = new MenuFlyoutItem
		{
			Text = "Copy Link",
			IconImageSource = new FontImageSource { Glyph = "+", Size = 24 },
			Command = new Command(() => { }),
		};
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open, copyLink });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			var plainRow = Descendants(popover).First(w => TypeName(w) == "GtkModelButton");
			var iconRow = Assert.Single(Descendants(popover).OfType<Gtk.Button>());

			plainRow.GrabFocus();
			PumpUntil(plainRow.GetHasFocus, "The plain row never took keyboard focus.");

			// Simulates the pointer entering the icon row (no click, no keyboard): a native
			// row's own GtkModelButton would move keyboard focus onto itself the same way, so
			// only one row is ever highlighted whether the user hovers or arrow-navigates.
			using var controllers = iconRow.ObserveControllers();
			var motion = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(index => controllers.GetObject((uint)index))
				.OfType<Gtk.EventControllerMotion>());
			EmitEnter(motion, 4, 4);

			PumpUntil(iconRow.GetHasFocus,
				"Hovering the icon row did not move keyboard focus onto it like a native row would.");
			Assert.False(plainRow.GetHasFocus(), "The plain row stayed focused/selected after the icon row was hovered.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_WithAnIconRow_DoesNotStartLoadingItsIconBeforeTheMenuCanShowItsFirstFrame()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var loadStarted = 0;
		var open = new MenuFlyoutItem
		{
			Text = "Open",
			// The callback itself runs synchronously the moment the loader invokes it - now off
			// the GTK thread (see RightClick_WithAFileOrStreamIcon_DecodesOffTheGtkThread) - so
			// this counts when that start actually happens relative to the click, without
			// needing a real slow file or a wall-clock race to make the test reliable.
			IconImageSource = new StreamImageSource { Stream = _ =>
			{
				Interlocked.Increment(ref loadStarted);
				return Task.FromResult<Stream>(new MemoryStream(Png1X1Red));
			} },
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
			PumpUntil(widget.GetMapped, "The context menu target was not mapped.");
			using var controllers = widget.ObserveControllers();
			var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(index => controllers.GetObject((uint)index))
				.OfType<Gtk.GestureClick>(), controller => controller.GetButton() == 3);
			EmitPressed(gesture, 1, 20, 20);

			// Popup() doesn't itself yield: if the load started inline in the same call as the
			// press, it would already have run by the time EmitPressed returns, before the main
			// loop gets a chance to let the popover draw its first frame.
			Assert.Equal(0, Volatile.Read(ref loadStarted));

			PumpUntil(() => Volatile.Read(ref loadStarted) > 0, "The icon load never started at all.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_IconInAnUnopenedNestedSubmenu_DoesNotLoadUntilThatSubmenuOpens()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var loadStarted = 0;
		var archive = new MenuFlyoutItem
		{
			Text = "Archive",
			IconImageSource = new StreamImageSource { Stream = _ =>
			{
				Interlocked.Increment(ref loadStarted);
				return Task.FromResult<Stream>(new MemoryStream(Png1X1Red));
			} },
			Command = new Command(() => { }),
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
			var nested = Descendants(popover).OfType<Gtk.PopoverMenu>().Single();
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.False(nested.GetMapped());
			// A submenu the user hasn't opened yet must not have its icon loading at all.
			Assert.Equal(0, Volatile.Read(ref loadStarted));

			nested.Popup();
			PumpUntil(() => Volatile.Read(ref loadStarted) > 0, "The nested submenu's icon never started loading once it opened.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_MovingFocusBetweenRows_LeavesExactlyOneRowSelectedOrFocused()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var open = new MenuFlyoutItem { Text = "Open", Command = new Command(() => { }) };
		var copyLink = new MenuFlyoutItem
		{
			Text = "Copy Link",
			IconImageSource = new FontImageSource { Glyph = "+", Size = 24 },
			Command = new Command(() => { }),
		};
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open, copyLink });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			var plainRow = Descendants(popover).First(w => TypeName(w) == "GtkModelButton");
			var iconRow = Assert.Single(Descendants(popover).OfType<Gtk.Button>());

			// Simulate the plain row already being the highlighted one - as GTK's own popover
			// keynav/hover would leave it - via the same GTK_STATE_FLAG_SELECTED its internal
			// navigation uses, independently of real keyboard focus.
			plainRow.SetStateFlags(Gtk.StateFlags.Selected, false);
			Assert.True(IsSelectedOrFocused(plainRow));

			using var controllers = iconRow.ObserveControllers();
			var motion = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(index => controllers.GetObject((uint)index))
				.OfType<Gtk.EventControllerMotion>());
			EmitEnter(motion, 4, 4);
			PumpUntil(iconRow.GetHasFocus, "Hovering the icon row never moved focus onto it.");

			Assert.False(IsSelectedOrFocused(plainRow),
				"The plain row stayed selected/focused after the icon row was focused.");
			Assert.True(IsSelectedOrFocused(iconRow), "The icon row isn't shown as the focused row.");

			// And the reverse direction: moving real focus back onto the plain row (as arrow-key
			// navigation would) must, in turn, clear the icon row's own highlight - its flat
			// button's :focus/:hover CSS, tied directly to real widget focus.
			plainRow.GrabFocus();
			PumpUntil(plainRow.GetHasFocus, "The plain row never regained focus.");
			Assert.False(iconRow.GetHasFocus(), "The icon row stayed focused after the plain row regained focus.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	static bool IsSelectedOrFocused(Gtk.Widget widget) =>
		widget.GetHasFocus() || (widget.GetStateFlags() & Gtk.StateFlags.Selected) != 0;

	[GtkRuntimeFact]
	public void RightClick_WithAFileOrStreamIcon_DecodesOffTheGtkThread()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var uiThreadId = Environment.CurrentManagedThreadId;
		var decodeThreadId = -1;
		var open = new MenuFlyoutItem
		{
			Text = "Open",
			IconImageSource = new StreamImageSource { Stream = _ =>
			{
				Interlocked.Exchange(ref decodeThreadId, Environment.CurrentManagedThreadId);
				return Task.FromResult<Stream>(new MemoryStream(Png1X1Red));
			} },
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
			PumpUntil(() => image.GetPaintable() != null, "The icon never loaded.");

			Assert.NotEqual(-1, Volatile.Read(ref decodeThreadId));
			Assert.NotEqual(uiThreadId, Volatile.Read(ref decodeThreadId));
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_PromotingAFocusedPlainRow_RestoresFocusToTheNewIconRow()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var open = new MenuFlyoutItem { Text = "Open", Command = new Command(() => { }) };
		var copyLink = new MenuFlyoutItem { Text = "Copy Link", Command = new Command(() => { }) };
		var delete = new MenuFlyoutItem { Text = "Delete", Command = new Command(() => { }) };
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open, copyLink, delete });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			// Focus the *middle* row specifically: a naive "focus whatever's first focusable"
			// fallback (rather than this row's own replacement) would land on "Open" instead,
			// which this distinguishes from a correct, row-specific restore.
			var focusedRow = Descendants(popover).First(w => TypeName(w) == "GtkModelButton" && RowText(w) == "Copy Link");
			focusedRow.GrabFocus();
			PumpUntil(focusedRow.GetHasFocus, "The row never took keyboard focus.");

			copyLink.IconImageSource = new FontImageSource { Glyph = "+", Size = 24 };

			Gtk.Button? button = null;
			PumpUntil(() => (button = Descendants(popover).OfType<Gtk.Button>().SingleOrDefault()) != null,
				"The row was not promoted to a custom icon row.");
			PumpUntil(button!.GetHasFocus,
				"Promoting the focused \"Copy Link\" row never moved focus onto its new icon row.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_DemotingAFocusedIconRow_RestoresFocusToTheNewPlainRow()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var open = new MenuFlyoutItem { Text = "Open", Command = new Command(() => { }) };
		var copyLink = new MenuFlyoutItem
		{
			Text = "Copy Link",
			IconImageSource = new FontImageSource { Glyph = "+", Size = 24 },
			Command = new Command(() => { }),
		};
		var delete = new MenuFlyoutItem { Text = "Delete", Command = new Command(() => { }) };
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open, copyLink, delete });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			var button = Assert.Single(Descendants(popover).OfType<Gtk.Button>());
			button.GrabFocus();
			PumpUntil(button.GetHasFocus, "The icon row never took keyboard focus.");

			copyLink.IconImageSource = null;

			PumpUntil(() => !Descendants(popover).OfType<Gtk.Button>().Any(), "The row was not demoted to a plain row.");
			// A naive "focus whatever's first focusable" fallback (rather than this row's own
			// replacement) would land on "Open" instead, which this distinguishes from a
			// correct, row-specific restore.
			var plainRow = Descendants(popover).First(w => TypeName(w) == "GtkModelButton" && RowText(w) == "Copy Link");
			PumpUntil(plainRow.GetHasFocus,
				"Demoting the focused \"Copy Link\" row never moved focus onto its new plain row.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_DemotingASecondRowWithADuplicateLabel_RestoresFocusAndActivatesItsOwnCommand()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var clicked = new List<string>();
		// Both rows say "Open": identifying a row by its Label text (rather than its own stable
		// action) would match the wrong one of the two.
		var open1 = new MenuFlyoutItem { Text = "Open", Command = new Command(() => clicked.Add("first")) };
		var open2 = new MenuFlyoutItem
		{
			Text = "Open",
			IconImageSource = new FontImageSource { Glyph = "+", Size = 24 },
			Command = new Command(() => clicked.Add("second")),
		};
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open1, open2 });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			var button = Assert.Single(Descendants(popover).OfType<Gtk.Button>());
			button.GrabFocus();
			PumpUntil(button.GetHasFocus, "The second row's icon row never took keyboard focus.");

			open2.IconImageSource = null;

			PumpUntil(() => !Descendants(popover).OfType<Gtk.Button>().Any(), "The row was not demoted to a plain row.");
			var rows = Descendants(popover).Where(w => TypeName(w) == "GtkModelButton").ToArray();
			Assert.Equal(2, rows.Length);
			Gtk.Widget? focusedRow = null;
			PumpUntil(() => (focusedRow = rows.SingleOrDefault(r => r.GetHasFocus())) != null,
				"Demoting the second \"Open\" row never moved focus onto either of its own rows.");

			Click(focusedRow!);
			PumpUntil(() => !HasPopover(widget), "The focused row did not activate.");
			Assert.Equal(["second"], clicked);
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_PromotingASecondRowWithADuplicateLabel_RestoresFocusToItsOwnNewIconRow()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var open1 = new MenuFlyoutItem { Text = "Open", Command = new Command(() => { }) };
		var open2 = new MenuFlyoutItem { Text = "Open", Command = new Command(() => { }) };
		var grid = new Grid { new Label { Text = "Right-click target" } };
		FlyoutBase.SetContextFlyout(grid, new MenuFlyout { open1, open2 });
		using var widget = (GtkLayoutPanel)grid.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDefaultSize(320, 240);
		window.SetChild(widget);
		window.Present();

		try
		{
			var popover = RightClick(widget, 20, 20);
			var rows = Descendants(popover).Where(w => TypeName(w) == "GtkModelButton").ToArray();
			Assert.Equal(2, rows.Length);
			// Rows render in append order (the same assumption GtkContextFlyout's own
			// FindRowByOrdinal relies on), so rows[1] is open2's row regardless of both rows
			// sharing identical Label text.
			var secondRow = rows[1];
			secondRow.GrabFocus();
			PumpUntil(secondRow.GetHasFocus, "The second \"Open\" row never took keyboard focus.");

			open2.IconImageSource = new FontImageSource { Glyph = "+", Size = 24 };

			Gtk.Button? button = null;
			PumpUntil(() => (button = Descendants(popover).OfType<Gtk.Button>().SingleOrDefault()) != null,
				"The row was not promoted to a custom icon row.");
			PumpUntil(button!.GetHasFocus,
				"Promoting the focused second \"Open\" row never moved focus onto its own new icon row.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void RightClick_ANativeRowWithStaleSelection_RestoresItOnItsOwnFocusControllerFiring()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var open = new MenuFlyoutItem { Text = "Open", Command = new Command(() => { }) };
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
			var plainRow = Descendants(popover).First(w => TypeName(w) == "GtkModelButton");
			plainRow.GrabFocus();
			PumpUntil(plainRow.GetHasFocus, "The plain row never took keyboard focus.");

			// A native row's own GTK_STATE_FLAG_SELECTED can go stale relative to its real focus
			// for reasons outside this row's own control (e.g. this class's ClearSelectionStateFlags,
			// which an *other* row's own OnRowFocused calls, touches every row in the popover -
			// simulate that directly rather than relying on a specific sequence of other actions
			// to reproduce it incidentally.
			plainRow.UnsetStateFlags(Gtk.StateFlags.Selected);
			Assert.False((plainRow.GetStateFlags() & Gtk.StateFlags.Selected) != 0);

			// InstrumentNativeRows wires every native row's own EventControllerFocus the same
			// way a custom icon row's is wired; GTK itself won't re-fire "enter" for a widget
			// that already has focus, so emit the signal directly - exactly what that controller
			// would see on a real re-focus - to exercise its handler in isolation. GtkModelButton
			// already has its own native focus controller (PropagationLimit SameNative); this
			// class's own one (added by InstrumentNativeRows, default PropagationLimit None) is
			// a distinct, second instance.
			using var controllers = plainRow.ObserveControllers();
			var focus = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(index => controllers.GetObject((uint)index))
				.OfType<Gtk.EventControllerFocus>(),
				f => f.GetPropagationLimit() == Gtk.PropagationLimit.None);
			g_signal_emit_by_name(focus.Handle.DangerousGetHandle(), "enter");

			PumpUntil(() => (plainRow.GetStateFlags() & Gtk.StateFlags.Selected) != 0,
				"A native row's own focus controller did not restore its SELECTED state.");
		}
		finally
		{
			grid.Handler?.DisconnectHandler();
			window.SetChild(null);
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void DecodesSynchronously_TreatsAFileUriTheSameAsAFileImageSource()
	{
		var method = typeof(GtkContextFlyout).GetMethod("DecodesSynchronously", BindingFlags.NonPublic | BindingFlags.Static);
		Assert.NotNull(method);

		var fileUri = new UriImageSource { Uri = new Uri("file:///does/not/need/to/exist.png") };
		var httpUri = new UriImageSource { Uri = new Uri("https://example.invalid/whatever.png") };
		var fileSource = new FileImageSource { File = "whatever.png" };

		Assert.True((bool)method!.Invoke(null, [fileUri])!);
		Assert.True((bool)method.Invoke(null, [fileSource])!);
		Assert.False((bool)method.Invoke(null, [httpUri])!);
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

	static string? RowText(Gtk.Widget modelButton) =>
		Descendants(modelButton).OfType<Gtk.Label>().Select(l => l.GetLabel()).FirstOrDefault(t => !string.IsNullOrEmpty(t));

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

	// GtkEventControllerMotion::enter(x, y): same technique and shape as EmitPressed, minus the
	// leading int arg "pressed" has.
	static void EmitEnter(Gtk.EventControllerMotion controller, double x, double y)
	{
		const int GValueSize = 24;
		var instance = controller.Handle.DangerousGetHandle();
		var values = Marshal.AllocHGlobal(GValueSize * 3);
		try
		{
			for (var i = 0; i < GValueSize * 3; i++)
				Marshal.WriteByte(values, i, 0);
			g_value_init(values, g_type_from_instance(instance));
			g_value_set_object(values, instance);
			g_value_init(values + GValueSize, (nuint)(15 << 2)); // G_TYPE_DOUBLE
			g_value_set_double(values + GValueSize, x);
			g_value_init(values + GValueSize * 2, (nuint)(15 << 2));
			g_value_set_double(values + GValueSize * 2, y);
			var signal = g_signal_lookup("enter", g_type_from_instance(instance));
			Assert.NotEqual(0u, signal);
			g_signal_emitv(values, signal, 0, IntPtr.Zero);
			for (var i = 0; i < 3; i++)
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
