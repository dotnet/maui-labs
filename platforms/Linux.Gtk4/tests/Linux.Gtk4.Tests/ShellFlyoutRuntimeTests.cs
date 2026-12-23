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
	public void FlyoutContent_FollowsFlyoutBehavior_ForASingleItemShell() => Run(CreateSidebarShell, async t =>
	{
		var sidebar = () => (Gtk.Widget?)t.Sidebar.Handler?.PlatformView;
		t.Flyout = sidebar;

		// Locked: the content is docked beside the page, below the header and above the footer.
		await t.WaitUntil(() => IsShown(sidebar()) && sidebar()!.GetAllocatedWidth() == FlyoutWidth
			&& IsShown(t.Page) && X(t.Page!, t.Root) >= FlyoutWidth, "locked");
		var header = (Gtk.Widget)t.Header.Handler!.PlatformView!;
		var footer = (Gtk.Widget)t.Footer.Handler!.PlatformView!;
		await t.WaitUntil(() => header.GetAllocatedHeight() == HeaderHeight && IsShown(footer), "header-footer");
		Assert.True(Y(sidebar()!, t.Root) >= HeaderHeight, "FlyoutContent overlaps the header.");
		Assert.True(Y(footer, t.Root) >= Y(sidebar()!, t.Root) + sidebar()!.GetAllocatedHeight(), "The footer is not below FlyoutContent.");
		Assert.Null(Find(t.Root, w => w is Gtk.ListBox && w.GetMapped()));
		Assert.Equal<(byte, byte, byte)?>((200, 30, 30), Render(t.FlyoutBox!, FlyoutWidth - 4, HeaderHeight + 40));

		// Disabled: no flyout, the page takes the whole width.
		t.Shell.FlyoutBehavior = FlyoutBehavior.Disabled;
		await t.WaitUntil(() => !IsShown(sidebar()) && FillsWidth(t.Page!, t.Root), "disabled");

		// Flyout: closed until the toggle opens it over the page.
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = false;
		await t.WaitUntil(() => !IsShown(sidebar()) && t.Toggle is { } toggle && toggle.GetMapped(), "flyout-closed");
		// Activating a button emits "clicked" once its press animation ends.
		t.Toggle!.Activate();
		// Nothing in this flyout can take the focus, so the flyout itself takes it.
		await t.WaitUntil(() => t.Shell.FlyoutIsPresented && IsShown(sidebar()) && sidebar()!.GetAllocatedWidth() == FlyoutWidth && X(sidebar()!, t.Root) == 0
			&& FillsWidth(t.Page!, t.Root) && t.FocusIn(t.FlyoutBox), "flyout-open");
		t.Shell.FlyoutIsPresented = false;
		await t.WaitUntil(() => !IsShown(sidebar()), "flyout-dismissed");

		// Locked again: shown regardless of FlyoutIsPresented.
		t.Shell.FlyoutBehavior = FlyoutBehavior.Locked;
		await t.WaitUntil(() => IsShown(sidebar()) && X(t.Page!, t.Root) >= FlyoutWidth, "relocked");
	});

	[GtkRuntimeFact]
	public void OverlayFlyout_WithoutFlyoutBackground_HidesThePage() => Run(CreateSidebarShell, async t =>
	{
		// No FlyoutBackground(Color): Shell's default color binding removed, as when Shell is created before the Application.
		t.Shell.FlyoutBackground = null;
		t.Shell.RemoveBinding(Shell.FlyoutBackgroundColorProperty);
		t.Shell.FlyoutBackgroundColor = null;
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = true;
		t.Flyout = () => (Gtk.Widget?)t.Sidebar.Handler?.PlatformView;
		var footer = () => (Gtk.Widget?)t.Footer.Handler?.PlatformView;
		var header = () => (Gtk.Widget?)t.Header.Handler?.PlatformView;
		await t.WaitUntil(() => IsShown(t.Flyout()) && X(t.FlyoutBox!, t.Root) == 0 && IsShown(footer()) && header()?.GetAllocatedHeight() == HeaderHeight
			&& Render(t.Root, FlyoutWidth - 4, HeaderHeight + 40) != null, "open");

		// Over the dimmed page, the content and footer areas show the flyout's own opaque (theme) background.
		var dimmedPage = Render(t.Root, FlyoutWidth + 100, HeaderHeight + 40);
		foreach (var (x, y, area) in new[]
		{
			(FlyoutWidth - 4, HeaderHeight + 40, "content"),
			(FlyoutWidth - 4, (int)(Y(footer()!, t.FlyoutBox!) + footer()!.GetAllocatedHeight() / 2), "footer"),
		})
		{
			var own = RenderPixel(t.FlyoutBox!, x, y);
			var shown = Render(t.Root, x, y);
			t.Output.WriteLine($"{area}: flyout {own}, window {shown}, dimmed page {dimmedPage}");
			Assert.Equal((byte?)255, own?.A);
			Assert.Equal<(byte, byte, byte)?>((own!.Value.R, own.Value.G, own.Value.B), shown);
			Assert.NotEqual(dimmedPage, shown);
		}

		// FlyoutBackgroundColor and FlyoutBackground still win over the default.
		t.Shell.FlyoutBackgroundColor = Color.FromRgb(30, 30, 200);
		await t.WaitUntil(() => Render(t.Root, FlyoutWidth - 4, HeaderHeight + 40) == (30, 30, 200), "background-color");
		t.Shell.FlyoutBackground = new SolidColorBrush(Color.FromRgb(200, 30, 30));
		await t.WaitUntil(() => Render(t.Root, FlyoutWidth - 4, HeaderHeight + 40) == (200, 30, 30), "background");
	});

	[GtkRuntimeFact]
	public void FlyoutBackdrop_ColorsTheScrim() => Run(CreateSidebarShell, async t =>
	{
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = false;
		await t.WaitUntil(() => IsShown(t.Page) && !IsShown(t.FlyoutBox) && Render(t.Root, 600, 300) != null, "closed");
		var page = Render(t.Root, 600, 300);
		t.Shell.FlyoutIsPresented = true;
		// The default backdrop dims the page.
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && Render(t.Root, 600, 300) is { } p && p != page, "open-default");
		var dimmed = Render(t.Root, 600, 300);
		t.Output.WriteLine($"page {page}, dimmed {dimmed}");

		// Like the other platforms: Brush.Transparent turns the dim off, a brush paints the backdrop.
		t.Shell.FlyoutBackdrop = Brush.Transparent;
		await t.WaitUntil(() => Render(t.Root, 600, 300) == page, "transparent");
		t.Shell.FlyoutBackdrop = new SolidColorBrush(Color.FromRgb(200, 30, 30));
		await t.WaitUntil(() => Render(t.Root, 600, 300) == (200, 30, 30), "solid");
		t.Shell.FlyoutBackdrop = new LinearGradientBrush(
			[new GradientStop(Color.FromRgb(30, 200, 30), 0), new GradientStop(Color.FromRgb(30, 200, 30), 1)], new Point(0, 0), new Point(1, 0));
		await t.WaitUntil(() => Render(t.Root, 600, 300) == (30, 200, 30), "gradient");

		// A page's own FlyoutBackdrop wins over the Shell's while it's shown.
		Shell.SetFlyoutBackdrop(t.Shell.CurrentPage, new SolidColorBrush(Color.FromRgb(30, 30, 200)));
		await t.WaitUntil(() => Render(t.Root, 600, 300) == (30, 30, 200), "page-backdrop");
		t.Shell.CurrentPage.ClearValue(Shell.FlyoutBackdropProperty);
		await t.WaitUntil(() => Render(t.Root, 600, 300) == (30, 200, 30), "page-backdrop-cleared");

		// Clearing it brings the default dim back.
		t.Shell.ClearValue(Shell.FlyoutBackdropProperty);
		await t.WaitUntil(() => Render(t.Root, 600, 300) == dimmed, "default-again");
	});

	[GtkRuntimeFact]
	public void FlyoutContent_Replaced_ShowsOnlyTheCurrentView() => Run(CreateSidebarShell, async t =>
	{
		t.Flyout = () => (Gtk.Widget?)t.Sidebar.Handler?.PlatformView;
		await t.WaitUntil(() => IsShown(t.Flyout()), "locked");

		// A new FlyoutContent replaces the old one.
		var previous = t.Flyout()!;
		var replacement = new Label { Text = "Replacement sidebar" };
		t.Shell.FlyoutContent = replacement;
		t.Flyout = () => (Gtk.Widget?)replacement.Handler?.PlatformView;
		await t.WaitUntil(() => IsShown(t.Flyout()) && t.Flyout()!.GetAllocatedWidth() == FlyoutWidth, "replaced");
		Assert.Null(previous.GetParent());

		// Content whose handler creation sets FlyoutContentTemplate: the templated view stays, the superseded one isn't mounted.
		var final = new Label { Text = "Final sidebar" };
		var superseded = new ReplacingView(() => t.Shell.FlyoutContentTemplate = new DataTemplate(() => final)) { Content = new Label { Text = "Superseded sidebar" } };
		t.Shell.FlyoutContent = superseded;
		t.Flyout = () => (Gtk.Widget?)final.Handler?.PlatformView;
		await t.WaitUntil(() => IsShown(t.Flyout()) && t.Flyout()!.GetAllocatedWidth() == FlyoutWidth, "reentrant-replaced");
		Assert.True(superseded.HandlerCreated, "The superseded view's handler wasn't created.");
		Assert.Null(superseded.Handler);
		Assert.Null(superseded.PlatformView!.GetParent());

		// Content whose handler creation replaces FlyoutContent and moves the view itself into FlyoutFooter: it stays
		// connected and mounted as the footer.
		t.Shell.FlyoutContentTemplate = null;
		var content = new Label { Text = "Content again" };
		ReplacingView? moved = null;
		moved = new ReplacingView(() =>
		{
			t.Shell.FlyoutContentTemplate = new DataTemplate(() => content);
			t.Shell.FlyoutFooter = moved;
		}) { Content = new Label { Text = "Moved to the footer" } };
		t.Shell.FlyoutContent = moved;
		t.Output.WriteLine($"moved: handler created {moved.HandlerCreated}, still connected {moved.Handler != null}, parent {moved.PlatformView?.GetParent()?.GetType().Name ?? "none"}");
		t.Flyout = () => (Gtk.Widget?)moved.Handler?.PlatformView;
		await t.WaitUntil(() => IsShown((Gtk.Widget?)content.Handler?.PlatformView) && IsShown(t.Flyout()), "moved-to-footer");
		Assert.True(moved.HandlerCreated, "The moved view's handler wasn't created.");
		Assert.NotNull(moved.Handler);
		Assert.Same(moved.PlatformView, moved.Handler!.PlatformView);
		Assert.True(Y(moved.PlatformView!, t.Root) > Y((Gtk.Widget)content.Handler!.PlatformView!, t.Root), "The moved view isn't below the content.");
	});

	[GtkRuntimeFact]
	public void FlyoutPart_MovedBetweenParts_StaysConnectedAndMeasured() => Run(CreateSidebarShell, async t =>
	{
		// The footer shows a view bound to the Shell's BindingContext; it then moves to FlyoutContent and back, each
		// through two property sets.
		var model = new NameModel { Name = "Ada" };
		t.Shell.BindingContext = model;
		var name = new Label();
		name.SetBinding(Label.TextProperty, nameof(NameModel.Name));
		var moving = new ContentView { HeightRequest = 30, BackgroundColor = Colors.SeaGreen, Content = name };
		t.Shell.FlyoutFooter = moving;
		t.Flyout = () => (Gtk.Widget?)moving.Handler?.PlatformView;
		var widget = () => (Gtk.Widget?)moving.Handler?.PlatformView;
		var header = () => (Gtk.Widget)t.Header.Handler!.PlatformView!;
		var nameShown = (string text) => name.Text == text && ((Gtk.Widget?)name.Handler?.PlatformView) is Gtk.Label label && label.GetText() == text;
		await t.WaitUntil(() => IsShown(widget()) && widget()!.GetAllocatedHeight() == 30 && nameShown("Ada"), "footer");
		var handler = moving.Handler;
		var native = widget();

		t.Shell.FlyoutContent = moving;
		t.Shell.FlyoutFooter = null;
		// FlyoutContent expands: the view fills the space under the header, with the same handler and widget, and keeps the
		// Shell as its parent, so its inherited binding still works.
		await t.WaitUntil(() => IsShown(widget()) && widget()!.GetAllocatedHeight() > 100
			&& Y(widget()!, t.Root) == Y(header(), t.Root) + HeaderHeight, "moved-to-content");
		Assert.Same(handler, moving.Handler);
		Assert.Same(native, widget());
		Assert.Same(t.Shell, moving.Parent);
		Assert.Same(model, moving.BindingContext);
		Assert.Equal(1, LogicalChildEntries(t.Shell, moving));
		model.Name = "Grace";
		await t.WaitUntil(() => nameShown("Grace"), "binding-in-content");

		t.Shell.FlyoutFooter = moving;
		t.Shell.FlyoutContent = null;
		await t.WaitUntil(() => IsShown(widget()) && widget()!.GetAllocatedHeight() == 30
			&& Y(widget()!, t.Root) + 30 >= t.FlyoutBox!.GetAllocatedHeight() - 2, "moved-back-to-footer");
		Assert.Same(handler, moving.Handler);
		Assert.Same(native, widget());
		Assert.Same(t.Shell, moving.Parent);
		Assert.Equal(1, LogicalChildEntries(t.Shell, moving));
		model.Name = "Linus";
		await t.WaitUntil(() => nameShown("Linus"), "binding-in-footer");

		// Still measured as the footer: a new height request resizes it.
		moving.HeightRequest = 60;
		await t.WaitUntil(() => widget()!.GetAllocatedHeight() == 60, "remeasured");

		// Released by the last part: no longer the Shell's child, and disconnected.
		t.Shell.FlyoutFooter = null;
		await t.WaitUntil(() => moving.Handler == null && moving.Parent == null, "released");
		Assert.Equal(0, LogicalChildEntries(t.Shell, moving));
	});

	[GtkRuntimeFact]
	public void FlyoutPart_MoveCycles_LeaveNoStaleLogicalChildren() => Run(CreateSidebarShell, async t =>
	{
		await t.WaitUntil(() => IsShown(t.FlyoutBox), "shown");
		t.Shell.FlyoutContent = null;
		t.Shell.FlyoutFooter = null;
		await t.WaitUntil(() => IsShown(t.List), "list");
		var baseline = ((IElementController)t.Shell).LogicalChildren.Count;

		// Fresh views moved footer -> content -> footer and released, five times: each is the Shell's logical child exactly
		// once while a part holds it, and not at all afterwards.
		for (var cycle = 1; cycle <= 5; cycle++)
		{
			var view = new Label { Text = $"Moving {cycle}" };
			var widget = () => (Gtk.Widget?)view.Handler?.PlatformView;
			t.Shell.FlyoutFooter = view;
			await t.WaitUntil(() => IsShown(widget()), $"cycle{cycle}-footer");
			Assert.Equal(1, LogicalChildEntries(t.Shell, view));

			t.Shell.FlyoutContent = view;
			t.Shell.FlyoutFooter = null;
			await t.WaitUntil(() => IsShown(widget()) && !IsShown(t.List), $"cycle{cycle}-content");
			Assert.Same(t.Shell, view.Parent);
			Assert.Equal(1, LogicalChildEntries(t.Shell, view));

			t.Shell.FlyoutFooter = view;
			t.Shell.FlyoutContent = null;
			await t.WaitUntil(() => IsShown(widget()) && IsShown(t.List), $"cycle{cycle}-footer-again");
			Assert.Same(t.Shell, view.Parent);
			Assert.Equal(1, LogicalChildEntries(t.Shell, view));

			t.Shell.FlyoutFooter = null;
			await t.WaitUntil(() => view.Handler == null && view.Parent == null, $"cycle{cycle}-released");
			Assert.Equal(0, LogicalChildEntries(t.Shell, view));
		}
		Assert.Equal(baseline, ((IElementController)t.Shell).LogicalChildren.Count);
	});

	static int LogicalChildEntries(Shell shell, Element view) =>
		((IElementController)shell).LogicalChildren.Count(child => ReferenceEquals(child, view));

	sealed class NameModel : System.ComponentModel.INotifyPropertyChanged
	{
		string? _name;

		public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

		public string? Name
		{
			get => _name;
			set
			{
				_name = value;
				PropertyChanged?.Invoke(this, new(nameof(Name)));
			}
		}
	}

	[GtkRuntimeFact]
	public void FlyoutWidth_Cleared_UsesTheDefaultWidth() => Run(CreateSidebarShell, async t =>
	{
		t.Flyout = () => (Gtk.Widget?)t.Sidebar.Handler?.PlatformView;
		await t.WaitUntil(() => IsShown(t.Flyout()) && t.Flyout()!.GetAllocatedWidth() == FlyoutWidth, "locked");

		// Clearing FlyoutWidth goes back to the backend default; a new width applies again.
		t.Shell.ClearValue(Shell.FlyoutWidthProperty);
		await t.WaitUntil(() => t.Flyout()!.GetAllocatedWidth() == Handlers.ShellHandler.DefaultFlyoutWidth
			&& X(t.Page!, t.Root) >= Handlers.ShellHandler.DefaultFlyoutWidth, "width-cleared");
		t.Shell.FlyoutWidth = 300;
		await t.WaitUntil(() => t.Flyout()!.GetAllocatedWidth() == 300 && X(t.Page!, t.Root) >= 300, "width-300");
	});

	[GtkRuntimeFact]
	public void ItemList_FollowsShellFlyoutItems() => Run(CreateListShell, async t =>
	{
		var app = (TestApplication)t.App;
		// Without FlyoutContent the list shows Shell's flyout items: FlyoutDisplayOptions, FlyoutItemIsVisible, menu items.
		await t.WaitUntil(() => IsShown(t.List) && IsShown(t.Page) && RowTitles(t.List!).SequenceEqual(["Cats", "Dogs", "About", "Help"])
			&& SelectedTitle(t.List!) == "Cats", "list");
		Shell.SetFlyoutItemIsVisible(app.About, false);
		await t.WaitUntil(() => RowTitles(t.List!).SequenceEqual(["Cats", "Dogs", "Help"]), "list-item-hidden");
		Shell.SetFlyoutItemIsVisible(app.About, true);
		await t.WaitUntil(() => RowTitles(t.List!).SequenceEqual(["Cats", "Dogs", "About", "Help"]), "list-item-shown");

		// Flyout: activating a row closes the flyout, also for the current destination and for a menu item.
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && IsShown(t.List), "list-open");
		Row(t.List!, "Dogs").Activate();
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented && t.Shell.CurrentItem?.CurrentItem?.Title == "Dogs" && SelectedTitle(t.List!) == "Dogs", "list-dogs");
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && IsShown(t.List), "list-reopened");
		Row(t.List!, "Dogs").Activate();
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented && !IsShown(t.List), "list-current-again");
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && IsShown(t.List), "list-reopened-again");
		Row(t.List!, "Help").Activate();
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented && app.HelpCommandRuns == 1 && SelectedTitle(t.List!) == "Dogs", "list-menu-item");
	});

	[GtkRuntimeFact]
	public void ItemList_Keyboard_MovesTheSelection_AndTheCurrentDestinationKeepsItsMark() => Run(CreateListShell, async t =>
	{
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = true;
		string? Focused() => t.GtkWindow.GetFocus() is Gtk.ListBoxRow row ? RowTitle(row) : null;
		string? Current() => Rows(t.List!).Where(row => row.HasCssClass("maui-shell-flyout-current")).Select(RowTitle).SingleOrDefault();
		await t.WaitUntil(() => IsShown(t.List) && Focused() == "Cats" && SelectedTitle(t.List!) == "Cats" && Current() == "Cats", "open");

		// Up/Down move the (visible) selection with the focus; the current destination keeps its own mark.
		FakeKeys(t.GtkWindow, XK_Down);
		await t.WaitUntil(() => Focused() == "Dogs" && SelectedTitle(t.List!) == "Dogs", "down");
		Assert.Equal("Cats", Current());
		FakeKeys(t.GtkWindow, XK_Down);
		await t.WaitUntil(() => Focused() == "About" && SelectedTitle(t.List!) == "About", "down-again");
		Assert.Equal("Cats", Current());
		Assert.Equal("Cats", t.Shell.CurrentItem.CurrentItem.Title);
		// The mark is drawn: the current row's start edge differs from a plain row's.
		var rowEdge = (string title) => Enumerable.Range(0, 12).Select(x => Render(t.FlyoutBox!, x,
			(int)(Y(Row(t.List!, title), t.FlyoutBox!) + Row(t.List!, title).GetAllocatedHeight() / 2))).ToArray();
		await t.WaitUntil(() => rowEdge("Help").All(pixel => pixel != null) && !rowEdge("Cats").SequenceEqual(rowEdge("Help")), "mark-drawn");
		t.Output.WriteLine($"start edge: current {string.Join(" ", rowEdge("Cats"))}, plain {string.Join(" ", rowEdge("Help"))}");
		SaveArtifact(t.FlyoutBox!, "shell-flyout-keyboard-selection.png");

		// Closing without activating: on reopening, the selection starts at the current destination again.
		FakeKeys(t.GtkWindow, XK_Escape);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented, "escape");
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.List) && SelectedTitle(t.List!) == "Cats" && Current() == "Cats", "reopened");

		// Enter activates the selected row: Shell navigates there and closes the flyout, and the mark follows.
		FakeKeys(t.GtkWindow, XK_Down);
		FakeKeys(t.GtkWindow, XK_Down);
		await t.WaitUntil(() => SelectedTitle(t.List!) == "About", "down-twice");
		FakeKeys(t.GtkWindow, XK_Return);
		await t.WaitUntil(() => t.Shell.CurrentItem.Title == "About" && !t.Shell.FlyoutIsPresented && Current() == "About", "enter");
	});

	[GtkRuntimeFact]
	public void ItemList_Long_ScrollsInsteadOfGrowingTheWindow() => Run(app =>
	{
		// More rows than fit on the screen (Xvfb's default screen is 640x480; the window asks for 900x600).
		var shell = CreateListShell(app);
		var screenHeight = 1200;
		if (Gdk.Display.GetDefault()?.GetMonitors().GetObject(0) is Gdk.Monitor monitor)
		{
			monitor.GetGeometry(out var geometry);
			screenHeight = geometry.Height;
		}
		for (var i = 1; i <= screenHeight / 20; i++)
			shell.Items.Add(new MenuItem { Text = $"Extra {i}" });
		return shell;
	}, async t =>
	{
		var scroller = () => t.List?.GetAncestor(Gtk.ScrolledWindow.GetGType()) as Gtk.ScrolledWindow;
		var offset = () => scroller()!.GetVadjustment().GetValue();
		var rowCount = t.Shell.Items.Count(item => item is not FlyoutItem || Shell.GetFlyoutItemIsVisible(item)) + 1;
		await t.WaitUntil(() => IsShown(t.List) && Rows(t.List!).Count() == rowCount, "list");
		t.List!.Measure(Gtk.Orientation.Vertical, -1, out var listHeight, out _, out _, out _);
		var windowHeight = () => t.GtkWindow.GetHeight();
		var overList = () => windowHeight() / 2;

		// Locked: the list scrolls inside the flyout; the window doesn't grow to the list's height.
		await t.WaitUntil(() => scroller() is { } s && s.GetVadjustment().GetUpper() > s.GetVadjustment().GetPageSize()
			&& windowHeight() < listHeight && t.FlyoutBox!.GetAllocatedHeight() <= t.Root.GetAllocatedHeight(), "locked");
		t.Output.WriteLine($"list {listHeight}px in a {windowHeight()}px window");
		var lockedWindowHeight = windowHeight();
		FakeButton(t.GtkWindow, 120, overList(), 5);
		await t.WaitUntil(() => offset() > 0, "wheel-scrolls");

		// FlyoutVerticalScrollMode.Disabled: no scrollbar, and neither the wheel nor a touch drag scrolls; Enabled scrolls again.
		t.Shell.FlyoutVerticalScrollMode = ScrollMode.Disabled;
		scroller()!.GetVadjustment().SetValue(0);
		await t.WaitUntil(() => scroller()!.VscrollbarPolicy == Gtk.PolicyType.External && scroller()!.GetVscrollbar()?.GetMapped() != true && offset() == 0, "disabled");
		FakeButton(t.GtkWindow, 120, overList(), 5);
		await t.WaitFrames(10);
		Assert.Equal(0, offset());
		Assert.Equal(lockedWindowHeight, windowHeight());
		// XTest has no touchscreen, so check what GTK uses for a touch drag: with kinetic scrolling off, the scrolled
		// window's touch-only drag gesture gets no events (propagation phase None).
		Assert.False(scroller()!.GetKineticScrolling());
		Assert.Equal(Gtk.PropagationPhase.None, TouchDragGesture(scroller()!).GetPropagationPhase());
		t.Shell.FlyoutVerticalScrollMode = ScrollMode.Enabled;
		// GTK shows the scrollbar (and scrolls) again once it has laid the list out.
		await t.WaitUntil(() => scroller()!.VscrollbarPolicy == Gtk.PolicyType.Automatic && scroller()!.GetVscrollbar()?.GetMapped() == true, "enabled");
		Assert.True(scroller()!.GetKineticScrolling());
		Assert.Equal(Gtk.PropagationPhase.Capture, TouchDragGesture(scroller()!).GetPropagationPhase());
		FakeButton(t.GtkWindow, 120, overList(), 5);
		await t.WaitUntil(() => offset() > 0, "wheel-scrolls-again");

		// Over the page (Flyout): the open flyout fits the window too.
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && t.FlyoutBox!.GetAllocatedHeight() <= t.Root.GetAllocatedHeight()
			&& windowHeight() == lockedWindowHeight && IsShown(scroller()), "overlay");
	});

	[GtkRuntimeFact]
	public void ItemList_RowsFollowTitleAndTextChanges() => Run(CreateListShell, async t =>
	{
		await t.WaitUntil(() => IsShown(t.List) && RowTitles(t.List!).SequenceEqual(["Cats", "Dogs", "About", "Help"]), "list");
		var rows = Rows(t.List!).ToArray();

		// A ShellSection's and a ShellContent's Title and a MenuItem's Text change at runtime (e.g. localisation).
		t.Shell.Items[0].Items[1].Title = "Puppies";
		t.App.About.Title = "Info";
		t.App.Help.Text = "Support";
		await t.WaitUntil(() => RowTitles(t.List!).SequenceEqual(["Cats", "Puppies", "Info", "Support"]), "renamed");
		// Updated in place: same rows, so the selection and focus stay.
		Assert.Equal(rows, Rows(t.List!).ToArray());
		Assert.Equal("Cats", SelectedTitle(t.List!));
	});

	[GtkRuntimeFact]
	public void ItemList_ShowsTheFlyoutBackground() => Run(CreateListShell, async t =>
	{
		await t.WaitUntil(() => IsShown(t.List) && t.List!.GetSelectedRow() != null, "list");

		// The list shows the flyout background, the current row keeps its selection style, and clearing restores the list.
		(byte, byte, byte) red = (200, 30, 30), blue = (30, 30, 200);
		var bottom = () => t.FlyoutBox!.GetAllocatedHeight() - 10;
		var listPixel = () => Render(t.List!, FlyoutWidth / 2, t.List!.GetAllocatedHeight() - 10);
		var selectedRowPixel = () => Render(t.List!, FlyoutWidth - 20, (int)Y(t.List!.GetSelectedRow()!, t.List!) + t.List!.GetSelectedRow()!.GetAllocatedHeight() / 2);
		var listOpaque = () => RenderPixel(t.List!, FlyoutWidth / 2, t.List!.GetAllocatedHeight() - 10) is { A: 255 };
		t.Shell.FlyoutBackgroundColor = null;
		// Rendered on its own, the list only fills this point if it paints its own (themed, opaque) background.
		await t.WaitUntil(listOpaque, "list-unstyled");
		var themedList = listPixel();
		t.Shell.FlyoutBackground = new SolidColorBrush(Color.FromRgb(red.Item1, red.Item2, red.Item3));
		await t.WaitUntil(() => Render(t.FlyoutBox!, FlyoutWidth / 2, bottom()) == red && !listOpaque(), "list-flyout-background");
		t.Output.WriteLine($"themed list {themedList}, selected row {selectedRowPixel()}");
		Assert.NotNull(selectedRowPixel());
		Assert.NotEqual(red, Render(t.FlyoutBox!, FlyoutWidth - 20, (int)Y(t.List!.GetSelectedRow()!, t.FlyoutBox!) + t.List!.GetSelectedRow()!.GetAllocatedHeight() / 2));
		t.Shell.FlyoutBackground = null;
		await t.WaitUntil(() => listPixel() == themedList && listOpaque(), "list-background-cleared");
		t.Shell.FlyoutBackgroundColor = Color.FromRgb(blue.Item1, blue.Item2, blue.Item3);
		await t.WaitUntil(() => Render(t.FlyoutBox!, FlyoutWidth / 2, bottom()) == blue && !listOpaque(), "list-flyout-background-color");
	});

	[GtkRuntimeFact]
	public void FlowDirection_RightToLeft_PutsTheFlyoutOnTheRight() => Run(CreateListShell, async t =>
	{
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && IsShown(t.Page), "list");

		// RightToLeft, set on the Shell or inherited from the window, docks the flyout on the right; live changes apply.
		var dockedRight = () => RightEdge(t.FlyoutBox!, t.Root) == t.Root.GetAllocatedWidth() && IsShown(t.Page)
			&& RightEdge(t.Page!, t.Root) <= X(t.FlyoutBox!, t.Root);
		var dockedLeft = () => X(t.FlyoutBox!, t.Root) == 0 && IsShown(t.Page) && X(t.Page!, t.Root) >= FlyoutWidth;
		t.Shell.FlowDirection = FlowDirection.RightToLeft;
		await t.WaitUntil(dockedRight, "rtl-locked");
		t.Shell.FlowDirection = FlowDirection.MatchParent;
		t.Window.FlowDirection = FlowDirection.LeftToRight;
		await t.WaitUntil(dockedLeft, "ltr-inherited");
		t.Window.FlowDirection = FlowDirection.RightToLeft;
		await t.WaitUntil(dockedRight, "rtl-inherited");

		// The overlay flyout opens at the right edge, and follows a live change back to LeftToRight.
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && RightEdge(t.FlyoutBox!, t.Root) == t.Root.GetAllocatedWidth()
			&& t.FlyoutBox!.GetAllocatedWidth() == FlyoutWidth, "open-rtl");
		t.Window.FlowDirection = FlowDirection.LeftToRight;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && X(t.FlyoutBox!, t.Root) == 0, "open-ltr");
	});

	[GtkRuntimeFact]
	public void OpenFlyout_KeepsTheKeyboard_AndEscapeClosesIt() => Run(CreateListShell, async t =>
	{
		// Keyboard: the open flyout takes the focus and keeps keys (Tab, typing, back) from the page behind it;
		// Escape closes it before the page sees it, and the focus goes back to the page.
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		var entry = new Entry();
		await t.WaitUntil(() => IsShown(t.Page), "page");
		await t.Shell.Navigation.PushAsync(new ContentPage { Content = entry });
		var entryWidget = () => (Gtk.Widget?)entry.Handler?.PlatformView;
		await t.WaitUntil(() => IsShown(entryWidget()) && IsShown(t.Page), "detail-pushed");
		var pageKeys = 0;
		var pageKeyController = Gtk.EventControllerKey.New();
		pageKeyController.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		pageKeyController.OnKeyPressed += (_, _) => { pageKeys++; return false; };
		t.Page!.AddController(pageKeyController);
		entryWidget()!.GrabFocus();
		await t.WaitUntil(() => t.FocusIn(entryWidget()), "page-focused");

		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && t.FocusIn(t.FlyoutBox), "flyout-focused");
		for (var i = 0; i < 12; i++)
		{
			t.GtkWindow.ChildFocus(Gtk.DirectionType.TabForward);
			Assert.False(t.FocusIn(t.Page), "Tab moved the focus to the page behind the open flyout.");
		}
		FakeKeys(t.GtkWindow, XK_x);
		FakeKeys(t.GtkWindow, XK_Alt_L, XK_Left);
		// The mouse back button (X1), over the dimmed page; a window-level probe sees it arrive.
		var backPresses = 0;
		var backProbe = Gtk.GestureClick.New();
		backProbe.SetButton(8);
		backProbe.SetPropagationPhase(Gtk.PropagationPhase.Capture);
		backProbe.OnPressed += (_, _) => backPresses++;
		t.GtkWindow.AddController(backProbe);
		FakeButton(t.GtkWindow, 600, 300, 8);
		await t.WaitUntil(() => backPresses == 1, "back-pressed");
		Assert.Equal(2, t.Shell.Navigation.NavigationStack.Count);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented, "back-button-closed-flyout");
		Assert.Equal(2, t.Shell.Navigation.NavigationStack.Count);
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && t.FocusIn(t.FlyoutBox), "flyout-reopened");
		FakeKeys(t.GtkWindow, XK_Escape);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented && !IsShown(t.FlyoutBox) && t.FocusIn(entryWidget()), "escape-closed");
		Assert.Equal(0, pageKeys);
		Assert.True(string.IsNullOrEmpty(entry.Text), $"Typing reached the page behind the open flyout: '{entry.Text}'.");
		Assert.Equal(2, t.Shell.Navigation.NavigationStack.Count);

		// With the flyout closed, keys go to the page again.
		FakeKeys(t.GtkWindow, XK_Escape);
		await t.WaitUntil(() => pageKeys == 1, "escape-to-page");

		// The focus stays in the open flyout when its content is replaced or removed, so Escape still closes it.
		var flyoutEntry = new Entry();
		t.Shell.FlyoutContent = new ContentView { Content = flyoutEntry };
		t.Shell.FlyoutIsPresented = true;
		var flyoutEntryWidget = () => (Gtk.Widget?)flyoutEntry.Handler?.PlatformView;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && t.FocusIn(flyoutEntryWidget()), "content-entry-focused");
		t.Shell.FlyoutContent = new Label { Text = "Nothing to focus" };
		await t.WaitUntil(() => t.FocusIn(t.FlyoutBox), "content-replaced-focus");
		t.Shell.FlyoutContent = null;
		await t.WaitUntil(() => IsShown(t.List) && t.FocusIn(t.List), "content-removed-focus");
		FakeKeys(t.GtkWindow, XK_Escape);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented && !IsShown(t.FlyoutBox) && t.FocusIn(entryWidget()), "content-changed-escape");
	});

	[GtkRuntimeFact]
	public void DisabledShellItems_AreInsensitiveAndNotActivated() => Run(CreateListShell, async t =>
	{
		var animals = t.Shell.Items[0];
		var dogs = animals.Items[1];
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && IsShown(t.List) && Row(t.List!, "Dogs").GetSensitive(), "open");

		// A disabled ShellSection: its row is insensitive and activating it neither navigates nor closes the flyout.
		dogs.IsEnabled = false;
		await t.WaitUntil(() => !Row(t.List!, "Dogs").GetSensitive() && Row(t.List!, "Cats").GetSensitive(), "section-disabled");
		EmitRowActivated(t.List!, Row(t.List!, "Dogs"));
		await t.WaitUntil(() => true, "section-activated");
		Assert.Equal("Cats", t.Shell.CurrentItem.CurrentItem.Title);
		Assert.True(t.Shell.FlyoutIsPresented, "Activating a disabled ShellSection closed the flyout.");
		dogs.IsEnabled = true;

		// A disabled ShellItem disables the rows of its sections; Shell ignores them, and the flyout stays open.
		animals.IsEnabled = false;
		await t.WaitUntil(() => !Row(t.List!, "Cats").GetSensitive() && !Row(t.List!, "Dogs").GetSensitive() && Row(t.List!, "About").GetSensitive(), "item-disabled");
		EmitRowActivated(t.List!, Row(t.List!, "Dogs"));
		await t.WaitUntil(() => true, "item-activated");
		Assert.Equal("Cats", t.Shell.CurrentItem.CurrentItem.Title);
		Assert.True(t.Shell.FlyoutIsPresented, "Activating an item of a disabled ShellItem closed the flyout.");

		// Enabled again (live): the row navigates and closes the flyout.
		animals.IsEnabled = true;
		await t.WaitUntil(() => Row(t.List!, "Dogs").GetSensitive(), "item-enabled");
		EmitRowActivated(t.List!, Row(t.List!, "Dogs"));
		await t.WaitUntil(() => t.Shell.CurrentItem.CurrentItem.Title == "Dogs" && !t.Shell.FlyoutIsPresented, "dogs");
	});

	[GtkRuntimeFact]
	public void DisabledCurrentDestination_KeepsItsMark_AndTheKeyboardStillEntersTheList() => Run(CreateListShell, async t =>
	{
		string? Focused() => t.GtkWindow.GetFocus() is Gtk.ListBoxRow row ? RowTitle(row) : null;
		string? Current() => Rows(t.List!).Where(row => row.HasCssClass("maui-shell-flyout-current")).Select(RowTitle).SingleOrDefault();
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		await t.WaitUntil(() => t.Toggle is { } toggle && toggle.GetMapped(), "closed");

		// The current destination (Cats) is disabled: it keeps its mark, isn't selected, and the focus lands on an enabled row.
		t.Shell.Items[0].Items[0].IsEnabled = false;
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.List) && !Row(t.List!, "Cats").GetSensitive() && Current() == "Cats"
			&& Focused() == "Dogs" && SelectedTitle(t.List!) == "Dogs", "open");
		FakeKeys(t.GtkWindow, XK_Down);
		await t.WaitUntil(() => Focused() == "About" && SelectedTitle(t.List!) == "About", "down");
		FakeKeys(t.GtkWindow, XK_Return);
		await t.WaitUntil(() => t.Shell.CurrentItem.Title == "About" && !t.Shell.FlyoutIsPresented && Current() == "About", "enter");
	});

	[GtkRuntimeFact]
	public void FocusedRow_DisabledWhileOpen_FocusStaysInTheFlyout() => Run(CreateListShell, async t =>
	{
		string? Focused() => t.GtkWindow.GetFocus() is Gtk.ListBoxRow row ? RowTitle(row) : null;
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.List) && Focused() == "Cats", "open");

		// Disabling the focused row moves the focus to the row selected instead, so the keyboard (Escape) still works.
		t.Shell.Items[0].Items[0].IsEnabled = false;
		await t.WaitUntil(() => !Row(t.List!, "Cats").GetSensitive() && SelectedTitle(t.List!) == "Dogs", "disabled");
		await t.WaitUntil(() => Focused() == "Dogs", "refocused");
		FakeKeys(t.GtkWindow, XK_Escape);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented && !IsShown(t.FlyoutBox), "escape");
	});

	[GtkRuntimeFact]
	public void AllRowsDisabled_ThenOneEnabled_TheKeyboardReachesIt() => Run(CreateListShell, async t =>
	{
		string? Focused() => t.GtkWindow.GetFocus() is Gtk.ListBoxRow row ? RowTitle(row) : null;
		var animals = t.Shell.Items[0];
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		animals.IsEnabled = false;
		t.App.About.IsEnabled = false;
		t.App.Help.IsEnabled = false;

		// No row can take the focus: it falls back to something in the flyout that isn't a row.
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.List) && Rows(t.List!).All(row => !row.GetSensitive()) && t.FocusIn(t.FlyoutBox), "all-disabled");
		t.Output.WriteLine($"fallback focus: {t.GtkWindow.GetFocus()?.GetType().Name}");

		// Enabling rows while it's open moves the focus to the selected row, and the keyboard moves on from there.
		animals.IsEnabled = true;
		await t.WaitUntil(() => Focused() == "Cats" && SelectedTitle(t.List!) == "Cats", "enabled");
		FakeKeys(t.GtkWindow, XK_Down);
		await t.WaitUntil(() => Focused() == "Dogs", "down");
		FakeKeys(t.GtkWindow, XK_Escape);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented, "escape");
	});

	[GtkRuntimeFact]
	public void ItemList_RebuiltWhileOpen_FocusIsOnTheSelectedRow() => Run(CreateListShell, async t =>
	{
		string? Focused() => t.GtkWindow.GetFocus() is Gtk.ListBoxRow row ? RowTitle(row) : null;
		var app = t.App;
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		await t.WaitUntil(() => IsShown(t.Page), "page");
		await t.Shell.GoToAsync("//animals/dogs");
		await t.WaitUntil(() => t.Shell.CurrentItem.CurrentItem.Title == "Dogs" && SelectedTitle(t.List!) == "Dogs", "navigated");
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.List) && Focused() == "Dogs" && SelectedTitle(t.List!) == "Dogs", "open");

		// Hiding an unrelated row rebuilds the list: the focus goes to the selected (current) row, and Enter activates it.
		Shell.SetFlyoutItemIsVisible(app.About, false);
		await t.WaitUntil(() => RowTitles(t.List!).SequenceEqual(["Cats", "Dogs", "Help"]), "rebuilt");
		await t.WaitUntil(() => Focused() == "Dogs" && SelectedTitle(t.List!) == "Dogs", "focused");
		FakeKeys(t.GtkWindow, XK_Return);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented, "enter");
		Assert.Equal("Dogs", t.Shell.CurrentItem.CurrentItem.Title);
	});

	[GtkRuntimeFact]
	public void FlyoutIsPresented_BindingSurvivesEveryDismissal() => Run(CreateListShell, async t =>
	{
		// FlyoutIsPresented bound OneWay: opening and closing from the flyout itself must not clear the binding.
		var model = new FlyoutModel();
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.BindingContext = model;
		t.Shell.SetBinding(Shell.FlyoutIsPresentedProperty, nameof(FlyoutModel.IsOpen), BindingMode.OneWay);
		await t.WaitUntil(() => t.Toggle is { } toggle && toggle.GetMapped() && !IsShown(t.FlyoutBox), "closed");

		async Task ModelOpensAndClosesIt(string phase)
		{
			model.IsOpen = true;
			await t.WaitUntil(() => t.Shell.FlyoutIsPresented && IsShown(t.FlyoutBox), $"{phase}-model-open");
			model.IsOpen = false;
			await t.WaitUntil(() => !t.Shell.FlyoutIsPresented && !IsShown(t.FlyoutBox), $"{phase}-model-closed");
		}

		// The menu button opens and closes it.
		EmitClicked(t.Toggle!);
		await t.WaitUntil(() => t.Shell.FlyoutIsPresented && IsShown(t.FlyoutBox), "toggle-open");
		EmitClicked(t.Toggle!);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented, "toggle-closed");
		await ModelOpensAndClosesIt("toggle");

		// Escape.
		model.IsOpen = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && t.FocusIn(t.FlyoutBox), "escape-open");
		FakeKeys(t.GtkWindow, XK_Escape);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented, "escape-closed");
		model.IsOpen = false;
		await ModelOpensAndClosesIt("escape");

		// A click on the dimmed page.
		model.IsOpen = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox), "scrim-open");
		FakeButton(t.GtkWindow, 600, 300, 1);
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented, "scrim-closed");
		model.IsOpen = false;
		await ModelOpensAndClosesIt("scrim");

		// A menu item.
		model.IsOpen = true;
		await t.WaitUntil(() => IsShown(t.List), "menu-open");
		EmitRowActivated(t.List!, Row(t.List!, "Help"));
		await t.WaitUntil(() => !t.Shell.FlyoutIsPresented && t.App.HelpCommandRuns == 1, "menu-closed");
		model.IsOpen = false;
		await ModelOpensAndClosesIt("menu");
	});

	sealed class FlyoutModel : System.ComponentModel.INotifyPropertyChanged
	{
		bool _isOpen;

		public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

		public bool IsOpen
		{
			get => _isOpen;
			set
			{
				if (_isOpen == value) return;
				_isOpen = value;
				PropertyChanged?.Invoke(this, new(nameof(IsOpen)));
			}
		}
	}

	[GtkRuntimeFact]
	public void DisabledMenuItem_IsNotActivated() => Run(CreateListShell, async t =>
	{
		var app = (TestApplication)t.App;
		var help = app.Help;
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;

		// A disabled MenuItem's row is insensitive and its activation is ignored (no Clicked); it follows IsEnabled live.
		var helpClickedEvents = 0;
		help.Clicked += (_, _) => helpClickedEvents++;
		help.IsEnabled = false;
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.FlyoutBox) && IsShown(t.List) && !Row(t.List!, "Help").GetSensitive(), "menu-item-disabled");
		EmitRowActivated(t.List!, Row(t.List!, "Help"));
		Assert.Equal(0, helpClickedEvents);
		Assert.Equal(0, app.HelpCommandRuns);
		Assert.True(t.Shell.FlyoutIsPresented, "Activating a disabled menu item closed the flyout.");
		help.IsEnabled = true;
		await t.WaitUntil(() => Row(t.List!, "Help").GetSensitive(), "menu-item-enabled");
		EmitRowActivated(t.List!, Row(t.List!, "Help"));
		await t.WaitUntil(() => helpClickedEvents == 1 && app.HelpCommandRuns == 1 && !t.Shell.FlyoutIsPresented, "menu-item-activated");
		// Exactly once: the command and Clicked don't run again after the activation settles.
		await t.WaitFrames(10);
		Assert.Equal(1, helpClickedEvents);
		Assert.Equal(1, app.HelpCommandRuns);

		// Disabled again (live while closed): still blocked.
		help.IsEnabled = false;
		t.Shell.FlyoutIsPresented = true;
		await t.WaitUntil(() => IsShown(t.List) && !Row(t.List!, "Help").GetSensitive(), "menu-item-disabled-again");
		EmitRowActivated(t.List!, Row(t.List!, "Help"));
		await t.WaitFrames(10);
		Assert.Equal(1, helpClickedEvents);
		Assert.Equal(1, app.HelpCommandRuns);
		Assert.True(t.Shell.FlyoutIsPresented, "Activating a disabled menu item closed the flyout.");
	});

	[GtkRuntimeFact]
	public void FlyoutIcon_ReplacesTheMenuButtonIcon() => Run(CreateListShell, async t =>
	{
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		var image = () => t.Toggle?.GetChild() as Gtk.Image;
		await t.WaitUntil(() => t.Toggle is { } toggle && toggle.GetMapped() && image()?.GetIconName() == "open-menu-symbolic", "default-icon");

		// A 4x4 red PNG as Shell.FlyoutIcon replaces the theme's menu icon; clearing it brings that back.
		var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAIAAAAmkwkpAAAAEElEQVR4nGM4IScHRwzEcQCxYxBBO0tjggAAAABJRU5ErkJggg==");
		t.Shell.FlyoutIcon = ImageSource.FromStream(() => new MemoryStream(png));
		await t.WaitUntil(() => image()?.GetStorageType() == Gtk.ImageType.Paintable && image()!.GetPaintable()?.GetIntrinsicWidth() == 4, "flyout-icon");
		t.Shell.FlyoutIcon = null;
		await t.WaitUntil(() => image()?.GetIconName() == "open-menu-symbolic", "icon-cleared");
	});

	[GtkRuntimeFact]
	public void DisconnectedHandler_IgnoresTheMenuButton() => Run(CreateListShell, async t =>
	{
		t.Shell.FlyoutBehavior = FlyoutBehavior.Flyout;
		t.Shell.FlyoutIsPresented = false;
		await t.WaitUntil(() => t.Toggle is { } toggle && toggle.GetMapped(), "toggle-before-disconnect");
		var disconnectedToggle = t.Toggle!;
		((IElementHandler)t.Shell.Handler!).DisconnectHandler();
		EmitClicked(disconnectedToggle);
		Assert.False(t.Shell.FlyoutIsPresented, "The menu button of a disconnected handler still toggles the flyout.");
	});

	void Run(Func<TestApplication, Shell> createShell, Func<Scenario, Task> scenario)
	{
		var host = new FlyoutTestHost(output, createShell, scenario);
		host.Run([]);
		if (host.Failure != null)
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(host.Failure).Throw();
		Assert.True(host.Completed);
	}

	/// <summary>The running scenario: its window and Shell, and lookups of the native widgets it checks.</summary>
	sealed class Scenario(ITestOutputHelper output, TestApplication app, Window window)
	{
		public ITestOutputHelper Output => output;
		public TestApplication App => app;
		public Window Window => window;
		public Gtk.Window GtkWindow => (Gtk.Window)window.Handler!.PlatformView!;
		public Shell Shell => (Shell)window.Page!;
		public ContentView Sidebar => app.Sidebar;
		public BoxView Header => app.Header;
		public Label Footer => app.Footer;
		public Gtk.Widget Root => (Gtk.Widget)Shell.Handler!.PlatformView!;
		public Gtk.Widget? Page => (Gtk.Widget?)Shell.CurrentPage?.Handler?.PlatformView;
		public Gtk.Widget? FlyoutBox => Find(Root, w => w.HasCssClass("maui-shell-flyout"));
		public Gtk.ListBox? List => FlyoutBox is { } box ? (Gtk.ListBox?)Find(box, w => w is Gtk.ListBox l && l.HasCssClass("navigation-sidebar")) : null;
		public Gtk.Button? Toggle => (Gtk.Button?)Find(Root, w => w is Gtk.Button && w.GetTooltipText() == "Open navigation");

		// The widget reported when a wait times out.
		public Func<Gtk.Widget?> Flyout { get; set; } = () => null;

		public bool FocusIn(Gtk.Widget? ancestor) => FocusWithin(window, ancestor);

		public async Task WaitUntil(Func<bool> condition, string phase)
		{
			var deadline = DateTime.UtcNow.AddSeconds(5);
			while (!condition())
			{
				if (DateTime.UtcNow > deadline)
					Assert.Fail($"Timed out at {phase}: {Describe()}");
				var frame = new TaskCompletionSource();
				GLib.Functions.TimeoutAdd(0, 16, () => { frame.SetResult(); return false; });
				await frame.Task;
			}
			output.WriteLine($"{phase}: {Describe()}");
		}

		public async Task WaitFrames(int frames)
		{
			for (var i = 0; i < frames; i++)
			{
				var frame = new TaskCompletionSource();
				GLib.Functions.TimeoutAdd(0, 16, () => { frame.SetResult(); return false; });
				await frame.Task;
			}
		}

		string Describe() => $"flyout {Describe(Flyout() ?? FlyoutBox)}, page {Describe(Page)}";

		string Describe(Gtk.Widget? widget) => widget == null ? "none"
			: $"mapped={widget.GetMapped()} at {X(widget, Root)},{Y(widget, Root)} size={widget.GetAllocatedWidth()}x{widget.GetAllocatedHeight()}";
	}

	sealed class FlyoutTestHost(ITestOutputHelper output, Func<TestApplication, Shell> createShell, Func<Scenario, Task> scenario) : GtkMauiApplication
	{
		static int s_runs;
		readonly int _run = Interlocked.Increment(ref s_runs);

		public Exception? Failure { get; private set; }
		public bool Completed { get; private set; }
		protected override string ApplicationId => $"com.maui.tests.shellflyout.p{Environment.ProcessId}.r{_run}";
		protected override bool CreateDesktopEntry => false;
		protected override MauiApp CreateMauiApp()
		{
			TestApplication.CreateShell = createShell;
			return MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<TestApplication>().Build();
		}

		protected override void OnStarted()
		{
			GLib.Functions.IdleAdd(0, () =>
			{
				RunScenario();
				return false;
			});
		}

		async void RunScenario()
		{
			var previousContext = SynchronizationContext.Current;
			SynchronizationContext.SetSynchronizationContext(new GtkTestSynchronizationContext());
			var app = (TestApplication)Application;
			var window = app.Windows[0];
			try
			{
				await scenario(new Scenario(output, app, window));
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
	}

	// Like an app that shows its own sidebar: one item with tabs, the sidebar in FlyoutContent.
	static Shell CreateSidebarShell(TestApplication app)
	{
		var item = new FlyoutItem { Route = "main", FlyoutDisplayOptions = FlyoutDisplayOptions.AsSingleItem };
		foreach (var title in new[] { "Home", "Settings" })
			item.Items.Add(CreateTab(title));
		var shell = new Shell
		{
			FlyoutBehavior = FlyoutBehavior.Locked,
			FlyoutIsPresented = true,
			FlyoutWidth = FlyoutWidth,
			FlyoutBackground = new SolidColorBrush(Color.FromRgb(200, 30, 30)),
			FlyoutHeader = app.Header,
			FlyoutContent = app.Sidebar,
			FlyoutFooter = app.Footer,
		};
		shell.Items.Add(item);
		return shell;
	}

	// Shell's own item list: an AsMultipleItems item with two tabs, a ShellContent, a hidden item and a MenuItem.
	static Shell CreateListShell(TestApplication app)
	{
		var animals = new FlyoutItem { Title = "Animals", Route = "animals", FlyoutDisplayOptions = FlyoutDisplayOptions.AsMultipleItems };
		animals.Items.Add(CreateTab("Cats"));
		animals.Items.Add(CreateTab("Dogs"));
		var hidden = new FlyoutItem { Title = "Hidden", Route = "hidden" };
		hidden.Items.Add(CreateTab("Secret"));
		Shell.SetFlyoutItemIsVisible(hidden, false);

		var shell = new Shell { FlyoutBehavior = FlyoutBehavior.Locked, FlyoutWidth = FlyoutWidth };
		shell.Items.Add(animals);
		shell.Items.Add(app.About);
		shell.Items.Add(hidden);
		shell.Items.Add(app.Help);
		return shell;
	}

	static Tab CreateTab(string title)
	{
		var tab = new Tab { Title = title, Route = title.ToLowerInvariant() };
		tab.Items.Add(new ShellContent { Content = new ContentPage { Content = new Label { Text = title } } });
		return tab;
	}

	static Gtk.GestureDrag TouchDragGesture(Gtk.ScrolledWindow scroller)
	{
		var controllers = scroller.ObserveControllers();
		for (uint i = 0; i < controllers.GetNItems(); i++)
		{
			if (controllers.GetObject(i) is Gtk.GestureDrag drag && drag.GetTouchOnly())
				return drag;
		}
		throw new InvalidOperationException("The scrolled window has no touch drag gesture.");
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

	static void SaveArtifact(Gtk.Widget widget, string fileName)
	{
		var artifacts = Environment.GetEnvironmentVariable("GTK_TEST_ARTIFACTS");
		if (string.IsNullOrEmpty(artifacts) || RenderTexture(widget) is not { } texture)
			return;
		Directory.CreateDirectory(artifacts);
		using (texture)
			Assert.True(texture.SaveToPng(Path.Combine(artifacts, fileName)));
	}

	static Gdk.Texture? RenderTexture(Gtk.Widget widget)
	{
		int width = widget.GetAllocatedWidth(), height = widget.GetAllocatedHeight();
		var renderer = widget.GetNative()?.GetRenderer();
		if (width <= 0 || height <= 0 || renderer == null)
			return null;
		using var paintable = Gtk.WidgetPaintable.New(widget);
		using var snapshot = Gtk.Snapshot.New();
		paintable.Snapshot(snapshot, width, height);
		var node = snapshot.ToNode();
		if (node == null)
			return null;
		var bounds = Graphene.Rect.Alloc();
		bounds.Init(0, 0, width, height);
		return renderer.RenderTexture(node, bounds);
	}

	static (byte R, byte G, byte B)? Render(Gtk.Widget widget, int x, int y) =>
		RenderPixel(widget, x, y) is { } pixel ? (pixel.R, pixel.G, pixel.B) : null;

	static (byte R, byte G, byte B, byte A)? RenderPixel(Gtk.Widget widget, int x, int y)
	{
		int width = widget.GetAllocatedWidth(), height = widget.GetAllocatedHeight();
		if (x >= width || y >= height)
			return null;
		using var texture = RenderTexture(widget);
		if (texture == null)
			return null;
		var pixels = new byte[width * height * 4];
		gdk_texture_download(texture.Handle.DangerousGetHandle(), pixels, (nuint)(width * 4));
		var offset = (y * width + x) * 4;
		return (pixels[offset + 2], pixels[offset + 1], pixels[offset], pixels[offset + 3]);
	}

	const uint XK_x = 0x78, XK_Escape = 0xff1b, XK_Left = 0xff51, XK_Alt_L = 0xffe9, XK_Down = 0xff54, XK_Return = 0xff0d;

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

	/// <summary>Moves the pointer to the window point and clicks the button through XTest, like real input.</summary>
	static void FakeButton(Gtk.Window window, int x, int y, uint button)
	{
		var gdkDisplay = Gdk.Display.GetDefault()!;
		Assert.True(gdkDisplay.GetName().StartsWith(':'), "Pointer input needs the X11 backend (GDK_BACKEND=x11).");
		var display = gdk_x11_display_get_xdisplay(gdkDisplay.Handle.DangerousGetHandle());
		var xid = gdk_x11_surface_get_xid(window.GetNative()!.GetSurface()!.Handle.DangerousGetHandle());
		XWarpPointer(display, 0, xid, 0, 0, 0, 0, x, y);
		XTestFakeButtonEvent(display, button, true, 0);
		XTestFakeButtonEvent(display, button, false, 0);
		XFlush(display);
	}

	[DllImport("libX11.so.6")]
	static extern int XWarpPointer(IntPtr display, nuint source, nuint destination, int sourceX, int sourceY, uint sourceWidth, uint sourceHeight, int destinationX, int destinationY);

	[DllImport("libXtst.so.6")]
	static extern int XTestFakeButtonEvent(IntPtr display, uint button, [MarshalAs(UnmanagedType.Bool)] bool isPress, nuint delay);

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
		public bool HandlerCreated { get; private set; }
		public Gtk.Widget? PlatformView { get; private set; }

		protected override void OnHandlerChanged()
		{
			base.OnHandlerChanged();
			if (Handler != null && !HandlerCreated)
			{
				HandlerCreated = true;
				PlatformView = (Gtk.Widget?)Handler.PlatformView;
				replace();
			}
		}
	}

	public sealed class TestApplication : Application
	{
		internal static Func<TestApplication, Shell> CreateShell = CreateSidebarShell;

		// No background of its own, so the flyout background shows through it.
		public ContentView Sidebar { get; } = new() { Content = new Label { Text = "Sidebar" } };
		public BoxView Header { get; } = new() { HeightRequest = HeaderHeight, Color = Colors.SteelBlue };
		public Label Footer { get; } = new() { Text = "Footer" };
		public ShellContent About { get; } = new() { Title = "About", Route = "about", Content = new ContentPage { Content = new Label { Text = "About" } } };
		public MenuItem Help { get; }
		public int HelpCommandRuns { get; private set; }

		public TestApplication() => Help = new MenuItem { Text = "Help", Command = new Command(() => HelpCommandRuns++) };

		protected override Window CreateWindow(IActivationState? activationState) =>
			new Window(CreateShell(this)) { Width = 900, Height = 600 };
	}
}
