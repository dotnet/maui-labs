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
		using var app = CreateApp();
		foreach (var kind in Enum.GetValues<PageContent>())
			CheckPage(new GtkMauiContext(app.Services), kind);
	}

	[GtkRuntimeFact]
	public void ScrollView_LaysOutItsContentAgain_WhenTheOrientationChangesWhileIdle()
	{
		using var app = CreateApp();
		var context = new GtkMauiContext(app.Services);
		foreach (bool layoutRoot in new[] { false, true })
		{
			// In both cases the scroll bar settings already gave GTK the policies of the new orientation.
			CheckOrientation(context, layoutRoot, ScrollOrientation.Vertical, ScrollOrientation.Both, ScrollBarVisibility.Default);
			CheckOrientation(context, layoutRoot, ScrollOrientation.Both, ScrollOrientation.Vertical, ScrollBarVisibility.Never);
		}
	}

	void CheckOrientation(GtkMauiContext context, bool layoutRoot, ScrollOrientation from, ScrollOrientation to, ScrollBarVisibility horizontalBar)
	{
		var panels = new List<GtkLayoutPanel>();
		var content = TrackPanel(new VerticalStackLayout { Children = { new BoxView { WidthRequest = 1200, HeightRequest = 30 } } }, panels);
		var scroll = new ScrollView
		{
			Content = layoutRoot ? content : TrackPanel(new ContentView { Content = content }, panels),
			Orientation = from,
			HorizontalScrollBarVisibility = horizontalBar,
		};
		var what = $"{content.Parent!.GetType().Name}, {from} to {to}";
		using var window = Show((Gtk.Widget)scroll.ToPlatform(context));
		try
		{
			PumpUntil(() => content.Width == WidthFor(from), $"{what}: first layout");
			AssertRests(window, $"{what}, shown");

			scroll.Orientation = to;
			PumpUntil(() => content.Width == WidthFor(to), $"{what}: change while idle");
			AssertRests(window, $"{what}, after the change");
		}
		finally
		{
			Close(window, scroll, panels);
		}

		static double WidthFor(ScrollOrientation orientation) => orientation == ScrollOrientation.Both ? 1200 : 400;
	}

	[GtkRuntimeFact]
	public void Layout_ArrangesItsChildrenAgain_WhenItReturnsFromAnotherPanelAtTheSameSize()
	{
		using var app = CreateApp();
		var panels = new List<GtkLayoutPanel>();
		var child = new BoxView { HeightRequest = 30 };
		var layout = TrackPanel(new VerticalStackLayout { Children = { child } }, panels);
		var native = (GtkLayoutPanel)layout.ToPlatform(new GtkMauiContext(app.Services));
		var nativeChild = (Gtk.Widget)child.Handler!.PlatformView!;
		using var window = Show(native);
		using var otherOwner = GtkLayoutPanel.NewWithProperties([]);
		try
		{
			PumpUntil(() => HasSize(400, 30), "first layout");
			AssertRests(window, "as root");

			window.SetChild(null);
			otherOwner.AddChild(native);
			otherOwner.SetChildBounds(native, 0, 0, 400, 300);
			native.SetChildBounds(nativeChild, 0, 0, 77, 11);
			window.SetChild(otherOwner);
			PumpUntil(() => HasSize(77, 11), "arranged by another owner");
			AssertRests(window, "in another panel");

			window.SetChild(null);
			otherOwner.RemoveChild(native);
			window.SetChild(native);
			PumpUntil(() => HasSize(400, 30), "root again");
			AssertRests(window, "as root again");
		}
		finally
		{
			Close(window, layout, panels);
		}

		bool HasSize(int width, int height) =>
			nativeChild.GetAllocatedWidth() == width && nativeChild.GetAllocatedHeight() == height;
	}

	[GtkRuntimeFact]
	public void Page_FollowsAResizeWhileIdle_AfterItMovedToAnotherWindow()
	{
		using var app = CreateApp();
		var panels = new List<GtkLayoutPanel>();
		var child = new BoxView { HeightRequest = 30 };
		var layout = TrackPanel(new VerticalStackLayout { Children = { child } }, panels);
		var page = new ContentPage { Content = layout };
		var native = (Gtk.Widget)page.ToPlatform(new GtkMauiContext(app.Services));
		var nativeChild = (Gtk.Widget)child.Handler!.PlatformView!;
		using var firstWindow = Show(native);
		Gtk.Window? secondWindow = null;
		try
		{
			PumpUntil(() => HasWidth(400), "first layout");
			AssertRests(firstWindow, "in the first window");

			// The first window stays open, so its frame clock is still there to be watched by mistake.
			firstWindow.SetChild(null);
			secondWindow = Show(native);
			PumpUntil(() => native.GetMapped() && HasWidth(400), "moved to the second window");
			AssertRests(secondWindow, "in the second window");

			secondWindow.SetDefaultSize(520, 340);
			PumpUntil(() => HasWidth(520), "resize while idle in the second window");
			AssertRests(secondWindow, "in the second window, after a resize");
		}
		finally
		{
			Close(secondWindow ?? firstWindow, page, panels);
			if (secondWindow != null)
			{
				firstWindow.Destroy();
				secondWindow.Dispose();
			}
		}

		bool HasWidth(int width) => page.Width == width && nativeChild.GetAllocatedWidth() == width;
	}

	void CheckPage(GtkMauiContext context, PageContent kind)
	{
		var panels = new List<GtkLayoutPanel>();
		var rows = new List<Grid>();
		var probe = new BoxView { HeightRequest = 30 };
		var layout = TrackPanel(new VerticalStackLayout { Children = { probe, new Label { Text = "Idle" } } }, panels);
		var page = new ContentPage
		{
			Content = kind switch
			{
				PageContent.ContentView => TrackPanel(new ContentView { Content = layout }, panels),
				PageContent.ScrollView => new ScrollView { Content = layout },
				PageContent.CollectionView => new CollectionView
				{
					Header = layout,
					// Long enough to need fewer lines in the wider window.
					ItemsSource = Enumerable.Range(0, 100)
						.Select(i => $"Item {i}" + string.Concat(Enumerable.Repeat(" with words to wrap", 16))).ToArray(),
					ItemTemplate = new DataTemplate(() =>
					{
						var label = new Label { LineBreakMode = LineBreakMode.WordWrap };
						label.SetBinding(Label.TextProperty, ".");
						var row = TrackPanel(new Grid { Children = { label } }, panels);
						rows.Add(row);
						return row;
					}),
				},
				_ => layout,
			},
		};
		using var window = Show((Gtk.Widget)page.ToPlatform(context));
		try
		{
			Gtk.Widget Probe() => (Gtk.Widget)probe.Handler!.PlatformView!;
			PumpUntil(() => Probe().GetAllocatedHeight() == 30 && page.Width == 400, $"{kind}: first layout");
			AssertRests(window, $"{kind}, shown");

			if (kind != PageContent.CollectionView)
			{
				probe.HeightRequest = 50;
				PumpUntil(() => Probe().GetAllocatedHeight() == 50, $"{kind}: change while idle");
				AssertRests(window, $"{kind}, after a change");
			}

			var row = rows.FirstOrDefault(IsMapped);
			var rowHeight = row?.Height;
			window.SetDefaultSize(520, 340);
			PumpUntil(() => page.Width == 520 && page.Height == 340 && Probe().GetAllocatedWidth() > 420, $"{kind}: resize while idle");
			if (kind == PageContent.CollectionView)
			{
				// GTK gives the row its new width by itself; its MAUI content has to follow.
				Assert.NotNull(row);
				PumpUntil(() => IsMapped(row) && row.Height < rowHeight && rows.Where(IsMapped).All(FillsItsRow),
					$"{kind}: rows follow a resize while idle");
			}
			AssertRests(window, $"{kind}, after a resize");

			window.SetVisible(false);
			AssertRests(window, $"{kind}, hidden");
			if (kind != PageContent.CollectionView)
				probe.HeightRequest = 70;
			window.SetVisible(true);
			PumpUntil(() => Probe().GetMapped() && (kind == PageContent.CollectionView || Probe().GetAllocatedHeight() == 70),
				$"{kind}: shown again");
			AssertRests(window, $"{kind}, shown again");
		}
		finally
		{
			Close(window, page, panels);
		}

		static bool IsMapped(Grid row) => row.Handler?.PlatformView is Gtk.Widget native && native.GetMapped();

		static bool FillsItsRow(Grid row)
		{
			var width = ((Gtk.Widget)row.Handler!.PlatformView!).GetAllocatedWidth();
			var label = (Label)row.Children[0];
			return width > 420 && row.Width == width && label.Width == width &&
				((Gtk.Widget)label.Handler!.PlatformView!).GetAllocatedWidth() == width;
		}
	}

	static MauiApp CreateApp()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		return MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
	}

	static Gtk.Window Show(Gtk.Widget content)
	{
		var window = Gtk.Window.New();
		window.SetChild(content);
		window.SetDefaultSize(400, 300);
		window.Present();
		return window;
	}

	// A list disconnects a row that it no longer shows, so the panels are collected when they are made.
	static T TrackPanel<T>(T view, List<GtkLayoutPanel> panels) where T : VisualElement
	{
		view.HandlerChanged += (_, _) =>
		{
			if (view.Handler?.PlatformView is GtkLayoutPanel panel)
				panels.Add(panel);
		};
		return view;
	}

	static void Close(Gtk.Window window, VisualElement root, List<GtkLayoutPanel> panels)
	{
		window.SetChild(null);
		window.Destroy();
		root.DisconnectHandlers();
		foreach (var panel in panels)
			panel.Dispose();
	}

	// The frame counter only goes up when GTK produces a frame.
	void AssertRests(Gtk.Window window, string state)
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
		}, $"{state}: no frames");
		output.WriteLine($"{state}: idle after {last} frames.");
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
