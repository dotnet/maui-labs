using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class MenuBarRuntimeTests(ITestOutputHelper output)
{
	[GtkRuntimeFact]
	public void WindowClose_CancelsPendingMenuUpdates()
	{
		var host = new ClosingHost();
		host.Run([]);
		Assert.Null(host.Failure);
		Assert.True(host.Completed);
		output.WriteLine("Passed native close-request cleanup with queued and subsequent menu changes.");
	}

	[GtkRuntimeFact]
	public async Task MenuOwnership_TransfersBetweenWindowsAndDisconnectsWithHandler()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var page = new ContentPage();
		var item = new MenuFlyoutItem { Text = "Original" };
		var menu = new MenuBarItem { Text = "First window" };
		menu.Add(item);
		page.MenuBarItems.Add(menu);
		var navigation = new NavigationPage(page);
		var mauiWindow = new Window(navigation);
		var handler = mauiWindow.ToHandler(context);
		var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
		var root = Assert.IsType<WindowRootViewContainer>(window.GetChild(), exactMatch: false);
		using var otherWindow = Gtk.Window.New();
		using var otherRoot = WindowRootViewContainer.NewWithProperties([]);
		otherWindow.SetChild(otherRoot);
		try
		{
			Assert.IsType<Gtk.PopoverMenuBar>(root.GetFirstChild());
			await navigation.PushAsync(new ContentPage(), false);
			Drain();
			Assert.DoesNotContain(Descendants(root), widget => widget is Gtk.PopoverMenuBar);
			item.Text = "Hidden page";
			Drain();
			Assert.DoesNotContain(Descendants(root), widget => widget is Gtk.PopoverMenuBar);
			await navigation.PopAsync(false);
			Drain();
			Assert.IsType<Gtk.PopoverMenuBar>(root.GetFirstChild());
			item.Text = "Pending transfer";
			GtkMenuBarManager.ApplyToWindow(otherWindow, page);
			Drain();
			Assert.DoesNotContain(Descendants(root), widget => widget is Gtk.PopoverMenuBar);
			Assert.Contains("Pending transfer", Labels(otherRoot));
			item.Text = "Transferred";
			Drain();
			Assert.DoesNotContain(Descendants(root), widget => widget is Gtk.PopoverMenuBar);
			Assert.Contains("Transferred", Labels(otherRoot));

			GtkMenuBarManager.ApplyToWindow(window, page);
			item.Text = "Pending disconnect";
			handler.DisconnectHandler();
			Drain();
			Assert.DoesNotContain(Descendants(root), widget => widget is Gtk.PopoverMenuBar);
			item.Text = "After disconnect";
			Drain();
			Assert.DoesNotContain(Descendants(root), widget => widget is Gtk.PopoverMenuBar);
			output.WriteLine("Passed NavigationPage startup menu, cross-window transfer, queued refresh cancellation, and WindowHandler disconnect.");
		}
		finally
		{
			GtkMenuBarManager.ApplyToWindow(otherWindow, null);
			handler.DisconnectHandler();
			window.Destroy();
			otherWindow.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void ContainerPages_KeepTheVisibleNavigationPagesMenu()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		foreach (bool flyout in new[] { true, false })
		{
			var page = new ContentPage { Title = "Detail" };
			var menu = new MenuBarItem { Text = "Visible menu" };
			menu.Add(new MenuFlyoutItem { Text = "Visible item" });
			page.MenuBarItems.Add(menu);
			Page container = flyout
				? new FlyoutPage { Flyout = new ContentPage { Title = "Flyout" }, Detail = new NavigationPage(page) }
				: new TabbedPage { Children = { new NavigationPage(page) } };
			var handler = new Window(container).ToHandler(context);
			var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
			try
			{
				Assert.Contains("Visible item", Labels(window));
			}
			finally
			{
				handler.DisconnectHandler();
				window.Destroy();
			}
		}

		var containerMenu = new MenuBarItem { Text = "Container menu" };
		containerMenu.Add(new MenuFlyoutItem { Text = "Container item" });
		var ownMenu = new NavigationPage(new ContentPage());
		ownMenu.MenuBarItems.Add(containerMenu);
		var ownHandler = new Window(ownMenu).ToHandler(context);
		var ownWindow = Assert.IsType<Gtk.Window>(ownHandler.PlatformView, exactMatch: false);
		try
		{
			Drain();
			Assert.Contains("Container item", Labels(ownWindow));
		}
		finally
		{
			ownHandler.DisconnectHandler();
			ownWindow.Destroy();
		}
		output.WriteLine("Passed FlyoutPage and TabbedPage wrapping a NavigationPage at startup, and a container's own menu.");
	}

	[GtkRuntimeFact]
	public async Task ContainerPages_FollowTabAndDetailChangesAndIgnoreHiddenNavigation()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var menuCommands = 0;
		var first = new NavigationPage(MenuPage("Tab A item")) { Title = "A" };
		var second = new NavigationPage(MenuPage("Tab B item")) { Title = "B" };
		var tabs = new TabbedPage { Children = { first, second } };
		var handler = new Window(tabs).ToHandler(context);
		var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
		try
		{
			Drain();
			Assert.Contains("Tab A item", MenuLabels(window));
			await second.PushAsync(MenuPage("Hidden push item"), false);
			Drain();
			var labels = MenuLabels(window).ToArray();
			output.WriteLine($"after hidden-tab push: {string.Join(" | ", labels)}");
			Assert.Contains("Tab A item", labels);
			Assert.DoesNotContain("Hidden push item", labels);
			tabs.CurrentPage = second;
			Drain();
			labels = MenuLabels(window).ToArray();
			output.WriteLine($"after tab switch: {string.Join(" | ", labels)}");
			Assert.Contains("Hidden push item", labels);
			Assert.DoesNotContain("Tab A item", labels);
			Assert.True(gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item0", IntPtr.Zero));
			output.WriteLine($"after tab switch activation: commands={menuCommands}");
			Assert.Equal(1, menuCommands);
			await second.PopAsync(false);
			Drain();
			Assert.Contains("Tab B item", MenuLabels(window));
			tabs.CurrentPage = first;
			Drain();
			Assert.Contains("Tab A item", MenuLabels(window));
			Assert.DoesNotContain("Tab B item", MenuLabels(window));
			var own = new MenuBarItem { Text = "Tabs" };
			own.Add(new MenuFlyoutItem { Text = "Tabs item" });
			tabs.MenuBarItems.Add(own);
			Drain();
			labels = MenuLabels(window).ToArray();
			output.WriteLine($"after container gains menu: {string.Join(" | ", labels)}");
			Assert.Contains("Tabs item", labels);
			tabs.MenuBarItems.Clear();
			Drain();
			labels = MenuLabels(window).ToArray();
			output.WriteLine($"after container clears menu: {string.Join(" | ", labels)}");
			Assert.Contains("Tab A item", labels);
			Assert.DoesNotContain("Tabs item", labels);
			await first.PushAsync(MenuPage("Visible push item"), false);
			Drain();
			labels = MenuLabels(window).ToArray();
			output.WriteLine($"after visible-tab push: {string.Join(" | ", labels)}");
			Assert.Contains("Visible push item", labels);
			Assert.DoesNotContain("Tab A item", labels);
		}
		finally
		{
			handler.DisconnectHandler();
			window.Destroy();
		}

		var flyout = new FlyoutPage { Flyout = new ContentPage { Title = "Flyout" }, Detail = new NavigationPage(MenuPage("Detail one item")) };
		var flyoutHandler = new Window(flyout).ToHandler(context);
		var flyoutWindow = Assert.IsType<Gtk.Window>(flyoutHandler.PlatformView, exactMatch: false);
		try
		{
			Drain();
			Assert.Contains("Detail one item", MenuLabels(flyoutWindow));
			var oldDetail = (NavigationPage)flyout.Detail;
			flyout.Detail = new NavigationPage(MenuPage("Detail two item"));
			Drain();
			var labels = MenuLabels(flyoutWindow).ToArray();
			output.WriteLine($"after detail swap: {string.Join(" | ", labels)}");
			Assert.Contains("Detail two item", labels);
			Assert.DoesNotContain("Detail one item", labels);
			await oldDetail.PushAsync(MenuPage("Detached push item"), false);
			Drain();
			labels = MenuLabels(flyoutWindow).ToArray();
			output.WriteLine($"after push on detached detail: {string.Join(" | ", labels)}");
			Assert.Contains("Detail two item", labels);
			Assert.DoesNotContain("Detached push item", labels);
		}
		finally
		{
			flyoutHandler.DisconnectHandler();
			flyoutWindow.Destroy();
		}
		output.WriteLine("Passed TabbedPage switch, hidden-tab push/pop, and FlyoutPage detail swap.");

		ContentPage MenuPage(string itemText)
		{
			var page = new ContentPage { Title = "Page" };
			var menu = new MenuBarItem { Text = "Menu" };
			menu.Add(new MenuFlyoutItem { Text = itemText, Command = new Command(() => menuCommands++) });
			page.MenuBarItems.Add(menu);
			return page;
		}
	}

	[GtkRuntimeFact]
	public void Shell_KeepsItsMenuAcrossTabSwitchesAndTabBarVisibility()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var commands = 0;
		var shell = new Shell();
		var menu = new MenuBarItem { Text = "Shell" };
		menu.Add(new MenuFlyoutItem { Text = "Shell item", Command = new Command(() => commands++) });
		shell.MenuBarItems.Add(menu);
		var home = new ShellContent { Title = "Home", Content = new ContentPage { Title = "Home" } };
		var other = new ShellContent { Title = "Other", Content = new ContentPage { Title = "Other" } };
		var tabs = new TabBar { Items = { new Tab { Title = "Home", Items = { home } }, new Tab { Title = "Other", Items = { other } } } };
		shell.Items.Add(tabs);
		var handler = new Window(shell).ToHandler(context);
		var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
		try
		{
			Drain();
			Assert.Contains("Shell item", MenuLabels(window));
			tabs.CurrentItem = tabs.Items[1];
			Drain();
			Shell.SetTabBarIsVisible(tabs.Items[1], false);
			Drain();
			var notebook = Assert.IsType<Gtk.Notebook>(Descendants(window).FirstOrDefault(w => w is Gtk.Notebook), exactMatch: false);
			Assert.False(notebook.GetShowTabs(), "The Shell tab bar should be hidden.");
			var labels = MenuLabels(window).ToArray();
			output.WriteLine($"shell after tab switch and hidden tab bar: showTabs={notebook.GetShowTabs()}, menu={string.Join(" | ", labels)}");
			Assert.Contains("Shell item", labels);
			Shell.SetTabBarIsVisible(tabs.Items[1], true);
			Drain();
			Assert.True(notebook.GetShowTabs());
			Assert.Contains("Shell item", MenuLabels(window));
			tabs.CurrentItem = tabs.Items[0];
			Drain();
			Assert.Contains("Shell item", MenuLabels(window));
			Assert.True(gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item0", IntPtr.Zero));
			output.WriteLine($"shell activation: commands={commands}");
			Assert.Equal(1, commands);
		}
		finally
		{
			handler.DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public async Task Shell_PageMenusJoinTheShellMenuAndFollowNavigation()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var shell = new Shell();
		shell.MenuBarItems.Add(NamedMenu("File", "Shell file item"));
		shell.MenuBarItems.Add(NamedMenu("Help", "Shell help item", priority: 1));
		var first = MenuPage("Page A", "Page A item");
		var second = MenuPage("Page B", "Page B item");
		var plain = new ContentPage { Title = "Plain" };
		var tabs = new TabBar
		{
			Items =
			{
				new Tab { Title = "A", Items = { new ShellContent { Title = "A", Content = first } } },
				new Tab { Title = "B", Items = { new ShellContent { Title = "B", Content = second } } },
				new Tab { Title = "Plain", Items = { new ShellContent { Title = "Plain", Content = plain } } },
			}
		};
		shell.Items.Add(tabs);
		var previousContext = SynchronizationContext.Current;
		// Navigation continues on the context it was started from, which has to be the GTK main loop.
		SynchronizationContext.SetSynchronizationContext(new GtkTestSynchronizationContext());
		var handler = new Window(shell).ToHandler(context);
		var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
		window.SetDefaultSize(400, 300);
		window.Present();
		try
		{
			PumpUntil(window.GetMapped, "The window was not mapped.");
			Drain();
			Assert.Equal(["File", "Page A", "Help"], Headings(window));
			Assert.Contains("Page A item", MenuLabels(window));
			Assert.Contains("Shell file item", MenuLabels(window));

			tabs.CurrentItem = tabs.Items[1];
			Drain();
			Assert.Equal(["File", "Page B", "Help"], Headings(window));
			Assert.DoesNotContain("Page A item", MenuLabels(window));

			await shell.Navigation.PushAsync(MenuPage("Pushed", "Pushed item"), false);
			Drain();
			Assert.Equal(["File", "Pushed", "Help"], Headings(window));
			await shell.Navigation.PushAsync(MenuPage("Deeper", "Deeper item"), false);
			Drain();
			Assert.Equal(["File", "Deeper", "Help"], Headings(window));
			await shell.Navigation.PopAsync(false);
			Drain();
			Assert.Equal(["File", "Pushed", "Help"], Headings(window));
			Await(tabs.Items[1].Navigation.PopToRootAsync(false));
			Drain();
			Assert.Equal(["File", "Page B", "Help"], Headings(window));

			tabs.CurrentItem = tabs.Items[2];
			Drain();
			Assert.Equal(["File", "Help"], Headings(window));

			plain.MenuBarItems.Add(NamedMenu("Later", "Later item"));
			Drain();
			Assert.Equal(["File", "Later", "Help"], Headings(window));
			Assert.True(gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item1", IntPtr.Zero));
			output.WriteLine("Passed Shell menu merge: " + string.Join(" | ", Headings(window)));
		}
		finally
		{
			SynchronizationContext.SetSynchronizationContext(previousContext);
			handler.DisconnectHandler();
			window.Destroy();
		}

		static MenuBarItem NamedMenu(string heading, string item, int priority = 0)
		{
			var menu = new MenuBarItem { Text = heading, Priority = priority };
			menu.Add(new MenuFlyoutItem { Text = item });
			return menu;
		}

		static ContentPage MenuPage(string heading, string item)
		{
			var page = new ContentPage { Title = heading };
			page.MenuBarItems.Add(NamedMenu(heading, item));
			return page;
		}
	}

	[GtkRuntimeFact]
	public void Shell_AndPageMenusWithTheSameTitleShareOneHeading()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var runs = new List<string>();
		var shellFile = new MenuBarItem { Text = "File" };
		shellFile.Add(new MenuFlyoutItem { Text = "Shell item", Command = new Command(() => runs.Add("shell")) });
		var pageFile = new MenuBarItem { Text = "file" };
		pageFile.Add(new MenuFlyoutItem { Text = "Page item", Command = new Command(() => runs.Add("page")) });
		var page = new ContentPage { Title = "Page" };
		page.MenuBarItems.Add(pageFile);
		var shell = new Shell();
		shell.MenuBarItems.Add(shellFile);
		shell.Items.Add(new ShellContent { Content = page });
		var handler = new Window(shell).ToHandler(context);
		var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
		window.SetDefaultSize(400, 300);
		window.Present();
		try
		{
			PumpUntil(window.GetMapped, "The window was not mapped.");
			Drain();
			Assert.Equal(["File"], Headings(window));
			Assert.Equal(["Shell item", "Page item"], MenuLabels(window).Where(label => label.EndsWith("item")).ToArray());

			// Each source still gates its own items.
			pageFile.IsEnabled = false;
			Drain();
			var bar = Descendants(window).OfType<Gtk.PopoverMenuBar>().First();
			Assert.True(bar.GetFirstChild()!.GetSensitive(), "The heading stays enabled while a contributing menu is enabled.");
			gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item0", IntPtr.Zero);
			gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item1", IntPtr.Zero);
			Drain();
			Assert.Equal(["shell"], runs);
		}
		finally
		{
			handler.DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void KeyboardAccelerator_RunsTheItemOnceAndShowsItsLabel()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		int commands = 0, clicks = 0;
		var item = new MenuFlyoutItem { Text = "Duplicate", Command = new Command(() => commands++) };
		item.Clicked += (_, _) => clicks++;
		var accelerator = new KeyboardAccelerator { Key = "D", Modifiers = KeyboardAcceleratorModifiers.Ctrl | KeyboardAcceleratorModifiers.Shift };
		item.KeyboardAccelerators.Add(accelerator);
		var macOnly = new MenuFlyoutItem { Text = "Mac only", Command = new Command(() => commands += 100) };
		macOnly.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = "M", Modifiers = KeyboardAcceleratorModifiers.Cmd });
		var other = new MenuFlyoutItem { Text = "Delete", Command = new Command(() => commands += 10) };
		other.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = "Delete" });
		var menu = new MenuBarItem { Text = "Edit" };
		menu.Add(item);
		menu.Add(macOnly);
		menu.Add(other);
		var page = new ContentPage { Content = new Label { Text = "Accelerators" } };
		page.MenuBarItems.Add(menu);
		var handler = new Window(page).ToHandler(context);
		var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
		window.SetDefaultSize(400, 200);
		window.Present();
		try
		{
			PumpUntil(window.GetMapped, "The window was not mapped.");
			Drain();
			var labels = Labels(window).ToArray();
			output.WriteLine($"menu labels: {string.Join(" | ", labels)}");
			Assert.Contains("Shift+Ctrl+D", labels); // GTK spells the label with Shift first
			Assert.DoesNotContain(labels, label => label.Contains("Cmd") || label.Contains("Super") || label == "M");

			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, GtkFakeKeyboard.Shift, 'd');
			PumpUntil(() => commands == 1, "Ctrl+Shift+D did not run the item.");
			Pump(TimeSpan.FromMilliseconds(300));
			output.WriteLine($"after accelerator: commands={commands}, clicks={clicks}");
			Assert.Equal(1, commands);
			Assert.Equal(1, clicks);

			// Cmd is a Mac modifier: it must not turn into a bare key; Ctrl+D without Shift is a different shortcut.
			GtkFakeKeyboard.Press(window, 'm');
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, 'd');
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(1, commands);

			// A named key works, and a disabled item does not run.
			GtkFakeKeyboard.Press(window, 0xffff /* Delete */);
			PumpUntil(() => commands == 11, "Delete did not run its item.");
			commands = 1;
			item.IsEnabled = false;
			Drain();
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, GtkFakeKeyboard.Shift, 'd');
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(1, commands);
			item.IsEnabled = true;
			Drain();

			// The accelerator follows live edits.
			accelerator.Key = "K";
			accelerator.Modifiers = KeyboardAcceleratorModifiers.Ctrl | KeyboardAcceleratorModifiers.Alt;
			Drain();
			Assert.Contains("Ctrl+Alt+K", Labels(window));
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, GtkFakeKeyboard.Shift, 'd');
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(1, commands);
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, GtkFakeKeyboard.Alt, 'k');
			PumpUntil(() => commands == 2, "The edited accelerator did not run the item.");
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(2, commands);
			Assert.Equal(2, clicks);

			item.KeyboardAccelerators.Clear();
			Drain();
			Assert.DoesNotContain("Ctrl+Alt+K", Labels(window));
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, GtkFakeKeyboard.Alt, 'k');
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(2, commands);
		}
		finally
		{
			handler.DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void KeyboardAccelerators_WorkWhileTheMenuIsOpenAndRunTheItemOnce()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		int commands = 0, clicks = 0;
		var item = new MenuFlyoutItem { Text = "Refresh", Command = new Command(() => commands++) };
		item.Clicked += (_, _) => clicks++;
		item.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = "F5" });
		item.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = "R", Modifiers = KeyboardAcceleratorModifiers.Ctrl });
		var menu = new MenuBarItem { Text = "View" };
		menu.Add(item);
		var page = new ContentPage { Content = new Label { Text = "Open menu" } };
		page.MenuBarItems.Add(menu);
		var handler = new Window(page).ToHandler(context);
		var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
		window.SetDefaultSize(400, 200);
		window.Present();
		try
		{
			PumpUntil(window.GetMapped, "The window was not mapped.");
			Drain();

			// Closed menu: both accelerators run the item once.
			GtkFakeKeyboard.Press(window, 0xffc2 /* F5 */);
			PumpUntil(() => commands == 1, "F5 did not run the item.");
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, 'r');
			PumpUntil(() => commands == 2, "Ctrl+R did not run the item.");
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(2, commands);

			var openPopover = Descendants(window).OfType<Gtk.PopoverMenu>().First();
			foreach (var (name, keys) in new (string, uint[])[] { ("F5", [0xffc2]), ("Ctrl+R", [GtkFakeKeyboard.Control, 'r']) })
			{
				commands = clicks = 0;
				openPopover.Popup();
				PumpUntil(() => openPopover.GetMapped(), "The menu did not open.");
				GtkFakeKeyboard.Press(window, keys);
				PumpUntil(() => commands > 0, $"{name} did not run the item while its menu was open.");
				Pump(TimeSpan.FromMilliseconds(300));
				output.WriteLine($"{name} with the menu open: commands={commands}, clicks={clicks}");
				Assert.Equal(1, commands);
				Assert.Equal(1, clicks);
				PumpUntil(() => !openPopover.GetMapped(), $"{name} left the menu open.");
			}
		}
		finally
		{
			handler.DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void KeyboardAccelerator_OnShellPageFollowsTheVisiblePage()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		int first = 0, second = 0;
		var shell = new Shell();
		var tabs = new TabBar
		{
			Items =
			{
				new Tab { Title = "A", Items = { new ShellContent { Title = "A", Content = AcceleratorPage("First", "a", () => first++) } } },
				new Tab { Title = "B", Items = { new ShellContent { Title = "B", Content = AcceleratorPage("Second", "b", () => second++) } } },
			}
		};
		shell.Items.Add(tabs);
		var handler = new Window(shell).ToHandler(context);
		var window = Assert.IsType<Gtk.Window>(handler.PlatformView, exactMatch: false);
		window.SetDefaultSize(400, 300);
		window.Present();
		try
		{
			PumpUntil(window.GetMapped, "The window was not mapped.");
			Drain();
			Assert.Contains("Ctrl+A", Labels(window));
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, 'a');
			PumpUntil(() => first == 1, "The visible Shell page's accelerator did not run.");
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, 'b');
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal(0, second);

			tabs.CurrentItem = tabs.Items[1];
			Drain();
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, 'b');
			PumpUntil(() => second == 1, "The new Shell page's accelerator did not run.");
			GtkFakeKeyboard.Press(window, GtkFakeKeyboard.Control, 'a');
			Pump(TimeSpan.FromMilliseconds(300));
			Assert.Equal([1, 1], [first, second]);
		}
		finally
		{
			handler.DisconnectHandler();
			window.Destroy();
		}

		static ContentPage AcceleratorPage(string heading, string key, Action action)
		{
			var item = new MenuFlyoutItem { Text = heading + " item", Command = new Command(action) };
			item.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = key, Modifiers = KeyboardAcceleratorModifiers.Ctrl });
			var menu = new MenuBarItem { Text = heading };
			menu.Add(item);
			var page = new ContentPage { Title = heading };
			page.MenuBarItems.Add(menu);
			return page;
		}
	}

	[GtkRuntimeFact]
	public void MenuActivation_UpdatesLabelsAndExecutesCommandOnce()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var window = Gtk.Window.New();
		using var root = WindowRootViewContainer.NewWithProperties([]);
		window.SetChild(root);
		window.SetDefaultSize(400, 200);
		var page = new ContentPage();
		var small = new MenuFlyoutItem { Text = "\u2713 Small" };
		int commands = 0, clicks = 0;
		bool canExecute = true;
		object? receivedParameter = null;
		var command = new Command<object>(parameter => { commands++; receivedParameter = parameter; }, _ => canExecute);
		var large = new MenuFlyoutItem { Text = "Large", Command = command, CommandParameter = "large" };
		large.Clicked += (_, _) =>
		{
			clicks++;
			small.Text = "Small";
			large.Text = "\u2713 Large";
		};
		var size = new MenuBarItem { Text = "Size" };
		size.Add(small);
		size.Add(large);
		page.MenuBarItems.Add(size);
		var view = new MenuBarItem { Text = "View" };
		view.Add(new MenuFlyoutItem { Text = "Zoom" });
		page.MenuBarItems.Add(view);
		GtkMenuBarManager.ApplyToWindow(window, page);
		window.Present();
		try
		{
			Capture("initial");
			Assert.True(gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item1", IntPtr.Zero));
			Capture("selected-large");
			var labels = Labels(root).ToArray();
			output.WriteLine($"commands={commands}, clicks={clicks}, managedSmall={small.Text}, managedLarge={large.Text}, nativeLabels={string.Join(" | ", labels)}");
			Assert.Equal(1, commands);
			Assert.Equal(1, clicks);
			Assert.Equal("large", receivedParameter);
			Assert.Contains("\u2713 Large", labels);
			Assert.DoesNotContain("\u2713 Small", labels);
			var bar = root.GetFirstChild();
			var popover = Descendants(root).OfType<Gtk.Popover>().First();
			popover.Popup();
			Drain();
			var label = Descendants(root).OfType<Gtk.Label>().Single(item => item.GetText() == "\u2713 Large");
			var activated = false;
			for (var widget = label.GetParent(); widget != null && widget != bar; widget = widget.GetParent())
			{
				if (widget.Activate())
				{
					output.WriteLine($"Rendered item activation: {widget.GetName()}");
					activated = true;
					break;
				}
			}
			Assert.True(activated);
			Drain();
			Assert.Equal(2, commands);
			Assert.Equal(2, clicks);
			Assert.Same(bar, root.GetFirstChild());

			var openPopover = Descendants(root).OfType<Gtk.Popover>().First();
			openPopover.Popup();
			Drain();
			Assert.True(openPopover.GetMapped());
			large.IsEnabled = false;
			Drain();
			Assert.Contains(openPopover, Descendants(root));
			Assert.True(openPopover.GetMapped(), "Changing IsEnabled must not close an open menu.");
			openPopover.Popdown();
			Drain();
			Assert.True(gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item1", IntPtr.Zero));
			Assert.Equal(2, commands);
			Assert.Equal(2, clicks);
			large.IsEnabled = true;
			Drain();
			canExecute = false;
			command.ChangeCanExecute();
			Drain();
			Assert.True(gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item1", IntPtr.Zero));
			Assert.Equal(2, commands);
			Assert.Equal(2, clicks);
			canExecute = true;
			command.ChangeCanExecute();
			size.IsEnabled = false;
			Drain();
			var heading = Assert.IsAssignableFrom<Gtk.Widget>(root.GetFirstChild()?.GetFirstChild());
			var otherHeading = Assert.IsAssignableFrom<Gtk.Widget>(heading.GetNextSibling());
			output.WriteLine($"disabled heading: sensitive={heading.GetSensitive()}, other heading: sensitive={otherHeading.GetSensitive()}");
			Assert.False(heading.GetSensitive(), "A disabled MenuBarItem heading must not open its menu.");
			Assert.True(otherHeading.GetSensitive());
			Assert.True(gtk_widget_activate_action_variant(window.Handle.DangerousGetHandle(), "menu.item1", IntPtr.Zero));
			Assert.Equal(2, commands);
			Assert.Equal(2, clicks);
			size.IsEnabled = true;
			Drain();
			Assert.Same(heading, root.GetFirstChild()?.GetFirstChild());
			Assert.True(heading.GetSensitive(), "Re-enabling must update the existing heading in place.");
			size.Text = "Scale";
			var added = new MenuFlyoutItem { Text = "Added" };
			size.Add(added);
			Drain();
			Assert.Contains("Scale", Labels(root));
			Assert.Contains("Added", Labels(root));
			size.Remove(added);
			Drain();
			Assert.DoesNotContain("Added", Labels(root));

			page.MenuBarItems.Clear();
			Drain();
			Assert.Null(root.GetFirstChild());
			page.MenuBarItems.Add(size);
			Drain();
			Assert.IsType<Gtk.PopoverMenuBar>(root.GetFirstChild());
			large.Text = "Queued old page";
			GtkMenuBarManager.ApplyToWindow(window, new ContentPage());
			Drain();
			Assert.Null(root.GetFirstChild());
			large.Text = "Detached old page";
			Drain();
			Assert.Null(root.GetFirstChild());
			output.WriteLine("Passed native widget activation, disabled action, heading text, child add/remove, top-level clear/add, and detached-page idle checks.");
		}
		finally
		{
			GtkMenuBarManager.ApplyToWindow(window, null);
			window.Destroy();
		}

		void Capture(string phase)
		{
			Drain();
			var bar = Assert.IsType<Gtk.PopoverMenuBar>(root.GetFirstChild());
			var popover = Descendants(bar).OfType<Gtk.Popover>().First();
			popover.Popup();
			var timer = Stopwatch.StartNew();
			while (timer.Elapsed < TimeSpan.FromSeconds(5))
			{
				g_main_context_iteration(IntPtr.Zero, false);
				if (popover.GetMapped() && popover.GetWidth() > 0 && popover.GetHeight() > 0)
				{
					using var paintable = Gtk.WidgetPaintable.New(popover);
					using var snapshot = Gtk.Snapshot.New();
					paintable.Snapshot(snapshot, popover.GetWidth(), popover.GetHeight());
					var node = snapshot.ToNode();
					var renderer = popover.GetNative()?.GetRenderer();
					if (node != null && renderer != null)
					{
						var bounds = Graphene.Rect.Alloc();
						bounds.Init(0, 0, popover.GetWidth(), popover.GetHeight());
						using var texture = renderer.RenderTexture(node, bounds);
						var artifacts = Environment.GetEnvironmentVariable("GTK_TEST_ARTIFACTS");
						if (!string.IsNullOrEmpty(artifacts))
						{
							Directory.CreateDirectory(artifacts);
							Assert.True(texture.SaveToPng(Path.Combine(artifacts, $"menu-{phase}.png")));
						}
						output.WriteLine($"{phase}: popover={texture.GetWidth()}x{texture.GetHeight()}, labels={string.Join(" | ", Labels(bar))}");
						popover.Popdown();
						return;
					}
				}
			}
			Assert.Fail("Menu popover did not render.");
		}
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

	static IEnumerable<string> MenuLabels(Gtk.Widget widget) =>
		Descendants(widget).OfType<Gtk.PopoverMenuBar>().SelectMany(Labels);

	static void Await(Task task)
	{
		PumpUntil(() => task.IsCompleted, "The navigation did not complete.");
		task.GetAwaiter().GetResult();
	}

	sealed class GtkTestSynchronizationContext : SynchronizationContext
	{
		public override void Post(SendOrPostCallback callback, object? state) =>
			GLib.Functions.IdleAdd(0, () => { callback(state); return false; });
	}

	static string[] Headings(Gtk.Widget widget)
	{
		var bar = Descendants(widget).OfType<Gtk.PopoverMenuBar>().FirstOrDefault();
		var headings = new List<string>();
		for (var heading = bar?.GetFirstChild(); heading != null; heading = heading.GetNextSibling())
		{
			var label = Descendants(heading).OfType<Gtk.Label>().FirstOrDefault();
			if (label != null)
				headings.Add(label.GetText());
		}
		return headings.ToArray();
	}

	static void PumpUntil(Func<bool> condition, string message)
	{
		var timer = Stopwatch.StartNew();
		while (!condition())
		{
			Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), message);
			g_main_context_iteration(IntPtr.Zero, false);
		}
	}

	static void Pump(TimeSpan duration)
	{
		var timer = Stopwatch.StartNew();
		while (timer.Elapsed < duration)
			g_main_context_iteration(IntPtr.Zero, false);
	}

	static IEnumerable<string> Labels(Gtk.Widget widget) =>
		Descendants(widget).OfType<Gtk.Label>().Select(label => label.GetText());

	static void Drain()
	{
		var timer = Stopwatch.StartNew();
		while (g_main_context_iteration(IntPtr.Zero, false))
			Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), "GTK did not become idle.");
	}

	sealed class ClosingHost : GtkMauiApplication
	{
		public Exception? Failure { get; private set; }
		public bool Completed { get; private set; }
		protected override string ApplicationId => $"com.maui.tests.menuclose.p{Environment.ProcessId}";
		protected override bool CreateDesktopEntry => false;
		protected override MauiApp CreateMauiApp() =>
			MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<ClosingApplication>().Build();

		protected override void OnStarted()
		{
			GLib.Functions.IdleAdd(0, () =>
			{
				var page = ((ClosingApplication)Application).Windows[0].Page!;
				var window = (Gtk.Window)page.Window.Handler!.PlatformView!;
				var root = window.GetChild()!;
				var item = (MenuFlyoutItem)page.MenuBarItems[0][0];
				try
				{
					item.Text = "Queued at close";
					window.Close();
					item.Text = "Changed after close";
					Drain();
					Assert.DoesNotContain(Descendants(root), widget => widget is Gtk.PopoverMenuBar);
					Completed = true;
				}
				catch (Exception exception)
				{
					Failure = exception;
					window.Close();
				}
				return false;
			});
		}
	}

	sealed class ClosingApplication : Application
	{
		protected override Window CreateWindow(IActivationState? activationState)
		{
			var page = new ContentPage();
			var menu = new MenuBarItem { Text = "Close test" };
			menu.Add(new MenuFlyoutItem { Text = "Original" });
			page.MenuBarItems.Add(menu);
			return new Window(page);
		}
	}

	[DllImport("libglib-2.0.so.0")]
	[return: MarshalAs(UnmanagedType.Bool)]
	static extern bool g_main_context_iteration(IntPtr context, [MarshalAs(UnmanagedType.Bool)] bool mayBlock);

	[DllImport("libgtk-4.so.1")]
	[return: MarshalAs(UnmanagedType.Bool)]
	static extern bool gtk_widget_activate_action_variant(IntPtr widget, string name, IntPtr args);
}
