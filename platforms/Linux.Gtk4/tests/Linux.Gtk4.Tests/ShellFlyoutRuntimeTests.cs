using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class ShellFlyoutRuntimeTests(ITestOutputHelper output)
{
	const int FlyoutWidth = 240;
	const int HeaderHeight = 40;

	[GtkRuntimeFact]
	public void FlyoutContent_FollowsFlyoutBehavior_ForASingleItemShell()
	{
		var host = new FlyoutTestHost(output);
		host.Run([]);
		Assert.Null(host.Failure);
		Assert.True(host.Completed);
	}

	sealed class FlyoutTestHost(ITestOutputHelper output) : GtkMauiApplication
	{
		public Exception? Failure { get; private set; }
		public bool Completed { get; private set; }
		protected override string ApplicationId => $"com.maui.tests.shellflyout.p{Environment.ProcessId}";
		protected override bool CreateDesktopEntry => false;
		protected override MauiApp CreateMauiApp() => MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<TestApplication>().Build();

		protected override void OnStarted()
		{
			GLib.Functions.IdleAdd(0, () =>
			{
				RunAssertions();
				return false;
			});
		}

		async void RunAssertions()
		{
			var previousContext = SynchronizationContext.Current;
			SynchronizationContext.SetSynchronizationContext(new GtkTestSynchronizationContext());
			var app = (TestApplication)Application;
			var window = app.Windows[0];
			var shell = (Shell)window.Page!;
			// The closures below follow the Shell that is shown.
			try
			{
				var root = () => (Gtk.Widget)shell.Handler!.PlatformView!;
				var sidebar = () => (Gtk.Widget?)app.Sidebar.Handler?.PlatformView;
				var page = () => (Gtk.Widget?)shell.CurrentPage?.Handler?.PlatformView;

				// Locked: the content is docked beside the page, below the header and above the footer.
				await WaitUntil(() => IsShown(sidebar()) && sidebar()!.GetAllocatedWidth() == FlyoutWidth
					&& IsShown(page()) && X(page()!, root()) >= FlyoutWidth, "locked", sidebar, page, root);
				var header = (Gtk.Widget)app.Header.Handler!.PlatformView!;
				var footer = (Gtk.Widget)app.Footer.Handler!.PlatformView!;
				await WaitUntil(() => header.GetAllocatedHeight() == HeaderHeight && IsShown(footer), "header-footer", sidebar, page, root);
				Assert.True(Y(sidebar()!, root()) >= HeaderHeight, "FlyoutContent overlaps the header.");
				Assert.True(Y(footer, root()) >= Y(sidebar()!, root()) + sidebar()!.GetAllocatedHeight(), "The footer is not below FlyoutContent.");
				Assert.Null(Find(root(), w => w is Gtk.ListBox && w.GetMapped()));
				Assert.Equal<(byte, byte, byte)?>((200, 30, 30), Render(sidebar()!.GetParent()!.GetParent()!, FlyoutWidth - 4, HeaderHeight + 40));

				// Disabled: no flyout, the page takes the whole width.
				shell.FlyoutBehavior = FlyoutBehavior.Disabled;
				await WaitUntil(() => !IsShown(sidebar()) && FillsWidth(page()!, root()), "disabled", sidebar, page, root);

				// Flyout: closed until the toggle opens it over the page.
				shell.FlyoutBehavior = FlyoutBehavior.Flyout;
				shell.FlyoutIsPresented = false;
				var toggle = () => (Gtk.Button?)Find(root(), w => w is Gtk.Button && w.GetTooltipText() == "Open navigation");
				await WaitUntil(() => !IsShown(sidebar()) && toggle() is { } t && t.GetMapped(), "flyout-closed", sidebar, page, root);
				shell.FlyoutIcon = ImageSource.FromFile("red.png");
				await WaitUntil(() => HasCustomFlyoutIcon(toggle()), "flyout-custom-icon", sidebar, page, root);
				shell.ClearValue(Shell.FlyoutIconProperty);
				await WaitUntil(() => HasSymbolicFlyoutIcon(toggle()), "flyout-default-icon", sidebar, page, root);
				// Activating a button emits "clicked" once its press animation ends.
				toggle()!.Activate();
				// Nothing in this flyout can take the focus, so the flyout itself takes it.
				await WaitUntil(() => shell.FlyoutIsPresented && IsShown(sidebar()) && sidebar()!.GetAllocatedWidth() == FlyoutWidth && X(sidebar()!, root()) == 0
					&& FillsWidth(page()!, root()) && FocusWithin(window, sidebar()!.GetParent()!.GetParent()), "flyout-open", sidebar, page, root);
				shell.FlyoutBackground = null;
				var overlayFlyout = sidebar()!.GetParent()!.GetParent()!;
				await WaitUntil(() => RenderPixel(overlayFlyout, FlyoutWidth - 2, HeaderHeight + 10) is { A: 255 },
					"flyout-theme-surface", sidebar, page, root);
				shell.FlyoutIsPresented = false;
				await WaitUntil(() => !IsShown(sidebar()), "flyout-dismissed", sidebar, page, root);

				// Locked again: shown regardless of FlyoutIsPresented.
				shell.FlyoutBehavior = FlyoutBehavior.Locked;
				await WaitUntil(() => IsShown(sidebar()) && X(page()!, root()) >= FlyoutWidth, "relocked", sidebar, page, root);

				// A new FlyoutContent replaces the old one.
				var previous = sidebar()!;
				var replacement = new Label { Text = "Replacement sidebar" };
				shell.FlyoutContent = replacement;
				var replacementWidget = () => (Gtk.Widget?)replacement.Handler?.PlatformView;
				await WaitUntil(() => IsShown(replacementWidget()) && replacementWidget()!.GetAllocatedWidth() == FlyoutWidth, "replaced", replacementWidget, page, root);
				Assert.Null(previous.GetParent());

				// Clearing FlyoutWidth goes back to the backend default; a new width applies again.
				shell.ClearValue(Shell.FlyoutWidthProperty);
				await WaitUntil(() => replacementWidget()!.GetAllocatedWidth() == Handlers.ShellHandler.DefaultFlyoutWidth
					&& X(page()!, root()) >= Handlers.ShellHandler.DefaultFlyoutWidth, "width-cleared", replacementWidget, page, root);
				shell.FlyoutWidth = 300;
				await WaitUntil(() => replacementWidget()!.GetAllocatedWidth() == 300 && X(page()!, root()) >= 300, "width-300", replacementWidget, page, root);

				// Content whose handler creation sets FlyoutContentTemplate: the templated view stays, the superseded one isn't mounted.
				var final = new Label { Text = "Final sidebar" };
				var superseded = new ReplacingView(() => shell.FlyoutContentTemplate = new DataTemplate(() => final)) { Content = new Label { Text = "Superseded sidebar" } };
				shell.FlyoutContent = superseded;
				var finalWidget = () => (Gtk.Widget?)final.Handler?.PlatformView;
				await WaitUntil(() => IsShown(finalWidget()) && finalWidget()!.GetAllocatedWidth() == 300, "reentrant-replaced", finalWidget, page, root);
				Assert.Null(((Gtk.Widget?)superseded.Handler?.PlatformView)?.GetParent());
				Assert.Null(superseded.HandlerWhenReplaced?.VirtualView);

				// Without FlyoutContent the list shows Shell's flyout items: FlyoutDisplayOptions, FlyoutItemIsVisible, menu items.
				var helpClicks = 0;
				shell = CreateListShell(() => helpClicks++, out var about, out var help);
				window.Page = shell;
				var list = () => (Gtk.ListBox?)Find(root(), w => w is Gtk.ListBox l && l.HasCssClass("navigation-sidebar"));
				var flyoutBox = () => list()?.GetParent();
				await WaitUntil(() => IsShown(list()) && IsShown(page()) && RowTitles(list()!).SequenceEqual(["Cats", "Dogs", "About", "Help"])
					&& SelectedTitle(list()!) == "Cats", "list", flyoutBox, page, root);
				Shell.SetFlyoutItemIsVisible(about, false);
				await WaitUntil(() => RowTitles(list()!).SequenceEqual(["Cats", "Dogs", "Help"]), "list-item-hidden", flyoutBox, page, root);
				Shell.SetFlyoutItemIsVisible(about, true);
				await WaitUntil(() => RowTitles(list()!).SequenceEqual(["Cats", "Dogs", "About", "Help"]), "list-item-shown", flyoutBox, page, root);

				// The list shows the flyout background, the current row keeps its selection style, and clearing restores the list.
				(byte, byte, byte) red = (200, 30, 30), blue = (30, 30, 200);
				var listPixel = () => Render(flyoutBox()!, FlyoutWidth / 2, flyoutBox()!.GetAllocatedHeight() - 10);
				var selectedRowPixel = () => Render(flyoutBox()!, FlyoutWidth - 20, (int)Y(list()!.GetSelectedRow()!, flyoutBox()!) + list()!.GetSelectedRow()!.GetAllocatedHeight() / 2);
				shell.FlyoutBackgroundColor = null;
				// Rendered on its own, the flyout has no background left, so only an opaque list fills this point.
				await WaitUntil(() => RenderPixel(flyoutBox()!, FlyoutWidth / 2, flyoutBox()!.GetAllocatedHeight() - 10) is { A: 255 }, "list-unstyled", flyoutBox, page, root);
				var themedList = listPixel();
				shell.FlyoutBackground = new SolidColorBrush(Color.FromRgb(red.Item1, red.Item2, red.Item3));
				await WaitUntil(() => listPixel() == red, "list-flyout-background", flyoutBox, page, root);
				output.WriteLine($"themed list {themedList}, selected row {selectedRowPixel()}");
				Assert.NotEqual(red, selectedRowPixel());
				shell.FlyoutBackground = null;
				await WaitUntil(() => listPixel() == themedList
					&& RenderPixel(flyoutBox()!, FlyoutWidth / 2, flyoutBox()!.GetAllocatedHeight() - 10) is { A: 255 }, "list-background-cleared", flyoutBox, page, root);
				shell.FlyoutBackgroundColor = Color.FromRgb(blue.Item1, blue.Item2, blue.Item3);
				await WaitUntil(() => listPixel() == blue, "list-flyout-background-color", flyoutBox, page, root);

				// RightToLeft, set on the Shell or inherited from the window, docks the flyout on the right; live changes apply.
				var dockedRight = () => RightEdge(flyoutBox()!, root()) == root().GetAllocatedWidth() && IsShown(page())
					&& RightEdge(page()!, root()) <= X(flyoutBox()!, root());
				var dockedLeft = () => X(flyoutBox()!, root()) == 0 && IsShown(page()) && X(page()!, root()) >= FlyoutWidth;
				shell.FlowDirection = FlowDirection.RightToLeft;
				await WaitUntil(dockedRight, "rtl-locked", flyoutBox, page, root);
				shell.FlowDirection = FlowDirection.MatchParent;
				window.FlowDirection = FlowDirection.LeftToRight;
				await WaitUntil(dockedLeft, "ltr-inherited", flyoutBox, page, root);
				window.FlowDirection = FlowDirection.RightToLeft;
				await WaitUntil(dockedRight, "rtl-inherited", flyoutBox, page, root);

				// Flyout: activating a row closes the flyout, also for the current destination and for a menu item.
				shell.FlyoutBehavior = FlyoutBehavior.Flyout;
				shell.FlyoutIsPresented = true;
				await WaitUntil(() => IsShown(flyoutBox()) && IsShown(list()) && RightEdge(flyoutBox()!, root()) == root().GetAllocatedWidth()
					&& flyoutBox()!.GetAllocatedWidth() == FlyoutWidth, "list-open-rtl", flyoutBox, page, root);
				window.FlowDirection = FlowDirection.LeftToRight;
				await WaitUntil(() => IsShown(flyoutBox()) && X(flyoutBox()!, root()) == 0, "list-open-ltr", flyoutBox, page, root);
				var gtkWindow = (Gtk.Window)window.Handler!.PlatformView!;
				await WaitUntil(() => FocusWithin(window, list()), "list-focused", flyoutBox, page, root);
				FakeKeys(gtkWindow, XK_Down);
				await WaitUntil(() => SelectedTitle(list()!) == "Dogs", "list-keyboard-selection", flyoutBox, page, root);
				Assert.True(shell.FlyoutIsPresented, "Moving the keyboard selection closed the flyout.");
				FakeKeys(gtkWindow, XK_Return);
				await WaitUntil(() => !shell.FlyoutIsPresented && shell.CurrentItem?.CurrentItem?.Title == "Dogs" && SelectedTitle(list()!) == "Dogs",
					"list-keyboard-dogs", flyoutBox, page, root);
				shell.FlyoutIsPresented = true;
				await WaitUntil(() => IsShown(flyoutBox()) && IsShown(list()), "list-reopened", flyoutBox, page, root);
				Row(list()!, "Dogs").Activate();
				await WaitUntil(() => !shell.FlyoutIsPresented && !IsShown(list()), "list-current-again", flyoutBox, page, root);
				shell.FlyoutIsPresented = true;
				await WaitUntil(() => IsShown(flyoutBox()) && IsShown(list()), "list-reopened-again", flyoutBox, page, root);
				Row(list()!, "Help").Activate();
				await WaitUntil(() => !shell.FlyoutIsPresented && helpClicks == 1 && SelectedTitle(list()!) == "Dogs", "list-menu-item", flyoutBox, page, root);

				// Keyboard: the open flyout takes the focus and keeps keys (Tab, typing, back) from the page behind it;
				// Escape closes it before the page sees it, and the focus goes back to the page.
				var focusIn = (Gtk.Widget? ancestor) => FocusWithin(window, ancestor);
				var entry = new Entry();
				await shell.Navigation.PushAsync(new ContentPage { Content = entry });
				var entryWidget = () => (Gtk.Widget?)entry.Handler?.PlatformView;
				await WaitUntil(() => IsShown(entryWidget()) && IsShown(page()), "detail-pushed", flyoutBox, page, root);
				var pageKeys = 0;
				var pageKeyController = Gtk.EventControllerKey.New();
				pageKeyController.SetPropagationPhase(Gtk.PropagationPhase.Capture);
				pageKeyController.OnKeyPressed += (_, _) => { pageKeys++; return false; };
				page()!.AddController(pageKeyController);
				entryWidget()!.GrabFocus();
				await WaitUntil(() => focusIn(entryWidget()), "page-focused", flyoutBox, page, root);

				shell.FlyoutIsPresented = true;
				await WaitUntil(() => IsShown(flyoutBox()) && focusIn(flyoutBox()), "flyout-focused", flyoutBox, page, root);
				var pageBeforeMouseBack = shell.CurrentPage;
				FakeMouseButton(gtkWindow, 8);
				await WaitUntil(() => !shell.FlyoutIsPresented && focusIn(entryWidget()), "mouse-back-dismissed-flyout", flyoutBox, page, root);
				Assert.Same(pageBeforeMouseBack, shell.CurrentPage);
				shell.FlyoutIsPresented = true;
				await WaitUntil(() => IsShown(flyoutBox()) && focusIn(flyoutBox()), "flyout-refocused", flyoutBox, page, root);
				for (var i = 0; i < 12; i++)
				{
					gtkWindow.ChildFocus(Gtk.DirectionType.TabForward);
					Assert.False(focusIn(page()), "Tab moved the focus to the page behind the open flyout.");
				}
				FakeKeys(gtkWindow, XK_x);
				FakeKeys(gtkWindow, XK_Alt_L, XK_Left);
				FakeKeys(gtkWindow, XK_Escape);
				await WaitUntil(() => !shell.FlyoutIsPresented && !IsShown(flyoutBox()) && focusIn(entryWidget()), "escape-closed", flyoutBox, page, root);
				Assert.Equal(0, pageKeys);
				Assert.True(string.IsNullOrEmpty(entry.Text), $"Typing reached the page behind the open flyout: '{entry.Text}'.");
				Assert.Equal(2, shell.Navigation.NavigationStack.Count);

				// With the flyout closed, keys go to the page again.
				FakeKeys(gtkWindow, XK_Escape);
				await WaitUntil(() => pageKeys == 1, "escape-to-page", flyoutBox, page, root);

				// The focus stays in the open flyout when its content is replaced or removed, so Escape still closes it.
				var flyoutEntry = new Entry();
				shell.FlyoutContent = new ContentView { Content = flyoutEntry };
				shell.FlyoutIsPresented = true;
				var flyoutEntryWidget = () => (Gtk.Widget?)flyoutEntry.Handler?.PlatformView;
				await WaitUntil(() => IsShown(flyoutBox()) && focusIn(flyoutEntryWidget()), "content-entry-focused", flyoutBox, page, root);
				shell.FlyoutContent = new Label { Text = "Nothing to focus" };
				await WaitUntil(() => focusIn(flyoutBox()), "content-replaced-focus", flyoutBox, page, root);
				shell.FlyoutContent = null;
				await WaitUntil(() => IsShown(list()) && focusIn(list()), "content-removed-focus", flyoutBox, page, root);
				FakeKeys(gtkWindow, XK_Escape);
				await WaitUntil(() => !shell.FlyoutIsPresented && !IsShown(flyoutBox()) && focusIn(entryWidget()), "content-changed-escape", flyoutBox, page, root);
				await shell.Navigation.PopAsync();

				// A disabled MenuItem's row is insensitive and its activation is ignored (no Clicked); it follows IsEnabled live.
				var helpClickedEvents = 0;
				help.Clicked += (_, _) => helpClickedEvents++;
				help.IsEnabled = false;
				shell.FlyoutIsPresented = true;
				await WaitUntil(() => IsShown(flyoutBox()) && IsShown(list()) && !Row(list()!, "Help").GetSensitive(), "menu-item-disabled", flyoutBox, page, root);
				EmitRowActivated(list()!, Row(list()!, "Help"));
				Assert.Equal(0, helpClickedEvents);
				Assert.Equal(1, helpClicks);
				Assert.True(shell.FlyoutIsPresented, "Activating a disabled menu item closed the flyout.");
				help.IsEnabled = true;
				await WaitUntil(() => Row(list()!, "Help").GetSensitive(), "menu-item-enabled", flyoutBox, page, root);
				EmitRowActivated(list()!, Row(list()!, "Help"));
				await WaitUntil(() => helpClickedEvents == 1 && helpClicks == 2 && !shell.FlyoutIsPresented, "menu-item-activated", flyoutBox, page, root);

				var animals = (FlyoutItem)shell.Items[0];
				var dogs = (Tab)animals.Items[1];
				shell.FlyoutIsPresented = true;
				await WaitUntil(() => IsShown(flyoutBox()) && IsShown(list()), "disabled-items-open", flyoutBox, page, root);
				dogs.IsEnabled = false;
				await WaitUntil(() => !Row(list()!, "Dogs").GetSensitive(), "section-disabled", flyoutBox, page, root);
				EmitRowActivated(list()!, Row(list()!, "Dogs"));
				Assert.True(shell.FlyoutIsPresented, "Activating a disabled ShellSection closed the flyout.");
				dogs.IsEnabled = true;
				await WaitUntil(() => Row(list()!, "Dogs").GetSensitive(), "section-enabled", flyoutBox, page, root);
				animals.IsEnabled = false;
				await WaitUntil(() => !Row(list()!, "Cats").GetSensitive() && !Row(list()!, "Dogs").GetSensitive(),
					"item-disabled", flyoutBox, page, root);
				EmitRowActivated(list()!, Row(list()!, "Cats"));
				Assert.True(shell.FlyoutIsPresented, "Activating a row under a disabled ShellItem closed the flyout.");
				animals.IsEnabled = true;
				await WaitUntil(() => Row(list()!, "Cats").GetSensitive() && Row(list()!, "Dogs").GetSensitive(),
					"item-enabled", flyoutBox, page, root);
				about.IsEnabled = false;
				await WaitUntil(() => !Row(list()!, "About").GetSensitive(), "content-disabled", flyoutBox, page, root);
				EmitRowActivated(list()!, Row(list()!, "About"));
				Assert.True(shell.FlyoutIsPresented, "Activating a disabled ShellContent closed the flyout.");
				about.IsEnabled = true;
				await WaitUntil(() => Row(list()!, "About").GetSensitive(), "content-enabled", flyoutBox, page, root);
				shell.FlyoutIsPresented = false;

				// A disconnected handler no longer reacts to its menu button.
				shell.FlyoutBehavior = FlyoutBehavior.Flyout;
				shell.FlyoutIsPresented = false;
				await WaitUntil(() => toggle() is { } t && t.GetMapped(), "toggle-before-disconnect", sidebar, page, root);
				var disconnectedToggle = toggle()!;
				((IElementHandler)shell.Handler!).DisconnectHandler();
				EmitClicked(disconnectedToggle);
				Assert.False(shell.FlyoutIsPresented, "The menu button of a disconnected handler still toggles the flyout.");
				Completed = true;
			}
			catch (Exception ex)
			{
				Failure = ex;
				Console.WriteLine(ex);
			}
			finally
			{
				SynchronizationContext.SetSynchronizationContext(previousContext);
				((Gtk.Window)window.Handler!.PlatformView!).Close();
			}
		}

		async Task WaitUntil(Func<bool> condition, string phase, Func<Gtk.Widget?> flyout, Func<Gtk.Widget?> page, Func<Gtk.Widget> root)
		{
			var deadline = DateTime.UtcNow.AddSeconds(5);
			while (!condition())
			{
				if (DateTime.UtcNow > deadline)
					Assert.Fail($"Timed out at {phase}: flyout {Describe(flyout(), root())}, page {Describe(page(), root())}");
				var frame = new TaskCompletionSource();
				GLib.Functions.TimeoutAdd(0, 16, () => { frame.SetResult(); return false; });
				await frame.Task;
			}
			output.WriteLine($"{phase}: flyout {Describe(flyout(), root())}, page {Describe(page(), root())}");
		}

		static string Describe(Gtk.Widget? widget, Gtk.Widget root) => widget == null ? "none"
			: $"mapped={widget.GetMapped()} at {X(widget, root)},{Y(widget, root)} size={widget.GetAllocatedWidth()}x{widget.GetAllocatedHeight()}";
	}

	static Shell CreateListShell(Action helpCommand, out ShellContent about, out MenuItem help)
	{
		var animals = new FlyoutItem { Title = "Animals", Route = "animals", FlyoutDisplayOptions = FlyoutDisplayOptions.AsMultipleItems };
		animals.Items.Add(CreateTab("Cats"));
		animals.Items.Add(CreateTab("Dogs"));
		about = new ShellContent { Title = "About", Route = "about", Content = new ContentPage { Content = new Label { Text = "About" } } };
		var hidden = new FlyoutItem { Title = "Hidden", Route = "hidden" };
		hidden.Items.Add(CreateTab("Secret"));
		Shell.SetFlyoutItemIsVisible(hidden, false);

		var shell = new Shell { FlyoutBehavior = FlyoutBehavior.Locked, FlyoutWidth = FlyoutWidth };
		shell.Items.Add(animals);
		shell.Items.Add(about);
		shell.Items.Add(hidden);
		help = new MenuItem { Text = "Help", Command = new Command(helpCommand) };
		shell.Items.Add(help);
		return shell;
	}

	static Tab CreateTab(string title)
	{
		var tab = new Tab { Title = title, Route = title.ToLowerInvariant() };
		tab.Items.Add(new ShellContent { Content = new ContentPage { Content = new Label { Text = title } } });
		return tab;
	}

	static IEnumerable<Gtk.ListBoxRow> Rows(Gtk.ListBox list)
	{
		for (var child = list.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (child is Gtk.ListBoxRow row)
				yield return row;
		}
	}

	static string? RowTitle(Gtk.ListBoxRow row) => (row.GetChild() as Gtk.Label)?.GetText();

	static string?[] RowTitles(Gtk.ListBox list) => Rows(list).Select(RowTitle).ToArray();

	static string? SelectedTitle(Gtk.ListBox list) => list.GetSelectedRow() is { } row ? RowTitle(row) : null;

	static Gtk.ListBoxRow Row(Gtk.ListBox list, string title) => Rows(list).First(row => RowTitle(row) == title);

	static bool FocusWithin(Window window, Gtk.Widget? ancestor) =>
		ancestor != null && ((Gtk.Window)window.Handler!.PlatformView!).GetFocus() is { } focus && (focus == ancestor || focus.IsAncestor(ancestor));

	static bool IsShown(Gtk.Widget? widget) =>
		widget != null && widget.GetMapped() && widget.GetAllocatedWidth() > 0 && widget.GetAllocatedHeight() > 0;

	// Allows for the notebook's frame around the page.
	static bool FillsWidth(Gtk.Widget page, Gtk.Widget root) =>
		X(page, root) < 10 && page.GetAllocatedWidth() > root.GetAllocatedWidth() - 10;

	static float X(Gtk.Widget widget, Gtk.Widget root) => Origin(widget, root).X;

	static float RightEdge(Gtk.Widget widget, Gtk.Widget root) => X(widget, root) + widget.GetAllocatedWidth();

	static float Y(Gtk.Widget widget, Gtk.Widget root) => Origin(widget, root).Y;

	static Graphene.Point Origin(Gtk.Widget widget, Gtk.Widget root)
	{
		var point = Graphene.Point.Alloc();
		point.Init(0, 0);
		return widget.ComputePoint(root, point, out var result) ? result : point;
	}

	static Gtk.Widget? Find(Gtk.Widget widget, Func<Gtk.Widget, bool> match)
	{
		if (match(widget))
			return widget;
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (Find(child, match) is { } found)
				return found;
		}
		return null;
	}

	static (byte R, byte G, byte B)? Render(Gtk.Widget widget, int x, int y) =>
		RenderPixel(widget, x, y) is { } pixel ? (pixel.R, pixel.G, pixel.B) : null;

	static (byte R, byte G, byte B, byte A)? RenderPixel(Gtk.Widget widget, int x, int y)
	{
		int width = widget.GetAllocatedWidth(), height = widget.GetAllocatedHeight();
		var renderer = widget.GetNative()?.GetRenderer();
		if (width <= 0 || height <= 0 || renderer == null || x >= width || y >= height)
			return null;
		using var paintable = Gtk.WidgetPaintable.New(widget);
		using var snapshot = Gtk.Snapshot.New();
		paintable.Snapshot(snapshot, width, height);
		var node = snapshot.ToNode();
		if (node == null)
			return null;
		var bounds = Graphene.Rect.Alloc();
		bounds.Init(0, 0, width, height);
		using var texture = renderer.RenderTexture(node, bounds);
		var pixels = new byte[width * height * 4];
		gdk_texture_download(texture.Handle.DangerousGetHandle(), pixels, (nuint)(width * 4));
		var offset = (y * width + x) * 4;
		return (pixels[offset + 2], pixels[offset + 1], pixels[offset], pixels[offset + 3]);
	}

	const uint XK_x = 0x78, XK_Escape = 0xff1b, XK_Left = 0xff51, XK_Down = 0xff54, XK_Return = 0xff0d, XK_Alt_L = 0xffe9;

	/// <summary>
	/// Presses and releases the keys (in order, released in reverse) through the X server's XTest extension, so
	/// GTK delivers them like real input: to the focus widget, through the capture and bubble phases.
	/// </summary>
	static void FakeKeys(Gtk.Window window, params uint[] keysyms)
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

	static void FakeMouseButton(Gtk.Window window, uint button)
	{
		var gdkDisplay = Gdk.Display.GetDefault()!;
		Assert.True(gdkDisplay.GetName().StartsWith(':'), "Mouse input needs the X11 backend (GDK_BACKEND=x11).");
		var display = gdk_x11_display_get_xdisplay(gdkDisplay.Handle.DangerousGetHandle());
		var surface = window.GetNative()!.GetSurface()!;
		var xid = gdk_x11_surface_get_xid(surface.Handle.DangerousGetHandle());
		XTranslateCoordinates(display, xid, XDefaultRootWindow(display), window.GetWidth() / 2, window.GetHeight() / 2,
			out var rootX, out var rootY, out _);
		var screen = XDefaultScreen(display);
		XTestFakeMotionEvent(display, screen, rootX, rootY, 0);
		XTestFakeButtonEvent(display, button, true, 0);
		XTestFakeButtonEvent(display, button, false, 0);
		XFlush(display);
	}

	static bool HasCustomFlyoutIcon(Gtk.Button? button) =>
		button?.GetChild() is Gtk.Image image
		&& gtk_image_get_paintable(image.Handle.DangerousGetHandle()) != IntPtr.Zero
		&& GetGtkImageIconName(image) == null;

	static bool HasSymbolicFlyoutIcon(Gtk.Button? button) =>
		button?.GetChild() is Gtk.Image image
		&& GetGtkImageIconName(image) == "open-menu-symbolic";

	static string? GetGtkImageIconName(Gtk.Image image)
	{
		gtk_image_get_icon_name(image.Handle.DangerousGetHandle(), out var name);
		return Marshal.PtrToStringUTF8(name);
	}

	[DllImport("libgtk-4.so.1")]
	static extern IntPtr gtk_image_get_paintable(IntPtr image);

	[DllImport("libgtk-4.so.1")]
	static extern void gtk_image_get_icon_name(IntPtr image, out IntPtr iconName);

	[DllImport("libgtk-4.so.1")]
	static extern IntPtr gdk_x11_display_get_xdisplay(IntPtr display);

	[DllImport("libgtk-4.so.1")]
	static extern nuint gdk_x11_surface_get_xid(IntPtr surface);

	[DllImport("libX11.so.6")]
	static extern int XSetInputFocus(IntPtr display, nuint window, int revertTo, nuint time);

	[DllImport("libX11.so.6")]
	static extern nuint XDefaultRootWindow(IntPtr display);

	[DllImport("libX11.so.6")]
	static extern int XDefaultScreen(IntPtr display);

	[DllImport("libX11.so.6")]
	static extern int XTranslateCoordinates(IntPtr display, nuint source, nuint destination, int sourceX, int sourceY,
		out int destinationX, out int destinationY, out nuint child);

	[DllImport("libX11.so.6")]
	static extern byte XKeysymToKeycode(IntPtr display, nuint keysym);

	[DllImport("libX11.so.6")]
	static extern int XFlush(IntPtr display);

	[DllImport("libXtst.so.6")]
	static extern int XTestFakeKeyEvent(IntPtr display, uint keycode, [MarshalAs(UnmanagedType.Bool)] bool isPress, nuint delay);

	[DllImport("libXtst.so.6")]
	static extern int XTestFakeMotionEvent(IntPtr display, int screen, int x, int y, nuint delay);

	[DllImport("libXtst.so.6")]
	static extern int XTestFakeButtonEvent(IntPtr display, uint button, [MarshalAs(UnmanagedType.Bool)] bool isPress, nuint delay);

	static void EmitClicked(Gtk.Button button) => EmitSignal(button, gtk_button_get_type(), "clicked");

	// Emits the signal the way a click or Enter on the row does, also for an insensitive row.
	static void EmitRowActivated(Gtk.ListBox list, Gtk.ListBoxRow row) =>
		EmitSignal(list, gtk_list_box_get_type(), "row-activated", (row, gtk_list_box_row_get_type()));

	static void EmitSignal(Gtk.Widget instance, nuint type, string signal, params (Gtk.Widget Value, nuint Type)[] args)
	{
		var values = new GValue[1 + args.Length];
		g_value_init(ref values[0], type);
		g_value_set_object(ref values[0], instance.Handle.DangerousGetHandle());
		for (var i = 0; i < args.Length; i++)
		{
			g_value_init(ref values[i + 1], args[i].Type);
			g_value_set_object(ref values[i + 1], args[i].Value.Handle.DangerousGetHandle());
		}
		g_signal_emitv(values, g_signal_lookup(signal, type), 0, IntPtr.Zero);
		for (var i = 0; i < values.Length; i++)
			g_value_unset(ref values[i]);
	}

	[StructLayout(LayoutKind.Sequential)]
	struct GValue
	{
		public nuint Type;
		public ulong Data0;
		public ulong Data1;
	}

	[DllImport("libgtk-4.so.1")]
	static extern nuint gtk_button_get_type();

	[DllImport("libgtk-4.so.1")]
	static extern nuint gtk_list_box_get_type();

	[DllImport("libgtk-4.so.1")]
	static extern nuint gtk_list_box_row_get_type();

	[DllImport("libgobject-2.0.so.0")]
	static extern IntPtr g_value_init(ref GValue value, nuint type);

	[DllImport("libgobject-2.0.so.0")]
	static extern void g_value_set_object(ref GValue value, IntPtr instance);

	[DllImport("libgobject-2.0.so.0")]
	static extern void g_value_unset(ref GValue value);

	[DllImport("libgobject-2.0.so.0")]
	static extern uint g_signal_lookup(string name, nuint type);

	[DllImport("libgobject-2.0.so.0")]
	static extern void g_signal_emitv([In] GValue[] instanceAndParams, uint signalId, uint detail, IntPtr returnValue);

	[DllImport("libgtk-4.so.1")]
	static extern void gdk_texture_download(IntPtr texture, [Out] byte[] data, nuint stride);

	sealed class GtkTestSynchronizationContext : SynchronizationContext
	{
		public override void Post(SendOrPostCallback callback, object? state) =>
			GLib.Functions.IdleAdd(0, () => { callback(state); return false; });
	}

	sealed class ReplacingView(Action replace) : ContentView
	{
		bool _replaced;
		public IElementHandler? HandlerWhenReplaced { get; private set; }

		protected override void OnHandlerChanged()
		{
			base.OnHandlerChanged();
			if (Handler != null && !_replaced)
			{
				_replaced = true;
				HandlerWhenReplaced = Handler;
				replace();
			}
		}
	}

	public sealed class TestApplication : Application
	{
		// No background of its own, so the flyout background shows through it.
		public ContentView Sidebar { get; } = new() { Content = new Label { Text = "Sidebar" } };
		public BoxView Header { get; } = new() { HeightRequest = HeaderHeight, Color = Colors.SteelBlue };
		public Label Footer { get; } = new() { Text = "Footer" };

		protected override Window CreateWindow(IActivationState? activationState)
		{
			// Like an app that shows its own sidebar: one item with tabs, the sidebar in FlyoutContent.
			var item = new FlyoutItem { Route = "main", FlyoutDisplayOptions = FlyoutDisplayOptions.AsSingleItem };
			foreach (var title in new[] { "Home", "Settings" })
			{
				var tab = new Tab { Title = title, Route = title.ToLowerInvariant() };
				tab.Items.Add(new ShellContent { Content = new ContentPage { Content = new Label { Text = title } } });
				item.Items.Add(tab);
			}
			var shell = new Shell
			{
				FlyoutBehavior = FlyoutBehavior.Locked,
				FlyoutIsPresented = true,
				FlyoutWidth = FlyoutWidth,
				FlyoutBackground = new SolidColorBrush(Color.FromRgb(200, 30, 30)),
				FlyoutHeader = Header,
				FlyoutContent = Sidebar,
				FlyoutFooter = Footer,
			};
			shell.Items.Add(item);
			return new Window(shell) { Width = 900, Height = 600 };
		}
	}
}
