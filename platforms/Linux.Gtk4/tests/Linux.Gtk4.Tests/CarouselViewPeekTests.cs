using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class CarouselViewPeekTests
{
	const double Tolerance = 1.5;

	readonly record struct PageBox(bool Shown, double X, double Y, double Width, double Height);

	[GtkRuntimeFact]
	public void PeekAreaInsets_NarrowEachItemAndRevealTheNeighbours()
	{
		WithCarousel(3, carousel =>
		{
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			// A 320 point carousel with 40 point insets: 240 point items, the next one shows in the trailing inset.
			AwaitPages(carousel, "first item at the leading inset", pages =>
				Near(pages[0].X, 40) && Near(pages[0].Width, 240) && pages[1].Shown && Near(pages[1].X, 290) && !pages[2].Shown);

			carousel.Position = 1;
			AwaitPages(carousel, "second item with both neighbours peeking", pages =>
				pages[0].Shown && Near(pages[0].X, -210) && Near(pages[1].X, 40) && pages[2].Shown && Near(pages[2].X, 290));

			carousel.Position = 2;
			AwaitPages(carousel, "last item rests at the leading inset with nothing after it", pages =>
				pages[1].Shown && Near(pages[1].X, -210) && Near(pages[2].X, 40) && !pages[0].Shown);

			carousel.PeekAreaInsets = new Thickness(20, 0, 60, 0);
			AwaitPages(carousel, "live asymmetric insets", pages =>
				Near(pages[2].X, 20) && Near(pages[2].Width, 240) && pages[1].Shown && Near(pages[1].X, -230));

			carousel.Position = 0;
			((LinearItemsLayout)carousel.ItemsLayout).ItemSpacing = 30;
			AwaitPages(carousel, "live ItemSpacing", pages => Near(pages[0].X, 20) && Near(pages[1].X, 290) && pages[1].Shown);

			carousel.PeekAreaInsets = new Thickness(0);
			AwaitPages(carousel, "cleared insets give full-width items", pages =>
				Near(pages[0].X, 0) && Near(pages[0].Width, 320) && !pages[1].Shown);
		});
	}

	[GtkRuntimeFact]
	public void PeekAreaInsets_OnAVerticalCarouselNarrowItemsByTopAndBottomOnly()
	{
		WithCarousel(3, carousel =>
		{
			carousel.PeekAreaInsets = new Thickness(15, 20, 15, 20);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 6 };
		}, carousel =>
		{
			// Height 120: 80 point items from y=20, the next shows from y=106. Left and right don't count.
			AwaitPages(carousel, "first item inset from the top and bottom", pages =>
				Near(pages[0].Y, 20) && Near(pages[0].Height, 80) && Near(pages[0].X, 0) && Near(pages[0].Width, 320)
					&& pages[1].Shown && Near(pages[1].Y, 106) && !pages[2].Shown);

			carousel.Position = 1;
			AwaitPages(carousel, "second item with both neighbours peeking", pages =>
				pages[0].Shown && Near(pages[0].Y, -66) && Near(pages[1].Y, 20) && pages[2].Shown && Near(pages[2].Y, 106));
		});
	}

	[GtkRuntimeFact]
	public void PeekAreaInsets_WithLoop_WrapsTheNeighboursAndSwipesStillSnap()
	{
		WithCarousel(3, carousel =>
		{
			carousel.Loop = true;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			AwaitPages(carousel, "the last item peeks before the first", pages =>
				Near(pages[0].X, 40) && pages[2].Shown && Near(pages[2].X, -210) && pages[1].Shown && Near(pages[1].X, 290));

			var outer = (Gtk.Widget)carousel.Handler!.PlatformView!;
			using var controllers = outer.ObserveControllers();
			var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(i => controllers.GetObject((uint)i)).OfType<Gtk.GestureSwipe>());

			Swipe(-200, 0);
			Assert.Equal(1, carousel.Position);
			AwaitPages(carousel, "a swipe snaps to the next item", pages =>
				Near(pages[1].X, 40) && Near(pages[0].X, -210) && Near(pages[2].X, 290));

			Swipe(-200, 0);
			Swipe(-200, 0);
			Assert.Equal(0, carousel.Position);
			AwaitPages(carousel, "a swipe past the last item wraps to the first", pages =>
				Near(pages[0].X, 40) && Near(pages[1].X, 290) && pages[2].Shown && Near(pages[2].X, -210));

			Swipe(200, 0);
			Assert.Equal(2, carousel.Position);
			AwaitPages(carousel, "a swipe before the first item wraps to the last", pages =>
				Near(pages[2].X, 40) && Near(pages[0].X, 290) && Near(pages[1].X, -210));

			void Swipe(double velocityX, double velocityY) =>
				GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", velocityX, velocityY);
		});
	}

	static bool Near(double value, double expected) => Math.Abs(value - expected) <= Tolerance;

	static PageBox[] Boxes(CarouselView carousel)
	{
		var outer = (Gtk.Widget)carousel.Handler!.PlatformView!;
		var container = outer.GetFirstChild();
		var origin = Graphene.Point.Alloc();
		origin.Init(0, 0);
		return ((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().Select(view =>
		{
			// The page is whatever the carousel's container places: the item itself, or a host around it.
			var page = (Gtk.Widget)view.Handler!.PlatformView!;
			while (page.GetParent() is { } parent && !ReferenceEquals(parent, container))
				page = parent;
			return page.GetMapped() && page.GetAllocatedWidth() > 0 && page.ComputePoint(outer, origin, out var position)
				? new PageBox(true, position.X, position.Y, page.GetAllocatedWidth(), page.GetAllocatedHeight())
				: default;
		}).ToArray();
	}

	static void AwaitPages(CarouselView carousel, string expectation, Func<PageBox[], bool> condition)
	{
		PageBox[] pages = [];
		var timeout = Stopwatch.StartNew();
		while (timeout.Elapsed < TimeSpan.FromSeconds(5))
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			pages = Boxes(carousel);
			if (pages.Length > 0 && condition(pages))
				return;
			Thread.Sleep(10);
		}
		Assert.Fail($"Expected {expectation}; pages were {string.Join(", ", pages.Select(p => p.Shown ? $"[x={p.X:0.#} y={p.Y:0.#} {p.Width}x{p.Height}]" : "[hidden]"))}.");
	}

	static void WithCarousel(int count, Action<CarouselView> configure, Action<CarouselView> test)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var carousel = new CarouselView
		{
			WidthRequest = 320,
			HeightRequest = 120,
			Loop = false,
			ItemsSource = Enumerable.Range(0, count).Select(i => $"Item {i}").ToArray(),
			ItemTemplate = new DataTemplate(() =>
			{
				var entry = new Entry();
				entry.SetBinding(Entry.TextProperty, ".", BindingMode.OneWay);
				return entry;
			}),
		};
		configure(carousel);
		var root = new VerticalStackLayout { Children = { carousel } };
		var rootWidget = (Gtk.Widget)root.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(400, 240);
			window.SetChild(rootWidget);
			window.Present();
			test(carousel);
		}
		finally
		{
			window.SetChild(null);
			root.DisconnectHandlers();
			window.Destroy();
		}
	}
}
