using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.LifecycleEvents;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

/// <summary>
/// Starting a program again activates the process that already runs, because GApplication is single-instance.
/// That must show the window that is there, not build a second MauiApp, Application and window in the same process.
/// </summary>
[Collection("GTK runtime")]
public class ApplicationActivationTests
{
	[GtkRuntimeFact]
	public void SecondActivation_ReusesTheRunningApplication()
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				var app = new TestPlatformApplication();
				app.Run([]);
				Assert.Null(app.Failure);
				Assert.True(app.Completed, "The activation checks did not complete.");
			}
			catch (Exception ex)
			{
				failure = ex;
			}
		}) { IsBackground = true };

		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "GTK main loop did not exit within two minutes.");
		Assert.Null(failure);
	}

	private sealed class TestPlatformApplication : GtkMauiApplication
	{
		private int _mauiApps;
		private int _started;
		private int _activatedEvents;

		public Exception? Failure { get; private set; }
		public bool Completed { get; private set; }
		protected override string ApplicationId => $"com.maui.activationtest.p{Environment.ProcessId}";
		protected override bool CreateDesktopEntry => false;

		protected override MauiApp CreateMauiApp()
		{
			_mauiApps++;
			return MauiApp.CreateBuilder()
				.UseMauiAppLinuxGtk4<TestApplication>()
				.ConfigureLifecycleEvents(events => events.AddGtk(gtk => gtk.OnApplicationActivated(_ => _activatedEvents++)))
				.Build();
		}

		protected override void OnStarted()
		{
			// Activate only after the first activation has returned, as a second launch does.
			if (++_started == 1)
				GLib.Functions.IdleAdd(0, () =>
				{
					Check();
					return false;
				});
		}

		private void Check()
		{
			var native = (Gtk.Application)Gio.Application.GetDefault()!;
			try
			{
				var app = (TestApplication)Application;
				var services = Services;
				var window = Assert.IsType<Gtk.Window>(Assert.Single(app.Windows).Handler!.PlatformView);

				window.SetVisible(false);
				native.Activate();

				Assert.True(window.GetVisible(), "A second activation must show the window that is there.");
				Assert.Same(window, Assert.Single(app.Windows).Handler!.PlatformView);
				Assert.Same(app, Application);
				Assert.Same(app, Microsoft.Maui.Controls.Application.Current);
				Assert.Same(services, Services);
				Assert.Equal(1, app.WindowsCreated);
				Assert.Equal(1, _mauiApps);
				Assert.Equal(1, _started);
				Assert.Equal(2, _activatedEvents);

				// Without a hold, GTK ends the application with its last window.
				native.Hold();
				window.Close();
				Assert.Empty(app.Windows);
				native.Activate();

				Assert.NotSame(window, Assert.Single(app.Windows).Handler!.PlatformView);
				Assert.Equal(2, app.WindowsCreated);
				Assert.Equal(1, _mauiApps);
				Completed = true;
			}
			catch (Exception ex)
			{
				Failure = ex;
			}
			finally
			{
				native.Quit();
			}
		}
	}

	public sealed class TestApplication : Application
	{
		public int WindowsCreated { get; private set; }

		protected override Window CreateWindow(IActivationState? activationState)
		{
			WindowsCreated++;
			return new(new ContentPage { Content = new Label { Text = "Activation" } });
		}
	}
}
