using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class SwipeViewHandlerTests
{
	[GtkRuntimeFact]
	public void Content_MeasuresAndArrangesAtDesiredSize_WithPadding_AndIsVisible()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();

		var box = new BoxView
		{
			Color = Colors.Teal,
			WidthRequest = 180,
			HeightRequest = 64,
		};
		var label = new Label
		{
			Text = "Inbox row",
			HeightRequest = 24,
		};
		var contentLayout = new VerticalStackLayout
		{
			Spacing = 4,
			Children = { label, box },
		};

		var swipeView = new SwipeView
		{
			Padding = new Thickness(12, 8),
			HorizontalOptions = LayoutOptions.Start,
			Content = contentLayout,
			LeftItems =
			[
				new SwipeItem { Text = "Archive", BackgroundColor = Colors.Green },
			],
		};

		var host = new VerticalStackLayout
		{
			WidthRequest = 400,
			Children = { swipeView },
		};

		var context = new GtkMauiContext(app.Services);
		var hostWidget = (Gtk.Widget)host.ToPlatform(context);
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(440, 260);
			window.SetChild(hostWidget);
			window.Present();

			// Content desired size: width = 180, height = 24 + 4 + 64 = 92; with Padding(12, 8): 204 x 108.
			var expectedContentSize = ((IView)contentLayout).Measure(400 - 24, double.PositiveInfinity);
			var expectedSwipeDesired = ((IView)swipeView).Measure(400, double.PositiveInfinity);
			Assert.True(expectedSwipeDesired.Height >= 108, $"Expected SwipeView desired height >= 108, got {expectedSwipeDesired.Height}.");

			Gtk.Widget? swipePlatform = null;
			Gtk.Widget? contentPlatform = null;
			Gtk.Widget? boxPlatform = null;
			WaitUntil(() =>
			{
				swipePlatform = swipeView.Handler?.PlatformView as Gtk.Widget;
				contentPlatform = contentLayout.Handler?.PlatformView as Gtk.Widget;
				boxPlatform = box.Handler?.PlatformView as Gtk.Widget;
				return swipePlatform != null
					&& contentPlatform != null
					&& boxPlatform != null
					&& swipePlatform.GetMapped()
					&& contentPlatform.GetMapped()
					&& boxPlatform.GetMapped()
					&& swipePlatform.GetAllocatedHeight() >= (int)expectedSwipeDesired.Height
					&& contentPlatform.GetAllocatedWidth() == (int)expectedContentSize.Width
					&& contentPlatform.GetAllocatedHeight() == (int)expectedContentSize.Height;
			}, () =>
			{
				var sw = swipePlatform?.GetAllocatedWidth() ?? 0;
				var sh = swipePlatform?.GetAllocatedHeight() ?? 0;
				var cw = contentPlatform?.GetAllocatedWidth() ?? 0;
				var ch = contentPlatform?.GetAllocatedHeight() ?? 0;
				return $"Expected SwipeView ({expectedSwipeDesired.Width}x{expectedSwipeDesired.Height}) and content ({expectedContentSize.Width}x{expectedContentSize.Height}) allocations to match desired size; got swipe={sw}x{sh}, content={cw}x{ch}.";
			});

			Assert.True(contentPlatform!.GetVisible());
			Assert.Equal(1.0, contentPlatform.GetOpacity(), 2);
			Assert.Equal(12, contentLayout.Frame.X, 1);
			Assert.Equal(8, contentLayout.Frame.Y, 1);
			Assert.Equal(expectedContentSize.Width, contentLayout.Frame.Width, 1);
			Assert.Equal(expectedContentSize.Height, contentLayout.Frame.Height, 1);
			Assert.Equal(180, boxPlatform!.GetAllocatedWidth());
			Assert.Equal(64, boxPlatform.GetAllocatedHeight());
		}
		finally
		{
			window.SetChild(null);
			host.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void SwipeItemView_And_OpenCloseRequests_RevealAndHideItems()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();

		var actionButton = new Button { Text = "+", WidthRequest = 44 };
		var swipeItemView = new SwipeItemView
		{
			BackgroundColor = Colors.LightGray,
			Content = new HorizontalStackLayout
			{
				Padding = new Thickness(8, 0),
				Children = { actionButton },
			},
		};

		var contentGrid = new Grid
		{
			Padding = new Thickness(16, 12),
			Children = { new Label { Text = "Espresso", HeightRequest = 32 } },
		};

		var swipeView = new SwipeView
		{
			WidthRequest = 360,
			Content = contentGrid,
			LeftItems =
			[
				new SwipeItem { Text = "Pin", BackgroundColor = Colors.Blue },
			],
			RightItems = new SwipeItems([swipeItemView])
			{
				SwipeBehaviorOnInvoked = SwipeBehaviorOnInvoked.RemainOpen,
			},
		};

		var host = new VerticalStackLayout { Children = { swipeView } };
		var context = new GtkMauiContext(app.Services);
		var hostWidget = (Gtk.Widget)host.ToPlatform(context);
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(400, 200);
			window.SetChild(hostWidget);
			window.Present();

			WaitUntil(() =>
			{
				var w = contentGrid.Handler?.PlatformView as Gtk.Widget;
				return w != null && w.GetMapped() && w.GetAllocatedHeight() >= 56;
			}, () => $"SwipeView content did not allocate; height={(contentGrid.Handler?.PlatformView as Gtk.Widget)?.GetAllocatedHeight() ?? 0}.");

			ISwipeView iswipe = swipeView;
			swipeView.Open(OpenSwipeItem.RightItems);
			WaitUntil(() =>
			{
				var btnWidget = actionButton.Handler?.PlatformView as Gtk.Widget;
				return iswipe.IsOpen && btnWidget is not null && btnWidget.GetMapped() && btnWidget.GetAllocatedWidth() >= 44;
			}, () => "Expected RightItems SwipeItemView child button to be realized and mapped when opened.");

			swipeView.Close();
			Assert.False(iswipe.IsOpen);

			swipeView.Open(OpenSwipeItem.LeftItems);
			Assert.True(iswipe.IsOpen);

			swipeView.Close();
			Assert.False(iswipe.IsOpen);
		}
		finally
		{
			window.SetChild(null);
			host.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void SwipeItemView_ReleaseInvokesOnceAndHonorsCloseBehavior()
	{
		var commands = 0;
		var invoked = 0;
		var action = new SwipeItemView
		{
			Content = new Label { Text = "Archive", WidthRequest = 80 },
			Command = new Command(() => commands++),
		};
		action.Invoked += (_, _) => invoked++;

		var items = new SwipeItems([action]) { SwipeBehaviorOnInvoked = SwipeBehaviorOnInvoked.RemainOpen };
		var swipe = new SwipeView { Content = new Label { Text = "Inbox" }, LeftItems = items };
		WithSwipeView(swipe, _ =>
		{
			var widget = Assert.IsAssignableFrom<Gtk.Widget>(action.Handler?.PlatformView);
			var clicks = Controllers<Gtk.GestureClick>(widget);
			swipe.Open(OpenSwipeItem.LeftItems);
			Release();
			Assert.Equal(1, commands);
			Assert.Equal(1, invoked);
			Assert.True(((ISwipeView)swipe).IsOpen);

			items.SwipeBehaviorOnInvoked = SwipeBehaviorOnInvoked.Close;
			clicks = Controllers<Gtk.GestureClick>(Assert.IsAssignableFrom<Gtk.Widget>(action.Handler?.PlatformView));
			swipe.Open(OpenSwipeItem.LeftItems);
			Release();
			Assert.Equal(2, commands);
			Assert.Equal(2, invoked);
			Assert.False(((ISwipeView)swipe).IsOpen);

			swipe.LeftItems = new SwipeItems();
			Assert.All(clicks, gesture => Assert.Null(gesture.GetWidget()));

			void Release()
			{
				foreach (var gesture in clicks)
					GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureClick.GetGType(), "released", 15, 15, pressCount: 1);
			}
		});
	}

	[GtkRuntimeFact]
	public void Drag_StartsOnlyAfterHorizontalSlopAndKeepsTheAxis()
	{
		var swipe = new SwipeView
		{
			Content = new Label { Text = "Inbox" },
			LeftItems = [new SwipeItem { Text = "Archive" }],
		};
		var events = new List<string>();
		swipe.SwipeStarted += (_, _) => events.Add("Started");
		swipe.SwipeChanging += (_, _) => events.Add("Changing");
		swipe.SwipeEnded += (_, _) => events.Add("Ended");

		WithSwipeView(swipe, widget =>
		{
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			foreach (var (x, y) in new[] { (7.0, 0.0), (65.0, 90.0), (55.0, 55.0) })
			{
				Emit("drag-begin", 0, 0);
				Emit("drag-update", x, y);
				Emit("drag-end", x, y);
				Assert.Empty(events);
				Assert.False(((ISwipeView)swipe).IsOpen);
			}

			Emit("drag-begin", 0, 0);
			Emit("drag-update", 18, 3);
			Emit("drag-update", 65, 80);
			Emit("drag-end", 65, 80);
			Assert.Equal(new[] { "Started", "Changing", "Changing", "Ended" }, events);
			Assert.True(((ISwipeView)swipe).IsOpen);

			void Emit(string signal, double x, double y) =>
				GtkSignalAssertions.EmitPointerSignal(drag, Gtk.GestureDrag.GetGType(), signal, x, y);
		});
	}

	static void WithSwipeView(SwipeView swipe, Action<Gtk.Widget> test)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var widget = (Gtk.Widget)swipe.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			test(widget);
		}
		finally
		{
			swipe.DisconnectHandlers();
		}
	}

	static T[] Controllers<T>(Gtk.Widget widget)
	{
		using var controllers = widget.ObserveControllers();
		return Enumerable.Range(0, (int)controllers.GetNItems())
			.Select(i => controllers.GetObject((uint)i)).OfType<T>().ToArray();
	}

	static void WaitUntil(Func<bool> condition, Func<string>? failureMessage = null)
	{
		var timeout = Stopwatch.StartNew();
		while (!condition() && timeout.Elapsed < TimeSpan.FromSeconds(5))
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
		}
		Assert.True(condition(), failureMessage?.Invoke() ?? "GTK did not realize the expected condition before the timeout.");
	}
}
