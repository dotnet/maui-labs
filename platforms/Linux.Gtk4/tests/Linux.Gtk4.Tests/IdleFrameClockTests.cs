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
public class IdleFrameClockTests(ITestOutputHelper output)
{
	static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(300);

	public enum PageContent { Layout, ContentView, ScrollView, CollectionView }

	[GtkRuntimeFact]
	public void Page_ProducesNoFramesWhileIdle_AndStillFollowsChanges()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		foreach (var kind in Enum.GetValues<PageContent>())
			CheckPage(new GtkMauiContext(app.Services), kind);
	}

	void CheckPage(GtkMauiContext context, PageContent kind)
	{
		var probe = new BoxView { HeightRequest = 30 };
		var layout = new VerticalStackLayout { Children = { probe, new Label { Text = "Idle" } } };
		var page = new ContentPage
		{
			Content = kind switch
			{
				PageContent.ContentView => new ContentView { Content = layout },
				PageContent.ScrollView => new ScrollView { Content = layout },
				PageContent.CollectionView => new CollectionView
				{
					Header = layout,
					ItemsSource = Enumerable.Range(0, 100).Select(i => $"Item {i}").ToArray(),
					ItemTemplate = new DataTemplate(() =>
					{
						var label = new Label();
						label.SetBinding(Label.TextProperty, ".");
						return new Grid { Children = { label } };
					}),
				},
				_ => layout,
			},
		};
		var native = (Gtk.Widget)page.ToPlatform(context);
		using var window = Gtk.Window.New();
		window.SetChild(native);
		window.SetDefaultSize(400, 300);
		window.Present();
		try
		{
			Gtk.Widget Probe() => (Gtk.Widget)probe.Handler!.PlatformView!;
			PumpUntil(() => Probe().GetAllocatedHeight() == 30 && page.Width == 400, $"{kind}: first layout");
			AssertRests("shown");

			if (kind != PageContent.CollectionView)
			{
				probe.HeightRequest = 50;
				PumpUntil(() => Probe().GetAllocatedHeight() == 50, $"{kind}: change while idle");
				AssertRests("after a change");
			}

			window.SetDefaultSize(520, 340);
			PumpUntil(() => page.Width == 520 && page.Height == 340 && Probe().GetAllocatedWidth() > 420, $"{kind}: resize while idle");
			AssertRests("after a resize");

			window.SetVisible(false);
			AssertRests("hidden");
			if (kind != PageContent.CollectionView)
				probe.HeightRequest = 70;
			window.SetVisible(true);
			PumpUntil(() => Probe().GetMapped() && (kind == PageContent.CollectionView || Probe().GetAllocatedHeight() == 70),
				$"{kind}: shown again");
			AssertRests("shown again");
		}
		finally
		{
			window.SetChild(null);
			page.Handler?.DisconnectHandler();
			window.Destroy();
		}

		// The frame counter only goes up when GTK produces a frame.
		void AssertRests(string state)
		{
			var clock = window.GetFrameClock()!;
			var last = clock.GetFrameCounter();
			var quiet = Stopwatch.StartNew();
			var turns = 0;
			PumpUntil(() =>
			{
				if (clock.GetFrameCounter() is var now && now != last)
				{
					last = now;
					quiet.Restart();
					turns = 0;
				}
				// The turns make sure that GTK had its chance, also when a busy machine paused the test.
				return ++turns > 100 && quiet.Elapsed >= Rest;
			}, $"{kind}: no frames while {state}");
			output.WriteLine($"{kind}, {state}: idle after {last} frames.");
		}
	}

	static void PumpUntil(Func<bool> condition, string what)
	{
		var timer = Stopwatch.StartNew();
		while (!condition())
		{
			Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Timed out: {what}.");
			g_main_context_iteration(IntPtr.Zero, false);
			Thread.Sleep(1);
		}
	}

	[DllImport("libglib-2.0.so.0")]
	[return: MarshalAs(UnmanagedType.Bool)]
	static extern bool g_main_context_iteration(IntPtr context, [MarshalAs(UnmanagedType.Bool)] bool mayBlock);
}
