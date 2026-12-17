using System.Runtime.InteropServices;
using System.Windows.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("Shell navigation")]
public class ShellNavigationBarRuntimeTests
{
	[GtkRuntimeFact]
	public void NavigationBar_FollowsShellBackButtonTitleAndToolbarState()
	{
		var app = new NavigationBarTestHost();
		app.Run([]);
		Assert.Null(app.Failure);
		Assert.True(app.Completed);
	}

	sealed class GtkRuntimeFactAttribute : FactAttribute
	{
		public GtkRuntimeFactAttribute()
		{
			if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("MAUI_GTK_RUNTIME_TESTS") != "1")
				Skip = "Requires Linux with a GTK display and MAUI_GTK_RUNTIME_TESTS=1.";
		}
	}

	sealed class NavigationBarTestHost : GtkMauiApplication
	{
		public Exception? Failure { get; private set; }
		public bool Completed { get; private set; }
		protected override string ApplicationId => $"com.maui.tests.shellnavbar.p{Environment.ProcessId}";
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
			var window = ((TestApplication)Application).Windows[0];
			var shell = (Shell)window.Page!;
			try
			{
				var bar = new NavBar(shell);
				var section = shell.CurrentItem.CurrentItem;
				var root = (Page)section.CurrentItem.Content;

				await WaitUntil(() => bar.Visible && bar.Title == "Home root" && !bar.BackVisible, "root");

				// Push: back button appears, title follows the pushed page, live title updates.
				var detail = new ContentPage { Title = "Detail" };
				await section.Navigation.PushAsync(detail, false);
				await WaitUntil(() => bar.BackVisible && bar.BackSensitive && bar.Title == "Detail", "push");
				detail.Title = "Renamed";
				await WaitUntil(() => bar.Title == "Renamed", "title-update");

				// Clicking back pops through Shell.
				bar.ClickBack();
				await WaitUntil(() => section.Stack.Count == 1 && !bar.BackVisible && bar.Title == "Home root", "back-click");

				// Deep stack then GoToAsync("..") pops one level at a time.
				await section.Navigation.PushAsync(new ContentPage { Title = "One" }, false);
				await section.Navigation.PushAsync(new ContentPage { Title = "Two" }, false);
				await section.Navigation.PushAsync(new ContentPage { Title = "Three" }, false);
				await WaitUntil(() => bar.Title == "Three" && bar.BackVisible, "deep-push");
				bar.ClickBack();
				await WaitUntil(() => section.Stack.Count == 3 && bar.Title == "Two", "deep-back");
				await shell.GoToAsync("..", false);
				await WaitUntil(() => section.Stack.Count == 2 && bar.Title == "One", "relative-back");
				await section.Navigation.PopToRootAsync(false);
				await WaitUntil(() => !bar.BackVisible && bar.Title == "Home root", "pop-to-root");

				// Page.OnBackButtonPressed can cancel the pop.
				var guarded = new GuardedPage { Title = "Guarded" };
				await section.Navigation.PushAsync(guarded, false);
				await WaitUntil(() => bar.Title == "Guarded" && bar.BackSensitive, "guarded-push");
				bar.ClickBack();
				await Frames(25);
				Assert.Equal(1, guarded.BackPressedCount);
				Assert.Equal(2, section.Stack.Count);
				guarded.AllowBack = true;
				bar.ClickBack();
				await WaitUntil(() => section.Stack.Count == 1, "guarded-allowed");

				// BackButtonBehavior: TextOverride, IsVisible, IsEnabled, Command and CanExecute.
				var behaviorPage = new ContentPage { Title = "Behavior" };
				var behavior = new BackButtonBehavior { TextOverride = "Cancel" };
				Shell.SetBackButtonBehavior(behaviorPage, behavior);
				await section.Navigation.PushAsync(behaviorPage, false);
				await WaitUntil(() => bar.BackVisible && bar.BackText == "Cancel", "text-override");
				behavior.IsVisible = false;
				await WaitUntil(() => !bar.BackVisible, "behavior-hidden");
				behavior.IsVisible = true;
				behavior.IsEnabled = false;
				await WaitUntil(() => bar.BackVisible && !bar.BackSensitive, "behavior-disabled");
				bar.ClickBack();
				await Frames(25);
				Assert.Equal(2, section.Stack.Count);
				behavior.IsEnabled = true;
				var command = new TestCommand();
				behavior.Command = command;
				behavior.CommandParameter = "param";
				await WaitUntil(() => bar.BackSensitive, "command-enabled");
				bar.ClickBack();
				await Frames(25);
				Assert.Equal(["param"], command.Executed);
				Assert.Equal(2, section.Stack.Count);
				command.CanRun = false;
				await WaitUntil(() => !bar.BackSensitive, "command-cannot-execute");
				bar.ClickBack();
				await Frames(25);
				Assert.Single(command.Executed);
				command.CanRun = true;
				await WaitUntil(() => bar.BackSensitive, "command-can-execute-again");
				behavior.Command = null;
				await section.Navigation.PopAsync(false);
				await WaitUntil(() => bar.BackText == null && !bar.BackVisible, "behavior-reset");

				// Keyboard/mouse back runs a BackButtonBehavior.Command on the root page too (Shell runs it before
				// checking the stack, like Android's hardware back); the bar button itself stays hidden there.
				var rootCommand = new TestCommand();
				Shell.SetBackButtonBehavior(root, new BackButtonBehavior { Command = rootCommand, CommandParameter = "root" });
				var shellHandler = (ShellHandler)shell.Handler!;
				await WaitUntil(() => !bar.BackVisible && shellHandler.TryNavigateBack(), "root-command");
				Assert.Equal(["root"], rootCommand.Executed);
				Assert.Single(section.Stack);
				Shell.SetBackButtonBehavior(root, null);
				await Frames(5);
				Assert.False(shellHandler.TryNavigateBack());
				Assert.Single(rootCommand.Executed);

				// Back on a root page still reaches Shell (which raises a cancelable Pop), and is claimed only when cancelled.
				var rootNavigating = 0;
				var cancelRoot = true;
				void OnRootNavigating(object? s, ShellNavigatingEventArgs e)
				{
					rootNavigating++;
					if (cancelRoot)
						e.Cancel();
				}
				shell.Navigating += OnRootNavigating;
				Assert.True(shellHandler.TryNavigateBack());
				cancelRoot = false;
				Assert.False(shellHandler.TryNavigateBack());
				shell.Navigating -= OnRootNavigating;
				Assert.Equal(2, rootNavigating);
				Assert.Single(section.Stack);

				// Replacing the Shell-level behavior refreshes the bar for pages without their own.
				await section.Navigation.PushAsync(new ContentPage { Title = "Shell behavior" }, false);
				Shell.SetBackButtonBehavior(shell, new BackButtonBehavior { TextOverride = "Done" });
				await WaitUntil(() => bar.BackText == "Done", "shell-behavior");
				Shell.SetBackButtonBehavior(shell, new BackButtonBehavior { TextOverride = "Close" });
				await WaitUntil(() => bar.BackText == "Close", "shell-behavior-replaced");
				Shell.SetBackButtonBehavior(shell, null);
				await WaitUntil(() => bar.BackText == null, "shell-behavior-cleared");

				// Shell-level appearance set at runtime reaches the Toolbar the bar reads (needs a registered observer).
				var shellToolbar = (Toolbar)((IToolbarElement)shell).Toolbar!;
				Shell.SetBackgroundColor(shell, Colors.DarkRed);
				await WaitUntil(() => (shellToolbar.BarBackground as SolidColorBrush)?.Color == Colors.DarkRed, "shell-background");
				Shell.SetBackgroundColor(shell, null);
				await WaitUntil(() => shellToolbar.BarBackground is not SolidColorBrush { Color: not null }, "shell-background-cleared");

				// TitleColor colors the title; ForegroundColor colors the back button, like other platforms.
				Shell.SetTitleColor(shell, Colors.Red);
				Shell.SetForegroundColor(shell, Colors.Blue);
				await WaitUntil(() => bar.TitleColor is { Red: > 0.9f, Blue: < 0.1f } && bar.BackColor is { Blue: > 0.9f, Red: < 0.1f },
					$"shell-colors (title {bar.TitleColor}, back {bar.BackColor})");
				Shell.SetTitleColor(shell, null);
				Shell.SetForegroundColor(shell, null);
				// The tab bar (a Gtk.Notebook) follows the effective appearance: Shell colors, then TabBar* overrides.
				var tabs = new TabBarProbe(shell);
				await WaitUntil(() => tabs.HeaderBackground() is not null, "tabbar-theme");
				var themeHeader = tabs.HeaderBackground()!.Value;
				var themeUnselected = tabs.TextColor(1);
				var themeSelected = tabs.TextColor(0);
				// One color alone styles only its own state: the selected tab keeps the theme color and indicator.
				Shell.SetTabBarUnselectedColor(shell, Color.FromRgb(0x00, 0xC8, 0x00));
				await WaitUntil(() => tabs.TextIs(1, 0x00, 0xC8, 0x00) && tabs.TextColor(0) == themeSelected, "tabbar-unselected-only", tabs.ToString);
				// Selected text and indicator fall back to each other (TabBarForegroundColor without TabBarTitleColor).
				Shell.SetTabBarForegroundColor(shell, Color.FromRgb(0xFF, 0x00, 0xFF));
				await WaitUntil(() => tabs.TextIs(0, 0xFF, 0x00, 0xFF) && tabs.IndicatorIs(0, 0xFF, 0x00, 0xFF)
					&& tabs.TextIs(1, 0x00, 0xC8, 0x00), "tabbar-foreground-fallback", tabs.ToString);
				shell.ClearValue(Shell.TabBarForegroundColorProperty);
				shell.ClearValue(Shell.TabBarUnselectedColorProperty);
				// A background alone keeps the theme's selection indicator, even while the selected tab is hovered.
				Shell.SetTabBarBackgroundColor(shell, Color.FromRgb(0x20, 0x40, 0x80));
				await WaitUntil(() => tabs.HeaderIs(0x20, 0x40, 0x80) && tabs.TextColor(0) == themeSelected && tabs.TextColor(1) == themeUnselected,
					"tabbar-background-only", tabs.ToString);
				var themeIndicator = tabs.IndicatorColor(0)!.Value;
				tabs.SetHovered(0, true);
				await Frames(5);
				await WaitUntil(() => tabs.IndicatorIs(0, themeIndicator.R, themeIndicator.G, themeIndicator.B), "tabbar-hover-keeps-indicator", tabs.ToString);
				tabs.SetHovered(0, false);
				shell.ClearValue(Shell.TabBarBackgroundColorProperty);
				await WaitUntil(() => tabs.HeaderIs(themeHeader.R, themeHeader.G, themeHeader.B), "tabbar-background-cleared", tabs.ToString);
				Shell.SetBackgroundColor(shell, Color.FromRgb(0x20, 0x40, 0x80));
				Shell.SetTitleColor(shell, Color.FromRgb(0xFF, 0xE0, 0x00));
				Shell.SetUnselectedColor(shell, Color.FromRgb(0x00, 0xC8, 0x00));
				Shell.SetForegroundColor(shell, Color.FromRgb(0xFF, 0x00, 0xFF));
				await WaitUntil(() => tabs.HeaderIs(0x20, 0x40, 0x80) && tabs.TextIs(0, 0xFF, 0xE0, 0x00)
					&& tabs.TextIs(1, 0x00, 0xC8, 0x00) && tabs.IndicatorIs(0, 0xFF, 0x00, 0xFF), "tabbar-shell-colors", tabs.ToString);
				Shell.SetTabBarBackgroundColor(shell, Color.FromRgb(0xC8, 0x32, 0x00));
				Shell.SetTabBarTitleColor(shell, Color.FromRgb(0xFF, 0xFF, 0xFF));
				Shell.SetTabBarUnselectedColor(shell, Color.FromRgb(0x00, 0x00, 0x00));
				Shell.SetTabBarForegroundColor(shell, Color.FromRgb(0x00, 0xFF, 0xFF));
				await WaitUntil(() => tabs.HeaderIs(0xC8, 0x32, 0x00) && tabs.TextIs(0, 0xFF, 0xFF, 0xFF)
					&& tabs.TextIs(1, 0x00, 0x00, 0x00) && tabs.IndicatorIs(0, 0x00, 0xFF, 0xFF), "tabbar-overrides", tabs.ToString);
				foreach (var property in new[] { Shell.BackgroundColorProperty, Shell.TitleColorProperty, Shell.UnselectedColorProperty,
					Shell.ForegroundColorProperty, Shell.TabBarBackgroundColorProperty, Shell.TabBarTitleColorProperty,
					Shell.TabBarUnselectedColorProperty, Shell.TabBarForegroundColorProperty })
				{
					shell.ClearValue(property);
				}
				await WaitUntil(() => tabs.HeaderIs(themeHeader.R, themeHeader.G, themeHeader.B) && tabs.TextColor(1) == themeUnselected,
					"tabbar-cleared", tabs.ToString);
				await section.Navigation.PopAsync(false);
				await WaitUntil(() => !bar.BackVisible, "shell-behavior-pop");

				// NavBarIsVisible hides the whole bar; TitleView replaces the title.
				var hidden = new ContentPage { Title = "Hidden" };
				Shell.SetNavBarIsVisible(hidden, false);
				await section.Navigation.PushAsync(hidden, false);
				await WaitUntil(() => !bar.Visible, "navbar-hidden");
				Shell.SetNavBarIsVisible(hidden, true);
				await WaitUntil(() => bar.Visible && bar.BackVisible, "navbar-shown");
				var titleLabel = new Label { Text = "Custom title" };
				var titleView = new HorizontalStackLayout { Spacing = 8, Children = { titleLabel, new Switch() } };
				Shell.SetTitleView(hidden, titleView);
				await WaitUntil(() => bar.TitleViewWidget == titleView.Handler?.PlatformView && !bar.TitleLabelVisible, "title-view");
				// A layout TitleView must not stretch the bar, and must be laid out inside it.
				await WaitUntil(() => bar.BarHeight is > 0 and < 80 && titleLabel.Width > 0 && titleLabel.Height is > 0 and < 40,
					$"title-view-layout (bar {bar.BarHeight}, label {titleLabel.Width}x{titleLabel.Height})");
				Shell.SetTitleView(hidden, null);
				await WaitUntil(() => bar.TitleViewWidget == null && bar.TitleLabelVisible && bar.Title == "Hidden", "title-view-removed");
				await section.Navigation.PopAsync(false);

				// Toolbar items: add, activate once, disable, secondary overflow, remove.
				var itemsPage = new ContentPage { Title = "Items" };
				var clicks = 0;
				var commandRuns = 0;
				var save = new ToolbarItem { Text = "Save", Command = new Command(() => commandRuns++) };
				save.Clicked += (_, _) => clicks++;
				itemsPage.ToolbarItems.Add(save);
				await section.Navigation.PushAsync(itemsPage, false);
				await WaitUntil(() => bar.PrimaryItems.Count == 1 && bar.PrimaryItems[0].GetLabel() == "Save", "toolbar-item");
				bar.PrimaryItems[0].Activate();
				await Frames(25);
				Assert.Equal(1, clicks);
				Assert.Equal(1, commandRuns);
				save.IsEnabled = false;
				await WaitUntil(() => bar.PrimaryItems.Count == 1 && !bar.PrimaryItems[0].GetSensitive(), "toolbar-item-disabled");
				itemsPage.ToolbarItems.Add(new ToolbarItem { Text = "More", Order = ToolbarItemOrder.Secondary });
				await WaitUntil(() => bar.OverflowVisible, "toolbar-secondary");
				save.Text = "Store";
				await WaitUntil(() => bar.PrimaryItems.Count == 1 && bar.PrimaryItems[0].GetLabel() == "Store", "toolbar-item-text");
				itemsPage.ToolbarItems.Clear();
				await WaitUntil(() => bar.PrimaryItems.Count == 0 && !bar.OverflowVisible, "toolbar-cleared");
				await section.Navigation.PopAsync(false);
				await WaitUntil(() => !bar.BackVisible, "items-pop");

				// Each tab keeps its own stack; the bar follows the selected tab.
				var other = shell.CurrentItem.Items[1];
				await other.Navigation.PushAsync(new ContentPage { Title = "Other detail" }, false);
				shell.CurrentItem.CurrentItem = other;
				await WaitUntil(() => bar.BackVisible && bar.Title == "Other detail", "other-tab");
				shell.CurrentItem.CurrentItem = section;
				await WaitUntil(() => !bar.BackVisible && bar.Title == "Home root", "home-tab");
				shell.CurrentItem.CurrentItem = other;
				await WaitUntil(() => bar.Title == "Other detail", "other-tab-again");
				bar.ClickBack();
				await WaitUntil(() => other.Stack.Count == 1 && !bar.BackVisible, "other-tab-back");
				shell.CurrentItem.CurrentItem = section;

				// A modal page above Shell disables Shell's back button.
				await section.Navigation.PushAsync(new ContentPage { Title = "Under modal" }, false);
				await WaitUntil(() => bar.BackSensitive, "under-modal");
				var modal = new ContentPage { Title = "Modal", Content = new Label { Text = "Modal" } };
				GtkPage.SetModalPresentationStyle(modal, GtkModalPresentationStyle.Inline);
				await shell.Navigation.PushModalAsync(modal, false);
				await WaitUntil(() => !bar.BackSensitive, "modal-disables-back");
				bar.ClickBack();
				await Frames(25);
				Assert.Equal(2, section.Stack.Count);
				await shell.Navigation.PopModalAsync(false);
				await section.Navigation.PopToRootAsync(false);
				await WaitUntil(() => !bar.BackVisible, "after-modal");

				var handler = shell.Handler!;
				var notebook = tabs.Notebook;
				handler.DisconnectHandler();
				Assert.DoesNotContain(notebook.GetCssClasses() ?? [], c => c.StartsWith("maui-shell-tabs-", StringComparison.Ordinal));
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

		static async Task WaitUntil(Func<bool> condition, string phase, Func<string>? detail = null)
		{
			var deadline = DateTime.UtcNow.AddSeconds(5);
			while (DateTime.UtcNow < deadline)
			{
				if (condition())
				{
					Console.WriteLine($"GTK-NAVBAR {phase}: ok");
					return;
				}
				await Frames(1);
			}
			Assert.Fail($"Navigation bar did not reach the expected state at {phase} {detail?.Invoke()}");
		}

		static async Task Frames(int count)
		{
			for (var i = 0; i < count; i++)
			{
				var frame = new TaskCompletionSource();
				GLib.Functions.TimeoutAdd(0, 16, () => { frame.SetResult(); return false; });
				await frame.Task;
			}
		}
	}

	/// <summary>Reads the Shell navigation bar widgets: back button, title host, items and overflow.</summary>
	sealed class NavBar(Shell shell)
	{
		Gtk.Box Bar
		{
			get
			{
				var root = (Gtk.Box)shell.Handler!.PlatformView!;
				var overlay = (Gtk.Overlay)root.GetFirstChild()!;
				var paned = (Gtk.Paned)overlay.GetChild()!;
				var content = (Gtk.Box)paned.GetEndChild()!;
				return (Gtk.Box)content.GetFirstChild()!;
			}
		}

		// The flyout toggle comes first, then the back button.
		Gtk.Button BackButton => (Gtk.Button)Bar.GetFirstChild()!.GetNextSibling()!;
		Gtk.Box TitleHost => (Gtk.Box)BackButton.GetNextSibling()!;
		Gtk.Label TitleLabel => (Gtk.Label)TitleHost.GetFirstChild()!;
		Gtk.Box ItemsBox => (Gtk.Box)TitleHost.GetNextSibling()!;
		Gtk.MenuButton Overflow => (Gtk.MenuButton)ItemsBox.GetNextSibling()!;

		public bool Visible => Bar.GetVisible();
		public bool BackVisible => BackButton.GetVisible();
		public bool BackSensitive => BackButton.GetSensitive();
		public string? BackText => BackButton.GetChild() is Gtk.Label label ? label.GetText() : null;
		public string Title => TitleLabel.GetText();
		public bool TitleLabelVisible => TitleLabel.GetVisible();
		public Gtk.Widget? TitleViewWidget => TitleLabel.GetNextSibling();
		public bool OverflowVisible => Overflow.GetVisible();
		public int BarHeight => Bar.GetAllocatedHeight();
		public (float Red, float Blue) TitleColor => ColorOf(TitleLabel);
		public (float Red, float Blue) BackColor => ColorOf(BackButton);

		static (float Red, float Blue) ColorOf(Gtk.Widget widget)
		{
			widget.GetColor(out var color);
			return (color.Red, color.Blue);
		}

		public List<Gtk.Button> PrimaryItems
		{
			get
			{
				var items = new List<Gtk.Button>();
				for (var child = ItemsBox.GetFirstChild(); child != null; child = child.GetNextSibling())
					items.Add((Gtk.Button)child);
				return items;
			}
		}

		// Matches a pointer click: insensitive buttons do not emit "clicked".
		public void ClickBack()
		{
			if (BackButton.GetSensitive() && BackButton.GetVisible())
				BackButton.Activate();
		}
	}

	/// <summary>Reads the rendered colors of the Shell tab bar: header background, tab text and selection indicator.</summary>
	sealed class TabBarProbe(Shell shell)
	{
		public Gtk.Notebook Notebook => (Gtk.Notebook)Find((Gtk.Widget)shell.Handler!.PlatformView!, w => w is Gtk.Notebook)!;
		Gtk.Widget Header => Find(Notebook, w => w.GetCssName() == "header")!;
		Gtk.Label TabLabel(int index) => (Gtk.Label)Notebook.GetTabLabel(Notebook.GetNthPage(index)!)!;

		public (byte R, byte G, byte B)? HeaderBackground()
		{
			// The tabs sit at the start of the header; its far end shows only the background.
			var header = Header;
			return Render(header, header.GetAllocatedWidth() - 4, header.GetAllocatedHeight() / 2);
		}

		public bool HeaderIs(byte r, byte g, byte b) => Near(HeaderBackground(), r, g, b);

		public (byte R, byte G, byte B) TextColor(int index)
		{
			gtk_widget_get_color(TabLabel(index).Handle.DangerousGetHandle(), out var rgba);
			return ((byte)Math.Round(rgba.Red * 255), (byte)Math.Round(rgba.Green * 255), (byte)Math.Round(rgba.Blue * 255));
		}

		public bool TextIs(int index, byte r, byte g, byte b) => Near(TextColor(index), r, g, b);

		// The checked tab draws a 4px inset underline at its bottom edge.
		public (byte R, byte G, byte B)? IndicatorColor(int index)
		{
			var tab = TabLabel(index).GetParent()!;
			return Render(tab, tab.GetAllocatedWidth() / 2, tab.GetAllocatedHeight() - 2);
		}

		public bool IndicatorIs(int index, byte r, byte g, byte b) => Near(IndicatorColor(index), r, g, b);

		public void SetHovered(int index, bool hovered)
		{
			var tab = TabLabel(index).GetParent()!;
			if (hovered)
				tab.SetStateFlags(Gtk.StateFlags.Prelight, false);
			else
				tab.UnsetStateFlags(Gtk.StateFlags.Prelight);
		}

		public override string ToString() =>
			$"header {HeaderBackground()}, text {TextColor(0)}/{TextColor(1)}";

		static bool Near((byte R, byte G, byte B)? color, byte r, byte g, byte b) =>
			color is { } c && Math.Abs(c.R - r) < 12 && Math.Abs(c.G - g) < 12 && Math.Abs(c.B - b) < 12;

		static (byte R, byte G, byte B)? Render(Gtk.Widget widget, int x, int y)
		{
			int width = widget.GetAllocatedWidth(), height = widget.GetAllocatedHeight();
			var renderer = widget.GetNative()?.GetRenderer();
			if (width <= 0 || height <= 0 || renderer == null || x < 0 || y < 0)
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
			if (texture.GetWidth() != width || texture.GetHeight() != height)
				return null;
			var pixels = new byte[width * height * 4];
			gdk_texture_download(texture.Handle.DangerousGetHandle(), pixels, (nuint)(width * 4));
			var offset = (y * width + x) * 4;
			return pixels[offset + 3] < 240 ? null : (pixels[offset + 2], pixels[offset + 1], pixels[offset]);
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

		[StructLayout(LayoutKind.Sequential)]
		struct GdkRgba
		{
			public float Red, Green, Blue, Alpha;
		}

		[DllImport("libgtk-4.so.1")]
		static extern void gtk_widget_get_color(IntPtr widget, out GdkRgba color);

		[DllImport("libgtk-4.so.1")]
		static extern void gdk_texture_download(IntPtr texture, [Out] byte[] data, nuint stride);
	}

	sealed class GuardedPage : ContentPage
	{
		public int BackPressedCount { get; private set; }
		public bool AllowBack { get; set; }

		protected override bool OnBackButtonPressed()
		{
			BackPressedCount++;
			return !AllowBack;
		}
	}

	sealed class TestCommand : ICommand
	{
		bool _canRun = true;
		public List<object?> Executed { get; } = [];
		public bool CanRun
		{
			get => _canRun;
			set
			{
				_canRun = value;
				CanExecuteChanged?.Invoke(this, EventArgs.Empty);
			}
		}
		public event EventHandler? CanExecuteChanged;
		public bool CanExecute(object? parameter) => _canRun;
		public void Execute(object? parameter) => Executed.Add(parameter);
	}

	sealed class GtkTestSynchronizationContext : SynchronizationContext
	{
		public override void Post(SendOrPostCallback callback, object? state) =>
			GLib.Functions.IdleAdd(0, () => { callback(state); return false; });
	}

	public sealed class TestApplication : Application
	{
		protected override Window CreateWindow(IActivationState? activationState)
		{
			var home = new ShellSection { Title = "Home" };
			home.Items.Add(new ShellContent { Content = new ContentPage { Title = "Home root", Content = new Label { Text = "Home" } } });
			var other = new ShellSection { Title = "Other" };
			other.Items.Add(new ShellContent { Content = new ContentPage { Title = "Other root", Content = new Label { Text = "Other" } } });
			var item = new ShellItem();
			item.Items.Add(home);
			item.Items.Add(other);
			var shell = new Shell();
			shell.Items.Add(item);
			return new Window(shell);
		}
	}
}
