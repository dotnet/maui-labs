using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class ShellTabBarVisibilityRuntimeTests(ITestOutputHelper output)
{
	[GtkRuntimeFact]
	public void Tabs_FollowTheDisplayedPagesEffectiveTabBarIsVisible()
	{
		var host = new TabBarTestHost(output);
		host.Run([]);
		Assert.Null(host.Failure);
		Assert.True(host.Completed);
	}

	sealed class TabBarTestHost(ITestOutputHelper output) : GtkMauiApplication
	{
		public Exception? Failure { get; private set; }
		public bool Completed { get; private set; }
		protected override string ApplicationId => $"com.maui.tests.shelltabbar.p{Environment.ProcessId}";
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
				var item = shell.CurrentItem;
				var home = item.Items[0];
				var other = item.Items[1];
				var homeContent = home.Items[0];
				var homePage = (Page)homeContent.Content;
				var root = (Gtk.Widget)shell.Handler!.PlatformView!;
				var notebook = (Gtk.Notebook)Find(root, w => w is Gtk.Notebook)!;

				string Describe() => string.Join(", ", new (string, BindableObject?)[] { ("page", shell.CurrentPage), ("content", shell.CurrentItem?.CurrentItem?.CurrentItem), ("section", shell.CurrentItem?.CurrentItem), ("item", shell.CurrentItem), ("shell", shell) }
					.Select(x => $"{x.Item1}={(x.Item2?.IsSet(Shell.TabBarIsVisibleProperty) == true ? Shell.GetTabBarIsVisible(x.Item2).ToString() : "unset")}")) + $" currentIsHome={ReferenceEquals(shell.CurrentPage, homePage)}";

				async Task Expect(bool tabs, string phase)
				{
					// The page sits below the tab strip only while it is shown.
					bool Matches() => notebook.GetShowTabs() == tabs
						&& shell.CurrentPage?.Handler?.PlatformView is Gtk.Widget page && page.GetMapped()
						&& (Y(page, root) > 20) == tabs;
					var deadline = DateTime.UtcNow.AddSeconds(5);
					while (!Matches())
					{
						if (DateTime.UtcNow > deadline)
							Assert.Fail($"Expected tabs={tabs} at {phase}; showTabs={notebook.GetShowTabs()}, page y={(shell.CurrentPage?.Handler?.PlatformView is Gtk.Widget p ? Y(p, root) : -1)}, {Describe()}");
						var frame = new TaskCompletionSource();
						GLib.Functions.TimeoutAdd(0, 16, () => { frame.SetResult(); return false; });
						await frame.Task;
					}
					var shown = (Gtk.Widget)shell.CurrentPage!.Handler!.PlatformView!;
					output.WriteLine($"{phase}: showTabs={notebook.GetShowTabs()} page y={Y(shown, root)}");
				}

				await Expect(true, "default");

				Shell.SetTabBarIsVisible(home, false);
				await Expect(false, "section-hides");

				// The page's own value comes first. Setting a value equal to the current one (true is
				// the default) raises no change, so the page goes through false.
				Shell.SetTabBarIsVisible(homePage, false);
				Shell.SetTabBarIsVisible(homePage, true);
				await Expect(true, "page-shows");
				Shell.SetTabBarIsVisible(homePage, false);
				homePage.ClearValue(Shell.TabBarIsVisibleProperty);
				await Expect(false, "page-cleared");

				// Switching sections resolves the new section's page.
				item.CurrentItem = other;
				await Expect(true, "other-section");
				item.CurrentItem = home;
				await Expect(false, "back-to-hidden-section");

				// A pushed page with its own value, then popping back.
				var detail = new ContentPage { Content = new Label { Text = "Detail" } };
				Shell.SetTabBarIsVisible(detail, true);
				await home.Navigation.PushAsync(detail, false);
				await Expect(true, "pushed-page-shows");
				await home.Navigation.PopAsync(false);
				await Expect(false, "popped");

				// ShellContent before ShellSection, ShellItem before Shell.
				Shell.SetTabBarIsVisible(homeContent, false);
				Shell.SetTabBarIsVisible(homeContent, true);
				await Expect(true, "content-shows");
				Shell.SetTabBarIsVisible(homeContent, false);
				homeContent.ClearValue(Shell.TabBarIsVisibleProperty);
				home.ClearValue(Shell.TabBarIsVisibleProperty);
				await Expect(true, "section-cleared");
				Shell.SetTabBarIsVisible(homeContent, false);
				await Expect(false, "content-hides");
				homeContent.ClearValue(Shell.TabBarIsVisibleProperty);
				await Expect(true, "content-cleared");
				Shell.SetTabBarIsVisible(homePage, false);
				await Expect(false, "page-hides");
				homePage.ClearValue(Shell.TabBarIsVisibleProperty);
				await Expect(true, "page-cleared-without-override");
				Shell.SetTabBarIsVisible(item, false);
				await Expect(false, "item-hides");
				item.ClearValue(Shell.TabBarIsVisibleProperty);
				await Expect(true, "item-cleared");
				Shell.SetTabBarIsVisible(shell, false);
				await Expect(false, "shell-hides");
				Shell.SetTabBarIsVisible(item, false);
				Shell.SetTabBarIsVisible(item, true);
				await Expect(true, "item-shows");
				Shell.SetTabBarIsVisible(item, false);
				item.ClearValue(Shell.TabBarIsVisibleProperty);
				await Expect(false, "item-cleared-to-shell");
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

	static float Y(Gtk.Widget widget, Gtk.Widget root)
	{
		var point = Graphene.Point.Alloc();
		point.Init(0, 0);
		return widget.ComputePoint(root, point, out var result) ? result.Y : -1;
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

	sealed class GtkTestSynchronizationContext : SynchronizationContext
	{
		public override void Post(SendOrPostCallback callback, object? state) =>
			GLib.Functions.IdleAdd(0, () => { callback(state); return false; });
	}

	public sealed class TestApplication : Application
	{
		protected override Window CreateWindow(IActivationState? activationState)
		{
			var item = new ShellItem { Route = "main" };
			foreach (var title in new[] { "Home", "Other" })
			{
				var tab = new Tab { Title = title, Route = title.ToLowerInvariant() };
				tab.Items.Add(new ShellContent { Content = new ContentPage { Content = new Label { Text = title } } });
				item.Items.Add(tab);
			}
			var shell = new Shell { FlyoutBehavior = FlyoutBehavior.Disabled };
			shell.Items.Add(item);
			return new Window(shell) { Width = 600, Height = 400 };
		}
	}
}
