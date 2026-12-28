using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.DevFlow.Agent.Core;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;
using static Microsoft.Maui.Platforms.Linux.Gtk4.Tests.GtkSignalAssertions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class CollectionViewHandlerTests(ITestOutputHelper output) : IDisposable
{
	// While the test thread owns the default context, GirCore defers finalizer-thread toggle-ref
	// removal to an idle on this thread, so released rows never run factory signals on the finalizer
	// thread concurrently with a handler. That thread can briefly hold the context itself.
	readonly GLib.MainContext _context = OwnDefaultContext();

	public void Dispose() => _context.Release();

	static GLib.MainContext OwnDefaultContext()
	{
		Gtk.Module.Initialize();
		var context = GLib.MainContext.Default();
		var acquiring = Stopwatch.StartNew();
		while (!context.Acquire())
		{
			Assert.True(acquiring.Elapsed < TimeSpan.FromSeconds(10), "Could not own the default GLib main context.");
			Thread.Sleep(1);
		}
		return context;
	}

	[GtkRuntimeFact]
	public void ScrollTo_SelectionModeChangeInSameFrame_ReissuesTarget() =>
		VerifyScrollToAfterRebuild(0);

	[GtkRuntimeFact]
	public void ScrollTo_ItemTemplateChangeInSameFrame_ReissuesTarget() =>
		VerifyScrollToAfterRebuild(1);

	[GtkRuntimeFact]
	public void ScrollTo_ItemsLayoutChangeInSameFrame_ReissuesTarget() =>
		VerifyScrollToAfterRebuild(2);

	static void VerifyScrollToAfterRebuild(int change)
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.ScrollMiddle();
			var target = fixture.Source[50];
			fixture.Collection.ScrollTo(target, position: ScrollToPosition.Center, animate: false);
			switch (change)
			{
				case 0:
					fixture.Collection.SelectionMode = SelectionMode.Single;
					break;
				case 1:
					fixture.Collection.ItemTemplate = new DataTemplate(() =>
					{
						var label = new Label { WidthRequest = 120, HeightRequest = 44 };
						label.SetBinding(Label.TextProperty, ".");
						return label;
					});
					break;
				case 2:
					var orientation = ((ItemsLayout)fixture.Collection.ItemsLayout).Orientation;
					fixture.Collection.ItemsLayout = fixture.Collection.ItemsLayout is GridItemsLayout
						? new LinearItemsLayout(orientation) : new GridItemsLayout(2, orientation);
					break;
			}
			fixture.Pump();
			var visible = fixture.FirstVisible(target, nativeRow: true);
			Assert.InRange(Math.Abs(visible.Offset - (fixture.Adjustment.GetPageSize() - visible.Extent) / 2), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void ScrollTo_HiddenTargetSettles_UpdateAndThresholdResume() =>
		VerifyUnrenderableScrollTarget(false);

	[GtkRuntimeFact]
	public void ScrollTo_NoViewTargetSettles_UpdateAndThresholdResume() =>
		VerifyUnrenderableScrollTarget(true);

	static void VerifyUnrenderableScrollTarget(bool noView)
	{
		WithUpdatingCollections(fixture =>
		{
			var target = fixture.Source[50];
			fixture.Collection.ItemTemplate = new UnrenderableItemTemplate(target, noView);
			fixture.Pump();
			fixture.ScrollMiddle();
			var events = 0;
			fixture.Collection.RemainingItemsThreshold = 5;
			fixture.Collection.RemainingItemsThresholdReached += (_, _) => events++;
			fixture.Collection.ScrollTo(target, position: ScrollToPosition.Center, animate: false);
			for (var i = 0; i < 3; i++)
				fixture.Pump();
			var before = fixture.Adjustment.GetValue();
			fixture.Source.Add("Appended after unrenderable target");
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.Adjustment.GetValue() - before), 0, 1);
			Assert.Equal(0, events);
			fixture.Adjustment.SetValue(fixture.Adjustment.GetUpper() - fixture.Adjustment.GetPageSize());
			WaitUntil(() => events == 1);
		});
	}

	sealed class UnrenderableItemTemplate(string target, bool noView) : DataTemplateSelector
	{
		public string Target { get; set; } = target;
		readonly DataTemplate _visible = new(() =>
		{
			var label = new Label { WidthRequest = 120, HeightRequest = 44 };
			label.SetBinding(Label.TextProperty, ".");
			return label;
		});
		readonly DataTemplate _unrenderable = new(() => noView
			? new object()
			: new Label { Text = target, WidthRequest = 120, HeightRequest = 44, IsVisible = false });

		protected override DataTemplate OnSelectTemplate(object item, BindableObject container) =>
			Equals(item, Target) ? _unrenderable : _visible;
	}

	[GtkRuntimeFact]
	public void ScrollTo_FirstItemThenInsertInSameFrame_WinsOverUpdateAnchor()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.ScrollMiddle();
			fixture.Collection.ScrollTo(0, animate: false);
			fixture.Source.Insert(0, "Fresh first item");
			fixture.Pump();
			Assert.InRange(fixture.Adjustment.GetValue(), 0, 1);
			fixture.FirstVisible("Fresh first item");
		});
	}

	[GtkRuntimeFact]
	public void ScrollTo_TargetThenRemoveAboveInSameFrame_FollowsTargetIdentity()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.ScrollMiddle();
			var target = fixture.Source[12];
			fixture.Collection.ScrollTo(12, position: ScrollToPosition.Start, animate: false);
			fixture.Source.RemoveAt(0);
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.FirstVisible(target).Offset), 0, 4);
		});
	}

	[GtkRuntimeFact]
	public void ScrollTo_TargetThenBackgroundRemoveBeforeAllocation_FollowsTargetIdentity()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.ScrollMiddle();
			var target = fixture.Source[12];
			fixture.Collection.ScrollTo(target, position: ScrollToPosition.Start, animate: false);
			Task.Run(() => fixture.Source.RemoveAt(0)).GetAwaiter().GetResult();
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.FirstVisible(target).Offset), 0, 4);
		});
	}

	[GtkRuntimeFact]
	public void ScrollTo_RequestWinsOverKeepLastItemUpdate()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepLastItemInView;
			fixture.ScrollMiddle();
			fixture.Collection.ScrollTo(0, animate: false);
			fixture.Source.Add("New last item");
			fixture.Pump();
			Assert.InRange(fixture.Adjustment.GetValue(), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void ScrollTo_ItemThenReplaceAndMoveInSameFrame_PreservesAlignment()
	{
		foreach (var position in new[] { ScrollToPosition.Center, ScrollToPosition.End })
			WithUpdatingCollections(fixture =>
			{
				fixture.ScrollMiddle();
				var target = fixture.Source[12];
				fixture.Collection.ScrollTo(target, position: position, animate: false);
				fixture.Source[0] = "Replacement before target";
				fixture.Source.Move(12, 65);
				fixture.Pump();
				var visible = fixture.FirstVisible(target, nativeRow: true);
				var expected = fixture.Adjustment.GetPageSize() - visible.Extent;
				if (position == ScrollToPosition.Center)
					expected /= 2;
				Assert.InRange(Math.Abs(visible.Offset - expected), 0, 4);
			});
	}

	[GtkRuntimeFact]
	public void ScrollTo_OversizedItemSettles_AndLaterUpdatesCanFollowEnd()
	{
		WithUpdatingCollections(fixture =>
		{
			bool horizontal = fixture.Collection.ItemsLayout is LinearItemsLayout { Orientation: ItemsLayoutOrientation.Horizontal }
				or GridItemsLayout { Orientation: ItemsLayoutOrientation.Horizontal };
			fixture.Collection.ItemTemplate = new DataTemplate(() =>
			{
				var label = new Label { WidthRequest = horizontal ? 600 : 120, HeightRequest = horizontal ? 44 : 500 };
				label.SetBinding(Label.TextProperty, ".");
				return label;
			});
			fixture.Pump();
			fixture.ScrollMiddle();
			var target = fixture.Source[12];
			fixture.Collection.ScrollTo(target, animate: false);
			fixture.Source.Insert(0, "Before oversized target");
			fixture.Pump();
			fixture.FirstVisible(target);
			fixture.Collection.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepLastItemInView;
			fixture.Source.Add("New final item");
			fixture.Pump();
			Assert.InRange(fixture.Adjustment.GetUpper() - fixture.Adjustment.GetPageSize()
				- fixture.Adjustment.GetValue(), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_AppendingKeepsScrollOffset()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.ScrollMiddle();
			var before = fixture.Adjustment.GetValue();
			fixture.Source.Add("Appended");
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.Adjustment.GetValue() - before), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_RemovingBeforeViewportKeepsVisibleItem()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.ScrollMiddle();
			var before = fixture.FirstVisible();
			fixture.Source.RemoveAt(0);
			fixture.Pump();
			var after = fixture.FirstVisible(before.Item);
			Assert.Equal(before.Item, after.Item);
			Assert.InRange(Math.Abs(after.Offset - before.Offset), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_RemovedAnchorWithHiddenFallback_SettlesAndAllowsScrollAndThreshold()
	{
		WithUpdatingCollections(fixture =>
		{
			var template = new UnrenderableItemTemplate(string.Empty, false);
			fixture.Collection.ItemTemplate = template;
			fixture.Pump();
			fixture.ScrollMiddle();
			var anchor = fixture.FirstVisible().Item;
			int index = fixture.Source.IndexOf(anchor);
			template.Target = fixture.Source[index + 1];
			var fallbackViews = ((IVisualTreeElement)fixture.Collection).GetVisualChildren().OfType<Label>()
				.Where(label => Equals(label.BindingContext, template.Target)).ToArray();
			Assert.NotEmpty(fallbackViews);
			foreach (var fallback in fallbackViews)
				fallback.IsVisible = false;
			var events = 0;
			fixture.Collection.RemainingItemsThreshold = 5;
			fixture.Collection.RemainingItemsThresholdReached += (_, _) => events++;
			fixture.Source.RemoveAt(index);
			for (var i = 0; i < 3; i++)
				fixture.Pump();

			// A user scroll after eighteen frames must not be undone by stale restoration.
			var userOffset = fixture.Adjustment.GetValue() / 2;
			fixture.Adjustment.SetValue(userOffset);
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.Adjustment.GetValue() - userOffset), 0, 1);
			Assert.Equal(0, events);
			fixture.Adjustment.SetValue(fixture.Adjustment.GetUpper() - fixture.Adjustment.GetPageSize());
			WaitUntil(() => events == 1);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_KeepLastItemInViewFollowsEnd()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepLastItemInView;
			fixture.Source.Add("New last item");
			fixture.Pump();
			Assert.InRange(fixture.Adjustment.GetUpper() - fixture.Adjustment.GetPageSize()
				- fixture.Adjustment.GetValue(), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_AddKeepsNativeSelection()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.SelectionMode = SelectionMode.Single;
			fixture.Pump();
			fixture.ScrollMiddle();
			var selected = fixture.Source[35];
			fixture.Collection.SelectedItem = selected;
			var selection = fixture.Selection;
			var changes = 0;
			fixture.Collection.SelectionChanged += (_, _) => changes++;
			fixture.Source.Insert(0, "Inserted before selection");
			fixture.Pump();
			Assert.Same(selection, fixture.Selection);
			Assert.Same(selected, fixture.Collection.SelectedItem);
			Assert.True(fixture.Selection.IsSelected(37)); // Header plus the inserted data item.
			Assert.Equal(0, changes);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_KeepScrollOffsetPreservesPixels()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepScrollOffset;
			fixture.ScrollMiddle();
			var before = fixture.Adjustment.GetValue();
			fixture.Source.RemoveAt(0);
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.Adjustment.GetValue() - before), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_ReplaceAndMoveKeepAnchorAndSelection()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.SelectionMode = SelectionMode.Single;
			fixture.Pump();
			fixture.ScrollMiddle();
			var before = fixture.FirstVisible();
			fixture.Collection.SelectedItem = before.Item;
			var selection = fixture.Selection;
			fixture.Source[0] = "Replacement";
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.FirstVisible(before.Item).Offset - before.Offset), 0, 1);
			fixture.Source.Move(0, fixture.Source.Count - 1);
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.FirstVisible(before.Item).Offset - before.Offset), 0, 1);
			var moved = fixture.FirstVisible().Item;
			fixture.Collection.SelectedItem = moved;
			fixture.Source.Move(fixture.Source.IndexOf(moved), fixture.Source.Count - 1);
			fixture.Pump();
			fixture.FirstVisible(moved);
			Assert.Same(selection, fixture.Selection);
			Assert.Equal(moved, fixture.Collection.SelectedItem);
			Assert.True(selection.IsSelected((uint)fixture.Source.Count));
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_GroupedSourcesAndEmptyRowsRemainUsable()
	{
		WithUpdatingCollections(fixture =>
		{
			var groups = fixture.ShowTwoGroups();
			fixture.ScrollMiddle();
			var before = fixture.FirstVisible();
			var model = fixture.Selection;
			groups[0].Insert(0, "Inserted in first group");
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.FirstVisible(before.Item).Offset - before.Offset), 0, 1);
			Assert.Same(model, fixture.Selection);
			groups.Move(0, 1);
			fixture.Pump();
			fixture.FirstVisible(before.Item);
			Assert.Same(model, fixture.Selection);
			groups.Clear();
			fixture.Pump();
			Assert.Contains("No items", NativeLabelTexts(fixture.Handler.PlatformView));
			groups.Add(new System.Collections.ObjectModel.ObservableCollection<string> { "Restored item" });
			fixture.Pump();
			Assert.Contains("Restored item", NativeLabelTexts(fixture.Handler.PlatformView));
			Assert.DoesNotContain("No items", NativeLabelTexts(fixture.Handler.PlatformView));
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_GroupedMoveRestoresAnchorWhenSlowFramesDelayIdle()
	{
		WithUpdatingCollections(fixture =>
		{
			var groups = fixture.ShowTwoGroups();
			fixture.ScrollMiddle();
			var before = fixture.FirstVisible();
			groups[0].Insert(0, "Inserted in first group");
			fixture.Pump();
			// Frames that overrun their interval starve idle sources, as on a loaded CI runner, so
			// the anchor restore gets fewer idle passes than there are frames.
			var slowFrames = 8;
			fixture.Handler.PlatformView.AddTickCallback((_, _) =>
			{
				Thread.Sleep(25);
				return --slowFrames > 0;
			});
			groups.Move(0, 1);
			fixture.Pump();
			fixture.FirstVisible(before.Item);
			Assert.False(fixture.Handler.IsScrollRestorationPending);
		});
	}

	[GtkRuntimeFact]
	public void ItemsUpdatingScrollModeChange_CancellingQueuedReset_RequeuesIt()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.Header = null;
			fixture.Collection.Footer = null;
			fixture.Collection.EmptyView = null;
			fixture.Collection.ItemsSource = new List<string>();
			fixture.Pump();
			fixture.Collection.ItemsSource = new List<string>();
			// An unresolvable ScrollTo clears the pending threshold check that would otherwise
			// requeue the reset restore.
			fixture.Collection.ScrollTo("missing", position: ScrollToPosition.Start, animate: false);
			// Tick callbacks run newest first: this idle is queued before the viewport observer
			// queues the reset restore, and runs before it.
			fixture.Handler.PlatformView.AddTickCallback((_, _) =>
			{
				GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_HIGH, () =>
				{
					fixture.Collection.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepScrollOffset;
					return false;
				});
				return false;
			});
			fixture.Pump();
			Assert.False(fixture.Handler.IsScrollRestorationPending);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_AnchorWithoutGeometryForSeveralPassesIsStillRestored()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.ScrollMiddle();
			string? anchor = null;
			double anchorOffset = 0;
			fixture.RunRestorePassesBeforeLayout(() =>
			{
				fixture.Source.Insert(0, "Inserted before the anchor");
				(anchor, anchorOffset) = fixture.CapturedAnchor();
				// Replacing the anchor with itself rebinds its row to a new template view, which has
				// no allocation until GTK's next layout.
				fixture.Source[fixture.Source.IndexOf(anchor)] = anchor;
			}, 3, () => fixture.IsUnallocated(anchor!));
			Assert.True(fixture.Handler.IsScrollRestorationPending);
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.FirstVisible(anchor, nativeRow: true).Offset - anchorOffset), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void ScrollTo_TargetWithoutGeometryForSeveralPassesIsStillAligned()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.ScrollMiddle();
			var index = fixture.Source.IndexOf(fixture.FirstVisible().Item) + 2;
			var target = fixture.Source[index];
			Assert.NotEqual(0, fixture.FirstVisible(target, nativeRow: true).Offset);
			fixture.RunRestorePassesBeforeLayout(() =>
			{
				fixture.Collection.ScrollTo(target, position: ScrollToPosition.Start, animate: false);
				fixture.Source[index] = "Replacement target";
			}, 3, () => fixture.IsUnallocated("Replacement target"));
			Assert.True(fixture.Handler.IsScrollRestorationPending);
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.FirstVisible("Replacement target", nativeRow: true).Offset), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_StringFactoryKeepsOffset()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.ItemTemplate = null;
			fixture.Collection.Header = null;
			fixture.Collection.Footer = null;
			fixture.Collection.EmptyView = null;
			fixture.Pump();
			fixture.ScrollMiddle();
			var before = fixture.Adjustment.GetValue();
			fixture.Source.Add("New string row");
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.Adjustment.GetValue() - before), 0, 1);
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_MultipleSelectionSurvivesMutation()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.SelectionMode = SelectionMode.Multiple;
			var selected = new object[] { fixture.Source[30], fixture.Source[40] };
			fixture.Collection.SelectedItems = selected;
			fixture.Source.Insert(0, "Before both selected items");
			fixture.Pump();
			Assert.Equal(selected, fixture.Collection.SelectedItems);
			Assert.True(fixture.Selection.IsSelected(32));
			Assert.True(fixture.Selection.IsSelected(42));
		});
	}

	[GtkRuntimeFact]
	public void CollectionChange_ResetThenRefillDoesNotRestoreRetiredOffset()
	{
		WithUpdatingCollections(fixture =>
		{
			fixture.Collection.Header = null;
			fixture.Collection.Footer = new HorizontalStackLayout
			{
				Padding = new Thickness(12, 12, 12, 16),
				HorizontalOptions = LayoutOptions.Center,
				Children = { new Label { Text = "Footer status", FontSize = 13 } },
			};
			fixture.Collection.EmptyView = null;
			fixture.Collection.ItemTemplate = new DataTemplate(() =>
			{
				var title = new Label { FontAttributes = FontAttributes.Bold };
				title.SetBinding(Label.TextProperty, ".");
				return new Grid
				{
				Padding = new Thickness(12, 10),
				Children =
				{
					new VerticalStackLayout
					{
						Children = { title, new Label { Text = "Details", FontSize = 13 } },
					},
				},
				};
			});
			fixture.Pump();
			fixture.ScrollMiddle();
			fixture.Source.Clear();
			for (var i = 0; i < 20; i++)
				fixture.Source.Add($"Reset row {i:000}");
			fixture.Pump();
			Assert.InRange(fixture.Adjustment.GetValue(), 0, 1);
		});
	}

	static void WithUpdatingCollections(Action<UpdatingCollection> test)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		foreach (var grid in new[] { false, true })
			foreach (var horizontal in new[] { false, true })
			{
				using var fixture = new UpdatingCollection(grid, horizontal);
				test(fixture);
			}
	}

	sealed class UpdatingCollection : IDisposable
	{
		readonly MauiApp _app;
		readonly Gtk.Window _window;
		readonly bool _horizontal;
		public System.Collections.ObjectModel.ObservableCollection<string> Source { get; } =
			new(Enumerable.Range(0, 80).Select(i => $"Item {i:000}"));
		public CollectionView Collection { get; }
		public CollectionViewHandler Handler { get; }
		public Gtk.Adjustment Adjustment => _horizontal
			? Handler.PlatformView.GetHadjustment() : Handler.PlatformView.GetVadjustment();
		public Gtk.SelectionModel Selection => Handler.PlatformView.GetChild() switch
		{
			Gtk.ListView list => list.GetModel()!,
			Gtk.GridView grid => grid.GetModel()!,
			_ => throw new InvalidOperationException("Expected a native items view."),
		};

		public UpdatingCollection(bool grid, bool horizontal)
		{
			_horizontal = horizontal;
			_app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
			var orientation = horizontal ? ItemsLayoutOrientation.Horizontal : ItemsLayoutOrientation.Vertical;
			Collection = new CollectionView
			{
				ItemsSource = Source,
				ItemsLayout = grid ? new GridItemsLayout(2, orientation) : new LinearItemsLayout(orientation),
				Header = "Header",
				Footer = "Footer",
				EmptyView = "No items",
				SelectionMode = SelectionMode.None,
				ItemTemplate = new DataTemplate(() =>
				{
					var label = new Label { WidthRequest = 120, HeightRequest = 44 };
					label.SetBinding(Label.TextProperty, ".");
					return label;
				}),
			};
			Handler = new CollectionViewHandler();
			Handler.SetMauiContext(new GtkMauiContext(_app.Services));
			Handler.SetVirtualView(Collection);
			_window = Gtk.Window.New();
			_window.SetDefaultSize(420, 260);
			_window.SetChild(Handler.PlatformView);
			_window.Present();
			WaitUntil(() => Adjustment.GetPageSize() > 0 && Adjustment.GetUpper() > Adjustment.GetPageSize() * 2);
			Pump();
		}

		public void ScrollMiddle()
		{
			Adjustment.SetValue((Adjustment.GetUpper() - Adjustment.GetPageSize()) / 2);
			Pump();
			Assert.True(Adjustment.GetValue() > Adjustment.GetPageSize());
		}

		public (string Item, double Offset, double Extent) FirstVisible(string? requiredItem = null, bool nativeRow = false)
		{
			using var point = Graphene.Point.Alloc();
			point.Init(0, 0);
			var visible = new List<(string Item, double Offset, double Extent)>();
			foreach (var label in ((IVisualTreeElement)Collection).GetVisualChildren().OfType<Label>())
				if (label.BindingContext is string item && label.Handler?.PlatformView is Gtk.Widget child)
				{
					var widget = nativeRow ? child.GetParent() ?? child : child;
					if (widget.GetMapped() && widget.ComputePoint(Handler.PlatformView, point, out var position))
					{
						var offset = _horizontal ? position.X : position.Y;
						var extent = _horizontal ? widget.GetAllocatedWidth() : widget.GetAllocatedHeight();
						if (offset < Adjustment.GetPageSize() && offset + extent > 0 &&
							(requiredItem == null || item == requiredItem))
							visible.Add((item, offset, extent));
					}
				}
			Assert.NotEmpty(visible);
			return visible.OrderBy(item => item.Offset).ThenBy(item => item.Item).First();
		}

		public System.Collections.ObjectModel.ObservableCollection<
			System.Collections.ObjectModel.ObservableCollection<string>> ShowTwoGroups()
		{
			var groups = new System.Collections.ObjectModel.ObservableCollection<
				System.Collections.ObjectModel.ObservableCollection<string>>
			{
				new(Enumerable.Range(0, 40).Select(i => $"First {i:000}")),
				new(Enumerable.Range(0, 40).Select(i => $"Second {i:000}")),
			};
			Collection.ItemsSource = null;
			Collection.IsGrouped = true;
			Collection.GroupHeaderTemplate = new DataTemplate(() => new Label { Text = "Group", HeightRequest = 36 });
			Collection.ItemsSource = groups;
			Pump();
			return groups;
		}

		// Applies a change from a frame's after-paint, where the next frame is not due yet, and runs
		// the given number of restore passes before GTK lays out the rows the change rebound.
		public void RunRestorePassesBeforeLayout(Action change, int passes, Func<bool> targetUnallocated)
		{
			var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
			var queueRestore = typeof(CollectionViewHandler).GetMethod("OnViewportAllocated", flags)!;
			var restoring = typeof(CollectionViewHandler).GetField("_scrollUpdateSource", flags)!;
			var clock = Handler.PlatformView.GetFrameClock()!;
			int? ranBeforeLayout = null;
			var unallocated = false;
			System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
			void Run(Gdk.FrameClock sender, EventArgs args)
			{
				clock.OnAfterPaint -= Run;
				var ran = 0;
				// GirCore exits the process for an exception that escapes a signal handler.
				try
				{
					change();
					unallocated = targetUnallocated();
					for (var pass = 0; pass < passes; pass++)
					{
						queueRestore.Invoke(Handler, [Handler.PlatformView.GetAllocatedWidth(), Handler.PlatformView.GetAllocatedHeight()]);
						if ((uint)restoring.GetValue(Handler)! == 0)
							break;
						for (var i = 0; i < 100 && (uint)restoring.GetValue(Handler)! != 0; i++)
							GLib.MainContext.Default().Iteration(false);
						if ((uint)restoring.GetValue(Handler)! != 0)
							break;
						ran++;
					}
				}
				catch (Exception ex)
				{
					failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
				}
				ranBeforeLayout = ran;
			}
			clock.OnAfterPaint += Run;
			PumpUntil(() => ranBeforeLayout != null);
			failure?.Throw();
			Assert.True(unallocated, "The change did not leave the target's row unallocated.");
			Assert.True(ranBeforeLayout == passes, $"Only {ranBeforeLayout} of {passes} restore passes ran before the next layout.");
		}

		public (string Item, double Offset) CapturedAnchor()
		{
			var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
			var update = typeof(CollectionViewHandler).GetField("_scrollUpdate", flags)!.GetValue(Handler)!;
			return ((string)update.GetType().GetProperty("Item")!.GetValue(update)!,
				(double)update.GetType().GetProperty("ItemOffset")!.GetValue(update)!);
		}

		public bool IsUnallocated(string item) => ((IVisualTreeElement)Collection).GetVisualChildren().OfType<Label>()
			.Any(label => Equals(label.BindingContext, item) && label.Handler?.PlatformView is Gtk.Widget widget &&
				widget.GetVisible() && widget.GetMapped() && (widget.GetAllocatedWidth() <= 0 || widget.GetAllocatedHeight() <= 0));

		public void Pump()
		{
			var frames = 0;
			Handler.PlatformView.AddTickCallback((_, _) => ++frames < 6);
			// Restoration runs in idle passes between frames; a fixed frame count can end first.
			PumpUntil(() => frames >= 6 && (!Handler.IsScrollRestorationPending || !Handler.PlatformView.GetMapped()));
			PumpThroughSentinel();
		}

		public void Dispose()
		{
			_window.SetChild(null);
			Collection.DisconnectHandlers();
			_window.Destroy();
			_window.Dispose();
			_app.Dispose();
		}
	}

	[GtkRuntimeFact]
	public void CollectionChange_AppendRearmsThresholdWithoutClamping()
	{
		WithUpdatingCollections(fixture =>
		{
			var events = 0;
			var commands = 0;
			fixture.Collection.RemainingItemsThreshold = 5;
			fixture.Collection.RemainingItemsThresholdReached += (_, _) => events++;
			fixture.Collection.RemainingItemsThresholdReachedCommand = new Command(() => commands++);
			fixture.Collection.ScrollTo(fixture.Source.Count - 1, position: ScrollToPosition.End, animate: false);
			WaitUntil(() => events == 1);
			fixture.Pump();
			var before = fixture.Adjustment.GetValue();
			for (var i = 0; i < 20; i++)
				fixture.Source.Add($"Next page {i}");
			fixture.Pump();
			Assert.InRange(Math.Abs(fixture.Adjustment.GetValue() - before), 0, 1);
			Assert.Equal(1, events);
			Assert.Equal(1, commands);
			fixture.Collection.ScrollTo(fixture.Source.Count - 1, position: ScrollToPosition.End, animate: false);
			WaitUntil(() => events == 2);
			Assert.Equal(2, commands);
			fixture.Collection.ItemsSource = new[] { "Filtered item" };
			fixture.Pump();
			Assert.Equal(0, fixture.Adjustment.GetValue());
			Assert.Equal(3, events);
			Assert.Equal(3, commands);
		});
	}

	[GtkRuntimeFact]
	public void RemainingItemsThreshold_VerticalList_FiresOnceAndRearms() =>
		VerifyRemainingItemsThreshold(false, ItemsLayoutOrientation.Vertical);

	[GtkRuntimeFact]
	public void RemainingItemsThreshold_HorizontalList_FiresOnceAndRearms() =>
		VerifyRemainingItemsThreshold(false, ItemsLayoutOrientation.Horizontal);

	[GtkRuntimeFact]
	public void RemainingItemsThreshold_VerticalGrid_FiresOnceAndRearms() =>
		VerifyRemainingItemsThreshold(true, ItemsLayoutOrientation.Vertical);

	[GtkRuntimeFact]
	public void RemainingItemsThreshold_HorizontalGrid_FiresOnceAndRearms() =>
		VerifyRemainingItemsThreshold(true, ItemsLayoutOrientation.Horizontal);

	void VerifyRemainingItemsThreshold(bool grid, ItemsLayoutOrientation orientation)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		foreach (var templated in new[] { false, true })
		{
			var source = new System.Collections.ObjectModel.ObservableCollection<string>(
				Enumerable.Range(0, 100).Select(i => $"Item {i}"));
			var parameter = new object();
			var events = 0;
			var commands = 0;
			var collection = new CollectionView
			{
				ItemsSource = source,
				ItemsLayout = grid ? new GridItemsLayout(2, orientation) : new LinearItemsLayout(orientation),
				Header = templated ? "Header" : null,
				Footer = templated ? "Footer" : null,
				EmptyView = templated ? "Empty" : null,
				RemainingItemsThreshold = -1,
				RemainingItemsThresholdReachedCommandParameter = parameter,
				RemainingItemsThresholdReachedCommand = new Command<object>(value =>
				{
					Assert.Same(parameter, value);
					commands++;
				}),
				ItemTemplate = templated ? new DataTemplate(() =>
				{
					var label = new Label { WidthRequest = 120, HeightRequest = 50 };
					label.SetBinding(Label.TextProperty, ".");
					return label;
				}) : null,
			};
			collection.RemainingItemsThresholdReached += (_, _) => events++;
			var handler = new CollectionViewHandler();
			handler.SetMauiContext(new GtkMauiContext(app.Services));
			using var window = Gtk.Window.New();
			try
			{
				handler.SetVirtualView(collection);
				window.SetDefaultSize(400, 240);
				window.SetChild(handler.PlatformView);
				window.Present();
				var adjustment = orientation == ItemsLayoutOrientation.Horizontal
					? handler.PlatformView.GetHadjustment() : handler.PlatformView.GetVadjustment();
				WaitUntil(() => adjustment.GetPageSize() > 0 && adjustment.GetUpper() > adjustment.GetPageSize() * 2);
				ScrollToEnd();
				Assert.Equal(0, events);
				collection.RemainingItemsThreshold = 0;
				PumpFrames();
				Assert.Equal(0, events);
				adjustment.SetValue(adjustment.GetValue() - 1);
				WaitUntil(() => events == 1, () => $"Expected threshold event for {orientation}, grid={grid}, templated={templated}.");
				Assert.Equal(1, commands);
				adjustment.SetValue(adjustment.GetValue() - 1);
				PumpFrames();
				Assert.Equal(1, events);

				adjustment.SetValue(0);
				PumpFrames();
				ScrollToEnd();
				Assert.Equal(2, events);
				Assert.Equal(2, commands);

				adjustment.SetValue(0);
				PumpFrames();
				source.Add("New last item");
				ScrollToEnd();
				Assert.Equal(3, events);
				Assert.Equal(3, commands);

				collection.RemainingItemsThreshold = -1;
				collection.ItemsSource = Array.Empty<string>();
				collection.RemainingItemsThreshold = 100;
				PumpFrames();
				Assert.Equal(3, events);
				collection.RemainingItemsThreshold = 2;
				collection.ItemsSource = source;
				adjustment.SetValue(0);
				PumpFrames();
				Assert.Equal(3, events);
				collection.RemainingItemsThreshold = 0;
				collection.ScrollTo(source.Count - 4, position: ScrollToPosition.End, animate: false);
				PumpFrames();
				Assert.Equal(3, events);
				collection.RemainingItemsThreshold = 5;
				PumpFrames();
				Assert.Equal(3, events);
				adjustment.SetValue(adjustment.GetValue() + 1);
				WaitUntil(() => events == 4);
				Assert.Equal(4, commands);
				adjustment.SetValue(0);
				PumpFrames();
				ScrollToEnd();
				Assert.Equal(5, events);
				Assert.Equal(5, commands);
				output.WriteLine($"Threshold passed: {orientation}, grid={grid}, templated={templated}; event/command counts={events}/{commands}.");
			}
			finally
			{
				window.SetChild(null);
				((IElementHandler)handler).DisconnectHandler();
				window.Destroy();
			}

			void ScrollToEnd()
			{
				PumpFrames();
				var adjustment = orientation == ItemsLayoutOrientation.Horizontal
					? handler.PlatformView.GetHadjustment() : handler.PlatformView.GetVadjustment();
				adjustment.SetValue(adjustment.GetUpper() - adjustment.GetPageSize());
				PumpFrames();
			}

			void PumpFrames()
			{
				var frames = 0;
				handler.PlatformView.AddTickCallback((_, _) => ++frames < 6);
				WaitUntil(() => frames >= 6);
				PumpThroughSentinel();
			}
		}
	}

	[GtkRuntimeFact]
	public void RemainingItemsThreshold_ShortList_DoesNotFireOnLayoutOrItemsChange()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		foreach (var grid in new[] { false, true })
			foreach (var orientation in new[] { ItemsLayoutOrientation.Vertical, ItemsLayoutOrientation.Horizontal })
				VerifyShortListSourceChanges(app.Services, grid, orientation);
	}

	static void VerifyShortListSourceChanges(IServiceProvider services, bool grid, ItemsLayoutOrientation orientation)
	{
		var source = new System.Collections.ObjectModel.ObservableCollection<string> { "First" };
		var events = 0;
		var collection = new CollectionView
		{
			ItemsSource = source,
			RemainingItemsThreshold = 5,
			ItemsLayout = grid ? new GridItemsLayout(2, orientation) : new LinearItemsLayout(orientation),
		};
		collection.RemainingItemsThresholdReached += (_, _) => events++;
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 240);
			window.SetChild(handler.PlatformView);
			window.Present();
			PumpLayout();
			Assert.Equal(0, events);
			source.Add("Second");
			PumpLayout();
			Assert.Equal(0, events);
			collection.RemainingItemsThreshold = 0;
			window.SetDefaultSize(420, 260);
			PumpLayout();
			Assert.Equal(0, events);
			collection.RemainingItemsThreshold = 5;
			collection.ItemsSource = Enumerable.Range(0, 60).Select(i => $"Long list {i}").ToArray();
			PumpLayout();
			Assert.Equal(0, events);
			var adjustment = orientation == ItemsLayoutOrientation.Horizontal
				? handler.PlatformView.GetHadjustment() : handler.PlatformView.GetVadjustment();
			adjustment.SetValue(adjustment.GetUpper() - adjustment.GetPageSize());
			WaitUntil(() => events == 1);
			collection.ItemsSource = Enumerable.Range(0, 4).Select(i => $"Filtered {i}").ToArray();
			PumpLayout();
			Assert.Equal(0, adjustment.GetValue());
			Assert.Equal(2, events);
			collection.ItemsSource = source;
			PumpLayout();
			Assert.Equal(2, events);
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		void PumpLayout()
		{
			var frames = 0;
			handler.PlatformView.AddTickCallback((_, _) => ++frames < 6);
			WaitUntil(() => frames >= 6);
			PumpThroughSentinel();
		}
	}

	[GtkRuntimeFact]
	public void RemainingItemsThreshold_CommandCanAppendSynchronously_WithoutReenteringGtkFactory()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var source = new System.Collections.ObjectModel.ObservableCollection<string>(
			Enumerable.Range(0, 20).Select(i => $"Initial {i}"));
		var commands = 0;
		var events = 0;
		var collection = new CollectionView
		{
			ItemsSource = source,
			RemainingItemsThreshold = 0,
			ItemTemplate = new DataTemplate(() => new Label { HeightRequest = 60 }),
			RemainingItemsThresholdReachedCommand = new Command(() =>
			{
				commands++;
				if (commands == 1)
					for (var i = 0; i < 30; i++)
						source.Add($"Added {i}");
			}),
		};
		collection.RemainingItemsThresholdReached += (_, _) => events++;
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 240);
			window.SetChild(handler.PlatformView);
			window.Present();
			WaitUntil(() => handler.PlatformView.GetVadjustment().GetUpper() > 1000);
			PumpThroughSentinel();
			Assert.Equal(0, commands);
			var adjustment = handler.PlatformView.GetVadjustment();
			collection.ScrollTo(source.Count - 1, position: ScrollToPosition.End, animate: false);
			WaitUntil(() => commands == 1);
			PumpThroughSentinel();
			Assert.Equal(1, events);
			Assert.Equal(50, source.Count);
			collection.ScrollTo(source.Count - 1, position: ScrollToPosition.End, animate: false);
			WaitUntil(() => commands == 2);
			Assert.Equal(2, events);
			((IElementHandler)handler).DisconnectHandler();
			source.Add("After disconnect");
			adjustment.SetValue(0);
			PumpThroughSentinel();
			Assert.Equal(2, events);
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void HorizontalGridEmptyView_FitsCrossAxis_AfterSpanAndViewportChanges()
	{
		VerifyGridEmptyViewCrossAxis(ItemsLayoutOrientation.Horizontal);
	}

	[GtkRuntimeFact]
	public void VerticalGridCenteredEmptyView_FitsCrossAxis_AfterSpanAndViewportChanges()
	{
		VerifyGridEmptyViewCrossAxis(ItemsLayoutOrientation.Vertical);
	}

	void VerifyGridEmptyViewCrossAxis(ItemsLayoutOrientation orientation)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var layout = new GridItemsLayout(2, orientation);
		var empty = new Grid
		{
			HorizontalOptions = orientation == ItemsLayoutOrientation.Vertical ? LayoutOptions.Center : LayoutOptions.Fill,
			VerticalOptions = orientation == ItemsLayoutOrientation.Horizontal ? LayoutOptions.Fill : LayoutOptions.Center,
			Children = { new Label { Text = string.Join(" ", Enumerable.Repeat("No matching items were found.", 8)) } },
		};
		var collection = new CollectionView { ItemsLayout = layout, EmptyView = empty, ItemsSource = new[] { "Present" } };
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(600, 360);
			window.SetChild(handler.PlatformView);
			window.Present();
			WaitUntil(() => handler.PlatformView.GetChild()!.GetAllocatedWidth() == 600);
			collection.ItemsSource = Array.Empty<string>();
			AssertFits();
			layout.Span = 3;
			AssertFits();
			collection.Header = new Grid { Children = { new Label { Text = "Header" } } };
			collection.Footer = new Grid { Children = { new Label { Text = "Footer" } } };
			AssertFits();
			handler.PlatformView.SetOverlayScrolling(false);
			handler.PlatformView.SetPolicy(Gtk.PolicyType.Always, Gtk.PolicyType.Always);
			AssertFits();
			handler.PlatformView.SetPolicy(Gtk.PolicyType.Automatic, Gtk.PolicyType.Automatic);
			AssertFits();
			window.SetDefaultSize(420, 270);
			WaitUntil(() => handler.PlatformView.GetAllocatedWidth() == 420);
			AssertFits();
			layout.Span = 2;
			AssertFits();
			collection.ItemsLayout = new GridItemsLayout(2, orientation == ItemsLayoutOrientation.Horizontal
				? ItemsLayoutOrientation.Vertical : ItemsLayoutOrientation.Horizontal);
			AssertFits();
			collection.ItemsLayout = layout;
			AssertFits();
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		void AssertFits()
		{
			// GTK maps a row before committing the new grid adjustment extents.
			var frames = 0;
			handler.PlatformView.AddTickCallback((_, _) => ++frames < 4);
			WaitUntil(() => frames >= 4);
			var currentLayout = (GridItemsLayout)collection.ItemsLayout;
			var cross = currentLayout.Orientation == ItemsLayoutOrientation.Horizontal
				? handler.PlatformView.GetVadjustment() : handler.PlatformView.GetHadjustment();
			WaitUntil(() => empty.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped() &&
				empty.Width > 0 && empty.Height > 0 && cross.GetPageSize() > 0 &&
				cross.GetUpper() <= cross.GetPageSize(),
				() => $"orientation={currentLayout.Orientation}, span={currentLayout.Span}, EmptyView={empty.Bounds}, cross-axis upper={cross.GetUpper()}, page_size={cross.GetPageSize()}.");
			output.WriteLine($"orientation={currentLayout.Orientation}, span={currentLayout.Span}, EmptyView={empty.Bounds}, cross-axis upper={cross.GetUpper()}, page_size={cross.GetPageSize()}.");
		}
	}

	[GtkRuntimeFact]
	public void GridTemplates_AllocateRequestedSpan_InBothOrientations_AndTrackSpanChanges()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var roots = new List<Grid>();
		var layout = new GridItemsLayout(2, ItemsLayoutOrientation.Vertical);
		var collection = new CollectionView
		{
			ItemsLayout = layout,
			SelectionMode = SelectionMode.Single,
			ItemsSource = Enumerable.Range(0, 6).ToArray(),
			ItemTemplate = new DataTemplate(() =>
			{
				var label = new Label { WidthRequest = 80, HeightRequest = 36 };
				label.SetBinding(Label.TextProperty, ".");
				var root = new Grid { Padding = 10, Children = { label } };
				roots.Add(root);
				return root;
			}),
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(600, 400);
			window.SetChild(handler.PlatformView);
			window.Present();
			AssertSpan(horizontal: false, span: 2);
			layout.Span = 3;
			AssertSpan(horizontal: false, span: 3);
			layout.Span = 1;
			AssertSpan(horizontal: false, span: 1);
			collection.SelectedItem = 2;
			layout = new GridItemsLayout(2, ItemsLayoutOrientation.Horizontal);
			collection.ItemsLayout = layout;
			AssertSpan(horizontal: true, span: 2);
			Assert.Equal(2, collection.SelectedItem);
			Assert.True(((Gtk.GridView)handler.PlatformView.GetChild()!).GetModel()!.IsSelected(2));
			layout.Span = 3;
			AssertSpan(horizontal: true, span: 3);
			collection.ItemsLayout = LinearItemsLayout.Vertical;
			AssertSpan(horizontal: false, span: 1);
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		void AssertSpan(bool horizontal, int span)
		{
			var point = Graphene.Point.Alloc();
			point.Init(0, 0);
			var positions = new List<(float X, float Y, int Width, int Height)>();
			WaitUntil(() =>
			{
				positions.Clear();
				foreach (var root in roots.Where(root => root.Parent == collection).OrderBy(root => (int)root.BindingContext))
					if (root.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped() &&
						widget.GetAllocatedWidth() > 0 && widget.ComputePoint(handler.PlatformView, point, out var origin))
						positions.Add((origin.X, origin.Y, widget.GetAllocatedWidth(), widget.GetAllocatedHeight()));
				if (positions.Count != 6)
					return false;
				var firstLine = positions.Take(span).ToArray();
				return firstLine.Select(p => horizontal ? p.Y : p.X).Distinct().Count() == span &&
					firstLine.Select(p => horizontal ? p.X : p.Y).Distinct().Count() == 1 &&
					(horizontal ? positions[span].X > positions[0].X : positions[span].Y > positions[0].Y);
			}, () => $"Expected {(horizontal ? "rows" : "columns")}={span}; allocations={string.Join(", ", positions)}");
			output.WriteLine($"horizontal={horizontal}, span={span}: {string.Join(", ", positions)}");
			for (var i = 1; i < span; i++)
				Assert.True(horizontal ? positions[i].Y >= positions[i - 1].Y + positions[i - 1].Height
					: positions[i].X >= positions[i - 1].X + positions[i - 1].Width);
		}
	}

	[GtkRuntimeFact]
	public void GridFirstMeasure_UsesCellWidth_BeforeTheAllocationObserverRuns()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var roots = new List<FirstMeasureGrid>();
		var collection = new CollectionView
		{
			ItemsLayout = new GridItemsLayout(2, ItemsLayoutOrientation.Vertical),
			ItemTemplate = new DataTemplate(() =>
			{
				var root = new FirstMeasureGrid { Children = { new Label { Text = new string('W', 100) } } };
				roots.Add(root);
				return root;
			}),
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(600, 400);
			window.SetChild(handler.PlatformView);
			window.Present();
			WaitUntil(() => handler.PlatformView.GetChild()!.GetAllocatedWidth() == 600);
			collection.ItemsSource = new[] { "One", "Two" };
			WaitUntil(() => roots.Count == 2 && roots.All(root => root.FirstWidth != null));
			Assert.All(roots, root => Assert.InRange(root.FirstWidth!.Value, 290, 300));
			output.WriteLine($"First template measures: {string.Join(", ", roots.Select(root => root.FirstWidth))}.");
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	sealed class FirstMeasureGrid : Grid
	{
		public double? FirstWidth { get; private set; }

		protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
		{
			FirstWidth ??= widthConstraint;
			return base.MeasureOverride(widthConstraint, heightConstraint);
		}
	}

	[GtkRuntimeFact]
	public void GridAccessibility_TracksWidgetType_WithoutOverridingExclusionOrHeading()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView { ItemsLayout = new GridItemsLayout(2, ItemsLayoutOrientation.Vertical) };
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		try
		{
			handler.SetVirtualView(collection);
			AssertRole(Gtk.AccessibleRole.Grid);
			SemanticProperties.SetHeadingLevel(collection, SemanticHeadingLevel.Level1);
			AssertRole(Gtk.AccessibleRole.Heading);
			AutomationProperties.SetExcludedWithChildren(collection, true);
			AssertRole(Gtk.AccessibleRole.None);
			SemanticProperties.SetHeadingLevel(collection, SemanticHeadingLevel.None);
			AutomationProperties.SetExcludedWithChildren(collection, false);
			AssertRole(Gtk.AccessibleRole.Grid);
			collection.ItemsLayout = LinearItemsLayout.Vertical;
			AssertRole(Gtk.AccessibleRole.List);
			collection.ItemsLayout = new GridItemsLayout(2, ItemsLayoutOrientation.Horizontal);
			AssertRole(Gtk.AccessibleRole.Grid);
		}
		finally
		{
			((IElementHandler)handler).DisconnectHandler();
		}

		void AssertRole(Gtk.AccessibleRole role)
		{
			Assert.Equal(role, handler.PlatformView.AccessibleRole);
			Assert.Equal(role, handler.PlatformView.GetChild()!.AccessibleRole);
		}
	}

	[GtkRuntimeFact]
	public void LayoutSubscriptions_ExcludeStaticLinearLayouts_AndDetachFromRetiredGrids()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView();
		var handler = new CollectionViewHandler();
		var grid = new GridItemsLayout(2, ItemsLayoutOrientation.Vertical);
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		try
		{
			handler.SetVirtualView(collection);
			AssertNoSubscription(LinearItemsLayout.Vertical);
			collection.ItemsLayout = LinearItemsLayout.Horizontal;
			AssertNoSubscription(LinearItemsLayout.Horizontal);
			collection.ItemsLayout = grid;
			Assert.True(HasSubscription(grid));
			collection.ItemsLayout = LinearItemsLayout.Vertical;
			AssertNoSubscription(LinearItemsLayout.Vertical);
			AssertNoSubscription(grid);
			collection.ItemsLayout = grid;
			Assert.True(HasSubscription(grid));
		}
		finally
		{
			((IElementHandler)handler).DisconnectHandler();
		}
		GC.Collect();
		GC.WaitForPendingFinalizers();
		AssertNoSubscription(grid);
		AssertNoSubscription(LinearItemsLayout.Vertical);
		AssertNoSubscription(LinearItemsLayout.Horizontal);

		void AssertNoSubscription(IItemsLayout layout) => Assert.False(HasSubscription(layout));

		bool HasSubscription(IItemsLayout layout)
		{
			var field = typeof(BindableObject).GetField(nameof(BindableObject.PropertyChanged),
				System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
			var subscribers = (MulticastDelegate?)field.GetValue(layout);
			return subscribers?.GetInvocationList().Any(callback => ReferenceEquals(callback.Target, handler)) == true;
		}
	}

	[GtkRuntimeFact]
	public void GridLayoutChanges_OnlySpanReconfiguresNativeColumns()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var layout = new GridItemsLayout(2, ItemsLayoutOrientation.Vertical);
		var collection = new CollectionView { ItemsLayout = layout, ItemsSource = new[] { "One", "Two" } };
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		handler.SetVirtualView(collection);
		var grid = Assert.IsType<Gtk.GridView>(handler.PlatformView.GetChild());
		var notifications = 0;
		void OnNotify(GObject.Object sender, GObject.Object.NotifySignalArgs args)
		{
			if (args.Pspec.GetName() == "min-columns")
				notifications++;
		}
		grid.OnNotify += OnNotify;
		try
		{
			layout.HorizontalItemSpacing = 20;
			layout.VerticalItemSpacing = 30;
			Assert.Equal(0, notifications);
			layout.Span = 3;
			Assert.True(notifications > 0);
			Assert.Equal(3u, grid.GetMinColumns());
		}
		finally
		{
			grid.OnNotify -= OnNotify;
			((IElementHandler)handler).DisconnectHandler();
		}
	}

	[GtkRuntimeFact]
	public void EmptyVerticalGrid_WithHeaderAndFooter_FitsBothAxes_AndRestoresSpanWhenPopulated()
	{
		VerifyEmptyGridBothAxes(ItemsLayoutOrientation.Vertical);
	}

	[GtkRuntimeFact]
	public void EmptyHorizontalGrid_WithHeaderAndFooter_FitsBothAxes_AndRestoresSpanWhenPopulated()
	{
		VerifyEmptyGridBothAxes(ItemsLayoutOrientation.Horizontal);
	}

	[GtkRuntimeFact]
	public void EmptyVerticalGrid_WithStringHeaderAndFooter_FitsBothAxes()
	{
		VerifyEmptyGridBothAxes(ItemsLayoutOrientation.Vertical, stringRows: true);
	}

	[GtkRuntimeFact]
	public void EmptyHorizontalGrid_WithStringHeaderAndFooter_FitsBothAxes()
	{
		VerifyEmptyGridBothAxes(ItemsLayoutOrientation.Horizontal, stringRows: true);
	}

	void VerifyEmptyGridBothAxes(ItemsLayoutOrientation orientation, bool stringRows = false)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		View empty = stringRows ? new Label { Text = "No items" }
			: new Grid { Children = { new Label { Text = "No items", HeightRequest = 36 } } };
		var collection = new CollectionView
		{
			Header = stringRows ? "Header" : new Grid { Children = { new Label { Text = "Header", HeightRequest = 40 } } },
			Footer = stringRows ? "Footer" : new Grid { Children = { new Label { Text = "Footer", HeightRequest = 40 } } },
			EmptyView = empty,
			ItemsSource = new[] { "One", "Two" },
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(stringRows ? 500 : 600, stringRows ? 300 : 360);
			window.SetChild(handler.PlatformView);
			window.Present();
			foreach (var span in stringRows ? new[] { 3, 1, 2 } : new[] { 1, 2, 3 })
			{
				collection.ItemsLayout = new GridItemsLayout(span, orientation);
				collection.ItemsSource = Array.Empty<string>();
				var grid = Assert.IsType<Gtk.GridView>(handler.PlatformView.GetChild());
				var h = handler.PlatformView.GetHadjustment();
				var v = handler.PlatformView.GetVadjustment();
				var frames = 0;
				grid.AddTickCallback((_, _) => ++frames < 4);
				WaitUntil(() => frames >= 4);
				WaitUntil(() => empty.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped() &&
					empty.Width > 100 && empty.Height >= 36 &&
					h.GetPageSize() > 0 && v.GetPageSize() > 0 &&
					h.GetUpper() <= h.GetPageSize() && v.GetUpper() <= v.GetPageSize(),
					() => $"{orientation}, span={span}: h={h.GetUpper()}/{h.GetPageSize()}, v={v.GetUpper()}/{v.GetPageSize()}.");
				Assert.Equal(1u, grid.GetMinColumns());
				Assert.Equal(1u, grid.GetMaxColumns());
				output.WriteLine($"{orientation}, span={span}: empty={empty.Bounds}, h={h.GetUpper()}/{h.GetPageSize()}, v={v.GetUpper()}/{v.GetPageSize()}.");
				collection.ItemsSource = new[] { "One", "Two" };
				Assert.Equal((uint)span, grid.GetMinColumns());
				Assert.Equal((uint)span, grid.GetMaxColumns());
			}
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void EmptyHorizontalList_WithStringHeaderAndFooter_FitsBothAxes()
	{
		VerifyStringSupplementaryRows(ItemsLayoutOrientation.Horizontal);
	}

	[GtkRuntimeFact]
	public void EmptyVerticalList_WithStringHeaderAndFooter_FitsBothAxes()
	{
		VerifyStringSupplementaryRows(ItemsLayoutOrientation.Vertical);
	}

	void VerifyStringSupplementaryRows(ItemsLayoutOrientation orientation)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView
		{
			ItemsLayout = new LinearItemsLayout(orientation),
			Header = "Header",
			Footer = "Footer",
			EmptyView = new Label { Text = "No items" },
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(500, orientation == ItemsLayoutOrientation.Vertical ? 290 : 300);
			window.SetChild(handler.PlatformView);
			window.Present();
			AssertFits();
			collection.Header = "Replacement header";
			collection.Footer = "Replacement footer";
			AssertFits();
			collection.ItemTemplate = new DataTemplate(() => new Label());
			AssertFits();
			collection.ItemTemplate = null;
			AssertFits();
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		void AssertFits()
		{
			var frames = 0;
			handler.PlatformView.AddTickCallback((_, _) => ++frames < 4);
			WaitUntil(() => frames >= 4);
			var h = handler.PlatformView.GetHadjustment();
			var v = handler.PlatformView.GetVadjustment();
			WaitUntil(() => h.GetPageSize() > 0 && v.GetPageSize() > 0 &&
				h.GetUpper() <= h.GetPageSize() && v.GetUpper() <= v.GetPageSize(),
				() => $"{orientation}: h={h.GetUpper()}/{h.GetPageSize()}, v={v.GetUpper()}/{v.GetPageSize()}.");
			output.WriteLine($"{orientation}: h={h.GetUpper()}/{h.GetPageSize()}, v={v.GetUpper()}/{v.GetPageSize()}.");
		}
	}

	[GtkRuntimeFact]
	public void HorizontalGroupHeaderTemplate_PreservesMeasuredWidth()
	{
		VerifyGroupHeaderTemplate(ItemsLayoutOrientation.Horizontal);
	}

	[GtkRuntimeFact]
	public void VerticalGroupHeaderTemplate_PreservesMeasuredHeight()
	{
		VerifyGroupHeaderTemplate(ItemsLayoutOrientation.Vertical);
	}

	void VerifyGroupHeaderTemplate(ItemsLayoutOrientation orientation)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var headers = new List<Grid>();
		var collection = new CollectionView
		{
			ItemsLayout = new LinearItemsLayout(orientation),
			IsGrouped = true,
			ItemsSource = new[] { new[] { "First" }, new[] { "Second" } },
			GroupHeaderTemplate = new DataTemplate(() =>
			{
				var header = new Grid
				{
					Padding = 10,
					Children = { new Label { Text = "Group header", WidthRequest = 140, HeightRequest = 50 } },
				};
				headers.Add(header);
				return header;
			}),
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(600, 160);
			window.SetChild(handler.PlatformView);
			window.Present();
			WaitUntil(() => headers.Count(header => header.Parent == collection &&
				header.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped() && widget.GetAllocatedHeight() > 0) == 2);
			foreach (var header in headers.Where(header => header.Parent == collection))
			{
				var widget = (Gtk.Widget)header.Handler!.PlatformView!;
				widget.GetSizeRequest(out var width, out var height);
				output.WriteLine($"Header request={width}x{height}, allocated={widget.GetAllocatedWidth()}x{widget.GetAllocatedHeight()}.");
				if (orientation == ItemsLayoutOrientation.Horizontal)
					Assert.True(width >= 160, "The group header's measured width must not be overwritten by default-header sizing.");
				else
				{
					Assert.True(height >= 70, "The template's measured height request must not be overwritten by default-header sizing.");
					Assert.True(widget.GetAllocatedHeight() >= 70, "The vertical template must not be forced into the default 36-pixel header.");
				}
			}
			WaitUntil(() => headers.All(header => orientation == ItemsLayoutOrientation.Horizontal ? header.Width >= 160 : header.Height >= 70));
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void ViewportChanged_DefersEmptyRowSizing_UntilTheNextTick()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView { ItemsLayout = LinearItemsLayout.Horizontal, EmptyView = new Grid() };
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 240);
			window.SetChild(handler.PlatformView);
			window.Present();
			Gtk.Widget? row = null;
			WaitUntil(() =>
			{
				row = FindWidgetWithCssClass(handler.PlatformView, "maui-collectionview-empty-row");
				return row?.GetAllocatedWidth() > 300;
			});
			row!.GetSizeRequest(out var beforeWidth, out var beforeHeight);
			var adjustment = handler.PlatformView.GetHadjustment();
			var changedPageSize = adjustment.GetPageSize() - 40;
			adjustment.SetPageSize(changedPageSize);
			row.GetSizeRequest(out var immediateWidth, out var immediateHeight);
			Assert.Equal((beforeWidth, beforeHeight), (immediateWidth, immediateHeight));
			WaitUntil(() =>
			{
				row.GetSizeRequest(out var width, out _);
				return width < beforeWidth;
			}, () => "Adjustment changes must invalidate deferred viewport work even when the widget allocation is unchanged.");
			((IElementHandler)handler).DisconnectHandler();
			adjustment.SetPageSize(changedPageSize - 20);
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void HorizontalEmptyView_FillsRemainingViewport_AndTracksResizeAndOrientation()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var empty = new Grid { Children = { new Label { Text = "No items", HeightRequest = 40 } } };
		var collection = new CollectionView
		{
			ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal),
			ItemsSource = Array.Empty<string>(),
			Header = new Label { Text = "Header", WidthRequest = 80, HeightRequest = 60 },
			Footer = new Label { Text = "Footer", WidthRequest = 90, HeightRequest = 80 },
			EmptyView = empty,
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 240);
			window.SetChild(handler.PlatformView);
			window.Present();
			AssertHorizontalEmpty();
			window.SetDefaultSize(600, 320);
			WaitUntil(() => handler.PlatformView.GetAllocatedWidth() == 600);
			AssertHorizontalEmpty();
			collection.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical);
			WaitUntil(() =>
			{
				var row = FindWidgetWithCssClass(handler.PlatformView, "maui-collectionview-empty-row");
				if (row == null)
					return false;
				row.GetSizeRequest(out var width, out var height);
				return width == -1 && height > 0 && height < handler.PlatformView.GetAllocatedHeight();
			});
			collection.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal);
			AssertHorizontalEmpty();
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		void AssertHorizontalEmpty()
		{
			Gtk.Widget? row = null;
			WaitUntil(() =>
			{
				row = FindWidgetWithCssClass(handler.PlatformView, "maui-collectionview-empty-row");
				if (row?.GetMapped() != true || row.GetAllocatedHeight() <= 0)
					return false;
				row.GetSizeRequest(out var requestedWidth, out var requestedHeight);
				return empty.Width > 100 && empty.Width == requestedWidth && empty.Height == requestedHeight &&
					requestedHeight >= handler.PlatformView.GetAllocatedHeight() - 30 &&
					empty.Width < handler.PlatformView.GetAllocatedWidth() - 160 &&
					handler.PlatformView.GetHadjustment().GetUpper() <= handler.PlatformView.GetHadjustment().GetPageSize() + 1;
			}, () =>
			{
				var requestedWidth = -1;
				var requestedHeight = -1;
				row?.GetSizeRequest(out requestedWidth, out requestedHeight);
				return $"Horizontal EmptyView request={requestedWidth}x{requestedHeight}, viewport={handler.PlatformView.GetAllocatedWidth()}x{handler.PlatformView.GetAllocatedHeight()}.";
			});
			row!.GetSizeRequest(out var width, out var height);
			var viewportWidth = handler.PlatformView.GetAllocatedWidth();
			var viewportHeight = handler.PlatformView.GetAllocatedHeight();
			output.WriteLine($"Empty row request={width}x{height}, viewport={viewportWidth}x{viewportHeight}.");
			Assert.InRange(width, 100, viewportWidth - 170);
			Assert.InRange(height, viewportHeight - 30, viewportHeight);
			Assert.Equal(width, ((Gtk.Widget)empty.Handler!.PlatformView!).GetAllocatedWidth());
			var point = Graphene.Point.Alloc();
			point.Init(0, 0);
			var header = (Gtk.Widget)((View)collection.Header).Handler!.PlatformView!;
			var footer = (Gtk.Widget)((View)collection.Footer).Handler!.PlatformView!;
			Assert.True(header.ComputePoint(handler.PlatformView, point, out var headerPosition));
			Assert.True(footer.ComputePoint(handler.PlatformView, point, out var footerPosition));
			Assert.InRange(headerPosition.X, 0, viewportWidth);
			Assert.True(footerPosition.X + footer.GetAllocatedWidth() <= viewportWidth,
				"Header, EmptyView and Footer must fit within the initial viewport.");
		}
	}

	[GtkRuntimeFact]
	public void HorizontalEmptyView_TracksUsableViewport_WhenScrollbarsChangeWithoutResize()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var empty = new Grid { Children = { new Label { Text = "Empty" } } };
		var collection = new CollectionView { ItemsLayout = LinearItemsLayout.Horizontal, EmptyView = empty };
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			handler.PlatformView.SetOverlayScrolling(false);
			handler.PlatformView.SetPolicy(Gtk.PolicyType.Always, Gtk.PolicyType.Always);
			window.SetDefaultSize(400, 240);
			window.SetChild(handler.PlatformView);
			window.Present();
			AssertFits();
			var narrowWidth = empty.Width;
			handler.PlatformView.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Never);
			WaitUntil(() => handler.PlatformView.GetHadjustment().GetPageSize() >= 400 && empty.Width > narrowWidth);
			AssertFits();
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		void AssertFits()
		{
			var h = handler.PlatformView.GetHadjustment();
			var v = handler.PlatformView.GetVadjustment();
			WaitUntil(() => empty.Width > 100 && empty.Height > 100 &&
				h.GetPageSize() > 0 && v.GetPageSize() > 0 &&
				empty.Width <= h.GetPageSize() && empty.Width >= h.GetPageSize() - 30 &&
				empty.Height <= v.GetPageSize() && empty.Height >= v.GetPageSize() - 16 &&
				h.GetUpper() <= h.GetPageSize() + 1 && v.GetUpper() <= v.GetPageSize() + 1,
				() => $"Empty={empty.Bounds}, horizontal={h.GetUpper()}/{h.GetPageSize()}, vertical={v.GetUpper()}/{v.GetPageSize()}.");
			output.WriteLine($"Empty={empty.Bounds}, usable={h.GetPageSize()}x{v.GetPageSize()}.");
		}
	}

	[GtkRuntimeFact]
	public void HorizontalTemplates_UseDesiredWidth_WithoutOverlap_AfterLayoutChanges()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var roots = new List<Grid>();
		var collection = new CollectionView
		{
			ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal),
			ItemsSource = new[] { "First", "Second", "Third" },
			ItemTemplate = new DataTemplate(() =>
			{
				var label = new Label { WidthRequest = 100, HeightRequest = 36 };
				label.SetBinding(Label.TextProperty, ".");
				var root = new Grid { Padding = 10, Children = { label } };
				roots.Add(root);
				return root;
			}),
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(500, 140);
			window.SetChild(handler.PlatformView);
			window.Present();
			AssertHorizontal();
			collection.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical);
			WaitUntil(() => roots.Where(root => root.Parent == collection).All(root => root.Width >= 490));
			collection.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal);
			AssertHorizontal();
			collection.ItemsSource = new[] { "Replacement", "Second", "Third" };
			AssertHorizontal();
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		void AssertHorizontal()
		{
			var point = Graphene.Point.Alloc();
			point.Init(0, 0);
			bool IsMapped(Grid root) => root.Parent == collection &&
				root.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped() &&
				widget.GetAllocatedHeight() > 0 && widget.ComputePoint(handler.PlatformView, point, out _);
			WaitUntil(() => roots.Count(IsMapped) == 3);
			var current = roots.Where(IsMapped).ToArray();
			foreach (var root in current)
			{
				((Gtk.Widget)root.Handler!.PlatformView!).GetSizeRequest(out var width, out _);
				Assert.True(width >= 120, "GTK must receive the MAUI template's measured width.");
			}
			WaitUntil(() => current.All(root =>
			{
				var widget = (Gtk.Widget)root.Handler!.PlatformView!;
				widget.GetSizeRequest(out var width, out _);
				return widget.GetAllocatedWidth() == width && root.Width >= 120;
			}));
			float right = 0;
			foreach (var root in current)
			{
				var widget = (Gtk.Widget)root.Handler!.PlatformView!;
				Assert.True(widget.ComputePoint(handler.PlatformView, point, out var origin));
				output.WriteLine($"{root.BindingContext}: x={origin.X}, width={widget.GetAllocatedWidth()}, MAUI={root.Bounds}");
				Assert.True(widget.GetAllocatedWidth() >= 120, "GTK must allocate the MAUI template's measured width.");
				Assert.True(origin.X >= right, $"Horizontal items overlap: x={origin.X}, previous right={right}.");
				right = origin.X + widget.GetAllocatedWidth();
			}
			WaitUntil(() => current.All(root => root.Width >= 120));
		}
	}

	[GtkRuntimeFact]
	public void Background_DarkAdwaita_ShowsParentOrCollectionBrush_WithoutHidingTemplateBackground()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var settings = Gtk.Settings.GetDefault()!;
		var theme = settings.GtkThemeName;
		var dark = settings.GtkApplicationPreferDarkTheme;
		settings.GtkThemeName = "Adwaita";
		settings.GtkApplicationPreferDarkTheme = true;
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView { ItemsSource = new[] { "Item" } };
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
		using var css = Gtk.CssProvider.New();
		css.LoadFromString("box { background: rgb(255,0,0); }");
		root.GetStyleContext().AddProvider(css, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			root.Append(handler.PlatformView);
			window.SetChild(root);
			window.SetDefaultSize(300, 200);
			window.Present();
			WaitUntil(() => handler.PlatformView.GetAllocatedHeight() == 200);
			AssertPixel("parent", 240, 150, 255, 0, 0);
			AssertPixel("unselected-row", 240, 20, 255, 0, 0);
			collection.BackgroundColor = Colors.Blue;
			AssertPixel("background-color", 240, 150, 0, 0, 255);
			collection.BackgroundColor = null;
			collection.Background = new SolidColorBrush(Colors.Lime);
			AssertPixel("background-brush", 240, 150, 0, 255, 0);
			collection.Background = null;
			collection.ItemTemplate = new DataTemplate(() => new Grid { HeightRequest = 40, BackgroundColor = Colors.Blue });
			AssertPixel("rebuilt-list", 240, 150, 255, 0, 0);
			AssertPixel("template", 240, 20, 0, 0, 255);

			var providers = (System.Collections.IDictionary)typeof(GtkViewHandler<IView, Gtk.ScrolledWindow>)
				.GetField("_cssProviders", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
				.GetValue(handler)!;
			var providerCount = providers.Count;
			for (var i = 0; i < 8; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
				collection.ItemTemplate = i % 2 == 0 ? null
					: new DataTemplate(() => new Grid { HeightRequest = 40, BackgroundColor = Colors.Blue });
				AssertPixel($"gc-rebuild-{i}", 240, 150, 255, 0, 0);
				Assert.True(providers.Count <= providerCount,
					$"Rebuilding the list retained retired widget CSS providers: before={providerCount}, after={providers.Count}.");
			}
		}
		finally
		{
			window.SetChild(null);
			((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
			settings.GtkThemeName = theme;
			settings.GtkApplicationPreferDarkTheme = dark;
		}

		void AssertPixel(string phase, int x, int y, byte red, byte green, byte blue)
		{
			using var paintable = Gtk.WidgetPaintable.New(root);
			var bounds = Graphene.Rect.Alloc();
			bounds.Init(0, 0, 300, 200);
			byte[] pixels = new byte[300 * 200 * 4];
			var timer = Stopwatch.StartNew();
			var matches = false;
			while (!matches && timer.Elapsed < TimeSpan.FromSeconds(5))
			{
				GLib.MainContext.Default().Iteration(false);
				using var snapshot = Gtk.Snapshot.New();
				paintable.Snapshot(snapshot, 300, 200);
				var node = snapshot.ToNode();
				if (node != null && root.GetNative()?.GetRenderer() is { } renderer)
				{
					using var texture = renderer.RenderTexture(node, bounds);
					gdk_texture_download(texture.Handle.DangerousGetHandle(), pixels, 300 * 4);
					var offset = (y * 300 + x) * 4;
					matches = pixels[offset] == blue && pixels[offset + 1] == green && pixels[offset + 2] == red;
					if (matches && Environment.GetEnvironmentVariable("GTK_TEST_ARTIFACTS") is { } artifacts)
					{
						Directory.CreateDirectory(artifacts);
						texture.SaveToPng(Path.Combine(artifacts, $"collection-background-{phase}.png"));
					}
				}
				Thread.Sleep(1);
			}
			Assert.True(matches, $"{phase}: BGRA={Convert.ToHexString(pixels.AsSpan((y * 300 + x) * 4, 4))}");
		}
	}

	[System.Runtime.InteropServices.DllImport("libgtk-4.so.1")]
	static extern void gdk_texture_download(nint texture, byte[] data, nuint stride);

	[GtkRuntimeFact]
	public void ScrollTo_GroupIndexTargetsItemInRequestedGroup()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView
		{
			IsGrouped = true,
			ItemsSource = new[]
			{
				Enumerable.Range(0, 20).Select(index => $"First group item {index}").ToArray(),
				Enumerable.Range(0, 20).Select(index => $"Second group item {index}").ToArray(),
			},
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 160);
			window.SetChild(handler.PlatformView);
			window.Present();
			WaitUntil(() => handler.PlatformView.GetAllocatedHeight() > 0);

			collection.ScrollTo(0, 1, ScrollToPosition.Start, animate: false);
			WaitUntil(() => handler.PlatformView.GetVadjustment().GetValue() > 0);
			Assert.True(handler.PlatformView.GetVadjustment().GetValue() > 0);
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void EmptyViewHeight_AccountsForStringHeaderAndUnrealizedFooter()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView
		{
			Header = "Header",
			Footer = "Footer",
			EmptyView = new Label { Text = "No items", VerticalOptions = LayoutOptions.Center },
			ItemsSource = Array.Empty<string>(),
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 300);
			window.SetChild(handler.PlatformView);
			window.Present();
			Gtk.Widget? emptyRow = null;
			WaitUntil(() =>
			{
				emptyRow = FindWidgetWithCssClass(handler.PlatformView, "maui-collectionview-empty-row");
				return emptyRow?.GetAllocatedHeight() > 0;
			});

			emptyRow!.GetSizeRequest(out _, out var requestedHeight);
			Assert.True(requestedHeight < handler.PlatformView.GetAllocatedHeight(),
				$"Expected header/footer height to be excluded from empty row; request={requestedHeight}, viewport={handler.PlatformView.GetAllocatedHeight()}.");
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void EmptyViewHeight_AccountsForHeaderAndFooterViews()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var header = new Label { Text = "Header view", HeightRequest = 60 };
		var footer = new Label { Text = "Footer view", HeightRequest = 80 };
		var collection = new CollectionView
		{
			Header = header,
			Footer = footer,
			EmptyView = "No items",
			ItemsSource = Array.Empty<string>(),
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 300);
			window.SetChild(handler.PlatformView);
			window.Present();

			var requestedHeight = -1;
			var headerHeight = 0;
			var footerHeight = 0;
			WaitUntil(() =>
			{
				FindWidgetWithCssClass(handler.PlatformView, "maui-collectionview-empty-row")?.GetSizeRequest(out _, out requestedHeight);
				headerHeight = (header.Handler?.PlatformView as Gtk.Widget)?.GetAllocatedHeight() ?? 0;
				footerHeight = (footer.Handler?.PlatformView as Gtk.Widget)?.GetAllocatedHeight() ?? 0;
				var adjustment = handler.PlatformView.GetVadjustment();
				return headerHeight >= 60 && footerHeight >= 80 &&
					requestedHeight > 0 && requestedHeight <= adjustment.GetPageSize() - headerHeight - footerHeight &&
					adjustment.GetUpper() <= adjustment.GetPageSize();
			}, () => $"Expected header, empty row and footer, including native row padding, to fit the usable viewport; request={requestedHeight}, header={headerHeight}, footer={footerHeight}, viewport={handler.PlatformView.GetVadjustment().GetPageSize()}.");
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void HeaderAndFooterViews_ReusedWhenGtkRebindsRows()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var header = new Label { Text = "Header view" };
		var footer = new Label { Text = "Footer view" };
		var collection = new CollectionView
		{
			Header = header,
			Footer = footer,
			// More rows than GTK keeps bound around the anchor (about 200), so the ends get unbound.
			ItemsSource = Enumerable.Range(0, 1000).Select(index => $"Item {index}").ToArray(),
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 160);
			window.SetChild(handler.PlatformView);
			window.Present();
			WaitUntil(() => IsShown(header));
			var headerHandler = header.Handler!;
			var headerWidget = (Gtk.Widget)headerHandler.PlatformView!;
			// GTK keeps the focused row bound, so move focus along with the scroll position.
			var listView = (Gtk.ListView)handler.PlatformView.GetChild()!;
			const uint footerRow = 1001;

			WaitUntil(() =>
			{
				listView.ScrollTo(footerRow, Gtk.ListScrollFlags.Focus, null);
				return IsShown(footer) && headerWidget.GetParent() == null;
			}, () => $"Expected GTK to unbind the header row at the end of the list; header parent={headerWidget.GetParent() != null}, footer shown={IsShown(footer)}.");
			var footerHandler = footer.Handler!;
			var footerWidget = (Gtk.Widget)footerHandler.PlatformView!;

			WaitUntil(() =>
			{
				listView.ScrollTo(0, Gtk.ListScrollFlags.Focus, null);
				return IsShown(header);
			}, () => "Expected GTK to rebind the header row after scrolling back to the top.");
			WaitUntil(() =>
			{
				listView.ScrollTo(footerRow, Gtk.ListScrollFlags.Focus, null);
				return IsShown(footer);
			});

			Assert.Same(headerHandler, header.Handler);
			Assert.Same(headerWidget, header.Handler!.PlatformView);
			Assert.Same(footerHandler, footer.Handler);
			Assert.Same(footerWidget, footer.Handler!.PlatformView);
			Assert.Same(collection, header.Parent);
			Assert.Same(collection, footer.Parent);
			var children = ((IVisualTreeElement)collection).GetVisualChildren();
			Assert.Single(children, child => ReferenceEquals(child, header));
			Assert.Single(children, child => ReferenceEquals(child, footer));
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		static bool IsShown(View view) =>
			view.Handler?.PlatformView is Gtk.Widget widget && widget.GetParent() != null && widget.GetAllocatedHeight() > 0;
	}

	[GtkRuntimeFact]
	public void SingleSelection_DoesNotSelectARowImplicitly()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView
		{
			SelectionMode = SelectionMode.Single,
			Header = "Header",
			ItemsSource = new[] { "One", "Two", "Three" },
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetChild(handler.PlatformView);
			window.Present();
			WaitUntil(() => NativeLabelTexts(handler.PlatformView).Contains("Three"));
			AssertSelectedRows(rowCount: 4);

			collection.ItemsSource = new[] { "Four", "Five" };
			WaitUntil(() => NativeLabelTexts(handler.PlatformView).Contains("Five"));
			AssertSelectedRows(rowCount: 3);

			collection.SelectedItem = "Five";
			AssertSelectedRows(rowCount: 3, 2);
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}

		// Rows are the Header row followed by the items.
		void AssertSelectedRows(int rowCount, params uint[] expected)
		{
			var model = ((Gtk.ListView)handler.PlatformView.GetChild()!).GetModel()!;
			var selected = Enumerable.Range(0, rowCount).Select(index => (uint)index).Where(model.IsSelected).ToArray();
			Assert.Equal(expected, selected);
			if (expected.Length == 0)
			{
				Assert.Null(collection.SelectedItem);
				Assert.Empty(collection.SelectedItems);
			}
		}
	}

	static Gtk.Widget? FindWidgetWithCssClass(Gtk.Widget widget, string cssClass)
	{
		if (widget.HasCssClass(cssClass))
			return widget;
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
			if (FindWidgetWithCssClass(child, cssClass) is { } match)
				return match;
		return null;
	}

	[GtkRuntimeFact]
	public void Accessibility_ExclusionWinsOverHeading_AndRestoresCurrentRole()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var collection = new CollectionView { ItemsSource = new[] { "Item" } };
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		handler.SetVirtualView(collection);
		try
		{
			var widgets = new[] { (Gtk.Widget)handler.PlatformView, handler.PlatformView.GetChild()! };
			void AssertRoles(Gtk.AccessibleRole expected)
			{
				CollectionViewHandler.MapAccessibility(handler, collection);
				handler.UpdateValue(nameof(IView.Semantics));
				Assert.All(widgets, widget => Assert.Equal(expected, widget.AccessibleRole));
			}

			SemanticProperties.SetHeadingLevel(collection, SemanticHeadingLevel.Level1);
			AssertRoles(Gtk.AccessibleRole.Heading);
			AutomationProperties.SetExcludedWithChildren(collection, true);
			AssertRoles(Gtk.AccessibleRole.None);
			SemanticProperties.SetHeadingLevel(collection, SemanticHeadingLevel.None);
			AssertRoles(Gtk.AccessibleRole.None);
			AutomationProperties.SetExcludedWithChildren(collection, false);
			AssertRoles(Gtk.AccessibleRole.List);
			AutomationProperties.SetIsInAccessibleTree(collection, false);
			SemanticProperties.SetHeadingLevel(collection, SemanticHeadingLevel.Level2);
			AssertRoles(Gtk.AccessibleRole.None);
			AutomationProperties.SetIsInAccessibleTree(collection, true);
			AssertRoles(Gtk.AccessibleRole.Heading);
			SemanticProperties.SetHeadingLevel(collection, SemanticHeadingLevel.None);
			AssertRoles(Gtk.AccessibleRole.List);
		}
		finally
		{
			((IElementHandler)handler).DisconnectHandler();
		}
	}

	[GtkRuntimeFact]
	public void NativeFactory_ParentsRealizedItems_AndCleansUpOnReloadRebuildAndDisconnect()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>()
			.ConfigureMauiHandlers(handlers => handlers.AddHandler<Label, DisconnectTrackingLabelHandler>())
			.Build();
		var created = new List<Label>();
		var connected = new List<DisconnectTrackingLabelHandler>();
		void Track(Label label, bool isRoot = true)
		{
			if (isRoot)
				created.Add(label);
			label.HandlerChanged += (_, _) =>
			{
				if (label.Handler is DisconnectTrackingLabelHandler tracking && !connected.Contains(tracking))
					connected.Add(tracking);
			};
		}
		var collection = new CollectionView
		{
			ItemsSource = new[] { "Card title", "Card title" },
			ItemTemplate = new DataTemplate(() =>
			{
				var label = new Label { AutomationId = "Card" };
				label.SetBinding(Label.TextProperty, ".");
				Track(label);
				return label;
			}),
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			handler.SetVirtualView(collection);
			window.SetDefaultSize(400, 300);
			window.SetChild(handler.PlatformView);
			window.Present();
			WaitUntil(() => created.Count >= 2);

			var realized = created.Where(view => view.Handler != null).ToArray();
			var originalHandlers = connected.ToArray();
			Assert.Equal(2, realized.Length);
			Assert.Equal(2, originalHandlers.Length);
			Assert.All(originalHandlers, item => Assert.Equal(0, item.DisconnectCount));
			Assert.All(realized, view => Assert.Same(collection, view.Parent));
			Assert.Equal(2, ((IVisualTreeElement)collection).GetVisualChildren().Count);
			var tree = new VisualTreeWalker().WalkElement(collection, null, 0, 20);
			Assert.Equal(2, tree!.Children!.Count(child => child.Text == "Card title" && child.AutomationId == "Card"));

			collection.ItemsSource = new[] { "Replacement" };
			WaitUntil(() => created.Any(view => view.Text == "Replacement") && realized.All(view => view.Parent == null));
			Assert.All(realized, view => Assert.Null(view.Parent));
			Assert.All(originalHandlers, item => Assert.Equal(1, item.DisconnectCount));
			Assert.Single(((IVisualTreeElement)collection).GetVisualChildren());

			var beforeRebuild = created.ToArray();
			var beforeRebuildHandlers = connected.ToArray();
			collection.ItemTemplate = new DataTemplate(() =>
			{
				var label = new Label { Text = "New template" };
				Track(label);
				return label;
			});
			WaitUntil(() => created.Any(view => view.Text == "New template" && view.Handler != null));
			Assert.All(beforeRebuild, view => Assert.Null(view.Parent));
			Assert.All(beforeRebuildHandlers, item => Assert.Equal(1, item.DisconnectCount));
			Assert.Single(((IVisualTreeElement)collection).GetVisualChildren());

			collection.GroupHeaderTemplate = new DataTemplate(() =>
			{
				var label = new Label { Text = "Group header" };
				Track(label);
				return label;
			});
			collection.IsGrouped = true;
			collection.ItemsSource = new[] { new[] { "Grouped card" } };
			WaitUntil(() => created.Any(view => view.Text == "Group header" && view.Handler != null));
			Assert.Contains(((IVisualTreeElement)collection).GetVisualChildren(),
				view => view is Label { Text: "Group header", Parent: not null });
			Assert.Equal(2, ((IVisualTreeElement)collection).GetVisualChildren().Count);

			var previousHeader = Assert.Single(created, view => view.Text == "Group header" && view.Parent != null);
			collection.GroupHeaderTemplate = new DataTemplate(() =>
			{
				var label = new Label { Text = "Replacement group header" };
				Track(label);
				return label;
			});
			WaitUntil(() => previousHeader.Parent == null &&
				created.Any(view => view.Text == "Replacement group header" && view.Parent == collection));
			var updatedTree = new VisualTreeWalker().WalkElement(collection, null, 0, 20);
			Assert.Contains(updatedTree!.Children!, child => child.Text == "Replacement group header");
			Assert.DoesNotContain(updatedTree.Children!, child => child.Text == "Group header");
			Assert.Equal(2, ((IVisualTreeElement)collection).GetVisualChildren().Count);

			collection.ItemTemplate = null;
			WaitUntil(() => ((IVisualTreeElement)collection).GetVisualChildren().Count == 1 &&
				NativeLabelTexts(handler.PlatformView).Contains("Grouped card"));
			var headerWithoutItemTemplate = Assert.IsType<Label>(
				Assert.Single(((IVisualTreeElement)collection).GetVisualChildren()));
			Assert.Equal("Replacement group header", headerWithoutItemTemplate.Text);
			collection.GroupHeaderTemplate = new DataTemplate(() =>
			{
				var label = new Label { Text = "Header with default rows" };
				Track(label);
				return label;
			});
			WaitUntil(() => headerWithoutItemTemplate.Parent == null &&
				created.Any(view => view.Text == "Header with default rows" && view.Parent == collection));
			var defaultRowsTree = new VisualTreeWalker().WalkElement(collection, null, 0, 20);
			Assert.Contains(defaultRowsTree!.Children!, child => child.Text == "Header with default rows");
			Assert.Contains("Grouped card", NativeLabelTexts(handler.PlatformView));

			collection.GroupHeaderTemplate = null;
			WaitUntil(() => created.All(view => view.Parent == null) &&
				NativeLabelTexts(handler.PlatformView).Contains("Grouped card"));
			Assert.Empty(((IVisualTreeElement)collection).GetVisualChildren());
			Assert.All(connected, item => Assert.Equal(1, item.DisconnectCount));

			collection.GroupHeaderTemplate = new DataTemplate(() =>
			{
				var label = new Label { Text = "Disconnect header" };
				Track(label);
				return label;
			});
			var nestedRoots = new List<VerticalStackLayout>();
			var nestedLeaves = new List<Label>();
			View CreateNestedItem()
			{
				var label = new Label { Text = "Disconnect item" };
				Track(label, isRoot: false);
				nestedLeaves.Add(label);
				var root = new VerticalStackLayout { new ContentView { Content = label } };
				nestedRoots.Add(root);
				return root;
			}
			collection.ItemTemplate = new DataTemplate(CreateNestedItem);
			WaitUntil(() => nestedRoots.Any(view => view.Parent == collection) &&
				nestedLeaves.Any(view => view.Handler != null));
			var firstNestedRoot = Assert.Single(nestedRoots, view => view.Parent == collection);
			var firstNestedLeaf = Assert.IsType<Label>(
				Assert.IsType<ContentView>(Assert.Single(firstNestedRoot.Children)).Content);
			var firstNestedHandler = Assert.IsType<DisconnectTrackingLabelHandler>(firstNestedLeaf.Handler);
			Assert.Equal(0, firstNestedHandler.DisconnectCount);
			collection.ItemsSource = new[] { new[] { "Replacement nested card" } };
			WaitUntil(() => firstNestedRoot.Parent == null &&
				nestedRoots.Any(view => view.Parent == collection));
			Assert.Equal(1, firstNestedHandler.DisconnectCount);

			var beforeNestedRebuild = connected.ToArray();
			var oldNestedRoots = nestedRoots.ToArray();
			collection.ItemTemplate = new DataTemplate(CreateNestedItem);
			WaitUntil(() => oldNestedRoots.All(view => view.Parent == null) &&
				nestedRoots.Any(view => view.Parent == collection));
			Assert.All(beforeNestedRebuild, item => Assert.Equal(1, item.DisconnectCount));
			Assert.Equal(2, ((IVisualTreeElement)collection).GetVisualChildren().Count);
			Assert.Contains(connected, item => item.DisconnectCount == 0);
			((IElementHandler)handler).DisconnectHandler();
			Assert.All(created, view => Assert.Null(view.Parent));
			Assert.All(nestedRoots, view => Assert.Null(view.Parent));
			Assert.All(connected, item => Assert.Equal(1, item.DisconnectCount));
			Assert.Empty(((IVisualTreeElement)collection).GetVisualChildren());
			((IElementHandler)handler).DisconnectHandler();
			Assert.All(connected, item => Assert.Equal(1, item.DisconnectCount));

			VerifyOwnedSignalLifetime(app.Services);
			VerifyLayoutCallbackLifetime(app.Services, window);
			VerifyGroupedHeaderRefresh(app.Services, window, singlePass: false);
			VerifyGroupedHeaderRefresh(app.Services, window, singlePass: true);
			VerifyTemplateRefreshState(app.Services, window);
		}
		finally
		{
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			window.Destroy();
		}
	}

	static void VerifyOwnedSignalLifetime(IServiceProvider services)
	{
		var collection = new CollectionView { ItemsSource = new[] { "First", "Second" } };
		var handler = new CollectionViewHandler();
		var layout = new Grid();
		var layoutHandler = new LayoutHandler();
		handler.SetMauiContext(new GtkMauiContext(services));
		layoutHandler.SetMauiContext(new GtkMauiContext(services));
		try
		{
			handler.SetVirtualView(collection);
			var listView = Assert.IsType<Gtk.ListView>(handler.PlatformView.GetChild());
			var factory = Assert.IsType<Gtk.SignalListItemFactory>(listView.GetFactory());
			AssertFactorySignals(factory, setup: true, bind: true, unbind: true, teardown: false);

			var retiredFactories = new List<Gtk.SignalListItemFactory> { factory };
			for (var i = 0; i < 20; i++)
			{
				collection.ItemTemplate = i % 2 == 0 ? new DataTemplate(() => new Label()) : null;
				AssertFactorySignals(factory, setup: false, bind: false, unbind: false, teardown: false);
				listView = Assert.IsType<Gtk.ListView>(handler.PlatformView.GetChild());
				var replacement = Assert.IsType<Gtk.SignalListItemFactory>(listView.GetFactory());
				Assert.NotSame(factory, replacement);
				var templated = collection.ItemTemplate != null;
				AssertFactorySignals(replacement, setup: !templated, bind: true, unbind: true, teardown: templated);
				factory = replacement;
				retiredFactories.Add(factory);
			}

			layoutHandler.SetVirtualView(layout);
			var widget = layoutHandler.PlatformView;
			var controllers = widget.ObserveControllers();
			var ownedControllers = Enumerable.Range(0, (int)controllers.GetNItems())
				.Select(i => controllers.GetObject((uint)i))
				.Where(controller => controller is Gtk.EventControllerMotion or Gtk.GestureClick or Gtk.EventControllerFocus)
				.Cast<Gtk.EventController>()
				.Where(controller => HasVisualStateSignals(controller))
				.ToArray();
			Assert.Equal(3, ownedControllers.Length);

			((IElementHandler)handler).DisconnectHandler();
			((IElementHandler)layoutHandler).DisconnectHandler();
			Assert.All(retiredFactories, retired => AssertFactorySignals(retired,
				setup: false, bind: false, unbind: false, teardown: false));
			Assert.All(ownedControllers, controller =>
			{
				Assert.Null(controller.GetWidget());
				Assert.False(HasVisualStateSignals(controller));
			});
			((IElementHandler)handler).DisconnectHandler();

			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.KeepAlive(retiredFactories);
			GC.KeepAlive(ownedControllers);
			GC.KeepAlive(widget);
			GC.KeepAlive(controllers);
		}
		finally
		{
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			if (layout.Handler != null)
				((IElementHandler)layoutHandler).DisconnectHandler();
		}
	}

	static void AssertFactorySignals(Gtk.SignalListItemFactory factory, bool setup, bool bind, bool unbind, bool teardown)
	{
		var type = Gtk.SignalListItemFactory.GetGType();
		Assert.Equal(setup, HasSignal(factory, type, "setup"));
		Assert.Equal(bind, HasSignal(factory, type, "bind"));
		Assert.Equal(unbind, HasSignal(factory, type, "unbind"));
		Assert.Equal(teardown, HasSignal(factory, type, "teardown"));
	}

	void VerifyLayoutCallbackLifetime(IServiceProvider services, Gtk.Window window)
	{
		var handler = new LayoutHandler();
		handler.SetMauiContext(new GtkMauiContext(services));
		using var paned = Gtk.Paned.New(Gtk.Orientation.Horizontal);
		using var sibling = Gtk.Label.New("Sibling pane");
		paned.SetEndChild(sibling);
		try
		{
			var disconnected = new CountingLayout();
			handler.SetVirtualView(disconnected);
			var disconnectedPanel = handler.PlatformView;
			window.SetChild(disconnectedPanel);
			Assert.Equal((0, 0), disconnected.Counts);
			((IElementHandler)handler).DisconnectHandler();
			window.SetChild(null);
			PumpThroughSentinel();
			Assert.Equal((0, 0), disconnected.Counts);
			Assert.Null(disconnectedPanel.CrossPlatformLayout);
			Assert.Null(((IElementHandler)handler).VirtualView);

			var superseded = new CountingLayout();
			handler.SetVirtualView(superseded);
			var panel = handler.PlatformView;
			var current = new CountingLayout();
			handler.SetVirtualView(current);
			Assert.Same(panel, handler.PlatformView);
			Assert.Same(current, panel.CrossPlatformLayout);
			paned.SetStartChild(panel);
			window.SetChild(paned);
			paned.SetPosition(160);
			// Swapping the window's child queues GTK's allocate pass on its frame
			// clock rather than the next idle round; a single PumpThroughSentinel()
			// can race ahead of that under CI's virtual display (observed as a real
			// CI failure: MeasureCount/ArrangeCount still 0 immediately after pump).
			// Wait for the actual condition instead, matching the pattern already
			// used below for the dirty-tick assertion.
			PumpUntil(() => current.MeasureCount > 0 && current.ArrangeCount > 0);
			Assert.Equal((0, 0), superseded.Counts);

			var sameBindingCounts = current.Counts;
			handler.SetVirtualView(current);
			Assert.Same(panel, handler.PlatformView);
			Assert.Equal(sameBindingCounts, current.Counts);
			window.SetDefaultSize(440, 320);
			// Same frame-clock-vs-idle race as above: a resize queues the allocate
			// pass asynchronously, so wait for the actual condition rather than
			// asserting immediately.
			PumpUntil(() => current.MeasureCount > sameBindingCounts.Measure && current.ArrangeCount > sameBindingCounts.Arrange);
			var beforePaned = current.Counts;
			paned.SetPosition(180);
			PumpUntil(() => current.MeasureCount > beforePaned.Measure && current.ArrangeCount > beforePaned.Arrange);
			var beforeTick = current.Counts;
			panel.LayoutDirty = true;
			PumpUntil(() => current.MeasureCount > beforeTick.Measure && current.ArrangeCount > beforeTick.Arrange);

			var retiredCounts = current.Counts;
			var replacement = new CountingLayout();
			handler.SetVirtualView(replacement);
			Assert.Same(panel, handler.PlatformView);
			Assert.Same(replacement, panel.CrossPlatformLayout);
			// SetVirtualView(replacement) queues a fresh layout pass on the frame
			// clock, same race as above: wait for it instead of a single blind
			// idle pump.
			PumpUntil(() => replacement.MeasureCount > 0 && replacement.ArrangeCount > 0);
			Assert.Equal(retiredCounts, current.Counts);
			var beforeResize = replacement.Counts;
			window.SetDefaultSize(460, 340);
			paned.SetPosition(200);
			PumpUntil(() => replacement.MeasureCount > beforeResize.Measure && replacement.ArrangeCount > beforeResize.Arrange);
			Assert.Equal(retiredCounts, current.Counts);

			var disconnectedCounts = replacement.Counts;
			((IElementHandler)handler).DisconnectHandler();
			Assert.Null(panel.CrossPlatformLayout);
			window.SetDefaultSize(480, 360);
			paned.SetPosition(220);
			panel.LayoutDirty = true;
			PumpThroughSentinel();
			Assert.Equal(disconnectedCounts, replacement.Counts);
			Assert.Equal(retiredCounts, current.Counts);
			Assert.Equal((0, 0), disconnected.Counts);
			Assert.Equal((0, 0), superseded.Counts);
			output.WriteLine("Layout callback lifetime passed: disconnect-before-pump and superseded bindings measured/arranged zero times; same/current bindings responded to resize, paned and dirty tick; retired counter deltas stayed zero.");
		}
		finally
		{
			if (((IElementHandler)handler).VirtualView != null)
				((IElementHandler)handler).DisconnectHandler();
			window.SetChild(null);
			paned.SetStartChild(null);
			paned.SetEndChild(null);
			window.SetDefaultSize(400, 300);
		}
	}

	sealed class CountingLayout : VerticalStackLayout, ICrossPlatformLayout
	{
		public int MeasureCount { get; private set; }
		public int ArrangeCount { get; private set; }
		public (int Measure, int Arrange) Counts => (MeasureCount, ArrangeCount);

		Size ICrossPlatformLayout.CrossPlatformMeasure(double widthConstraint, double heightConstraint)
		{
			MeasureCount++;
			return new Size(Math.Min(80, widthConstraint), Math.Min(40, heightConstraint));
		}

		Size ICrossPlatformLayout.CrossPlatformArrange(Rect bounds)
		{
			ArrangeCount++;
			return bounds.Size;
		}
	}

	static void PumpThroughSentinel()
	{
		var reached = false;
		var source = GLib.Functions.IdleAdd(200, () =>
		{
			reached = true;
			return false;
		});
		try
		{
			PumpUntil(() => reached);
		}
		finally
		{
			if (!reached)
				GLib.Functions.SourceRemove(source);
		}
	}

	static void PumpUntil(Func<bool> condition)
	{
		var timedOut = false;
		uint timeoutSource = 0;
		timeoutSource = GLib.Functions.TimeoutAdd(0, 10_000, () =>
		{
			timeoutSource = 0;
			timedOut = true;
			return false;
		});
		try
		{
			while (!condition() && !timedOut)
				GLib.MainContext.Default().Iteration(true);
			Assert.True(condition(), "GTK did not complete the queued lifecycle work before the deadline.");
		}
		finally
		{
			if (timeoutSource != 0)
				GLib.Functions.SourceRemove(timeoutSource);
		}
	}

	void VerifyGroupedHeaderRefresh(IServiceProvider services, Gtk.Window window, bool singlePass)
	{
		var created = new List<Label>();
		var connected = new List<DisconnectTrackingLabelHandler>();
		Label Track(Label label)
		{
			created.Add(label);
			label.HandlerChanged += (_, _) =>
			{
				if (label.Handler is DisconnectTrackingLabelHandler tracking && !connected.Contains(tracking))
					connected.Add(tracking);
			};
			return label;
		}
		var collection = new CollectionView();
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(services));
		try
		{
			handler.SetVirtualView(collection);
			window.SetChild(handler.PlatformView);
			collection.IsGrouped = true;
			collection.ItemTemplate = new DataTemplate(() =>
			{
				var label = Track(new Label());
				label.SetBinding(Label.TextProperty, ".");
				return label;
			});
			collection.GroupHeaderTemplate = new DataTemplate(() => Track(new Label { Text = "Initial one-pass header" }));
			var source = new TrackingGroupedSource(singlePass);
			collection.ItemsSource = source;

			bool HasAllocatedRows(string header) =>
				created.Count(view => view.Parent == collection && IsAllocated(view)) == 2 &&
				NativeLabelTexts(handler.PlatformView).Contains(header) &&
				NativeLabelTexts(handler.PlatformView).Contains("One-pass card");
			WaitUntil(() => HasAllocatedRows("Initial one-pass header"));
			Assert.Equal(1, source.EnumerationCount);
			var original = ((IVisualTreeElement)collection).GetVisualChildren().Cast<Label>().ToArray();
			Assert.Equal(2, original.Length);
			Assert.All(original, view => Assert.Same(collection, view.Parent));
			Assert.Contains(original, view => view.Text == "Initial one-pass header");
			Assert.Contains(original, view => view.Text == "One-pass card");
			var originalHandlers = connected.ToArray();
			Assert.Equal(2, originalHandlers.Length);
			Assert.All(originalHandlers, item => Assert.Equal(0, item.DisconnectCount));
			output.WriteLine($"Grouped header initial state: singlePass={singlePass}, allocated rows=2, enumerations={source.EnumerationCount}.");

			collection.GroupHeaderTemplate = new DataTemplate(() => Track(new Label { Text = "Replacement one-pass header" }));
			WaitUntil(() => HasAllocatedRows("Replacement one-pass header"),
				() => $"After GroupHeaderTemplate-only change (singlePass={singlePass}), expected allocated header and card; logical rows={((IVisualTreeElement)collection).GetVisualChildren().Count}, source enumerations={source.EnumerationCount}.");
			Assert.Same(source, collection.ItemsSource);
			Assert.All(original, view => Assert.Null(view.Parent));
			Assert.All(originalHandlers, item => Assert.Equal(1, item.DisconnectCount));
			Assert.Equal(2, ((IVisualTreeElement)collection).GetVisualChildren().Count);
			if (singlePass)
				Assert.Equal(1, source.EnumerationCount);
			output.WriteLine($"Grouped header refresh passed: singlePass={singlePass}, allocated rows=2, enumerations={source.EnumerationCount}.");
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			Assert.All(created, view => Assert.Null(view.Parent));
			Assert.All(connected, item => Assert.Equal(1, item.DisconnectCount));
		}
	}

	void VerifyTemplateRefreshState(IServiceProvider services, Gtk.Window window)
	{
		var created = new List<Label>();
		var connected = new List<DisconnectTrackingLabelHandler>();
		DataTemplate BoundTemplate() => new(() =>
		{
			var label = new Label();
			label.SetBinding(Label.TextProperty, ".");
			created.Add(label);
			label.HandlerChanged += (_, _) =>
			{
				if (label.Handler is DisconnectTrackingLabelHandler tracking && !connected.Contains(tracking))
					connected.Add(tracking);
			};
			return label;
		});
		var source = new System.Collections.ObjectModel.ObservableCollection<string> { "First", "Second" };
		var collection = new CollectionView
		{
			ItemsSource = source,
			ItemTemplate = BoundTemplate(),
			SelectionMode = SelectionMode.Single,
			EmptyView = "No cards",
		};
		var handler = new CollectionViewHandler();
		handler.SetMauiContext(new GtkMauiContext(services));
		try
		{
			handler.SetVirtualView(collection);
			window.SetChild(handler.PlatformView);
			WaitUntil(() => created.Count(view => view.Parent == collection && IsAllocated(view)) == 2);
			collection.SelectedItem = source[1];
			var selected = collection.SelectedItem;
			var selectedItems = collection.SelectedItems;
			var changes = 0;
			collection.SelectionChanged += (_, _) => changes++;
			foreach (var templated in new[] { false, true })
			{
				collection.ItemTemplate = templated ? BoundTemplate() : null;
				WaitUntil(() => ((IVisualTreeElement)collection).GetVisualChildren().Count == (templated ? 2 : 0) &&
					NativeLabelTexts(handler.PlatformView).Contains("Second"));
				var list = Assert.IsType<Gtk.ListView>(handler.PlatformView.GetChild());
				Assert.Equal(1u, Assert.IsType<Gtk.SingleSelection>(list.GetModel()).GetSelected());
				Assert.Same(selected, collection.SelectedItem);
				Assert.Same(selectedItems, collection.SelectedItems);
				Assert.Equal(0, changes);
			}
			var currentList = Assert.IsType<Gtk.ListView>(handler.PlatformView.GetChild());
			Assert.IsType<Gtk.SingleSelection>(currentList.GetModel()).SetSelected(0);
			Assert.Equal("First", collection.SelectedItem);

			source.Clear();
			WaitUntil(() => NativeLabelTexts(handler.PlatformView).Contains("No cards"));
			collection.ItemTemplate = BoundTemplate();
			Assert.Equal("No cards", Assert.Single(NativeLabelTexts(handler.PlatformView)));
			source.Add("Third");
			WaitUntil(() => created.Any(view => view.Parent == collection && view.Text == "Third" && IsAllocated(view)));
			Assert.Same(source, collection.ItemsSource);
			Assert.Single(((IVisualTreeElement)collection).GetVisualChildren());
			output.WriteLine("Template refresh retained selection, empty view and observable updates.");
		}
		finally
		{
			window.SetChild(null);
			if (collection.Handler != null)
				((IElementHandler)handler).DisconnectHandler();
			Assert.All(created, view => Assert.Null(view.Parent));
			Assert.All(connected, item => Assert.Equal(1, item.DisconnectCount));
		}
	}

	static bool IsAllocated(Label view) =>
		view.Handler is DisconnectTrackingLabelHandler handler &&
		handler.PlatformView.GetWidth() > 0 && handler.PlatformView.GetHeight() > 0;

	sealed class TrackingGroupedSource(bool singlePass) : System.Collections.IEnumerable
	{
		public int EnumerationCount { get; private set; }

		public System.Collections.IEnumerator GetEnumerator()
		{
			EnumerationCount++;
			return singlePass && EnumerationCount > 1
				? Array.Empty<object>().GetEnumerator()
				: Groups().GetEnumerator();
		}

		static System.Collections.IEnumerable Groups()
		{
			yield return new[] { "One-pass card" };
		}
	}

	public sealed class DisconnectTrackingLabelHandler : LabelHandler
	{
		public int DisconnectCount { get; private set; }

		protected override void DisconnectHandler(Gtk.Label platformView)
		{
			DisconnectCount++;
			base.DisconnectHandler(platformView);
		}
	}

	static IEnumerable<string> NativeLabelTexts(Gtk.Widget widget)
	{
		if (widget is Gtk.Label label)
			yield return label.GetText();
		for (var child = widget.GetFirstChild(); child != null; child = child.GetNextSibling())
			foreach (var text in NativeLabelTexts(child))
				yield return text;
	}

	static void WaitUntil(Func<bool> condition, Func<string>? failureMessage = null)
	{
		var timeout = Stopwatch.StartNew();
		while (!condition() && timeout.Elapsed < TimeSpan.FromSeconds(10))
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
		}
		Assert.True(condition(), failureMessage?.Invoke() ?? "GTK did not realize the expected item before the timeout.");
	}
}
