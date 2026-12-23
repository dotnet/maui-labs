using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public sealed class AlertManagerRuntimeTests
{
	[GtkRuntimeFact]
	public void DialogResults_ArriveAfterTheNativeWindowCloses()
	{
		var host = new TestHost();
		host.Run([]);
		Assert.Null(host.Failure);
		Assert.True(host.Completed, "The dialog sequence did not finish.");
	}

	sealed class TestHost : GtkMauiApplication
	{
		public Exception? Failure { get; private set; }
		public bool Completed { get; private set; }
		protected override string ApplicationId => $"com.maui.tests.alerts.p{Environment.ProcessId}";
		protected override bool CreateDesktopEntry => false;
		protected override MauiApp CreateMauiApp() =>
			MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<TestApplication>().Build();

		protected override void OnStarted()
		{
			var window = ((TestApplication)Application).Windows[0];
			var main = (Gtk.Window)window.Handler!.PlatformView!;
			var app = main.GetApplication()!;
			RunDialogs(window.Page!, app, main);
		}

		async void RunDialogs(Page page, Gtk.Application app, Gtk.Window main)
		{
			var watchdog = GLib.Functions.TimeoutAdd(0, 10000, () =>
			{
				app.Quit();
				return false;
			});
			try
			{
				await CheckDialog("Save as", page.DisplayActionSheetAsync("Save as", "Cancel", null, "A", "B"), "B", "B");
				await CheckDialog("Close sheet", page.DisplayActionSheetAsync("Close sheet", "Cancel", null, "A"), null, "Cancel");
				await CheckDialog("Alert", page.DisplayAlertAsync("Alert", "Continue?", "Yes", "No"), "Yes", true);
				await CheckDialog("Close alert", page.DisplayAlertAsync("Close alert", "Continue?", "Yes", "No"), null, false);
				await CheckDialog("Prompt", page.DisplayPromptAsync("Prompt", "Name?", initialValue: "Maui"), "OK", "Maui");
				await CheckDialog<string?>("Close prompt", page.DisplayPromptAsync("Close prompt", "Name?"), null, null);
				await CheckDialog("Destroy sheet", page.DisplayActionSheetAsync("Destroy sheet", "Cancel", null, "A"), null, "Cancel", destroy: true);
				await CheckDialog("Destroy alert", page.DisplayAlertAsync("Destroy alert", "Continue?", "Yes", "No"), null, false, destroy: true);
				await CheckDialog<string?>("Destroy prompt", page.DisplayPromptAsync("Destroy prompt", "Name?"), null, null, destroy: true);
				Completed = true;
			}
			catch (Exception ex)
			{
				Failure = ex;
			}
			finally
			{
				GLib.Internal.Source.Remove(watchdog);
				app.Quit();
			}

			async Task CheckDialog<T>(string title, Task<T> result, string? buttonLabel, T expected, bool destroy = false)
			{
				Gtk.Window? dialog = null;
				GLib.Functions.TimeoutAdd(0, 16, () =>
				{
					var active = app.GetActiveWindow();
					if (active?.GetTitle() != title || !active.GetMapped())
						return true;

					dialog = active;
					if (destroy)
						dialog.Destroy();
					else if (buttonLabel is null)
						dialog.Close();
					else
						FindButton(dialog, buttonLabel)?.Activate();
					return false;
				});

				Assert.Equal(expected, await result);
				Assert.NotNull(dialog);
				Assert.False(dialog.GetMapped(), $"'{title}' was still mapped after its result arrived.");
				Assert.Same(main, app.GetActiveWindow());
			}
		}
	}

	static Gtk.Button? FindButton(Gtk.Widget root, string label)
	{
		if (root is Gtk.Button button && button.GetLabel() == label)
			return button;

		for (var child = root.GetFirstChild(); child is not null; child = child.GetNextSibling())
		{
			if (FindButton(child, label) is { } match)
				return match;
		}

		return null;
	}

	sealed class TestApplication : Application
	{
		protected override Window CreateWindow(IActivationState? activationState) =>
			new(new ContentPage()) { Title = "Main window" };
	}
}
