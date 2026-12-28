using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

/// <summary>
/// An app can keep its window when the user closes it, for example to hide it to a tray icon. The MAUI window must then
/// stay connected; it is torn down only when GTK really closes the window.
/// </summary>
[Collection("GTK runtime")]
public class WindowCloseRequestTests
{
	[GtkRuntimeFact]
	public void CloseRequest_TearsDownTheMauiWindowOnlyWhenNotCancelled()
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				var app = new TestPlatformApplication();
				app.Run([]);
				Assert.Null(app.Failure);
				Assert.True(app.Completed, "The close checks did not complete.");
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
		public Exception? Failure { get; private set; }
		public bool Completed { get; private set; }
		protected override string ApplicationId => $"com.maui.closetest.p{Environment.ProcessId}";
		protected override bool CreateDesktopEntry => false;

		protected override MauiApp CreateMauiApp() =>
			MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<TestApplication>().Build();

		protected override void OnStarted() => GLib.Functions.IdleAdd(0, () =>
		{
			var native = Gio.Application.GetDefault()!;
			native.Hold();
			try
			{
				CancelledByHandler();
				HiddenByGtk();
				ClosedByTheApp();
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

			return false;
		});

		private void CancelledByHandler()
		{
			var (window, native, destroying) = CurrentWindow();
			var cancel = true;
			native.OnCloseRequest += (sender, _) =>
			{
				if (cancel)
					sender.SetVisible(false);
				return cancel;
			};

			native.Close();
			AssertAlive(window, native, destroying);
			native.Present();
			Assert.True(native.GetVisible());

			cancel = false;
			native.Close();
			AssertClosed(window, destroying);
		}

		private void HiddenByGtk()
		{
			var (window, native, destroying) = OpenWindow();
			native.SetHideOnClose(true);
			native.Close();
			AssertAlive(window, native, destroying);
			Assert.False(native.GetVisible());

			native.SetHideOnClose(false);
			native.Present();
			native.Close();
			AssertClosed(window, destroying);
		}

		// The app has decided already, so its own handler is not asked again.
		private void ClosedByTheApp()
		{
			var (window, native, destroying) = OpenWindow();
			native.OnCloseRequest += (_, _) => true;
			((Application)Application).CloseWindow(window);
			AssertClosed(window, destroying);
			Assert.Null(native.GetApplication());
		}

		private (Window Window, Gtk.Window Native, Func<int> Destroying) OpenWindow()
		{
			((Application)Application).OpenWindow(new Window(new ContentPage()));
			return CurrentWindow();
		}

		private (Window Window, Gtk.Window Native, Func<int> Destroying) CurrentWindow()
		{
			var window = Assert.Single(((Application)Application).Windows);
			var destroying = 0;
			window.Destroying += (_, _) => destroying++;
			return (window, Assert.IsType<Gtk.Window>(window.Handler!.PlatformView), () => destroying);
		}

		private void AssertAlive(Window window, Gtk.Window native, Func<int> destroying)
		{
			Assert.Equal(0, destroying());
			Assert.Same(window, Assert.Single(((Application)Application).Windows));
			Assert.Same(native, window.Handler!.PlatformView);
		}

		private void AssertClosed(Window window, Func<int> destroying)
		{
			Assert.Equal(1, destroying());
			Assert.Empty(((Application)Application).Windows);
			Assert.Null(window.Handler);
		}
	}

	public sealed class TestApplication : Application
	{
		protected override Window CreateWindow(IActivationState? activationState) =>
			activationState is null ? new(new ContentPage()) : base.CreateWindow(activationState);
	}
}
