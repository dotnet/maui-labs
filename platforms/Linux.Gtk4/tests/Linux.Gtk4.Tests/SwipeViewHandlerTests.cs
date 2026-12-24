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
	public void ExecuteDrag_StartingOnOpenSide_DoesNotInvokeAgain() =>
		VerifyExecuteDragStartingOnOpenSide(false);

	[GtkRuntimeFact]
	public void ExecuteDrag_StartingOnProgrammaticallyOpenSide_DoesNotInvoke() =>
		VerifyExecuteDragStartingOnOpenSide(true);

	static void VerifyExecuteDragStartingOnOpenSide(bool programmatic)
	{
		foreach (var right in new[] { false, true })
			foreach (var delta in new[] { -20, 20 })
			{
				var invoked = 0;
				var item = new SwipeItem { Command = new Command(() => invoked++) };
				var items = new SwipeItems([item])
				{
					Mode = SwipeMode.Execute,
					SwipeBehaviorOnInvoked = SwipeBehaviorOnInvoked.RemainOpen,
				};
				var swipe = new SwipeView { Content = new Label() };
				if (right)
					swipe.RightItems = items;
				else
					swipe.LeftItems = items;
				WithSwipeView(swipe, widget =>
				{
					var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
					var sign = right ? -1 : 1;
					if (programmatic)
						swipe.Open(right ? OpenSwipeItem.RightItems : OpenSwipeItem.LeftItems);
					else
					{
						Drag(drag, "drag-begin", 0, 0);
						Drag(drag, "drag-update", sign * 100, 0);
						Drag(drag, "drag-end", sign * 100, 0);
						PumpEvents();
					}
					var expected = programmatic ? 0 : 1;
					Assert.Equal(expected, invoked);
					Assert.True(((ISwipeView)swipe).IsOpen);
					Drag(drag, "drag-begin", 0, 0);
					Drag(drag, "drag-update", sign * delta, 0);
					Drag(drag, "drag-end", sign * delta, 0);
					PumpEvents();
					Assert.Equal(expected, invoked);
					Assert.True(((ISwipeView)swipe).IsOpen);

					swipe.Close();
					Drag(drag, "drag-begin", 0, 0);
					Drag(drag, "drag-update", sign * 100, 0);
					Drag(drag, "drag-end", sign * 100, 0);
					PumpEvents();
					Assert.Equal(expected + 1, invoked);
				});
			}
	}

	[GtkRuntimeFact]
	public void ExecuteDrag_StartingOnOppositeSide_InvokesNewSide()
	{
		var left = 0;
		var right = 0;
		var swipe = new SwipeView
		{
			Content = new Label(),
			LeftItems = new SwipeItems([new SwipeItem { Command = new Command(() => left++) }]) { Mode = SwipeMode.Execute },
			RightItems = new SwipeItems([new SwipeItem { Command = new Command(() => right++) }]) { Mode = SwipeMode.Execute },
		};
		WithSwipeView(swipe, widget =>
		{
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			swipe.Open(OpenSwipeItem.LeftItems);
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", -200, 0);
			Drag(drag, "drag-end", -200, 0);
			PumpEvents();
			Assert.Equal(0, left);
			Assert.Equal(1, right);
			Assert.False(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkRuntimeFact]
	public void ExecuteDrag_InvokesFirstVisibleItemOnce_AndHonorsBehavior()
	{
		foreach (var right in new[] { false, true })
			foreach (var behavior in new[] { SwipeBehaviorOnInvoked.Auto, SwipeBehaviorOnInvoked.Close, SwipeBehaviorOnInvoked.RemainOpen })
			{
				var commands = 0;
				var invoked = 0;
				var otherInvoked = 0;
				var parameter = new object();
				var first = new SwipeItem
				{
					CommandParameter = parameter,
					Command = new Command<object>(value => { Assert.Same(parameter, value); commands++; }),
				};
				first.Invoked += (_, _) => invoked++;
				var hidden = new SwipeItem { IsVisible = false };
				hidden.Invoked += (_, _) => otherInvoked++;
				var second = new SwipeItem();
				second.Invoked += (_, _) => otherInvoked++;
				var items = new SwipeItems([hidden, first, second]) { Mode = SwipeMode.Execute, SwipeBehaviorOnInvoked = behavior };
				var swipe = new SwipeView { Content = new Label(), Threshold = 50 };
				if (right)
					swipe.RightItems = items;
				else
					swipe.LeftItems = items;
				bool? endedOpen = null;
				swipe.SwipeEnded += (_, e) => endedOpen = e.IsOpen;
				WithSwipeView(swipe, widget =>
				{
					var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
					var sign = right ? -1 : 1;
#if NET10_0
					const int below = 29;
#else
					const int below = 49;
#endif
					Drag(drag, "drag-begin", 0, 0);
					Drag(drag, "drag-update", sign * below, 0);
					Drag(drag, "drag-end", sign * below, 0);
					Assert.Equal(0, invoked);
					Assert.False(((ISwipeView)swipe).IsOpen);
					Drag(drag, "drag-begin", 0, 0);
					Drag(drag, "drag-update", sign * 160, 0);
					Assert.Equal(0, invoked);
					Drag(drag, "drag-end", sign * 160, 0);
					PumpEvents();
					Assert.Equal(1, commands);
					Assert.Equal(1, invoked);
					Assert.Equal(0, otherInvoked);
					Assert.Equal(behavior == SwipeBehaviorOnInvoked.RemainOpen, ((ISwipeView)swipe).IsOpen);
					Assert.Equal(((ISwipeView)swipe).IsOpen, endedOpen);
					Drag(drag, "drag-end", sign * 160, 0);
					PumpEvents();
					Assert.Equal(1, invoked);
				});
			}
	}

	[GtkRuntimeFact]
	public void ExecuteDrag_TwoGesturesEndingBeforeIdle_RunBothActionsInOrder()
	{
		var runs = new List<string>();
		var ended = new List<bool>();
		var swipe = new SwipeView
		{
			Content = new Label(),
			LeftItems = new SwipeItems([new SwipeItem { Command = new Command(() => runs.Add("left")) }]) { Mode = SwipeMode.Execute },
			RightItems = new SwipeItems([new SwipeItem { Command = new Command(() => runs.Add("right")) }]) { Mode = SwipeMode.Execute },
		};
		swipe.SwipeEnded += (_, e) => ended.Add(e.IsOpen);
		WithSwipeView(swipe, widget =>
		{
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", 200, 0);
			Drag(drag, "drag-end", 200, 0);
			// The second gesture ends before the first one's idle callback has run.
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", -500, 0);
			Drag(drag, "drag-end", -500, 0);
			Assert.Empty(runs);
			PumpEvents();
			Assert.Equal(["left", "right"], runs);
			Assert.Equal([false, false], ended);
			Assert.False(((ISwipeView)swipe).IsOpen);
		});
	}

	sealed class EqualById(string id) : SwipeItem
	{
		public string ActionId { get; } = id;

		public override bool Equals(object? other) => other is EqualById item && item.ActionId == ActionId;

		public override int GetHashCode() => ActionId.GetHashCode();
	}

	[GtkRuntimeFact]
	public void ExecuteDrag_QueuedSwipe_NeverRunsAnActionThatReplacedTheOneShown()
	{
		foreach (var change in new[] { "replace", "replace-equal", "remove", "disable", "hide" })
		{
			var runs = new List<string>();
			var ended = 0;
			SwipeView? swipe = null;
			var shownOnTheRight = new EqualById("action") { Command = new Command(() => runs.Add("right")) };
			var left = new SwipeItem
			{
				Command = new Command(() =>
				{
					runs.Add("left");
					switch (change)
					{
						case "replace":
							swipe!.RightItems[0] = new SwipeItem { Command = new Command(() => runs.Add("replacement")) };
							break;
						case "replace-equal":
							// Equal to the removed item by its own Equals, but another instance.
							swipe!.RightItems[0] = new EqualById("action") { Command = new Command(() => runs.Add("replacement")) };
							break;
						case "remove":
							swipe!.RightItems.Clear();
							swipe.RightItems.Add(new SwipeItem { Command = new Command(() => runs.Add("replacement")) });
							break;
						case "disable":
							shownOnTheRight.IsEnabled = false;
							break;
						default:
							shownOnTheRight.IsVisible = false;
							swipe!.RightItems.Add(new SwipeItem { Command = new Command(() => runs.Add("replacement")) });
							break;
					}
				}),
			};
			swipe = new SwipeView
			{
				Content = new Label(),
				LeftItems = new SwipeItems([left]) { Mode = SwipeMode.Execute },
				RightItems = new SwipeItems([shownOnTheRight]) { Mode = SwipeMode.Execute },
			};
			swipe.SwipeEnded += (_, _) => ended++;
			var view = swipe;
			WithSwipeView(view, widget =>
			{
				var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
				Drag(drag, "drag-begin", 0, 0);
				Drag(drag, "drag-update", 200, 0);
				Drag(drag, "drag-end", 200, 0);
				// Both gestures end before the first one's idle callback runs.
				Drag(drag, "drag-begin", 0, 0);
				Drag(drag, "drag-update", -500, 0);
				Drag(drag, "drag-end", -500, 0);
				PumpEvents();
				Assert.True(new[] { "left" }.SequenceEqual(runs), $"{change}: ran {string.Join(", ", runs)}");
				Assert.Equal(2, ended);
				Assert.False(((ISwipeView)view).IsOpen);
			});
		}
	}

	[GtkRuntimeFact]
	public void ExecuteDrag_RemainOpen_KeepsWhatTheCommandDid()
	{
		foreach (var command in new[] { "close", "open-other-side", "nothing" })
		{
			SwipeView? swipe = null;
			var item = new SwipeItem();
			item.Invoked += (_, _) =>
			{
				if (command == "close")
					swipe!.Close();
				else if (command == "open-other-side")
					swipe!.Open(OpenSwipeItem.RightItems);
			};
			swipe = new SwipeView
			{
				Content = new Label(),
				LeftItems = new SwipeItems([item]) { Mode = SwipeMode.Execute, SwipeBehaviorOnInvoked = SwipeBehaviorOnInvoked.RemainOpen },
				RightItems = new SwipeItems([new SwipeItem { Text = "Other" }]),
			};
			bool? endedOpen = null;
			swipe.SwipeEnded += (_, e) => endedOpen = e.IsOpen;
			var view = swipe;
			WithSwipeView(view, widget =>
			{
				var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
				Drag(drag, "drag-begin", 0, 0);
				Drag(drag, "drag-update", 200, 0);
				Drag(drag, "drag-end", 200, 0);
				PumpEvents();

				var canvas = Assert.IsAssignableFrom<Gtk.Widget>(((Gtk.Box)widget).GetFirstChild());
				var leftVisible = canvas.GetFirstChild()!.GetVisible();
				var rightVisible = canvas.GetFirstChild()!.GetNextSibling()!.GetVisible();
				var (open, left, right) = command switch
				{
					"close" => (false, false, false),
					"open-other-side" => (true, false, true),
					_ => (true, true, false),
				};
				Assert.Equal(open, ((ISwipeView)view).IsOpen);
				Assert.Equal(open, endedOpen);
				Assert.True(left == leftVisible && right == rightVisible, $"{command}: left={leftVisible}, right={rightVisible}");
			});
		}
	}

	[GtkRuntimeFact]
	public void ExecuteDrag_DisabledFirstItemDoesNotInvokeAnotherItem()
	{
		var invoked = 0;
		var disabled = new SwipeItem { Command = new Command(() => invoked++, () => false) };
		disabled.Invoked += (_, _) => invoked++;
		var second = new SwipeItem();
		second.Invoked += (_, _) => invoked++;
		var swipe = new SwipeView
		{
			Content = new Label(),
			LeftItems = new SwipeItems([disabled, second]) { Mode = SwipeMode.Execute },
		};
		WithSwipeView(swipe, widget =>
		{
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", 180, 0);
			Drag(drag, "drag-end", 180, 0);
			PumpEvents();
			Assert.Equal(0, invoked);
			Assert.False(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkRuntimeFact]
	public void ExecuteDrag_SwipeItemViewCanRemoveItselfDuringInvocation()
	{
		var invoked = 0;
		var item = new SwipeItemView { Content = new Label { WidthRequest = 80 } };
		var swipe = new SwipeView
		{
			Content = new Label(),
			LeftItems = new SwipeItems([item]) { Mode = SwipeMode.Execute },
		};
		item.Invoked += (_, _) =>
		{
			invoked++;
			swipe.LeftItems.Clear();
		};
		WithSwipeView(swipe, widget =>
		{
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", 80, 0);
			Drag(drag, "drag-end", 80, 0);
			PumpEvents();
			Assert.Equal(1, invoked);
			Assert.False(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkX11PointerFact]
	public void RealPointer_ExecuteDragInvokesAndCloses()
	{
		foreach (var disconnect in new[] { false, true })
		{
			var commands = 0;
			var invoked = 0;
			var item = new SwipeItem { Text = "Archive" };
			item.Invoked += (_, _) => invoked++;
			var swipe = new SwipeView
			{
				Content = new BoxView { HeightRequest = 60 },
				LeftItems = new SwipeItems([item]) { Mode = SwipeMode.Execute },
			};
			item.Command = new Command(() =>
			{
				commands++;
				if (disconnect)
					swipe.DisconnectHandlers();
			});
			WithWindow(swipe, () =>
			{
				DragWindow(120, 30, 150);
				PumpEvents();
				Assert.Equal(1, commands);
				Assert.Equal(1, invoked);
				Assert.False(((ISwipeView)swipe).IsOpen);
			});
		}
	}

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
			WaitUntil(() => commands == 1);
			Assert.Equal(1, commands);
			Assert.Equal(1, invoked);
			Assert.True(((ISwipeView)swipe).IsOpen);

			items.SwipeBehaviorOnInvoked = SwipeBehaviorOnInvoked.Close;
			clicks = Controllers<Gtk.GestureClick>(Assert.IsAssignableFrom<Gtk.Widget>(action.Handler?.PlatformView));
			swipe.Open(OpenSwipeItem.LeftItems);
			Release();
			WaitUntil(() => commands == 2);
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
	public void SwipeItemView_InvokingHidesItself_RespectsCloseBehavior()
	{
		foreach (var behavior in new[] { SwipeBehaviorOnInvoked.Auto, SwipeBehaviorOnInvoked.RemainOpen })
		{
			SwipeItemView? action = null;
			var calls = 0;
			action = new SwipeItemView
			{
				Content = new Label { WidthRequest = 80 },
				Command = new Command(() => { calls++; action!.IsVisible = false; }),
			};
			VerifyRebuildingInvocation(action, behavior, () => calls, expectedWidth: 90);
		}
	}

	[GtkRuntimeFact]
	public void SwipeItemView_InvokingChangesBackground_RespectsCloseBehavior()
	{
		foreach (var behavior in new[] { SwipeBehaviorOnInvoked.Auto, SwipeBehaviorOnInvoked.RemainOpen })
		{
			SwipeItemView? action = null;
			var child = new BoxView { WidthRequest = 80 };
			var calls = 0;
			action = new SwipeItemView
			{
				Content = child,
				Command = new Command(() =>
				{
					calls++;
					child.WidthRequest = 140;
					action!.BackgroundColor = Colors.Red;
				}),
			};
			VerifyRebuildingInvocation(action, behavior, () => calls, expectedWidth: 230);
		}
	}

	static void VerifyRebuildingInvocation(SwipeItemView action, SwipeBehaviorOnInvoked behavior, Func<int> calls, int expectedWidth)
	{
		var swipe = new SwipeView
		{
			Content = new Label { Text = "Inbox" },
			LeftItems = new SwipeItems([action, new SwipeItem { Text = "Other" }])
			{
				SwipeBehaviorOnInvoked = behavior,
			},
		};
		WithSwipeView(swipe, widget =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			var actionWidget = Assert.IsAssignableFrom<Gtk.Widget>(action.Handler?.PlatformView);
			foreach (var click in Controllers<Gtk.GestureClick>(actionWidget))
				GtkSignalAssertions.EmitPointerSignal(click, Gtk.GestureClick.GetGType(), "released", 15, 15, pressCount: 1);
			WaitUntil(() => calls() == 1);
			PumpEvents();
			Assert.Equal(behavior == SwipeBehaviorOnInvoked.RemainOpen, ((ISwipeView)swipe).IsOpen);
			if (behavior == SwipeBehaviorOnInvoked.RemainOpen)
			{
				double offset = 0;
				swipe.SwipeChanging += (_, e) => offset = e.Offset;
				var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
				Drag(drag, "drag-begin", 0, 0);
				Drag(drag, "drag-update", -10, 0);
				Assert.Equal(expectedWidth - 10, offset);
				Drag(drag, "drag-end", -10, 0);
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

	[GtkRuntimeFact]
	public void Drag_VerticalFirstNeverClaimsEvenIfHorizontalLaterDominates()
	{
		var swipe = new SwipeView { Content = new Label(), LeftItems = [new SwipeItem()] };
		var started = 0;
		swipe.SwipeStarted += (_, _) => started++;
		WithSwipeView(swipe, widget =>
		{
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", 4, 12);
			Drag(drag, "drag-update", 70, 13);
			Drag(drag, "drag-end", 70, 13);
			Assert.Equal(0, started);
			Assert.False(((ISwipeView)swipe).IsOpen);
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", 70, 1);
			Drag(drag, "drag-end", 70, 1);
			Assert.Equal(1, started);
			Assert.True(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkRuntimeFact]
	public void Drag_ThresholdLargerThanItemsCanStillOpen()
	{
		var swipe = new SwipeView { Content = new Label(), Threshold = 120, LeftItems = [new SwipeItem()] };
		WithSwipeView(swipe, widget =>
		{
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			Drag(drag, "drag-begin", 0, 0);
#if NET10_0
			const int below = 53, opens = 55;
#else
			const int below = 89, opens = 90;
#endif
			Drag(drag, "drag-update", below, 0);
			Drag(drag, "drag-end", below, 0);
			Assert.False(((ISwipeView)swipe).IsOpen);
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", opens, 0);
			Drag(drag, "drag-end", opens, 0);
			Assert.True(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkRuntimeFact]
	public void Threshold_SmallerThanActionsMatchesTargetMauiBehavior()
	{
		var swipe = new SwipeView { Content = new Label(), Threshold = 40, LeftItems = [new SwipeItem()] };
		double offset = 0;
		swipe.SwipeChanging += (_, e) => offset = e.Offset;
		WithSwipeView(swipe, widget =>
		{
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", 23, 0);
			Drag(drag, "drag-end", 23, 0);
			Assert.False(((ISwipeView)swipe).IsOpen);
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", 25, 0);
			Drag(drag, "drag-end", 25, 0);
#if NET10_0
			Assert.True(((ISwipeView)swipe).IsOpen);
			const int expectedOffset = 30;
#else
			Assert.False(((ISwipeView)swipe).IsOpen);
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", 40, 0);
			Drag(drag, "drag-end", 40, 0);
			Assert.True(((ISwipeView)swipe).IsOpen);
			const int expectedOffset = 80;
#endif
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", -10, 0);
			Assert.Equal(expectedOffset, offset);
			Drag(drag, "drag-end", -10, 0);
			swipe.Close();
			swipe.Open(OpenSwipeItem.LeftItems);
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", -10, 0);
			Assert.Equal(expectedOffset, offset);
			Drag(drag, "drag-end", -10, 0);
		});
	}

	[GtkRuntimeFact]
	public void Drag_WhenPartiallyClosing_ReportsRevealedSide()
	{
		var swipe = new SwipeView { Content = new Label(), LeftItems = [new SwipeItem()] };
		SwipeDirection? started = null, ended = null;
		swipe.SwipeStarted += (_, e) => started = e.SwipeDirection;
		swipe.SwipeEnded += (_, e) => ended = e.SwipeDirection;
		WithSwipeView(swipe, widget =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", -20, 0);
			Drag(drag, "drag-end", -20, 0);
			Assert.Equal(SwipeDirection.Right, started);
			Assert.Equal(SwipeDirection.Right, ended);
			Assert.True(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkRuntimeFact]
	public void SwipeItem_EnabledStateTracksCommandAndExplicitChanges()
	{
		bool canExecute = false;
		var command = new Command(() => { }, () => canExecute);
		var item = new SwipeItem { Text = "Action", Command = command };
		var swipe = new SwipeView { Content = new Label(), LeftItems = [item] };
		WithSwipeView(swipe, widget =>
		{
			var canvas = Assert.IsAssignableFrom<Gtk.Widget>(((Gtk.Box)widget).GetFirstChild());
			var row = Assert.IsType<Gtk.Box>(canvas.GetFirstChild());
			var button = Assert.IsType<Gtk.Button>(row.GetFirstChild());
			Assert.False(button.GetSensitive());
			canExecute = true;
			command.ChangeCanExecute();
			Assert.True(button.GetSensitive());
			item.IsEnabled = false;
			Assert.False(button.GetSensitive());
			item.IsEnabled = true;
			Assert.True(button.GetSensitive());
		});
	}

	static void Drag(Gtk.GestureDrag drag, string signal, double x, double y) =>
		GtkSignalAssertions.EmitPointerSignal(drag, Gtk.GestureDrag.GetGType(), signal, x, y);

	[GtkRuntimeFact]
	public void ActionChanges_RebuildOnlyTheAffectedSide()
	{
		var left = new SwipeItem { Text = "Before" };
		var right = new SwipeItemView { Content = new Label { Text = "Right", WidthRequest = 80 } };
		var swipe = new SwipeView { Content = new Label(), LeftItems = [left], RightItems = [right] };
		WithSwipeView(swipe, widget =>
		{
			var canvas = Assert.IsAssignableFrom<Gtk.Widget>(((Gtk.Box)widget).GetFirstChild());
			var leftRow = Assert.IsType<Gtk.Box>(canvas.GetFirstChild());
			var rightWidget = right.Handler!.PlatformView;
			left.Text = "After";
			var button = Assert.IsType<Gtk.Button>(leftRow.GetFirstChild());
			Assert.Equal("After", Assert.IsType<Gtk.Label>(button.GetChild()).GetText());
			Assert.Same(rightWidget, right.Handler?.PlatformView);
			left.IsVisible = false;
			Assert.Null(leftRow.GetFirstChild());
			swipe.Open(OpenSwipeItem.LeftItems);
			Assert.False(((ISwipeView)swipe).IsOpen);
			left.IsVisible = true;
			Assert.NotNull(leftRow.GetFirstChild());
			right.IsVisible = false;
			swipe.Open(OpenSwipeItem.RightItems);
			Assert.False(((ISwipeView)swipe).IsOpen);
			right.IsVisible = true;
			swipe.Open(OpenSwipeItem.RightItems);
			Assert.True(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkRuntimeFact]
	public void TopAndOppositeSideChanges_DoNotCloseOrRebuildOpenSide()
	{
		var left = new SwipeItemView { Content = new Label { WidthRequest = 80 } };
		var swipe = new SwipeView { Content = new Label(), LeftItems = [left], RightItems = [new SwipeItem()] };
		WithSwipeView(swipe, _ =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			var native = left.Handler!.PlatformView;
			swipe.RightItems.Add(new SwipeItem());
			Assert.True(((ISwipeView)swipe).IsOpen);
			Assert.Same(native, left.Handler?.PlatformView);
			swipe.TopItems.Add(new SwipeItem());
			Assert.True(((ISwipeView)swipe).IsOpen);
			Assert.Same(native, left.Handler?.PlatformView);
		});
	}

	[GtkRuntimeFact]
	public void HiddenActionsBecomeVisibleAndMenuStyleAndIconUpdate()
	{
		var item = new SwipeItem { Text = "Action", IsVisible = false };
		var custom = new SwipeItemView { Content = new Label { WidthRequest = 80 }, IsVisible = false };
		var swipe = new SwipeView { Content = new Label(), LeftItems = [item], RightItems = [custom] };
		WithSwipeView(swipe, widget =>
		{
			var canvas = Assert.IsAssignableFrom<Gtk.Widget>(((Gtk.Box)widget).GetFirstChild());
			var row = Assert.IsType<Gtk.Box>(canvas.GetFirstChild());
			Assert.Null(row.GetFirstChild());
			item.IsVisible = true;
			var original = Assert.IsType<Gtk.Button>(row.GetFirstChild());
			item.BackgroundColor = Colors.Red;
			Assert.NotSame(original, row.GetFirstChild());
			item.IconImageSource = new FontImageSource { Glyph = "+", Size = 24 };
			var button = Assert.IsType<Gtk.Button>(row.GetFirstChild());
			var content = Assert.IsType<Gtk.Box>(button.GetChild());
			var picture = Assert.IsType<Gtk.Picture>(content.GetFirstChild());
			WaitUntil(() => picture.GetPaintable() != null);
			item.IconImageSource = null;
			Assert.IsType<Gtk.Label>(Assert.IsType<Gtk.Button>(row.GetFirstChild()).GetChild());
			custom.IsVisible = true;
			swipe.Open(OpenSwipeItem.RightItems);
			Assert.True(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkRuntimeFact]
	public void ActionBackgroundAndIconChangesRefreshNativeButton()
	{
		var item = new SwipeItem { Text = "Action" };
		var swipe = new SwipeView { Content = new Label(), LeftItems = [item] };
		WithSwipeView(swipe, widget =>
		{
			var canvas = Assert.IsAssignableFrom<Gtk.Widget>(((Gtk.Box)widget).GetFirstChild());
			var row = Assert.IsType<Gtk.Box>(canvas.GetFirstChild());
			var original = Assert.IsType<Gtk.Button>(row.GetFirstChild());
			item.BackgroundColor = Colors.Red;
			Assert.NotSame(original, row.GetFirstChild());
			item.IconImageSource = new FontImageSource { Glyph = "+", Size = 24 };
			var content = Assert.IsType<Gtk.Box>(Assert.IsType<Gtk.Button>(row.GetFirstChild()).GetChild());
			var picture = Assert.IsType<Gtk.Picture>(content.GetFirstChild());
			WaitUntil(() => picture.GetPaintable() != null);
			item.IconImageSource = null;
			Assert.IsType<Gtk.Label>(Assert.IsType<Gtk.Button>(row.GetFirstChild()).GetChild());
		});
	}

	[GtkRuntimeFact]
	public void TopAndBottomUpdates_DoNotCloseOrRebuildHorizontalActions()
	{
		var action = new SwipeItemView { Content = new Label { WidthRequest = 80 } };
		var swipe = new SwipeView { Content = new Label(), LeftItems = [action] };
		WithSwipeView(swipe, _ =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			var native = action.Handler!.PlatformView;
			swipe.TopItems.Add(new SwipeItem());
			swipe.BottomItems.Add(new SwipeItem());
			Assert.True(((ISwipeView)swipe).IsOpen);
			Assert.Same(native, action.Handler?.PlatformView);
		});
	}

	[GtkRuntimeFact]
	public void ActionIconChange_LoadsAndRemovesTheNativePicture()
	{
		var item = new SwipeItem { Text = "Action" };
		var swipe = new SwipeView { Content = new Label(), LeftItems = [item] };
		WithSwipeView(swipe, widget =>
		{
			var canvas = Assert.IsAssignableFrom<Gtk.Widget>(((Gtk.Box)widget).GetFirstChild());
			var row = Assert.IsType<Gtk.Box>(canvas.GetFirstChild());
			item.IconImageSource = new FontImageSource { Glyph = "+", Size = 24 };
			var content = Assert.IsType<Gtk.Box>(Assert.IsType<Gtk.Button>(row.GetFirstChild()).GetChild());
			WaitUntil(() => Assert.IsType<Gtk.Picture>(content.GetFirstChild()).GetPaintable() != null);
			item.IconImageSource = null;
			Assert.IsType<Gtk.Label>(Assert.IsType<Gtk.Button>(row.GetFirstChild()).GetChild());
		});
	}

	[GtkRuntimeFact]
	public void Disconnect_OpenSwipeViewResetsIsOpen()
	{
		var swipe = new SwipeView { Content = new Label(), LeftItems = [new SwipeItem()] };
		WithSwipeView(swipe, _ =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			Assert.True(((ISwipeView)swipe).IsOpen);
			swipe.Handler!.DisconnectHandler();
			Assert.False(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkRuntimeFact]
	public void SwipeItemView_InvalidatedMeasureUpdatesOpenWidth()
	{
		var child = new BoxView { WidthRequest = 80, HeightRequest = 40 };
		var item = new SwipeItemView { Content = child };
		var swipe = new SwipeView { Content = new Label(), LeftItems = [item] };
		WithSwipeView(swipe, widget =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			child.WidthRequest = 150;
			PumpEvents();
			swipe.Close();
			swipe.Open(OpenSwipeItem.LeftItems);
			double offset = 0;
			swipe.SwipeChanging += (_, e) => offset = e.Offset;
			var drag = Assert.Single(Controllers<Gtk.GestureDrag>(widget));
			Drag(drag, "drag-begin", 0, 0);
			Drag(drag, "drag-update", -10, 0);
			Assert.Equal(140, offset);
		});
	}

	[GtkX11PointerFact]
	public void RealPointer_OpenContentButtonIsNotActivatedUntilNextClick()
	{
		var clicks = 0;
		var button = new Button { Text = "Content", HeightRequest = 60 };
		button.Clicked += (_, _) => clicks++;
		var swipe = new SwipeView { Content = button, LeftItems = [new SwipeItem()] };
		WithWindow(swipe, () =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			PumpEvents();
			ClickWindow(200, 30);
			WaitUntil(() => !((ISwipeView)swipe).IsOpen);
			PumpEvents();
			Assert.Equal(0, clicks);
			ClickWindow(200, 30);
			WaitUntil(() => clicks == 1);
		});
	}

	[GtkRuntimeFact]
	public void ScrollView_DirectTallSwipeContentRetainsScrollExtent()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var content = new BoxView { HeightRequest = 800 };
		var swipe = new SwipeView { Content = content };
		var scroll = new ScrollView { Content = swipe };
		var widget = (Gtk.ScrolledWindow)scroll.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			window.SetDefaultSize(320, 200);
			window.SetChild(widget);
			window.Present();
			WaitUntil(() => widget.GetMapped() && content.Height > 0);
			var adjustment = widget.GetVadjustment();
			WaitUntil(() => adjustment.GetUpper() > adjustment.GetPageSize(),
				() => $"upper={adjustment.GetUpper()}, page={adjustment.GetPageSize()}, swipe height={swipe.Height}");
			Assert.True(swipe.Height >= 800);
		}
		finally
		{
			window.SetChild(null);
			scroll.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void CollectionView_SwipeTemplateReflowsAfterNarrowing()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		SwipeView? row = null;
		var collection = new CollectionView
		{
			ItemsSource = new[] { "A" },
			ItemTemplate = new DataTemplate(() => row = new SwipeView
			{
				Content = new BoxView { HeightRequest = 50 },
				LeftItems = [new SwipeItem { Text = "Action" }],
			}),
		};
		var widget = (Gtk.Widget)collection.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetDecorated(false);
		try
		{
			window.SetDefaultSize(400, 200);
			window.SetChild(widget);
			window.Present();
			WaitUntil(() => row?.Handler?.PlatformView is Gtk.Widget w && w.GetAllocatedWidth() >= 350);
			PumpEvents();
			((Gtk.Widget)row!.Handler!.PlatformView!).GetSizeRequest(out var initialWidth, out _);
			Assert.Equal(-1, initialWidth);
			window.SetDefaultSize(240, 200);
			WaitUntil(() => widget.GetAllocatedWidth() <= 250 &&
				((Gtk.Widget)row.Handler!.PlatformView!).GetAllocatedWidth() <= 250);
			((Gtk.Widget)row.Handler!.PlatformView!).GetSizeRequest(out var narrowWidth, out _);
			Assert.Equal(-1, narrowWidth);
		}
		finally
		{
			window.SetChild(null);
			collection.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkX11PointerFact]
	public void RealPointer_NestedActionInvokesBothChildAndSwipeItem()
	{
		int childClicks = 0, invokes = 0;
		var child = new Button { Text = "+", WidthRequest = 80, HeightRequest = 60 };
		child.Clicked += (_, _) => childClicks++;
		var action = new SwipeItemView { Content = child, Command = new Command(() => invokes++) };
		var swipe = new SwipeView
		{
			Content = new BoxView { HeightRequest = 60 },
			LeftItems = new SwipeItems([action]) { SwipeBehaviorOnInvoked = SwipeBehaviorOnInvoked.RemainOpen },
		};
		WithWindow(swipe, () =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			WaitUntil(() => (child.Handler?.PlatformView as Gtk.Widget)?.GetAllocatedWidth() >= 80);
			PumpEvents();
			ClickWindow(40, 30);
			WaitUntil(() => childClicks == 1);
			Assert.Equal(1, invokes);
			Assert.True(((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkX11PointerFact]
	public void RealPointer_TappingOpenContentClosesIt()
	{
		var swipe = new SwipeView { Content = new BoxView { HeightRequest = 60 }, LeftItems = [new SwipeItem()] };
		WithWindow(swipe, () =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			PumpEvents();
			ClickWindow(200, 30);
			WaitUntil(() => !((ISwipeView)swipe).IsOpen);
		});
	}

	[GtkX11PointerFact]
	public void RealPointer_DragFurtherAfterDragOpen_KeepsRowOpen() =>
		VerifyDragFurtherOnOpenRow(openWithDrag: true);

	[GtkX11PointerFact]
	public void RealPointer_DragFurtherAfterProgrammaticOpen_KeepsRowOpen() =>
		VerifyDragFurtherOnOpenRow(openWithDrag: false);

	[GtkX11PointerFact]
	public void RealPointer_DragFurtherAfterDragOpenRight_KeepsRowOpen() =>
		VerifyDragFurtherOnOpenRow(openWithDrag: true, revealRight: true);

	[GtkX11PointerFact]
	public void RealPointer_DragFurtherAfterProgrammaticOpenRight_KeepsRowOpen() =>
		VerifyDragFurtherOnOpenRow(openWithDrag: false, revealRight: true);

	[GtkX11PointerFact]
	public void RealPointer_VerticalDragOnOpenContentDoesNotClose()
	{
		var swipe = new SwipeView { Content = new BoxView { HeightRequest = 60 }, LeftItems = [new SwipeItem()] };
		WithWindow(swipe, () =>
		{
			swipe.Open(OpenSwipeItem.LeftItems);
			PumpEvents();
			DragWindow(160, 30, 0, 40);
			PumpEvents();
			Assert.True(((ISwipeView)swipe).IsOpen);
		});
	}

	static void VerifyDragFurtherOnOpenRow(bool openWithDrag, bool revealRight = false)
	{
		var swipe = new SwipeView
		{
			Content = new BoxView { HeightRequest = 60 },
			LeftItems = [new SwipeItem()],
			RightItems = [new SwipeItem()],
		};
		var expectedDirection = revealRight ? SwipeDirection.Left : SwipeDirection.Right;
		var started = new List<SwipeDirection>();
		var ended = new List<(SwipeDirection Direction, bool IsOpen)>();
		swipe.SwipeStarted += (_, e) => started.Add(e.SwipeDirection);
		swipe.SwipeEnded += (_, e) => ended.Add((e.SwipeDirection, e.IsOpen));

		WithWindow(swipe, () =>
		{
			if (openWithDrag)
				DragWindow(revealRight ? 200 : 120, 30, revealRight ? -100 : 100);
			else
				swipe.Open(revealRight ? OpenSwipeItem.RightItems : OpenSwipeItem.LeftItems);
			PumpEvents();
			Assert.True(((ISwipeView)swipe).IsOpen);
			started.Clear();
			ended.Clear();

			DragWindow(160, 30, revealRight ? -40 : 40);
			PumpEvents();
			Assert.True(((ISwipeView)swipe).IsOpen);
			Assert.Equal(new[] { expectedDirection }, started);
			Assert.Equal(new[] { (expectedDirection, true) }, ended);
			ClickWindow(200, 30);
			WaitUntil(() => !((ISwipeView)swipe).IsOpen);
		});
	}

	static void WithWindow(SwipeView swipe, Action test)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var widget = (Gtk.Widget)swipe.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		window.SetTitle("SwipeView native pointer test");
		window.SetDecorated(false);
		try
		{
			window.SetDefaultSize(320, 120);
			window.SetChild(widget);
			window.Present();
			WaitUntil(() => widget.GetMapped() && widget.GetAllocatedWidth() >= 300);
			test();
		}
		finally
		{
			window.SetChild(null);
			swipe.DisconnectHandlers();
			window.Destroy();
		}
	}

	static void DragWindow(int x, int y, int dx, int dy = 0)
	{
		using var process = Process.Start(new ProcessStartInfo
		{
			FileName = "sh",
			ArgumentList =
			{
				"-c",
				$"xdotool search --name '^SwipeView native pointer test$' mousemove --window %1 {x} {y} mousedown 1; " +
				$"sleep 0.1; xdotool mousemove_relative --sync -- {dx / 2} {dy / 2}; " +
				$"sleep 0.1; xdotool mousemove_relative --sync -- {dx - dx / 2} {dy - dy / 2}; sleep 0.1; xdotool mouseup 1"
			},
			UseShellExecute = false,
		})!;
		WaitUntil(() => process.HasExited, () => "xdotool drag timed out");
		Assert.Equal(0, process.ExitCode);
	}

	static void ClickWindow(int x, int y)
	{
		using var process = Process.Start(new ProcessStartInfo
		{
			FileName = "sh",
			ArgumentList = { "-c", $"xdotool search --name '^SwipeView native pointer test$' mousemove --window %1 {x} {y} click 1" },
			UseShellExecute = false,
		})!;
		Assert.True(process.WaitForExit(5000) && process.ExitCode == 0, "xdotool click failed");
	}

	static void PumpEvents()
	{
		var timer = Stopwatch.StartNew();
		while (timer.ElapsedMilliseconds < 250)
		{
			while (GLib.MainContext.Default().Pending())
				GLib.MainContext.Default().Iteration(false);
			Thread.Sleep(10);
		}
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
