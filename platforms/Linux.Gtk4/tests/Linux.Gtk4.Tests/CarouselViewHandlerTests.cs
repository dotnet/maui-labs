using System.Collections.ObjectModel;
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
			var carouselWidget = Assert.IsType<Gtk.Box>(carousel.Handler!.PlatformView);
			var stack = Assert.IsType<Gtk.Stack>(carouselWidget.GetFirstChild());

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
			WaitUntil(() => !stack.GetTransitionRunning());
			var transitionType = stack.GetTransitionType();

			// Live ObservableCollection update re-realizes items cleanly
			items.Add(new CarouselTestItem("Four"));
			WaitUntil(() => ((IVisualTreeElement)carousel).GetVisualChildren().Count == 4);
			Assert.False(stack.GetTransitionRunning());
			Assert.Equal(transitionType, stack.GetTransitionType());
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
	public void Swipe_LoopWrapsPastBothEnds()
	{
		WithCarousel(new[] { "A", "B", "C" }, (carousel, widget) =>
		{
			carousel.Loop = true;
			using var controllers = widget.ObserveControllers();
			var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(i => controllers.GetObject((uint)i)).OfType<Gtk.GestureSwipe>());

			carousel.Position = 0;
			GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", 180, 0);
			Assert.Equal(2, carousel.Position);

			carousel.Position = 2;
			GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", -180, 0);
			Assert.Equal(0, carousel.Position);
		});
	}

	[GtkRuntimeFact]
	public void Swipe_WithoutLoopClampsAtBothEnds()
	{
		WithCarousel(new[] { "A", "B", "C" }, (carousel, widget) =>
		{
			carousel.Loop = false;
			using var controllers = widget.ObserveControllers();
			var gesture = Assert.Single(Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(i => controllers.GetObject((uint)i)).OfType<Gtk.GestureSwipe>());

			carousel.Position = 0;
			GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", 180, 0);
			Assert.Equal(0, carousel.Position);

			carousel.Position = 2;
			GtkSignalAssertions.EmitPointerSignal(gesture, Gtk.GestureSwipe.GetGType(), "swipe", -180, 0);
			Assert.Equal(2, carousel.Position);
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
	public void PositionAndCurrentItem_PreserveExactInstancesWhenItemsCompareEqual()
	{
		var first = new CarouselTestItem("A");
		var second = new CarouselTestItem("A");
		var items = new[] { first, second, new CarouselTestItem("B") };
		WithCarousel(items, (carousel, _) =>
		{
			Assert.Same(second, carousel.CurrentItem);

			carousel.Position = 0;
			Assert.Same(first, carousel.CurrentItem);

			carousel.CurrentItem = second;
			Assert.Equal(1, carousel.Position);
			Assert.Same(second, carousel.CurrentItem);
		});
	}

	[GtkRuntimeFact]
	public void CurrentItemMapping_PrefersTheCurrentOrNearestEqualItem()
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

			carousel.Position = 3;
			carousel.CurrentItem = items[0];
			Assert.Equal(2, carousel.Position);
		});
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
