using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class CarouselViewHandlerTests
{
	sealed record CarouselTestItem(string Title, string Kind = "A")
	{
		public override string ToString() => $"RawToString:{Title}";
	}

	sealed class KindTemplateSelector(DataTemplate templateA, DataTemplate templateB) : DataTemplateSelector
	{
		protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
			=> item is CarouselTestItem { Kind: "B" } ? templateB : templateA;
	}

	[GtkRuntimeFact]
	public void ItemTemplate_RealizesTemplateRootWithBindingContextAndParentResources()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();

		var items = new[]
		{
			new CarouselTestItem("Alpha"),
			new CarouselTestItem("Beta"),
		};

		var carousel = new CarouselView
		{
			WidthRequest = 320,
			HeightRequest = 160,
			ItemsSource = items,
			ItemTemplate = new DataTemplate(() =>
			{
				var label = new Label();
				label.SetBinding(Label.TextProperty, nameof(CarouselTestItem.Title));
				label.SetDynamicResource(Label.TextColorProperty, "CardForeground");
				return new Border
				{
					Padding = new Thickness(12),
					Content = label,
				};
			}),
		};

		var hostPage = new ContentPage
		{
			Resources = new ResourceDictionary
			{
				["CardForeground"] = Colors.Crimson,
			},
			Content = carousel,
		};

		var context = new GtkMauiContext(app.Services);
		var hostWidget = (Gtk.Widget)hostPage.ToPlatform(context);
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(400, 240);
			window.SetChild(hostWidget);
			window.Present();

			Border? firstCard = null;
			WaitUntil(() =>
			{
				firstCard = ((IVisualTreeElement)carousel).GetVisualChildren().OfType<Border>().FirstOrDefault();
				return firstCard?.Handler?.PlatformView is Gtk.Widget widget
					&& widget.GetMapped()
					&& widget.GetAllocatedWidth() > 0
					&& widget.GetAllocatedHeight() > 0;
			}, () => $"Expected CarouselView to realize Border template roots as visual/logical children with positive allocation; children={((IVisualTreeElement)carousel).GetVisualChildren().Count}.");

			Assert.Same(items[0], firstCard!.BindingContext);
			Assert.Same(carousel, firstCard.Parent);
			var firstLabel = Assert.IsType<Label>(firstCard.Content);
			Assert.Equal("Alpha", firstLabel.Text);
			Assert.Equal(Colors.Crimson, firstLabel.TextColor);
			Assert.Equal("Alpha", Assert.IsType<Gtk.Label>(firstLabel.Handler!.PlatformView).GetText());

			// Verify CurrentItem and Position switch to the second realized template root.
			Assert.Same(items[0], carousel.CurrentItem);
			carousel.Position = 1;

			Border? secondCard = null;
			WaitUntil(() =>
			{
				secondCard = ((IVisualTreeElement)carousel).GetVisualChildren().OfType<Border>().Skip(1).FirstOrDefault();
				return secondCard?.Handler?.PlatformView is Gtk.Widget widget
					&& widget.GetMapped()
					&& widget.GetAllocatedWidth() > 0;
			}, () => "Expected second realized template root to become mapped and allocated when Position moves to 1.");

			Assert.Same(items[1], secondCard!.BindingContext);
			Assert.Same(items[1], carousel.CurrentItem);
			Assert.Equal("Beta", Assert.IsType<Label>(secondCard.Content).Text);
		}
		finally
		{
			window.SetChild(null);
			hostPage.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void ItemTemplate_DataTemplateSelector_SelectsTemplatePerItem()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();

		var templateA = new DataTemplate(() =>
		{
			var label = new Label { AutomationId = "TemplateA" };
			label.SetBinding(Label.TextProperty, nameof(CarouselTestItem.Title));
			return label;
		});
		var templateB = new DataTemplate(() =>
		{
			var label = new Label { AutomationId = "TemplateB" };
			label.SetBinding(Label.TextProperty, nameof(CarouselTestItem.Title));
			return new VerticalStackLayout { Children = { label } };
		});

		var items = new[]
		{
			new CarouselTestItem("First", "A"),
			new CarouselTestItem("Second", "B"),
		};

		var carousel = new CarouselView
		{
			WidthRequest = 300,
			HeightRequest = 140,
			ItemsSource = items,
			ItemTemplate = new KindTemplateSelector(templateA, templateB),
		};

		var handler = new CarouselViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(carousel);
			window.SetDefaultSize(360, 200);
			window.SetChild(handler.PlatformView);
			window.Present();

			WaitUntil(() => ((IVisualTreeElement)carousel).GetVisualChildren().Count == 2);
			var children = ((IVisualTreeElement)carousel).GetVisualChildren();
			var realizedA = Assert.IsType<Label>(children[0]);
			Assert.Equal("TemplateA", realizedA.AutomationId);
			Assert.Equal("First", realizedA.Text);
			Assert.Same(items[0], realizedA.BindingContext);

			var realizedB = Assert.IsType<VerticalStackLayout>(children[1]);
			Assert.Same(items[1], realizedB.BindingContext);
			var labelB = Assert.IsType<Label>(realizedB.Children[0]);
			Assert.Equal("TemplateB", labelB.AutomationId);
			Assert.Equal("Second", labelB.Text);
		}
		finally
		{
			window.SetChild(null);
			if (carousel.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void IndicatorView_CurrentItem_And_CollectionChanges_StaySynchronized()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();

		var items = new ObservableCollection<CarouselTestItem>
		{
			new("One"),
			new("Two"),
			new("Three"),
		};

		var indicator = new IndicatorView();
		var carousel = new CarouselView
		{
			WidthRequest = 320,
			HeightRequest = 140,
			ItemsSource = items,
			IndicatorView = indicator,
			CurrentItem = items[1],
			PeekAreaInsets = new Thickness(20, 0),
			ItemTemplate = new DataTemplate(() =>
			{
				var label = new Label();
				label.SetBinding(Label.TextProperty, nameof(CarouselTestItem.Title));
				return label;
			}),
		};

		var root = new VerticalStackLayout { Children = { carousel, indicator } };
		var context = new GtkMauiContext(app.Services);
		var rootWidget = (Gtk.Widget)root.ToPlatform(context);
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(400, 240);
			window.SetChild(rootWidget);
			window.Present();
			WaitUntil(() => indicator.Count == 3 && ((IVisualTreeElement)carousel).GetVisualChildren().Count == 3);
			Assert.Equal(1, carousel.Position);
			Assert.Same(items[1], carousel.CurrentItem);
			WaitUntil(() => indicator.Position == 1, () => $"Expected linked indicator at position 1, was {indicator.Position}.");

			// IndicatorView handler update drives CarouselView position & CurrentItem without breaking TwoWay binding
			((IIndicatorView)indicator).Position = 2;
			Assert.Equal(2, carousel.Position);
			Assert.Same(items[2], carousel.CurrentItem);

			// Setting CurrentItem programmatically drives Position & IndicatorView
			carousel.CurrentItem = items[1];
			Assert.Equal(1, carousel.Position);
			WaitUntil(() => indicator.Position == 1);
			WaitUntil(() => !Sliding(carousel));

			// Live ObservableCollection update realizes the new item without sliding
			items.Add(new CarouselTestItem("Four"));
			WaitUntil(() => ((IVisualTreeElement)carousel).GetVisualChildren().Count == 4);
			Assert.False(Sliding(carousel));
			Assert.Equal(4, indicator.Count);

			// When an earlier item is removed, keep the selected item at its new position.
			var selectedItem = items[1];
			items.RemoveAt(0);
			Assert.Same(selectedItem, carousel.CurrentItem);
			Assert.Equal(0, carousel.Position);
			WaitUntil(() => indicator.Position == 0);
		}
		finally
		{
			window.SetChild(null);
			root.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void Swipe_RequiresSpeedAndDominanceOnTheCarouselAxis()
	{
		WithCarousel(new[] { "A", "B", "C" }, (carousel, widget) =>
		{
			using var controllers = widget.ObserveControllers();
			var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(i => controllers.GetObject((uint)i)).OfType<Gtk.GestureSwipe>());

			EmitSwipe(0, 0);
			EmitSwipe(-35, 0);
			EmitSwipe(-150, 300);
			EmitSwipe(-200, 200);
			EmitSwipe(-200, 90, expected: 2);

			carousel.Position = 1;
			carousel.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical);
			EmitSwipe(250, -145);
			EmitSwipe(80, 200, expected: 0);

			void EmitSwipe(double x, double y, int expected = 1)
			{
				GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", x, y);
				Assert.Equal(expected, carousel.Position);
			}
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_PreserveTheSelectedDuplicateOrMoveToItsNearestMatch()
	{
		var items = new ObservableCollection<CarouselTestItem>
		{
			new("A"), new("B"), new("A"), new("C"),
		};
		WithCarousel(items, (carousel, _) =>
		{
			carousel.Position = 2;
			items.Add(new("D"));
			Assert.Equal(2, carousel.Position);

			items.Insert(1, new("Inserted"));
			Assert.Equal(3, carousel.Position);

			items.RemoveAt(1);
			Assert.Equal(2, carousel.Position);
		});
	}

	[GtkRuntimeFact]
	public void CurrentItemMapping_PrefersTheExactInstanceThenTheNearestEqualItem()
	{
		var items = new[]
		{
			new CarouselTestItem("A"), new("B"), new("A"), new("C"),
		};
		WithCarousel(items, (carousel, _) =>
		{
			carousel.Position = 2;
			carousel.Handler!.UpdateValue(nameof(CarouselView.CurrentItem));
			Assert.Equal(2, carousel.Position);

			// An exact instance wins over a nearer value-equal one.
			carousel.Position = 3;
			carousel.CurrentItem = items[0];
			Assert.Equal(0, carousel.Position);

			// An instance that isn't in the list falls back to the nearest equal item.
			carousel.Position = 3;
			carousel.CurrentItem = new CarouselTestItem("A");
			Assert.Equal(2, carousel.Position);
		});
	}

	[GtkRuntimeFact]
	public void Swipe_PastEitherEnd_WrapsWhenLoopAndClampsOtherwise()
	{
		WithCarousel(new[] { "A", "B", "C" }, (carousel, widget) =>
		{
			using var controllers = widget.ObserveControllers();
			var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(i => controllers.GetObject((uint)i)).OfType<Gtk.GestureSwipe>());

			const double backward = 200;
			const double forward = -200;

			carousel.Loop = true;
			carousel.Position = 0;
			Swipe(backward, expected: 2);
			Swipe(forward, expected: 0);
			carousel.Position = 2;
			Swipe(forward, expected: 0);
			Swipe(backward, expected: 2);

			carousel.Loop = false;
			carousel.Position = 0;
			Swipe(backward, expected: 0);
			carousel.Position = 2;
			Swipe(forward, expected: 2);
			Swipe(backward, expected: 1);
			Swipe(forward, expected: 2);

			void Swipe(double velocityX, int expected)
			{
				GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", velocityX, 0);
				Assert.Equal(expected, carousel.Position);
				Assert.Same(carousel.ItemsSource.Cast<object>().ElementAt(expected), carousel.CurrentItem);
			}
		});
	}

	[GtkRuntimeFact]
	public void DuplicateEqualItems_KeepTheExactSelectedInstance()
	{
		var first = new CarouselTestItem("Same");
		var second = new CarouselTestItem("Same");
		Assert.Equal(first, second);
		var items = new ObservableCollection<CarouselTestItem> { first, second, new("Other") };

		WithCarousel(items, (carousel, _) =>
		{
			Assert.Same(second, carousel.CurrentItem);

			carousel.Position = 0;
			Assert.Same(first, carousel.CurrentItem);
			carousel.Position = 1;
			Assert.Same(second, carousel.CurrentItem);

			carousel.Position = 2;
			carousel.CurrentItem = second;
			Assert.Equal(1, carousel.Position);
			Assert.Same(second, carousel.CurrentItem);

			carousel.Position = 2;
			carousel.CurrentItem = first;
			Assert.Equal(0, carousel.Position);
			Assert.Same(first, carousel.CurrentItem);

			// Removing an equal instance before the selection must not move the selection to it.
			carousel.Position = 1;
			items.RemoveAt(0);
			Assert.Equal(0, carousel.Position);
			Assert.Same(second, carousel.CurrentItem);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_AddAndRemoveKeepRealizedViewsAndTheVisiblePage()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C", "D" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 2;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[2]) && !Sliding(carousel));
			var viewC = RealizedView(carousel, items[2]);
			viewC.Text = "typed into C";
			var before = items.ToDictionary(i => i, i => RealizedView(carousel, i));
			using var flash = new VisibleChildWatcher(carousel);

			items.Add(new CarouselTestItem("E"));
			flash.AssertUnchanged();
			Assert.Equal(2, carousel.Position);
			Assert.Same(items[2], carousel.CurrentItem);
			AssertSurvivors(carousel, before, items, flash);

			items.Insert(0, new CarouselTestItem("Z"));
			flash.AssertUnchanged();
			Assert.Equal(3, carousel.Position);
			Assert.Same(viewC.BindingContext, carousel.CurrentItem);
			AssertSurvivors(carousel, before, items, flash);

			items.RemoveAt(0);
			flash.AssertUnchanged();
			Assert.Equal(2, carousel.Position);
			AssertSurvivors(carousel, before, items, flash);
			Assert.Equal("typed into C", viewC.Text);

			// Removing a page after the selection leaves everything in place.
			var removed = items[4];
			items.RemoveAt(4);
			before.Remove(removed);
			flash.AssertUnchanged();
			Assert.Equal(2, carousel.Position);
			AssertSurvivors(carousel, before, items, flash);
			Assert.DoesNotContain(RealizedViews(carousel), v => ReferenceEquals(v.BindingContext, removed));

			// Removing the selected item shows its successor without sliding.
			var successor = items[3];
			items.RemoveAt(2);
			before.Remove((CarouselTestItem)viewC.BindingContext);
			Assert.Equal(2, carousel.Position);
			Assert.Same(successor, carousel.CurrentItem);
			Assert.Same(successor, VisibleItem(carousel));
			Assert.False(Sliding(carousel));
			AssertSurvivors(carousel, before, items, flash);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_MoveAndReplaceKeepTheOtherRealizedViews()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C", "D" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 1;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[1]) && !Sliding(carousel));
			var before = items.ToDictionary(i => i, i => RealizedView(carousel, i));
			var selected = items[1];
			using var flash = new VisibleChildWatcher(carousel);

			items.Move(3, 0);
			flash.AssertUnchanged();
			Assert.Equal(2, carousel.Position);
			Assert.Same(selected, carousel.CurrentItem);
			AssertSurvivors(carousel, before, items, flash);

			// Moving the selected page itself carries the selection with it.
			items.Move(2, 3);
			flash.AssertUnchanged();
			Assert.Equal(3, carousel.Position);
			Assert.Same(selected, carousel.CurrentItem);
			AssertSurvivors(carousel, before, items, flash);

			var untouched = items[0];
			var replacedOld = items[1];
			var replacement = new CarouselTestItem("Replacement");
			items[1] = replacement;
			flash.AssertUnchanged();
			Assert.Equal(3, carousel.Position);
			Assert.Same(selected, carousel.CurrentItem);
			Assert.Same(before[untouched], RealizedView(carousel, untouched));
			Assert.Equal(replacement, RealizedView(carousel, replacement).BindingContext);
			Assert.DoesNotContain(RealizedViews(carousel), v => ReferenceEquals(v.BindingContext, replacedOld));

			// Replacing the selected page shows the replacement.
			var replacement2 = new CarouselTestItem("Replacement2");
			items[3] = replacement2;
			Assert.Equal(3, carousel.Position);
			Assert.Same(replacement2, carousel.CurrentItem);
			Assert.Same(replacement2, VisibleItem(carousel));
			Assert.False(Sliding(carousel));

			// Reset is allowed to rebuild but must still end up consistent.
			items.Clear();
			Assert.Empty(RealizedViews(carousel));
			Assert.Null(carousel.CurrentItem);
			items.Add(new CarouselTestItem("Fresh"));
			Assert.Same(items[0], carousel.CurrentItem);
			Assert.Same(items[0], VisibleItem(carousel));
		});
	}

	[GtkRuntimeFact]
	public void Populate_ShowsTheSelectedPageWithoutSlidingFromTheFirst()
	{
		var items = new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)).ToArray();
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 2;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[2]) && !Sliding(carousel));

			var replacement = new[] { "X", "Y", "Z" }.Select(t => new CarouselTestItem(t)).ToArray();
			carousel.ItemsSource = replacement;
			Assert.Equal(2, carousel.Position);
			Assert.Same(replacement[2], VisibleItem(carousel));
			Assert.False(Sliding(carousel));
		});
	}

	sealed class SpliceCollection<T>(IEnumerable<T> items) : ObservableCollection<T>(items)
	{
		public void ReplaceRange(int index, int oldCount, IList<T> replacements)
		{
			var old = Items.Skip(index).Take(oldCount).ToList();
			for (int i = 0; i < oldCount; i++)
				Items.RemoveAt(index);
			for (int i = 0; i < replacements.Count; i++)
				Items.Insert(index + i, replacements[i]);
			OnCollectionChanged(new NotifyCollectionChangedEventArgs(
				NotifyCollectionChangedAction.Replace, replacements.ToList(), old, index));
		}
	}

	// A dedicated thread: Task.Run(...).Wait() may run the work inline on the waiting thread.
	static void RunOnWorkerThread(Action action)
	{
		Exception? failure = null;
		int callerThread = Environment.CurrentManagedThreadId;
		var worker = new Thread(() =>
		{
			try
			{
				Assert.NotEqual(callerThread, Environment.CurrentManagedThreadId);
				action();
			}
			catch (Exception ex)
			{
				failure = ex;
			}
		});
		worker.Start();
		worker.Join();
		if (failure != null)
			throw new InvalidOperationException("The worker thread failed.", failure);
	}

	// Items can be changed without raising an event, then announced as a Reset.
	sealed class ResettableCollection<T>(IEnumerable<T> items) : ObservableCollection<T>(items)
	{
		public void ResetTo(IEnumerable<T> replacement)
		{
			Items.Clear();
			foreach (var item in replacement)
				Items.Add(item);
			OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
		}
	}

	// Every position must show its own item, in the source's order.
	static void AssertPagesMatch(CarouselView carousel, IList<CarouselTestItem> items)
	{
		Assert.Equal(items.Count, RealizedViews(carousel).Count());
		AssertStripMatchesPages(carousel);
		int original = carousel.Position;
		for (int i = 0; i < items.Count; i++)
		{
			carousel.Position = i;
			Assert.Same(items[i], carousel.CurrentItem);
			Assert.Same(items[i], VisibleItem(carousel));
		}
		carousel.Position = original;
	}

	// Every realized page is a child of the strip, and nothing else is.
	static void AssertStripMatchesPages(CarouselView carousel)
	{
		var strip = Strip(carousel);
		var children = new List<Gtk.Widget>();
		for (var child = strip.GetFirstChild(); child != null; child = child.GetNextSibling())
			children.Add(child);

		var pages = RealizedViews(carousel).Select(v => ((Gtk.Widget)v.Handler!.PlatformView!).GetParent()!).ToList();
		Assert.Equal(pages.Count, children.Count);
		Assert.All(pages, page => Assert.Contains(page, children));
	}

	static void Settle()
	{
		for (int i = 0; i < 20; i++)
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
		}
	}

	sealed class KindedItem(string title, string kind)
	{
		public string Title { get; } = title;
		public string Kind { get; } = kind;
		public override bool Equals(object? obj) => obj is KindedItem other && other.Title == Title;
		public override int GetHashCode() => Title.GetHashCode();
		public override string ToString() => $"{Title}/{Kind}";
	}

	sealed class KindedSelector(DataTemplate a, DataTemplate b) : DataTemplateSelector
	{
		protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
			=> item is KindedItem { Kind: "B" } ? b : a;
	}

	sealed class DisconnectOnMeasureView : ContentView
	{
		public static Action<DisconnectOnMeasureView>? MeasureHook;

		protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
		{
			MeasureHook?.Invoke(this);
			return base.MeasureOverride(widthConstraint, heightConstraint);
		}
	}

	static View ViewFor(CarouselView carousel, object item)
		=> ((IVisualTreeElement)carousel).GetVisualChildren().OfType<View>().Single(v => ReferenceEquals(v.BindingContext, item));

	static int ChildCount(Gtk.Widget parent)
	{
		int count = 0;
		for (var child = parent.GetFirstChild(); child != null; child = child.GetNextSibling())
			count++;
		return count;
	}

	[GtkRuntimeFact]
	public void CollectionChanges_FromABackgroundThread_AreAppliedOnTheGtkThreadInOrder()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		int uiThread = Environment.CurrentManagedThreadId;
		var templateThreads = new List<int>();
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 1;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[1]) && !Sliding(carousel));
			var before = items.ToDictionary(i => i, i => RealizedView(carousel, i));
			var c = items[2];
			int pages = ChildCount(Strip(carousel));
			lock (templateThreads)
				templateThreads.Clear();

			RunOnWorkerThread(() =>
			{
				items.Add(new CarouselTestItem("D"));
				items.Insert(0, new CarouselTestItem("Z"));
				items.RemoveAt(2);
			});

			// Nothing touched GTK on the worker thread.
			Assert.Equal(pages, ChildCount(Strip(carousel)));
			lock (templateThreads)
				Assert.Empty(templateThreads);

			WaitUntil(() => RealizedViews(carousel).Count() == items.Count && Equals(carousel.CurrentItem, c));
			lock (templateThreads)
				Assert.All(templateThreads, thread => Assert.Equal(uiThread, thread));
			Assert.Equal(2, carousel.Position);
			Assert.Equal(new[] { "Z", "A", "C", "D" }, items.Select(i => i.Title).Take(4));
			using var flash = new VisibleChildWatcher(carousel);
			AssertSurvivors(carousel, before, items, flash);
		}, () =>
		{
			lock (templateThreads)
				templateThreads.Add(Environment.CurrentManagedThreadId);
		});
	}

	[GtkRuntimeFact]
	public void IndicatorView_RebuildsItsDotsOnTheGtkThreadWhenTheCollectionChangesElsewhere()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		var indicator = new IndicatorView();
		var carousel = new CarouselView
		{
			WidthRequest = 320,
			HeightRequest = 140,
			ItemsSource = items,
			IndicatorView = indicator,
			ItemTemplate = new DataTemplate(() => new Label()),
		};
		var root = new VerticalStackLayout { Children = { carousel, indicator } };
		var rootWidget = (Gtk.Widget)root.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(400, 240);
			window.SetChild(rootWidget);
			window.Present();
			var dots = (Gtk.Widget)indicator.Handler!.PlatformView!;
			WaitUntil(() => indicator.Count == 3 && ChildCount(dots) == 3);

			RunOnWorkerThread(() => items.Add(new CarouselTestItem("D")));
			Assert.Equal(3, ChildCount(dots));

			WaitUntil(() => ChildCount(dots) == 4);
			Assert.Equal(4, indicator.Count);
		}
		finally
		{
			window.SetChild(null);
			root.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void CollectionChanges_FromAReplacedSource_AreIgnored()
	{
		var original = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		var replacement = new ObservableCollection<CarouselTestItem>(new[] { "X", "Y", "Z" }.Select(t => new CarouselTestItem(t)));
		CarouselView? carouselToSwap = null;
		// Subscribed first, so it swaps the source while the original is still notifying the carousel.
		original.CollectionChanged += (_, _) =>
		{
			if (carouselToSwap != null && ReferenceEquals(carouselToSwap.ItemsSource, original))
				carouselToSwap.ItemsSource = replacement;
		};

		WithMappedCarousel(original, carousel =>
		{
			carouselToSwap = carousel;
			original[0] = new CarouselTestItem("A2");

			Assert.Same(replacement, carousel.ItemsSource);
			Assert.Equal(new[] { "X", "Y", "Z" }, RealizedViews(carousel).Select(v => ((CarouselTestItem)v.BindingContext).Title));
			carousel.Position = 0;
			Assert.Same(replacement[0], carousel.CurrentItem);
			Assert.Same(replacement[0], VisibleItem(carousel));
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_ReplaceWithADifferentCount_KeepsTheUntouchedViews()
	{
		var items = new SpliceCollection<CarouselTestItem>(new[] { "A", "B", "C", "D" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 2;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[2]) && !Sliding(carousel));
			var before = items.ToDictionary(i => i, i => RealizedView(carousel, i));
			var selected = items[2];
			using var flash = new VisibleChildWatcher(carousel);

			// [A] -> [X, Y] grows the list and shifts the selection.
			items.ReplaceRange(0, 1, new[] { new CarouselTestItem("X"), new CarouselTestItem("Y") });
			flash.AssertUnchanged();
			Assert.Equal(new[] { "X", "Y", "B", "C", "D" }, items.Select(i => i.Title));
			Assert.Equal(3, carousel.Position);
			Assert.Same(selected, carousel.CurrentItem);
			AssertSurvivors(carousel, before, items, flash);

			// [B, C] -> [Z] shrinks it and replaces the selected page.
			items.ReplaceRange(2, 2, new[] { new CarouselTestItem("Z") });
			Assert.Equal(new[] { "X", "Y", "Z", "D" }, items.Select(i => i.Title));
			Assert.Equal(2, carousel.Position);
			Assert.Same(items[2], carousel.CurrentItem);
			Assert.Same(items[2], VisibleItem(carousel));
			Assert.False(Sliding(carousel));
			flash.Reset();
			AssertSurvivors(carousel, before, items, flash);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_RaisedOnTheGtkThreadAfterAQueuedReset_AreNotAppliedTwice()
	{
		var items = new ResettableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			var d = new CarouselTestItem("D");
			RunOnWorkerThread(() => items.ResetTo(items.Concat(new[] { d }).ToList()));

			// The Reset is still queued, and the rebuild it causes already sees this move.
			items.Move(0, 2);

			WaitUntil(() => RealizedViews(carousel).Count() == 4);
			Assert.Equal(new[] { "B", "C", "A", "D" }, items.Select(i => i.Title));
			AssertPagesMatch(carousel, items);
		});
	}

	[GtkRuntimeFact]
	public void SelectionMappings_ResolveAgainstQueuedChangesFirst()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			var d = new CarouselTestItem("D");
			RunOnWorkerThread(() => items.Add(d));
			carousel.CurrentItem = d;
			WaitUntil(() => RealizedViews(carousel).Count() == 4);
			Assert.Equal(3, carousel.Position);
			Assert.Same(d, carousel.CurrentItem);
			Assert.Same(d, VisibleItem(carousel));

			var e = new CarouselTestItem("E");
			RunOnWorkerThread(() => items.Insert(0, e));
			carousel.Position = 4;
			WaitUntil(() => RealizedViews(carousel).Count() == 5);
			Assert.Equal(4, carousel.Position);
			Assert.Same(d, carousel.CurrentItem);
			Assert.Same(d, VisibleItem(carousel));

			var f = new CarouselTestItem("F");
			RunOnWorkerThread(() => items.Add(f));
			carousel.Position = 5;
			WaitUntil(() => RealizedViews(carousel).Count() == 6);
			Assert.Equal(5, carousel.Position);
			Assert.Same(f, carousel.CurrentItem);
			Assert.Same(f, VisibleItem(carousel));
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_RaisedByAPositionChangedListenerWhileUpdating_StayConsistent()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C", "D" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			var a = items[0];
			bool armed = false;
			// Updating after the worker's moves changes Position, and this listener reorders the source again.
			carousel.PositionChanged += (_, e) =>
			{
				if (armed)
				{
					armed = false;
					items.Move(0, 1);
				}
			};
			armed = true;
			RunOnWorkerThread(() =>
			{
				items.Move(0, 3);
				items.Move(0, 3);
			});

			WaitUntil(() => !armed);
			WaitUntil(() => Equals(carousel.CurrentItem, a) && carousel.Position == items.IndexOf(a));
			Assert.Equal(new[] { "D", "C", "A", "B" }, items.Select(i => i.Title));
			AssertPagesMatch(carousel, items);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_FromAWorkerWhileRebuilding_AreNotAppliedTwice()
	{
		var items = new ResettableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			bool armed = true;
			// Releasing the old pages runs app code, which lets a worker move an item mid-teardown.
			carousel.ChildRemoved += (_, _) =>
			{
				if (!armed)
					return;
				armed = false;
				RunOnWorkerThread(() => items.Move(0, 2));
			};

			items.ResetTo(new[] { "A2", "B2", "C2", "D2" }.Select(t => new CarouselTestItem(t)).ToList());

			Assert.False(armed);
			WaitUntil(() => RealizedViews(carousel).Count() == 4 && VisibleItem(carousel) != null);
			Assert.Equal(new[] { "B2", "C2", "A2", "D2" }, items.Select(i => i.Title));
			AssertPagesMatch(carousel, items);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_WhenAChildAddedListenerDisconnects_ReleaseTheNewChild()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			bool armed = true;
			carousel.ChildAdded += (_, _) =>
			{
				if (!armed)
					return;
				armed = false;
				carousel.DisconnectHandlers();
			};

			items.Add(new CarouselTestItem("D"));

			Assert.False(armed);
			Assert.Empty(((IVisualTreeElement)carousel).GetVisualChildren());
		});
	}

	[GtkRuntimeFact]
	public void SelectionRequestedFromPositionChanged_WhileUpdating_IsKept()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 1;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[1]) && !Sliding(carousel));
			bool armed = true;
			// Inserting at the front moves the selected page to 2; the listener asks for the first one.
			carousel.PositionChanged += (_, _) =>
			{
				if (!armed)
					return;
				armed = false;
				carousel.Position = 0;
			};

			var z = new CarouselTestItem("Z");
			RunOnWorkerThread(() => items.Insert(0, z));

			WaitUntil(() => !armed && carousel.Position == 0 && Equals(carousel.CurrentItem, z) && ReferenceEquals(VisibleItem(carousel), z));
		});
	}

	[GtkRuntimeFact]
	public void UnresolvableCurrentItem_AfterQueuedChanges_LeavesTheSelectionAgreeing()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 1;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[1]) && !Sliding(carousel));
			var b = items[1];

			RunOnWorkerThread(() => items.Insert(0, new CarouselTestItem("Z")));
			carousel.CurrentItem = new CarouselTestItem("Not in the list");

			// B moved to index 2; Position and CurrentItem go back to the page that is shown.
			WaitUntil(() => RealizedViews(carousel).Count() == 4 && carousel.Position == 2 && ReferenceEquals(carousel.CurrentItem, b));
			Assert.Same(b, VisibleItem(carousel));
		});
	}

	[GtkRuntimeFact]
	public void EqualReplacement_GetsAFreshPageWithItsOwnTemplate()
	{
		var templateA = new DataTemplate(() => new Entry { AutomationId = "A" });
		var templateB = new DataTemplate(() => new Label { AutomationId = "B" });
		var items = new ObservableCollection<KindedItem> { new("X", "A"), new("Y", "A") };
		WithMappedCarousel(items, carousel =>
		{
			var old = items[0];
			var replacement = new KindedItem("X", "B");
			Assert.Equal(old, replacement);

			items[0] = replacement;

			var view = ViewFor(carousel, replacement);
			Assert.Equal("B", view.AutomationId);
			Assert.IsType<Label>(view);
			Assert.DoesNotContain(((IVisualTreeElement)carousel).GetVisualChildren(), v => ReferenceEquals(((View)v).BindingContext, old));
		}, template: new KindedSelector(templateA, templateB));
	}

	[GtkRuntimeFact]
	public void EqualReplacement_WithoutATemplate_ShowsTheNewItemsText()
	{
		var items = new ObservableCollection<KindedItem> { new("X", "old"), new("Y", "old") };
		WithMappedCarousel(items, carousel =>
		{
			items[0] = new KindedItem("X", "new");

			var host = Assert.IsAssignableFrom<Gtk.Widget>(ShownWidget(carousel));
			var card = Assert.IsAssignableFrom<Gtk.Widget>(host.GetFirstChild());
			Assert.Equal("X/new", Assert.IsType<Gtk.Label>(card.GetFirstChild()).GetText());
		}, withTemplate: false);
	}

	[GtkRuntimeFact]
	public void PublishingPosition_DoesNotOverwriteASelectionMadeByAListener()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 1;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[1]) && !Sliding(carousel));
			var c = items[2];
			bool armed = true;
			// B moves to index 2 and Position is published; the listener picks C in response.
			carousel.PositionChanged += (_, _) =>
			{
				if (!armed)
					return;
				armed = false;
				carousel.CurrentItem = c;
			};

			RunOnWorkerThread(() => items.Insert(0, new CarouselTestItem("Z")));

			WaitUntil(() => !armed && ReferenceEquals(carousel.CurrentItem, c) && carousel.Position == 3 && ReferenceEquals(VisibleItem(carousel), c));
			Settle();
			Assert.Same(c, carousel.CurrentItem);
			Assert.Equal(3, carousel.Position);
			Assert.Same(c, VisibleItem(carousel));
		});
	}

	[GtkRuntimeFact]
	public void ACorrectionAfterTheItemTemplateChanges_IsNotBlockedByAnObsoleteOne()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			carousel.Position = 1;
			WaitUntil(() => ReferenceEquals(VisibleItem(carousel), items[1]) && !Sliding(carousel));
			var b = items[1];

			carousel.CurrentItem = new CarouselTestItem("Not in the list");
			carousel.ItemTemplate = new DataTemplate(() => new Entry());
			carousel.CurrentItem = new CarouselTestItem("Still not in the list");

			WaitUntil(() => ReferenceEquals(carousel.CurrentItem, b));
			Assert.Equal(1, carousel.Position);
		});
	}

	[GtkRuntimeFact]
	public void Strip_StaysInStepWithTheItemsAfterAMove()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C", "D" }.Select(t => new CarouselTestItem(t)));
		WithMappedCarousel(items, carousel =>
		{
			items.Move(0, 3);
			items.Move(2, 1);

			AssertStripMatchesPages(carousel);
			AssertPagesMatch(carousel, items);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChanges_WhenLayoutDisconnectsTheCarousel_DoNotRemoveAChildTwice()
	{
		var items = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		// Removing a widget from a container that isn't its parent only logs a GTK critical. Installing a handler
		// for them makes that visible: GirCore throws from the callback, and anything it records is asserted below.
		var criticals = new List<string>();
		var handlerId = GLib.Functions.LogSetHandler("Gtk", GLib.LogLevelFlags.LevelCritical,
			(_, _, message) => { lock (criticals) criticals.Add(message ?? string.Empty); });
		try
		{
			WithMappedCarousel(items, carousel =>
			{
				carousel.Position = 1;
				WaitUntil(() => !Sliding(carousel));
				// Removing the selected B makes C the shown page; measuring it disconnects the carousel.
				DisconnectOnMeasureView.MeasureHook = view =>
				{
					if (view.BindingContext is CarouselTestItem { Title: "C" })
					{
						DisconnectOnMeasureView.MeasureHook = null;
						carousel.DisconnectHandlers();
					}
				};
				lock (criticals)
					criticals.Clear();

				items.RemoveAt(1);

				Assert.Null(DisconnectOnMeasureView.MeasureHook);
				Assert.Empty(((IVisualTreeElement)carousel).GetVisualChildren());
				lock (criticals)
					Assert.Empty(criticals);
			}, template: new DataTemplate(() => new DisconnectOnMeasureView { Content = new Label() }));
		}
		finally
		{
			DisconnectOnMeasureView.MeasureHook = null;
			GLib.Functions.LogRemoveHandler("Gtk", handlerId);
		}
	}

	[GtkRuntimeFact]
	public void CollectionChanges_FromASubscriptionReplacedAndRestored_AreIgnored()
	{
		var original = new ObservableCollection<CarouselTestItem>(new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)));
		var other = new ObservableCollection<CarouselTestItem>(new[] { "X", "Y", "Z" }.Select(t => new CarouselTestItem(t)));
		CarouselView? carouselToSwap = null;
		int created = 0;
		// Subscribed first: the carousel goes A -> B -> A while A is still notifying it.
		original.CollectionChanged += (_, _) =>
		{
			if (carouselToSwap == null)
				return;
			var carousel = carouselToSwap;
			carouselToSwap = null;
			carousel.ItemsSource = other;
			carousel.ItemsSource = original;
		};

		WithMappedCarousel(original, carousel =>
		{
			carouselToSwap = carousel;
			created = 0;
			original[0] = new CarouselTestItem("A2");

			// Two rebuilds of three templates each; the stale Replace must not add a seventh.
			Assert.Equal(6, created);
			Assert.Same(original, carousel.ItemsSource);
			AssertPagesMatch(carousel, original);
		}, () => created++);
	}

	[GtkRuntimeFact]
	public void TogglingLoopDuringAWrappingSlide_SettlesOnTheSelectedPage()
	{
		foreach (var forward in new[] { false, true })
		{
			var items = new[] { "A", "B", "C" }.Select(t => new CarouselTestItem(t)).ToArray();
			WithMappedCarousel(items, carousel =>
			{
				carousel.Loop = true;
				carousel.Position = forward ? 2 : 0;
				WaitUntil(() => !Sliding(carousel) && ReferenceEquals(VisibleItem(carousel), items[forward ? 2 : 0]));
				// The loop's short way round leaves the strip: before the first page, or past the last one.
				carousel.Position = forward ? 0 : 2;
				Assert.True(Sliding(carousel), "The wrapping selection did not slide.");

				carousel.Loop = false;
				var handler = (CarouselViewHandler)carousel.Handler!;
				Assert.False(Sliding(carousel));
				Assert.Equal(carousel.Position, handler.ScrollPosition);
				Assert.Same(items[carousel.Position], VisibleItem(carousel));
			});
		}
	}

	[GtkRuntimeFact]
	public void AutoHeight_WithoutAnItemTemplate_MeasuresTheTextPage()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var carousel = new CarouselView { WidthRequest = 320, ItemsSource = new[] { "First page", "Second page" } };
		var host = new VerticalStackLayout { carousel };
		var widget = (Gtk.Widget)host.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(400, 300);
			window.SetChild(widget);
			window.Present();
			WaitUntil(() => carousel.Handler != null && ShownWidget(carousel) is { } shown && shown.GetMapped());
			var desired = ((IView)carousel).Measure(320, double.PositiveInfinity);
			Assert.True(desired.Height >= 10, $"An auto-height carousel of text pages measured {desired.Height}px.");
		}
		finally
		{
			window.SetChild(null);
			host.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void AutoHeight_WithoutAnItemTemplate_FollowsTheSelectedPage()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var carousel = new CarouselView
		{
			WidthRequest = 160,
			Loop = false,
			ItemsSource = new[] { "Short", string.Join(' ', Enumerable.Repeat("a much longer page of wrapping text", 6)) },
		};
		var host = new VerticalStackLayout { carousel };
		var widget = (Gtk.Widget)host.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(400, 600);
			window.SetChild(widget);
			window.Present();
			WaitUntil(() => carousel.Handler != null && ShownWidget(carousel) is { } shown && shown.GetMapped() && carousel.Height > 1);
			var short_ = carousel.Height;

			carousel.Position = 1;
			WaitUntil(() => carousel.Height > short_ + 20, () => $"The carousel stayed {carousel.Height}px tall on the taller page (was {short_}px).");
			var tall = carousel.Height;

			carousel.Position = 0;
			WaitUntil(() => carousel.Height < tall - 20, () => $"The carousel stayed {carousel.Height}px tall on the shorter page.");
		}
		finally
		{
			window.SetChild(null);
			host.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void AutoHeight_WithoutAnItemTemplate_MeasuresAtTheWidthTheCarouselEndsUpWith()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		foreach (var maximum in new[] { false, true })
		{
			// Either the carousel asks for 400px in a 200px column, or it allows 200px at most in a 400px column:
			// the text wraps at 200 in both.
			var carousel = new CarouselView
			{
				Loop = false,
				ItemsSource = new[] { string.Join(' ', Enumerable.Repeat("a long page of wrapping text", 6)) },
			};
			if (maximum)
				carousel.MaximumWidthRequest = 200;
			else
				carousel.WidthRequest = 400;
			var host = new Grid { ColumnDefinitions = { new ColumnDefinition(maximum ? 400 : 200) }, Children = { carousel } };
			var widget = (Gtk.Widget)host.ToPlatform(new GtkMauiContext(app.Services));
			using var window = Gtk.Window.New();
			try
			{
				window.SetDefaultSize(500, 600);
				window.SetChild(widget);
				window.Present();
				WaitUntil(() => carousel.Handler != null && ShownWidget(carousel) is { } shown && shown.GetMapped() && carousel.Height > 1);

				var offered = ((IView)carousel).Measure(maximum ? 400 : 200, double.PositiveInfinity);
				var reference = ((IView)carousel).Measure(200, double.PositiveInfinity);
				Assert.Equal(200, offered.Width);
				Assert.Equal(reference.Height, offered.Height);
				// Several lines at 200px, two at 400px: the height was not measured at the wider width.
				Assert.True(reference.Height > 40, $"Measured {reference.Height}px at 200px wide ({(maximum ? "maximum" : "request")}).");
				WaitUntil(() => carousel.Height >= reference.Height - 1, () => $"The carousel is {carousel.Height}px tall, the wrapped text needs {reference.Height}px.");
			}
			finally
			{
				window.SetChild(null);
				host.DisconnectHandlers();
				window.Destroy();
			}
		}
	}

	sealed class InvalidatingView : ContentView
	{
		public View? Invalidates { get; set; }
		public int Measures { get; private set; }

		protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
		{
			Measures++;
			if (Invalidates is IVisualElementController other)
				other.InvalidateMeasure(InvalidationTrigger.MeasureChanged);
			return base.MeasureOverride(widthConstraint, heightConstraint);
		}
	}

	[GtkRuntimeFact]
	public void ArrangingOnePage_ThatInvalidatesAnother_ArrangesTheOtherAgain()
	{
		var pages = new List<InvalidatingView>();
		var template = new DataTemplate(() =>
		{
			var page = new InvalidatingView { Content = new Label { Text = "page" } };
			pages.Add(page);
			return page;
		});
		WithMappedCarousel(new[] { "A", "B" }, carousel =>
		{
			carousel.PeekAreaInsets = new Thickness(40, 0);
			WaitUntil(() => pages.Count == 2 && pages.All(page => page.Measures > 0 && page.Handler?.PlatformView is Gtk.Widget { } w && w.GetMapped()));
			var (first, second) = (pages[0], pages[1]);
			first.Invalidates = second;
			Pump();
			var before = second.Measures;

			((IVisualElementController)first).InvalidateMeasure(InvalidationTrigger.MeasureChanged);
			WaitUntil(() => second.Measures > before, () => "Arranging the first page invalidated the second, which was not arranged again.");
		}, template: template);
	}

	static void Pump()
	{
		var timeout = Stopwatch.StartNew();
		while (timeout.Elapsed < TimeSpan.FromMilliseconds(300))
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
		}
	}

	static void AssertSurvivors(CarouselView carousel, Dictionary<CarouselTestItem, Entry> before, IEnumerable<CarouselTestItem> items, VisibleChildWatcher flash)
	{
		foreach (var item in items.Where(before.ContainsKey))
		{
			var view = RealizedView(carousel, item);
			Assert.Same(before[item], view);
			Assert.NotNull(view.Handler);
		}

		AssertStripMatchesPages(carousel);

		// Every position must still map to its item's page.
		var list = items.ToList();
		int original = carousel.Position;
		for (int i = 0; i < list.Count; i++)
		{
			carousel.Position = i;
			Assert.Same(list[i], carousel.CurrentItem);
			Assert.Same(list[i], VisibleItem(carousel));
		}
		carousel.Position = original;
		WaitUntil(() => !Sliding(carousel));
		flash.Reset();
	}

	static IEnumerable<Entry> RealizedViews(CarouselView carousel)
		=> ((IVisualTreeElement)carousel).GetVisualChildren().OfType<Entry>();

	static Entry RealizedView(CarouselView carousel, object item)
		=> RealizedViews(carousel).Single(v => ReferenceEquals(v.BindingContext, item));

	static Gtk.Widget Strip(CarouselView carousel)
		=> Assert.IsType<GtkLayoutPanel>(((Gtk.Widget)carousel.Handler!.PlatformView!).GetFirstChild());

	static bool Sliding(CarouselView carousel) => ((CarouselViewHandler)carousel.Handler!).IsSliding;

	static Gtk.Widget? ShownWidget(CarouselView carousel) => ((CarouselViewHandler)carousel.Handler!).ShownPage;

	static IEnumerable<Gtk.Widget> VisiblePages(CarouselView carousel)
	{
		for (var child = Strip(carousel).GetFirstChild(); child != null; child = child.GetNextSibling())
		{
			if (child.GetVisible())
				yield return child;
		}
	}

	static object? VisibleItem(CarouselView carousel)
	{
		var visible = ShownWidget(carousel);
		return visible != null
			? RealizedViews(carousel).FirstOrDefault(v => ReferenceEquals((v.Handler?.PlatformView as Gtk.Widget)?.GetParent(), visible))?.BindingContext
			: null;
	}

	// The strip shows exactly the selected page, and no frame between two selections shows another one.
	sealed class VisibleChildWatcher : IDisposable
	{
		readonly CarouselView _carousel;
		readonly uint _tick;
		Gtk.Widget? _initial;
		int _flashes;

		public VisibleChildWatcher(CarouselView carousel)
		{
			_carousel = carousel;
			_initial = ShownWidget(carousel);
			_tick = Strip(carousel).AddTickCallback((_, _) =>
			{
				if (!ShowsOnlyTheInitialPage())
					_flashes++;
				return true;
			});
		}

		bool ShowsOnlyTheInitialPage() => VisiblePages(_carousel).SequenceEqual(new[] { _initial! });

		public void Reset()
		{
			_flashes = 0;
			_initial = ShownWidget(_carousel);
		}

		public void AssertUnchanged()
		{
			Assert.Equal(0, _flashes);
			Assert.False(Sliding(_carousel));
			Assert.Same(_initial, ShownWidget(_carousel));
			Assert.True(ShowsOnlyTheInitialPage());
		}

		public void Dispose() => Strip(_carousel).RemoveTickCallback(_tick);
	}

	static void WithMappedCarousel(System.Collections.IList items, Action<CarouselView> test, Action? onTemplateCreated = null,
		DataTemplate? template = null, bool withTemplate = true)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var carousel = new CarouselView
		{
			WidthRequest = 320,
			HeightRequest = 120,
			ItemsSource = items,
			ItemTemplate = !withTemplate ? null : template ?? new DataTemplate(() =>
			{
				onTemplateCreated?.Invoke();
				return new Entry();
			}),
		};
		var widget = (Gtk.Widget)carousel.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(400, 200);
			window.SetChild(widget);
			window.Present();
			WaitUntil(() => ChildCount(Strip(carousel)) == items.Count
				&& ShownWidget(carousel) is { } visible && visible.GetMapped() && visible.GetAllocatedWidth() > 0);
			test(carousel);
		}
		finally
		{
			window.SetChild(null);
			carousel.DisconnectHandlers();
			window.Destroy();
		}
	}

	static void WithCarousel<T>(IEnumerable<T> items, Action<CarouselView, Gtk.Widget> test)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var carousel = new CarouselView { ItemsSource = items, Position = 1 };
		var widget = (Gtk.Widget)carousel.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			test(carousel, widget);
		}
		finally
		{
			carousel.DisconnectHandlers();
		}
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
