using System.Windows.Threading;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Handlers.WPF;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;
using Xunit.Abstractions;
using WPoint = System.Windows.Point;
using WWindow = System.Windows.Window;

namespace HandlerTests;

[Collection("WPF UI actions")]
public class ScrollViewHandlerTests(ITestOutputHelper output)
{
	[Fact]
	public void ScrollToOffset_UpdatesMauiOffsetAndRaisesScrolled()
	{
		var content = new Label { Text = "Scrollable content", HeightRequest = 1500 };
		var scroll = new ScrollView { Content = content };
		var events = 0;
		scroll.Scrolled += (_, _) => events++;

		Host(scroll, (handler, window) =>
		{
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			output.WriteLine($"native={handler.PlatformView.VerticalOffset}, MAUI={scroll.ScrollY}, events={events}, completed={request.IsCompleted}, content={content.Width}x{content.Height}");
			Assert.Equal(500, handler.PlatformView.VerticalOffset);
			Assert.Equal(500, scroll.ScrollY);
			Assert.Equal(1, events);
			Assert.True(request.IsCompletedSuccessfully);
		});
	}

	[Fact]
	public void Content_IsArrangedByMaui_SoFrameIsSet()
	{
		var content = new Label { Text = "Scrollable content", HeightRequest = 1500 };
		var scroll = new ScrollView { Content = content };

		Host(scroll, (_, _) =>
		{
			Assert.Equal(1500, content.Frame.Height);
			Assert.True(content.Frame.Width > 0);
			Assert.True(scroll.ContentSize.Height >= 1500);
		});
	}

	[Fact]
	public void ScrollToElement_ScrollsToElementAndCompletes()
	{
		var target = new Label { Text = "Target", HeightRequest = 40 };
		var stack = new VerticalStackLayout
		{
			new BoxView { HeightRequest = 800 },
			new Border { Content = target },
			new BoxView { HeightRequest = 800 },
		};
		var scroll = new ScrollView { Content = stack };

		Host(scroll, (handler, window) =>
		{
			var request = scroll.ScrollToAsync(target, ScrollToPosition.Start, false);
			Layout(window);
			output.WriteLine($"ScrollY={scroll.ScrollY}, native={handler.PlatformView.VerticalOffset}, completed={request.IsCompleted}");
			Assert.True(request.IsCompletedSuccessfully);
			Assert.InRange(scroll.ScrollY, 799, 801);
			Assert.Equal(scroll.ScrollY, handler.PlatformView.VerticalOffset);
		});
	}

	[Fact]
	public void ScrollRequestBeforeFirstLayout_IsAppliedAndCompletes()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };
		Task? request = null;

		Host(scroll, (handler, window) =>
		{
			Assert.NotNull(request);
			Layout(window);
			Assert.True(request!.IsCompletedSuccessfully);
			Assert.Equal(400, scroll.ScrollY);
			Assert.Equal(400, handler.PlatformView.VerticalOffset);
		}, beforeShow: () => request = scroll.ScrollToAsync(0, 400, false));
	}

	[Fact]
	public void ShrinkingContent_ClampsOffset_AndOldOffsetDoesNotReturn()
	{
		var content = new BoxView { HeightRequest = 1500 };
		var scroll = new ScrollView { Content = content };

		Host(scroll, (handler, window) =>
		{
			scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.Equal(500, scroll.ScrollY);

			content.HeightRequest = 100;
			Layout(window);
			Assert.Equal(0, scroll.ScrollY);

			content.HeightRequest = 1500;
			Layout(window);
			output.WriteLine($"after regrow: ScrollY={scroll.ScrollY}, native={handler.PlatformView.VerticalOffset}");
			Assert.Equal(0, scroll.ScrollY);
			Assert.Equal(0, handler.PlatformView.VerticalOffset);
		});
	}

	[Fact]
	public void StartAlignedFixedWidthContent_IsNotCentered()
	{
		var content = new BoxView { WidthRequest = 100, HeightRequest = 1500, HorizontalOptions = LayoutOptions.Start };
		var scroll = new ScrollView { Content = content };

		Host(scroll, (handler, _) =>
		{
			var native = (System.Windows.FrameworkElement)content.Handler!.PlatformView!;
			var origin = native.TranslatePoint(new WPoint(0, 0), handler.PlatformView);
			output.WriteLine($"Frame={content.Frame}, native origin={origin}, width={native.ActualWidth}");
			Assert.Equal(0, content.Frame.X);
			Assert.Equal(100, content.Frame.Width);
			Assert.Equal(0, origin.X, 1);
			Assert.Equal(100, native.ActualWidth, 1);
		});
	}

	[Fact]
	public void RequestBeyondEnd_IsClampedAndCompletes_AndSameOffsetRequestCompletes()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var beyond = scroll.ScrollToAsync(0, 100_000, false);
			Layout(window);
			Assert.True(beyond.IsCompletedSuccessfully);
			Assert.Equal(handler.PlatformView.ScrollableHeight, scroll.ScrollY);

			var same = scroll.ScrollToAsync(0, scroll.ScrollY, false);
			Layout(window);
			Assert.True(same.IsCompletedSuccessfully);
		});
	}

	[Fact]
	public void NestedScrollViewScrolling_DoesNotChangeOuterOffset()
	{
		var inner = new ScrollView
		{
			Orientation = ScrollOrientation.Horizontal,
			HeightRequest = 100,
			Content = new BoxView { WidthRequest = 2000, HeightRequest = 100 },
		};
		var outer = new ScrollView
		{
			Content = new VerticalStackLayout { inner, new BoxView { HeightRequest = 1500 } },
		};
		var outerEvents = 0;
		outer.Scrolled += (_, _) => outerEvents++;

		Host(outer, (_, window) =>
		{
			var request = inner.ScrollToAsync(300, 0, false);
			Layout(window);
			output.WriteLine($"inner ScrollX={inner.ScrollX}, outer ScrollX={outer.ScrollX}, outer ScrollY={outer.ScrollY}, outer events={outerEvents}");
			Assert.True(request.IsCompletedSuccessfully);
			Assert.Equal(300, inner.ScrollX);
			Assert.Equal(0, outer.ScrollX);
			Assert.Equal(0, outer.ScrollY);
			Assert.Equal(0, outerEvents);
		});
	}

	[Fact]
	public void ContentSetAfterLayout_RequestInSameTurn_ScrollsToTarget()
	{
		var scroll = new ScrollView();

		Host(scroll, (handler, window) =>
		{
			scroll.Content = new BoxView { HeightRequest = 1500 };
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);
			Assert.Equal(500, scroll.ScrollY);
			Assert.Equal(500, handler.PlatformView.VerticalOffset);
		});
	}

	[Fact]
	public void ContentGrowsInSameTurnAsRequest_ScrollsToTarget()
	{
		var content = new BoxView { HeightRequest = 100 };
		var scroll = new ScrollView { Content = content };

		Host(scroll, (handler, window) =>
		{
			content.HeightRequest = 1500;
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);
			Assert.Equal(500, scroll.ScrollY);
			Assert.Equal(500, handler.PlatformView.VerticalOffset);
		});
	}

	[Fact]
	public void OverlappingRequests_LatestWins_AndCompletesAtItsTarget()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			double? offsetAtCompletion = null;
			_ = scroll.ScrollToAsync(0, 500, false);
			var latest = scroll.ScrollToAsync(0, 0, false);
			latest.ContinueWith(_ => offsetAtCompletion = handler.PlatformView.VerticalOffset, TaskContinuationOptions.ExecuteSynchronously);

			Layout(window);
			Assert.True(latest.IsCompletedSuccessfully);
			Assert.Equal(0, offsetAtCompletion);
			Assert.Equal(0, scroll.ScrollY);
			Assert.Equal(0, handler.PlatformView.VerticalOffset);
		});
	}

	[Fact]
	public void RequestFromScrolledHandler_IsNotCompletedByTheEarlierScroll()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };
		Task? second = null;
		double? offsetAtCompletion = null;

		Host(scroll, (handler, window) =>
		{
			scroll.Scrolled += (_, _) =>
			{
				if (second is not null)
					return;
				second = scroll.ScrollToAsync(0, 600, false);
				second.ContinueWith(_ => offsetAtCompletion = handler.PlatformView.VerticalOffset, TaskContinuationOptions.ExecuteSynchronously);
			};

			_ = scroll.ScrollToAsync(0, 300, false);
			Layout(window);
			Assert.NotNull(second);
			Assert.True(second!.IsCompletedSuccessfully);
			Assert.Equal(600, offsetAtCompletion);
			Assert.Equal(600, scroll.ScrollY);
		});
	}

	[Fact]
	public void DisconnectWithDeferredRequest_CompletesTheRequest()
	{
		var scroll = new ScrollView();

		Host(scroll, (handler, _) =>
		{
			scroll.Content = new BoxView { HeightRequest = 1500 };
			var request = scroll.ScrollToAsync(0, 500, false);
			Assert.False(request.IsCompleted);

			((IElementHandler)handler).DisconnectHandler();
			Assert.True(request.IsCompletedSuccessfully);
		});
	}

	[Fact]
	public void CollapsedContent_RequestStillCompletes()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500, IsVisible = false } };

		Host(scroll, (_, window) =>
		{
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);
			Assert.Equal(0, scroll.ScrollY);
		});
	}

	[Fact]
	public void HiddenScrollViewWithChangedContent_RequestStillCompletes()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (_, window) =>
		{
			scroll.IsVisible = false;
			scroll.Content = new BoxView { HeightRequest = 2000 };
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);
		});
	}

	[Fact]
	public void NativeScrollQueuedBeforeRequest_RequestWinsAndCompletesAtItsTarget()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			double? offsetAtCompletion = null;
			handler.PlatformView.ScrollToVerticalOffset(500);
			var request = scroll.ScrollToAsync(0, 0, false);
			request.ContinueWith(_ => offsetAtCompletion = handler.PlatformView.VerticalOffset, TaskContinuationOptions.ExecuteSynchronously);

			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);
			Assert.Equal(0, offsetAtCompletion);
			Assert.Equal(0, handler.PlatformView.VerticalOffset);
		});
	}

	[Fact]
	public void SwappingVirtualView_CompletesOldRequest_AndOldScrollDoesNotMoveNewView()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var request = scroll.ScrollToAsync(0, 500, false);
			var other = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };
			handler.SetVirtualView(other);
			Assert.True(request.IsCompletedSuccessfully);

			Layout(window);
			Assert.Equal(0, handler.PlatformView.VerticalOffset);
			Assert.Equal(0, other.ScrollY);
			handler.SetVirtualView(scroll);
		});
	}

	[Fact]
	public void SwappingVirtualView_AfterCompletedScroll_ShowsNewViewOffset()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);
			Assert.Equal(500, handler.PlatformView.VerticalOffset);

			var other = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };
			handler.SetVirtualView(other);
			Layout(window);
			Assert.Equal(0, handler.PlatformView.VerticalOffset);
			Assert.Equal(0, other.ScrollY);

			handler.SetVirtualView(scroll);
			Layout(window);
			Assert.Equal(500, handler.PlatformView.VerticalOffset);
			Assert.Equal(500, scroll.ScrollY);
		});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void SwappingVirtualView_ScrollRequestedOnHandlerChanged_IsKept(bool native)
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			var other = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };
			Task? otherRequest = null;
			other.HandlerChanged += (_, _) =>
			{
				if (native)
					handler.PlatformView.ScrollToVerticalOffset(200);
				else
					otherRequest = other.ScrollToAsync(0, 200, false);
			};
			handler.SetVirtualView(other);
			Layout(window);
			Layout(window);

			Assert.Equal(200, handler.PlatformView.VerticalOffset);
			Assert.Equal(200, other.ScrollY);
			if (otherRequest is not null)
				Assert.True(otherRequest.IsCompletedSuccessfully);
			handler.SetVirtualView(scroll);
		});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void SwappingVirtualView_ScrollRequestedAfterLayoutFlushOnHandlerChanged_UsesNewContent(bool pumpDispatcher)
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 50 } };

		Host(scroll, (handler, window) =>
		{
			var root = (Grid)scroll.Parent;
			var other = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };
			Task? otherRequest = null;
			other.HandlerChanged += (_, _) =>
			{
				// The new view's content is not mapped yet, so this layout pass still measures the old content.
				window.UpdateLayout();
				otherRequest = other.ScrollToAsync(0, 200, false);
				if (pumpDispatcher)
					window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
			};
			handler.SetVirtualView(other);
			root.Children[0] = other;
			Layout(window);
			Layout(window);

			Assert.Equal(200, handler.PlatformView.VerticalOffset);
			Assert.Equal(200, other.ScrollY);
			Assert.True(otherRequest?.IsCompletedSuccessfully);
		});
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void SwappingBackView_ScrollRequestedOnHandlerChanged_DoesNotRestoreOldOffset(bool toBottom)
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var root = (Grid)scroll.Parent;
			scroll.ScrollToAsync(0, 1000, false);
			Layout(window);
			Assert.Equal(1000, scroll.ScrollY);

			var other = new ScrollView { Content = new BoxView { HeightRequest = 800 } };
			handler.SetVirtualView(other);
			root.Children[0] = other;
			((BoxView)scroll.Content).HeightRequest = 800;
			Layout(window);
			var bottom = handler.PlatformView.ScrollableHeight;
			Assert.True(bottom > 200 && bottom < 1000);
			var target = toBottom ? bottom : 200;

			Task? request = null;
			scroll.HandlerChanged += (_, _) => request = scroll.ScrollToAsync(0, target, false);
			handler.SetVirtualView(scroll);
			root.Children[0] = scroll;
			Layout(window);
			Layout(window);
			Assert.True(request?.IsCompletedSuccessfully);
			Assert.Equal(target, scroll.ScrollY, 0.5);

			((BoxView)scroll.Content).HeightRequest = 1500;
			Layout(window);
			Layout(window);
			Assert.Equal(target, handler.PlatformView.VerticalOffset, 0.5);
			Assert.Equal(target, scroll.ScrollY, 0.5);
		});
	}
	[Fact]
	public void RequestOnNeverLaidOutScrollView_AppliesWhenShown()
	{
		var scroll = new ScrollView { IsVisible = false, Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			scroll.IsVisible = true;
			Layout(window);
			Assert.Equal(500, handler.PlatformView.VerticalOffset);
			Assert.Equal(500, scroll.ScrollY);
		});
	}

	[Fact]
	public void RequestOnDetachedViewerWithStaleShortExtent_AppliesWhenReattached()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 50 } };

		Host(scroll, (handler, window) =>
		{
			var content = window.Content;
			window.Content = null;
			scroll.Content = new BoxView { HeightRequest = 2000 };
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			window.Content = content;
			Layout(window);
			Assert.Equal(500, handler.PlatformView.VerticalOffset);
			Assert.Equal(500, scroll.ScrollY);
		});
	}

	[Fact]
	public void BeyondEndRequestOnDetachedViewer_DoesNotJumpWhenContentLaterGrows()
	{
		var box = new BoxView { HeightRequest = 1500 };
		var scroll = new ScrollView { Content = box };

		Host(scroll, (handler, window) =>
		{
			var content = window.Content;
			window.Content = null;
			handler.PlatformView.InvalidateMeasure();
			var request = scroll.ScrollToAsync(0, 100_000, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			window.Content = content;
			Layout(window);
			var bottom = handler.PlatformView.ScrollableHeight;
			Assert.Equal(bottom, handler.PlatformView.VerticalOffset);
			Assert.Equal(bottom, scroll.ScrollY);

			box.HeightRequest = 3000;
			Layout(window);
			Assert.Equal(bottom, handler.PlatformView.VerticalOffset);
			Assert.Equal(bottom, scroll.ScrollY);
		});
	}

	[Fact]
	public void BeyondEndRequestOnDetachedViewer_DoesNotJumpWhenScrolledHandlerGrowsContent()
	{
		var box = new BoxView { HeightRequest = 1500 };
		var scroll = new ScrollView { Content = box };

		Host(scroll, (handler, window) =>
		{
			var content = window.Content;
			window.Content = null;
			handler.PlatformView.InvalidateMeasure();
			var request = scroll.ScrollToAsync(0, 100_000, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			var firstScrollY = double.NaN;
			scroll.Scrolled += (_, e) =>
			{
				if (double.IsNaN(firstScrollY))
				{
					firstScrollY = e.ScrollY;
					box.HeightRequest = 3000;
				}
			};
			window.Content = content;
			Layout(window);
			Assert.True(firstScrollY > 0);
			Assert.Equal(firstScrollY, handler.PlatformView.VerticalOffset);
			Assert.Equal(firstScrollY, scroll.ScrollY);
		});
	}

	[Fact]
	public void BeyondEndRequestOnDetachedViewer_DoesNotJumpWhenContentGrowsBeforeDispatcherRuns()
	{
		var box = new BoxView { HeightRequest = 1500 };
		var scroll = new ScrollView { Content = box };

		Host(scroll, (handler, window) =>
		{
			var atEnd = scroll.ScrollToAsync(0, 100_000, false);
			Layout(window);
			Assert.True(atEnd.IsCompletedSuccessfully);
			var bottom = handler.PlatformView.VerticalOffset;
			Assert.True(bottom > 0);

			var content = window.Content;
			window.Content = null;
			handler.PlatformView.InvalidateMeasure();
			var request = scroll.ScrollToAsync(0, 100_000, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			window.Content = content;
			window.UpdateLayout();
			box.HeightRequest = 3000;
			Layout(window);
			Assert.Equal(bottom, handler.PlatformView.VerticalOffset);
			Assert.Equal(bottom, scroll.ScrollY);
		});
	}

	[Fact]
	public void BeyondEndRequestOnDetachedViewer_DoesNotJumpWhenScrolledHandlerGrowsContentAfterViewportWidens()
	{
		var box = new BoxView { HeightRequest = 1500 };
		var scroll = new ScrollView { Content = box };

		Host(scroll, (handler, window) =>
		{
			var content = window.Content;
			window.Content = null;
			handler.PlatformView.InvalidateMeasure();
			var request = scroll.ScrollToAsync(0, 100_000, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			var firstScrollY = double.NaN;
			scroll.Scrolled += (_, e) =>
			{
				if (double.IsNaN(firstScrollY))
				{
					firstScrollY = e.ScrollY;
					box.HeightRequest = 3000;
				}
			};
			window.Width = 600;
			window.Content = content;
			Layout(window);
			Assert.True(firstScrollY > 0);
			Assert.Equal(firstScrollY, handler.PlatformView.VerticalOffset);
			Assert.Equal(firstScrollY, scroll.ScrollY);
		});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void BeyondEndRequestOnDetachedViewer_DoesNotJumpWhenLayoutListenerGrowsContentOnFirstClamp(bool invalidateArrangeFirst)
	{
		var box = new BoxView { HeightRequest = 1500 };
		var scroll = new ScrollView { Content = box };

		Host(scroll, (handler, window) =>
		{
			var content = window.Content;
			window.Content = null;
			handler.PlatformView.InvalidateMeasure();
			var request = scroll.ScrollToAsync(0, 100_000, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			var presenter = (System.Windows.Controls.Primitives.IScrollInfo)System.Windows.Media.VisualTreeHelper.GetParent((System.Windows.DependencyObject)handler.PlatformView.Content);
			var firstClamp = double.NaN;
			EventHandler? listener = null;
			listener = (_, _) =>
			{
				if (presenter.VerticalOffset > 0)
				{
					handler.PlatformView.LayoutUpdated -= listener;
					firstClamp = presenter.VerticalOffset;
					if (invalidateArrangeFirst)
						((System.Windows.UIElement)presenter).InvalidateArrange();
					box.HeightRequest = 3000;
				}
			};
			handler.PlatformView.LayoutUpdated += listener;
			window.Content = content;
			Layout(window);
			Assert.True(firstClamp > 0);
			Assert.Equal(firstClamp, handler.PlatformView.VerticalOffset);
			Assert.Equal(firstClamp, scroll.ScrollY);
		});
	}

	[Fact]
	public void PlatformView_PicksUpImplicitScrollViewerStyle()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var style = new System.Windows.Style(typeof(System.Windows.Controls.ScrollViewer));
			style.Setters.Add(new System.Windows.Setter(System.Windows.FrameworkElement.TagProperty, "implicit"));
			window.Resources.Add(typeof(System.Windows.Controls.ScrollViewer), style);
			Layout(window);

			Assert.Equal("implicit", handler.PlatformView.Tag);
		});
	}

	[Fact]
	public void NativeScrollAfterReattach_WinsOverEarlierTimedOutRequest()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var content = window.Content;
			window.Content = null;
			handler.PlatformView.InvalidateMeasure();
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			window.Content = content;
			handler.PlatformView.ScrollToVerticalOffset(200);
			Layout(window);
			Assert.Equal(200, handler.PlatformView.VerticalOffset);
			Assert.Equal(200, scroll.ScrollY);
		});
	}

	[Fact]
	public void NativeScrollToCurrentOffsetAfterReattach_WinsOverEarlierTimedOutRequest()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var content = window.Content;
			window.Content = null;
			handler.PlatformView.InvalidateMeasure();
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			window.Content = content;
			handler.PlatformView.ScrollToVerticalOffset(0);
			Layout(window);
			Assert.Equal(0, handler.PlatformView.VerticalOffset);
			Assert.Equal(0, scroll.ScrollY);
		});
	}

	[Fact]
	public void TimedOutRequest_ReplacesEarlierRetainedBeyondEndOffset()
	{
		var box = new BoxView { HeightRequest = 1500 };
		var scroll = new ScrollView { Content = box };

		Host(scroll, (handler, window) =>
		{
			handler.PlatformView.ScrollToVerticalOffset(100_000);
			Layout(window);

			var content = window.Content;
			window.Content = null;
			handler.PlatformView.InvalidateMeasure();
			var request = scroll.ScrollToAsync(0, 200, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			box.HeightRequest = 3000;
			window.Content = content;
			Layout(window);
			Assert.Equal(200, handler.PlatformView.VerticalOffset);
			Assert.Equal(200, scroll.ScrollY);
		});
	}

	[Fact]
	public void RequestOnLaidOutEmptyScrollView_DoesNotScrollContentAddedLater()
	{
		var scroll = new ScrollView();

		Host(scroll, (handler, window) =>
		{
			var request = scroll.ScrollToAsync(0, 500, false);
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			scroll.Content = new BoxView { HeightRequest = 1500 };
			Layout(window);
			Assert.Equal(0, handler.PlatformView.VerticalOffset);
			Assert.Equal(0, scroll.ScrollY);
		});
	}

	[Fact]
	public void SwappingVirtualView_AfterTimedOutRequestOnDetachedViewer_DoesNotMoveNewView()
	{
		var scroll = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };

		Host(scroll, (handler, window) =>
		{
			var content = window.Content;
			var request = scroll.ScrollToAsync(0, 500, false);
			window.Content = null;
			Layout(window);
			Assert.True(request.IsCompletedSuccessfully);

			var other = new ScrollView { Content = new BoxView { HeightRequest = 1500 } };
			handler.SetVirtualView(other);
			window.Content = content;
			Layout(window);
			Assert.Equal(0, handler.PlatformView.VerticalOffset);
			Assert.Equal(0, other.ScrollY);
			handler.SetVirtualView(scroll);
		});
	}

	void Host(ScrollView scroll, Action<ScrollViewHandler, WWindow> test, Action? beforeShow = null)
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);
			var root = new Grid { scroll };
			var page = new ContentPage { Content = root };
			var platformView = root.ToPlatform(context);
			var handler = Assert.IsType<ScrollViewHandler>(scroll.Handler);
			var window = new WWindow { Content = platformView, Width = 400, Height = 300, Left = -20000, Top = -20000, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
			try
			{
				beforeShow?.Invoke();
				window.Show();
				Layout(window);
				test(handler, window);
			}
			finally
			{
				window.Content = null;
				window.Close();
				Disconnect(root);
				GC.KeepAlive(page);
			}
		});
	}

	static void Disconnect(IView view)
	{
		switch (view)
		{
			case Microsoft.Maui.Controls.Layout layout:
				foreach (var child in layout.Children)
					Disconnect(child);
				break;
			case IContentView { PresentedContent: { } content }:
				Disconnect(content);
				break;
		}
		view.Handler?.DisconnectHandler();
	}

	static void Layout(WWindow window)
	{
		window.UpdateLayout();
		window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
		window.UpdateLayout();
		window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
	}
}
