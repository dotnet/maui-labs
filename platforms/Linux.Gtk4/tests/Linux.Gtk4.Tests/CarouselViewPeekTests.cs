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

	[GtkRuntimeFact]
	public void ItemLayoutInvalidation_RearrangesAVisiblePageThatKeepsItsSize()
	{
		var stacks = new List<VerticalStackLayout>();
		var added = new Entry();
		WithCarousel(2, carousel =>
		{
			carousel.Loop = false;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemTemplate = new DataTemplate(() =>
			{
				var stack = new VerticalStackLayout { Children = { new Entry() } };
				stacks.Add(stack);
				return stack;
			});
		}, carousel =>
		{
			AwaitFirstTemplateRoot(carousel, stacks);
			Assert.Equal(2, stacks.Count);
			Settle();

			// The page keeps its 320 x 120 size; only its content grows.
			stacks[1].Children.Add(added);
			var native = (Gtk.Widget)added.Handler!.PlatformView!;
			var timeout = Stopwatch.StartNew();
			while (timeout.Elapsed < TimeSpan.FromSeconds(5) && !(native.GetMapped() && native.GetAllocatedWidth() >= 200))
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);
				Thread.Sleep(10);
			}
			var outer = (Gtk.Widget)carousel.Handler!.PlatformView!;
			var origin = Graphene.Point.Alloc();
			origin.Init(0, 0);
			var first = (Gtk.Widget)((Entry)stacks[1].Children[0]).Handler!.PlatformView!;
			Assert.True(first.ComputePoint(outer, origin, out var firstPosition));
			Assert.True(native.ComputePoint(outer, origin, out var addedPosition));
			Assert.True(native.GetMapped() && native.GetAllocatedWidth() >= 200 && addedPosition.Y >= firstPosition.Y + first.GetAllocatedHeight() - Tolerance,
				$"The child added to a visible page was never arranged; it is {native.GetAllocatedWidth()} x {native.GetAllocatedHeight()} at y={addedPosition.Y} (first entry y={firstPosition.Y}, h={first.GetAllocatedHeight()}).");
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_DuringASlide_KeepsTheSlideAndLandsOnTheSelectedItem()
	{
		var items = new System.Collections.ObjectModel.ObservableCollection<string>(new[] { "A", "B", "C", "D" });
		WithCarousel(0, carousel =>
		{
			carousel.Loop = false;
			carousel.ItemsSource = items;
		}, carousel =>
		{
			AwaitPages(carousel, "first item shown", pages => pages[0].Shown && Near(pages[0].X, 0));
			var handler = (Handlers.CarouselViewHandler)carousel.Handler!;

			carousel.Position = 3;
			Assert.True(handler.IsSliding, "Selecting an item slides to it.");
			items.Add("E");
			Assert.True(handler.IsSliding, "Adding an item to the end ended the slide.");
			items.Insert(0, "Z");
			Assert.True(handler.IsSliding, "Inserting an item before the selection ended the slide.");

			// Pages are listed in the order their views were created, which isn't the order of the items.
			int selected = ((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().ToList().FindIndex(e => (string?)e.BindingContext == "D");
			AwaitPages(carousel, "the selected item at rest", pages =>
				pages.Length == 6 && pages[selected].Shown && Near(pages[selected].X, 0) && pages.Count(p => p.Shown) == 1);
			Assert.Equal(4, carousel.Position);
			Assert.Equal("D", carousel.CurrentItem);
		});
	}

	[GtkRuntimeFact]
	public void KeyboardFocus_InANeighbourPage_BringsThatPageIntoView()
	{
		Entry? second = null;
		WithCarousel(3, carousel =>
		{
			carousel.Loop = false;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			AwaitPages(carousel, "second item peeking", pages => pages.Length == 3 && pages[1].Shown && Near(pages[1].X, 290));
			second = ((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().ElementAt(1);

			// Tab can land on a control in the peeking sliver; that page must come into view rather than keep a
			// focused control that is mostly clipped.
			((Gtk.Widget)second.Handler!.PlatformView!).GrabFocus();
			var timeout = Stopwatch.StartNew();
			while (timeout.Elapsed < TimeSpan.FromSeconds(5) && carousel.Position != 1)
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);
				Thread.Sleep(10);
			}
			Assert.Equal(1, carousel.Position);
			AwaitPages(carousel, "the focused page at the leading inset", pages => Near(pages[1].X, 40));
		});
	}

	[GtkRuntimeFact]
	public void TwoItemLoop_ShowsTheRepeatedNeighbourOnBothSidesAndKeepsTheSwipeDirection()
	{
		WithCarousel(2, carousel =>
		{
			carousel.Loop = true;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			AwaitPages(carousel, "the other item peeking on the right", pages => Near(pages[0].X, 40) && pages[1].Shown && Near(pages[1].X, 290));
			var container = ((Gtk.Widget)carousel.Handler!.PlatformView!).GetFirstChild()!;
			Assert.Contains(-210, Ghosts(carousel, container), new NearComparer());

			var outer = (Gtk.Widget)carousel.Handler!.PlatformView!;
			using var controllers = outer.ObserveControllers();
			var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(i => controllers.GetObject((uint)i)).OfType<Gtk.GestureSwipe>());
			var handler = (Handlers.CarouselViewHandler)carousel.Handler!;

			// A backwards swipe brings the other item in from the left.
			GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", 200, 0);
			Assert.Equal(1, carousel.Position);
			var samples = new List<double>();
			var timeout = Stopwatch.StartNew();
			while (timeout.Elapsed < TimeSpan.FromSeconds(5) && handler.IsSliding)
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);
				var pages = Boxes(carousel);
				if (pages[1].Shown)
					samples.Add(pages[1].X);
				Thread.Sleep(5);
			}
			Assert.DoesNotContain(samples, x => x > 40 + Tolerance && x < 290 - Tolerance);
			AwaitPages(carousel, "the other item at rest", pages => Near(pages[1].X, 40) && Near(pages[0].X, 290));
		});
	}

	[GtkRuntimeFact]
	public void RightToLeft_MirrorsTheStripAndTheSwipeDirection()
	{
		WithCarousel(3, carousel =>
		{
			carousel.Loop = false;
			carousel.FlowDirection = FlowDirection.RightToLeft;
			carousel.PeekAreaInsets = new Thickness(20, 0, 60, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			// The first item rests at the leading (right) inset and the next one peeks in from the left.
			AwaitPages(carousel, "mirrored first item with the next one on the left", pages =>
				Near(pages[0].X, 60) && Near(pages[0].Width, 240) && pages[1].Shown && Near(pages[1].X, -190) && !pages[2].Shown);

			var outer = (Gtk.Widget)carousel.Handler!.PlatformView!;
			using var controllers = outer.ObserveControllers();
			var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(i => controllers.GetObject((uint)i)).OfType<Gtk.GestureSwipe>());

			GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", 200, 0);
			Assert.Equal(1, carousel.Position);
			AwaitPages(carousel, "the next item snapped to the leading inset", pages =>
				Near(pages[1].X, 60) && pages[0].Shown && Near(pages[0].X, 310));
		});
	}

	static void Settle()
	{
		for (int i = 0; i < 40; i++)
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
		}
	}

	sealed class RemoveOnMeasureView : ContentView
	{
		public static Action<RemoveOnMeasureView>? MeasureHook;

		protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
		{
			MeasureHook?.Invoke(this);
			return base.MeasureOverride(widthConstraint, heightConstraint);
		}
	}

	[GtkRuntimeFact]
	public void LayoutPass_SuspendedInAppCodeThatRemovesAPage_DoesNotRecreateItsRepeatedPicture()
	{
		var items = new System.Collections.ObjectModel.ObservableCollection<string>(new[] { "A", "B" });
		WithCarousel(0, carousel =>
		{
			carousel.Loop = true;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
			carousel.ItemsSource = items;
			carousel.ItemTemplate = new DataTemplate(() => new RemoveOnMeasureView { Content = new Entry() });
		}, carousel =>
		{
			var container = ((Gtk.Widget)carousel.Handler!.PlatformView!).GetFirstChild()!;
			var timeout = Stopwatch.StartNew();
			while (timeout.Elapsed < TimeSpan.FromSeconds(5) && Ghosts(carousel, container).Count == 0)
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);
				Thread.Sleep(10);
			}
			Assert.NotEmpty(Ghosts(carousel, container));
			Settle();

			// Measuring B, while it is laid out again, removes B.
			var viewB = ((IVisualTreeElement)carousel).GetVisualChildren().OfType<RemoveOnMeasureView>().Single(v => (string?)v.BindingContext == "B");
			RemoveOnMeasureView.MeasureHook = view =>
			{
				if (!ReferenceEquals(view, viewB))
					return;
				RemoveOnMeasureView.MeasureHook = null;
				items.Remove("B");
			};
			try
			{
				viewB.Padding = new Thickness(2);
				Settle();
			}
			finally
			{
				RemoveOnMeasureView.MeasureHook = null;
			}

			Assert.Single(items);
			var children = new List<Gtk.Widget>();
			for (var child = container.GetFirstChild(); child != null; child = child.GetNextSibling())
				children.Add(child);
			Assert.Single(children);
			Assert.DoesNotContain(children, child => child is Gtk.Picture);
		});
	}

	[GtkRuntimeFact]
	public void RetargetedSlide_KeepsTheWayRoundThatTheSlideStartedWith()
	{
		var items = new System.Collections.ObjectModel.ObservableCollection<string>(new[] { "A", "B", "C", "D" });
		WithCarousel(0, carousel =>
		{
			carousel.Loop = true;
			carousel.ItemsSource = items;
			carousel.Position = 2;
			// Nothing to focus, so only the slide is under test.
			carousel.ItemTemplate = new DataTemplate(() => new BoxView { Color = Colors.Orange });
		}, carousel =>
		{
			var handler = (Handlers.CarouselViewHandler)carousel.Handler!;
			var timeout = Stopwatch.StartNew();
			while (timeout.Elapsed < TimeSpan.FromSeconds(5) && !(handler.ShownPage is { } shown && shown.GetMapped() && shown.GetAllocatedWidth() > 1))
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);
				Thread.Sleep(10);
			}
			Settle();
			Assert.Equal(2, carousel.Position);
			Assert.Equal(2, handler.ScrollPosition, 3);

			// 2 to 0 is two items either way round; the programmatic jump goes backwards.
			carousel.Position = 0;
			Assert.True(handler.IsSliding, $"No slide started: scroll={handler.ScrollPosition} position={carousel.Position}");
			timeout.Restart();
			while (timeout.Elapsed < TimeSpan.FromSeconds(5) && handler.IsSliding && handler.ScrollPosition > 1.8)
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);
				Thread.Sleep(2);
			}
			Assert.True(handler.IsSliding, $"The slide ended before it could be changed under (scroll={handler.ScrollPosition}).");
			double before = handler.ScrollPosition;
			Assert.InRange(before, 0, 1.9);

			items[3] = "Z";
			Assert.True(handler.IsSliding, "Replacing an unrelated item ended the slide.");
			Assert.True(Math.Abs(handler.ScrollPosition - before) < 0.5,
				$"The strip jumped from {before:0.00} to {handler.ScrollPosition:0.00} when an unrelated item was replaced.");

			WaitUntilIdle(handler);
			Assert.Equal(0, carousel.Position);
			Assert.Equal(0, handler.ScrollPosition, 3);
		});
	}

	[GtkRuntimeFact]
	public void FocusAskedForDuringASlide_IsHandledOnceTheSlideHasSettled()
	{
		WithCarousel(3, carousel =>
		{
			carousel.Loop = false;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			AwaitPages(carousel, "second item peeking", pages => pages.Length == 3 && pages[1].Shown && Near(pages[1].X, 290));
			Settle();
			var handler = (Handlers.CarouselViewHandler)carousel.Handler!;
			var first = (Gtk.Widget)((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().First().Handler!.PlatformView!;

			// Focus starts outside the pages, so asking for it in page 0 is a new request.
			((Gtk.Window)((Gtk.Widget)carousel.Handler!.PlatformView!).GetRoot()!).SetFocus(null);
			Settle();
			carousel.Position = 1;
			Assert.True(handler.IsSliding);
			first.GrabFocus();

			// Focus went to the page that is now only the leading sliver, so the carousel goes there, as when idle.
			WaitUntilIdle(handler);
			Settle();
			Assert.Equal(0, carousel.Position);
			Assert.True(FocusIsInShownPage(carousel), "Focus is left in a page that isn't shown.");
		});
	}

	[GtkRuntimeFact]
	public void FocusInThePageThatWasLeft_MovesToTheShownPage()
	{
		WithCarousel(3, carousel =>
		{
			carousel.Loop = false;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			AwaitPages(carousel, "first item shown", pages => pages.Length == 3 && pages[0].Shown && Near(pages[0].X, 40));
			Settle();
			var handler = (Handlers.CarouselViewHandler)carousel.Handler!;
			var first = (Gtk.Widget)((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().First().Handler!.PlatformView!;
			first.GrabFocus();
			Settle();
			Assert.True(FocusIsInShownPage(carousel));

			// The page that was left stays on screen as the leading sliver, and keeps focus unless it is moved.
			carousel.Position = 1;
			WaitUntilIdle(handler);
			Settle();
			Assert.Equal(1, carousel.Position);
			Assert.True(FocusIsInShownPage(carousel), "Focus stayed in the page that was left, or was lost.");
		});
	}

	[GtkRuntimeFact]
	public void TogglingLoopDuringASlide_MovesFocusOutOfThePeekingPageThatHadIt()
	{
		WithCarousel(3, carousel =>
		{
			carousel.Loop = false;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			AwaitPages(carousel, "first item shown", pages => pages.Length == 3 && pages[0].Shown && Near(pages[0].X, 40));
			Settle();
			var handler = (Handlers.CarouselViewHandler)carousel.Handler!;
			var first = (Gtk.Widget)((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().First().Handler!.PlatformView!;
			first.GrabFocus();
			Settle();
			Assert.True(FocusIsInShownPage(carousel));

			carousel.Position = 1;
			Assert.True(handler.IsSliding);
			// Snapping to the selected page leaves page 0 on screen as the leading sliver, still holding focus.
			carousel.Loop = true;
			Assert.False(handler.IsSliding);
			Settle();
			Assert.Equal(1, carousel.Position);
			Assert.True(FocusIsInShownPage(carousel), "Focus stayed in the clipped page after the slide was settled.");
		});
	}

	[GtkRuntimeFact]
	public void Tab_BeforeGtkRelocatesFocusOutOfAHiddenPage_IsNotSwallowed()
	{
		var items = new System.Collections.ObjectModel.ObservableCollection<string>(new[] { "A", "B", "C", "D" });
		WithCarousel(0, carousel =>
		{
			carousel.Loop = false;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
			carousel.ItemsSource = items;
		}, carousel =>
		{
			AwaitPages(carousel, "second item peeking", pages => pages.Length == 4 && pages[1].Shown && Near(pages[1].X, 290));
			Settle();
			var handler = (Handlers.CarouselViewHandler)carousel.Handler!;
			var first = (Gtk.Widget)((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().First().Handler!.PlatformView!;
			first.GrabFocus();
			Settle();
			Assert.True(FocusIsInShownPage(carousel));

			// Removing the item the slide is going to makes the carousel land on item 2, which hides the page that has
			// focus. A Tab that is already queued moves focus to the peeking page 1 before GTK has moved the focus on
			// its own.
			carousel.Position = 3;
			Assert.True(handler.IsSliding);
			items.RemoveAt(3);
			var second = (Gtk.Widget)((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().ElementAt(1).Handler!.PlatformView!;
			second.GrabFocus();

			WaitUntilIdle(handler);
			Settle();
			Assert.True(FocusIsInShownPage(carousel), "Focus is left in a clipped neighbour page.");
		});
	}

	[GtkRuntimeFact]
	public void LayoutPass_SuspendedInAppCodeThatMovesAPage_DoesNotOverwriteItsNewPlace()
	{
		var items = new System.Collections.ObjectModel.ObservableCollection<string>(new[] { "A", "B", "C" });
		WithCarousel(0, carousel =>
		{
			carousel.Loop = true;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
			carousel.ItemsSource = items;
			carousel.Position = 1;
			carousel.ItemTemplate = new DataTemplate(() => new RemoveOnMeasureView { Content = new BoxView { Color = Colors.Orange } });
		}, carousel =>
		{
			var handler = (Handlers.CarouselViewHandler)carousel.Handler!;
			var timeout = Stopwatch.StartNew();
			while (timeout.Elapsed < TimeSpan.FromSeconds(5) && !(handler.ShownPage is { } shown && shown.GetMapped() && shown.GetAllocatedWidth() > 1))
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);
				Thread.Sleep(10);
			}
			Settle();
			var views = ((IVisualTreeElement)carousel).GetVisualChildren().OfType<RemoveOnMeasureView>().ToDictionary(v => (string)v.BindingContext);
			Assert.True(Near(BoxOf(carousel, views["A"]).X, -210), "A is the item before the selected B.");

			// Measuring A, while it is laid out again, moves it behind B. Later layout passes would put A right
			// again, so the bounds the strip holds are read as soon as the interrupted pass has finished.
			double? storedX = null;
			RemoveOnMeasureView.MeasureHook = view =>
			{
				if (!ReferenceEquals(view, views["A"]))
					return;
				RemoveOnMeasureView.MeasureHook = null;
				items.Move(0, 1);
				GLib.Functions.IdleAdd(-100, () =>
				{
					storedX = ((GtkLayoutPanel)Strip(carousel)).GetChildBounds(HostOf(carousel, views["A"]))?.X;
					return false;
				});
			};
			try
			{
				views["A"].Padding = new Thickness(2);
				Settle();
			}
			finally
			{
				RemoveOnMeasureView.MeasureHook = null;
			}

			Assert.Equal(new[] { "B", "A", "C" }, items);
			Assert.True(storedX is { } x && Near(x, 290), $"The strip stored A at x={storedX} when the interrupted pass finished; it follows B at x=290.");
			var a = BoxOf(carousel, views["A"]);
			Assert.True(a.Shown && Near(a.X, 290), $"A should follow B at x=290 but is at x={a.X}.");
			Assert.True(Near(BoxOf(carousel, views["C"]).X, -210), "C is now the item before B.");
		});
	}

	static Gtk.Widget Strip(CarouselView carousel) => ((Gtk.Widget)carousel.Handler!.PlatformView!).GetFirstChild()!;

	// What the carousel's container places for a view: the view's widget, or a host around it.
	static Gtk.Widget HostOf(CarouselView carousel, View view)
	{
		var container = Strip(carousel);
		var page = (Gtk.Widget)view.Handler!.PlatformView!;
		while (page.GetParent() is { } parent && !ReferenceEquals(parent, container))
			page = parent;
		return page;
	}

	static PageBox BoxOf(CarouselView carousel, View view)
	{
		var outer = (Gtk.Widget)carousel.Handler!.PlatformView!;
		var origin = Graphene.Point.Alloc();
		origin.Init(0, 0);
		var page = HostOf(carousel, view);
		return page.GetMapped() && page.GetAllocatedWidth() > 0 && page.ComputePoint(outer, origin, out var position)
			? new PageBox(true, position.X, position.Y, page.GetAllocatedWidth(), page.GetAllocatedHeight())
			: default;
	}

	[GtkRuntimeFact]
	public void FocusMovedOutsideTheCarousel_WhileItsFocusIsPending_IsNotStolenBack()
	{
		var external = new Entry();
		WithCarousel(4, carousel =>
		{
			carousel.Loop = false;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			var handler = StrandFocusInAHiddenPage(carousel);

			// Someone clicks an Entry outside the carousel while its own focus is waiting for the slide to end.
			((Gtk.Widget)external.Handler!.PlatformView!).GrabFocus();
			WaitUntilIdle(handler);
			Settle();
			Assert.Equal(3, carousel.Position);
			Assert.True(FocusIsIn(carousel, (Gtk.Widget)external.Handler!.PlatformView!), "The carousel took focus back from the control that asked for it.");
		}, external);
	}

	[GtkRuntimeFact]
	public void PendingFocus_DoesNotSurviveAResetOfThePages()
	{
		WithCarousel(4, carousel =>
		{
			carousel.Loop = false;
			carousel.PeekAreaInsets = new Thickness(40, 0);
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 10 };
		}, carousel =>
		{
			var handler = StrandFocusInAHiddenPage(carousel);

			carousel.ItemsSource = new[] { "W", "X", "Y", "Z" };
			WaitUntilIdle(handler);
			Settle();
			Assert.False(FocusIsInShownPage(carousel), "Focus the old pages were waiting to give back went to the new pages.");
		});
	}

	// Focus is in page 0 and a slide to page 3 has hidden it, so the carousel holds the focus back until the slide ends.
	static Handlers.CarouselViewHandler StrandFocusInAHiddenPage(CarouselView carousel)
	{
		AwaitPages(carousel, "second item peeking", pages => pages.Length == 4 && pages[1].Shown && Near(pages[1].X, 290));
		Settle();
		var handler = (Handlers.CarouselViewHandler)carousel.Handler!;
		((Gtk.Widget)((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>().First().Handler!.PlatformView!).GrabFocus();
		Settle();
		Assert.True(FocusIsInShownPage(carousel));

		carousel.Position = 3;
		var timeout = Stopwatch.StartNew();
		while (timeout.Elapsed < TimeSpan.FromSeconds(5) && handler.IsSliding && handler.ScrollPosition < 1.6)
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(2);
		}
		Assert.True(handler.IsSliding, "The slide ended before it could be interrupted.");
		Assert.False(FocusIsInShownPage(carousel), "Page 0 should have lost focus by being hidden.");
		return handler;
	}

	static bool FocusIsIn(CarouselView carousel, Gtk.Widget widget)
	{
		var focus = ((Gtk.Window?)((Gtk.Widget)carousel.Handler!.PlatformView!).GetRoot())?.GetFocus();
		return focus != null && (focus.IsAncestor(widget) || ReferenceEquals(focus, widget));
	}

	static void WaitUntilIdle(Handlers.CarouselViewHandler handler)
	{
		var timeout = Stopwatch.StartNew();
		while (timeout.Elapsed < TimeSpan.FromSeconds(5) && handler.IsSliding)
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(5);
		}
		Assert.False(handler.IsSliding);
	}

	static bool FocusIsInShownPage(CarouselView carousel)
	{
		var shown = ((Handlers.CarouselViewHandler)carousel.Handler!).ShownPage;
		var focus = ((Gtk.Window?)((Gtk.Widget)carousel.Handler!.PlatformView!).GetRoot())?.GetFocus();
		return shown != null && focus != null && (focus.IsAncestor(shown) || ReferenceEquals(focus, shown));
	}

	static void AwaitFirstTemplateRoot(CarouselView carousel, List<VerticalStackLayout> stacks)
	{
		var timeout = Stopwatch.StartNew();
		while (timeout.Elapsed < TimeSpan.FromSeconds(5) && !(stacks.Count == 2 && stacks[1].Handler?.PlatformView is Gtk.Widget w && w.GetMapped() && w.GetAllocatedWidth() >= 200))
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
		}
	}

	// Pictures the carousel draws for an item that has to appear a second time, such as the other item of a two-item loop.
	static List<double> Ghosts(CarouselView carousel, Gtk.Widget container)
	{
		var outer = (Gtk.Widget)carousel.Handler!.PlatformView!;
		var origin = Graphene.Point.Alloc();
		origin.Init(0, 0);
		var xs = new List<double>();
		for (var child = container.GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (child is Gtk.Picture picture && picture.GetMapped() && picture.GetAllocatedWidth() > 0 && picture.ComputePoint(outer, origin, out var position))
				xs.Add(position.X);
		}
		return xs;
	}

	sealed class NearComparer : IEqualityComparer<double>
	{
		public bool Equals(double x, double y) => Math.Abs(x - y) <= Tolerance;
		public int GetHashCode(double value) => 0;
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

	static void WithCarousel(int count, Action<CarouselView> configure, Action<CarouselView> test, View? beside = null)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var carousel = new CarouselView
		{
			WidthRequest = 320,
			HeightRequest = 120,
			Loop = false,
			ItemsSource = count == 0 ? null : Enumerable.Range(0, count).Select(i => $"Item {i}").ToArray(),
			ItemTemplate = new DataTemplate(() =>
			{
				var entry = new Entry();
				entry.SetBinding(Entry.TextProperty, ".", BindingMode.OneWay);
				return entry;
			}),
		};
		configure(carousel);
		var root = new VerticalStackLayout { Children = { carousel } };
		if (beside != null)
			root.Children.Add(beside);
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
