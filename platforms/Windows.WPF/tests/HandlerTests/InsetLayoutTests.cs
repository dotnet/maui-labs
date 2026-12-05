using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;
using Xunit.Abstractions;
using WElement = System.Windows.FrameworkElement;
using WRect = System.Windows.Rect;
using WSize = System.Windows.Size;

namespace HandlerTests;

// Regression tests for https://github.com/dotnet/maui-labs/issues/963:
// Margin, Border padding and Border stroke must be applied exactly once.
[Collection("Layout handlers")]
public class InsetLayoutTests(ITestOutputHelper output)
{
	[Fact]
	public void Margin_IsAppliedOnce_ToNativeOrigin()
	{
		Run(context =>
		{
			var label = new Label { Text = "Margin left 40", Margin = new Thickness(40, 0, 0, 0) };
			var root = new VerticalStackLayout { Children = { label } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 800);
				var native = Native(label);
				var origin = native.TranslatePoint(default, panel);
				output.WriteLine($"Frame={label.Frame}, native origin={origin}, native size={native.RenderSize}");
				Assert.InRange(label.Frame.X, 39.9, 40.1);
				Assert.InRange(origin.X, 39.9, 40.1);
				Assert.InRange(native.ActualWidth, label.Frame.Width - 0.1, label.Frame.Width + 0.1);
			});
		});
	}

	[Fact]
	public void Margin_IsAppliedOnce_ToMeasuredHeight()
	{
		Run(context =>
		{
			var reference = new Label { Text = "Row" };
			var inner = new Label { Text = "Row" };
			var stack = new HorizontalStackLayout { Margin = new Thickness(40, 10), Children = { inner } };
			var root = new VerticalStackLayout { Children = { reference, stack } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 800);
				var nativeStack = Native(stack);
				var origin = nativeStack.TranslatePoint(default, panel);
				output.WriteLine($"Reference={reference.Frame}, stack frame={stack.Frame}, native origin={origin}, native size={nativeStack.RenderSize}");
				Assert.InRange(stack.Frame.Height, reference.Frame.Height - 0.1, reference.Frame.Height + 0.1);
				Assert.InRange(origin.X, 39.9, 40.1);
				Assert.InRange(origin.Y, reference.Frame.Bottom + 9.9, reference.Frame.Bottom + 10.1);
				Assert.InRange(nativeStack.ActualHeight, reference.Frame.Height - 0.1, reference.Frame.Height + 0.1);
				Assert.InRange(panel.DesiredSize.Height, 2 * reference.Frame.Height + 19.9, 2 * reference.Frame.Height + 20.1);
			});
		});
	}

	[Fact]
	public void Margin_IsHonoredOnce_ByNativeScrollViewerHost()
	{
		Run(context =>
		{
			var content = new VerticalStackLayout { Margin = new Thickness(20), Children = { new Label { Text = "Scrolled" } } };
			var scroll = new ScrollView { Content = content };
			var root = new VerticalStackLayout { Children = { scroll } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 400);
				var nativeScroll = Native(scroll);
				var nativeContent = Native(content);
				var origin = nativeContent.TranslatePoint(default, nativeScroll);
				output.WriteLine($"Content origin in ScrollViewer={origin}, scroll size={nativeScroll.RenderSize}");
				Assert.InRange(origin.X, 19.9, 20.1);
				Assert.InRange(origin.Y, 19.9, 20.1);
			});
		});
	}

	[Fact]
	public void Border_PaddingAndStroke_AreAppliedOnce()
	{
		Run(context =>
		{
			var reference = new Label { Text = "Bordered" };
			var content = new Label { Text = "Bordered" };
			var border = new Border
			{
				Padding = new Thickness(20),
				StrokeThickness = 1,
				Stroke = Colors.Gray,
				WidthRequest = 400,
				Content = content,
			};
			var root = new VerticalStackLayout { Children = { reference, border } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 800);
				var nativeBorder = Native(border);
				var nativeContent = Native(content);
				var contentOrigin = nativeContent.TranslatePoint(default, nativeBorder);
				output.WriteLine($"Reference={reference.Frame}, border={border.Frame}, native border={nativeBorder.RenderSize}, content origin={contentOrigin}, content frame={content.Frame}");
				var expectedHeight = reference.Frame.Height + 2 * 20 + 2 * 1;
				Assert.InRange(border.Frame.Height, expectedHeight - 0.1, expectedHeight + 0.1);
				Assert.InRange(nativeBorder.ActualHeight, expectedHeight - 0.1, expectedHeight + 0.1);
				Assert.InRange(nativeBorder.ActualWidth, 399.9, 400.1);
				Assert.InRange(contentOrigin.X, 20.9, 21.1);
				Assert.InRange(contentOrigin.Y, 20.9, 21.1);
			});
		});
	}

	[Fact]
	public void Border_Chip_SizeMatchesContentPlusInsets()
	{
		Run(context =>
		{
			var reference = new Label { Text = "chip", FontSize = 12 };
			var border = new Border
			{
				Padding = new Thickness(10, 2),
				StrokeThickness = 1,
				Stroke = Colors.Gray,
				StrokeShape = new RoundRectangle { CornerRadius = 12 },
				HorizontalOptions = LayoutOptions.Start,
				Content = new Label { Text = "chip", FontSize = 12 },
			};
			var root = new VerticalStackLayout { Children = { reference, border } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 800);
				output.WriteLine($"Reference={reference.DesiredSize}, chip={border.Frame}");
				Assert.InRange(border.Frame.Width, reference.DesiredSize.Width + 22 - 0.1, reference.DesiredSize.Width + 22 + 0.1);
				Assert.InRange(border.Frame.Height, reference.DesiredSize.Height + 6 - 0.1, reference.DesiredSize.Height + 6 + 0.1);
			});
		});
	}

	[Fact]
	public void Margin_NegativeAndChanged_ArePositionedOnce()
	{
		Run(context =>
		{
			var box = new BoxView { WidthRequest = 40, HeightRequest = 10, HorizontalOptions = LayoutOptions.Start, Margin = new Thickness(-20, 0, 0, 0) };
			var root = new VerticalStackLayout { Padding = new Thickness(50, 0), Children = { box } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 400);
				var native = Native(box);
				var origin = native.TranslatePoint(default, panel);
				output.WriteLine($"Negative margin: frame={box.Frame}, native origin={origin}, size={native.RenderSize}");
				Assert.InRange(origin.X, 29.9, 30.1);
				Assert.InRange(native.ActualWidth, 39.9, 40.1);

				box.Margin = new Thickness(15, 5, 0, 0);
				MeasureAndArrange(panel, 400);
				origin = native.TranslatePoint(default, panel);
				output.WriteLine($"Changed margin: frame={box.Frame}, native origin={origin}");
				Assert.InRange(origin.X, 64.9, 65.1);
				Assert.InRange(origin.Y, 4.9, 5.1);

				// A negative margin larger than the view keeps the view's size and shifts it.
				box.Margin = new Thickness(-60, 0, 0, 0);
				MeasureAndArrange(panel, 400);
				origin = native.TranslatePoint(default, panel);
				output.WriteLine($"Large negative margin: frame={box.Frame}, native origin={origin}, width={native.ActualWidth}");
				Assert.InRange(origin.X, -10.1, -9.9);
				Assert.InRange(native.ActualWidth, 39.9, 40.1);
			});
		});
	}

	[Fact]
	public void Border_ContentIsClippedInsideStroke_AndStrokeIsBehindContent()
	{
		Run(context =>
		{
			var content = new BoxView { Color = Colors.Orange };
			var border = new Border
			{
				Padding = new Thickness(0),
				StrokeThickness = 4,
				Stroke = Colors.Blue,
				StrokeDashArray = new DoubleCollection { 4, 2 },
				StrokeShape = new RoundRectangle { CornerRadius = 10 },
				WidthRequest = 200,
				HeightRequest = 100,
				HorizontalOptions = LayoutOptions.Start,
				Content = content,
			};
			var root = new VerticalStackLayout { Children = { border } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 400);
				var nativeBorder = Assert.IsAssignableFrom<System.Windows.Controls.Border>(Native(border));
				var host = Assert.IsAssignableFrom<System.Windows.UIElement>(nativeBorder.Child);
				Assert.Null(nativeBorder.Clip);
				var clip = Assert.IsAssignableFrom<System.Windows.Media.Geometry>(host.Clip);
				output.WriteLine($"Content clip bounds={clip.Bounds}, content origin={Native(content).TranslatePoint(default, nativeBorder)}");
				Assert.InRange(clip.Bounds.X, 3.9, 4.1);
				Assert.InRange(clip.Bounds.Y, 3.9, 4.1);
				Assert.InRange(clip.Bounds.Width, 191.9, 192.1);
				Assert.InRange(clip.Bounds.Height, 91.9, 92.1);
				// Inner corner follows the stroke's inner edge (radius 10 - 2 = 8): the corner
				// point just inside the stroke is outside the clip, the center is inside.
				Assert.False(clip.FillContains(new System.Windows.Point(4.5, 4.5)));
				Assert.True(clip.FillContains(new System.Windows.Point(100, 50)));
			});
		});
	}

	[Fact]
	public void Border_EllipseWithArcs_ProducesSingleClosedContour()
	{
		Run(context =>
		{
			var border = new Border
			{
				StrokeThickness = 2,
				Stroke = Colors.Blue,
				StrokeShape = new Ellipse(),
				WidthRequest = 100,
				HeightRequest = 60,
				HorizontalOptions = LayoutOptions.Start,
				Content = new Label { Text = "E" },
			};
			var root = new VerticalStackLayout { Children = { border } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 400);
				var nativeBorder = Assert.IsAssignableFrom<System.Windows.Controls.Border>(Native(border));
				var clip = Assert.IsAssignableFrom<System.Windows.Media.Geometry>(((System.Windows.UIElement)nativeBorder.Child).Clip);
				output.WriteLine($"Ellipse clip bounds={clip.Bounds}");
				Assert.InRange(clip.Bounds.Width, 95, 96.5);
				Assert.InRange(clip.Bounds.Height, 55, 56.5);
				Assert.True(clip.FillContains(new System.Windows.Point(50, 30)));
				Assert.False(clip.FillContains(new System.Windows.Point(4, 4)));
			});
		});
	}

	[Fact]
	public void Border_OpenLineShape_DoesNotHideContent_AndBackgroundColorChangeRedraws()
	{
		Run(context =>
		{
			var border = new Border
			{
				StrokeThickness = 2,
				Stroke = Colors.Blue,
				StrokeShape = new Line(0, 0, 100, 60),
				WidthRequest = 100,
				HeightRequest = 60,
				HorizontalOptions = LayoutOptions.Start,
				Content = new Label { Text = "L" },
			};
			var filled = new Border { BackgroundColor = Colors.Red, WidthRequest = 100, HeightRequest = 40, HorizontalOptions = LayoutOptions.Start };
			var root = new VerticalStackLayout { Children = { border, filled } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 400);
				var nativeBorder = Assert.IsAssignableFrom<System.Windows.Controls.Border>(Native(border));
				Assert.Null(((System.Windows.UIElement)nativeBorder.Child).Clip);

				var nativeFilled = Native(filled);
				var before = RenderedFill(nativeFilled);
				filled.BackgroundColor = Colors.Green;
				nativeFilled.UpdateLayout();
				var after = RenderedFill(nativeFilled);
				output.WriteLine($"Fill before={before}, after={after}");
				Assert.Equal(System.Windows.Media.Colors.Red.ToString(), before);
				Assert.Equal(System.Windows.Media.Colors.Green.ToString(), after);
			});
		});
	}

	[Fact]
	public void Border_ArcAfterClosedContour_StartsNewFigureOnTheArc()
	{
		Run(context =>
		{
			var border = new Border
			{
				StrokeThickness = 0,
				StrokeShape = new ClosedSquareThenArcShape(),
				WidthRequest = 100,
				HeightRequest = 40,
				HorizontalOptions = LayoutOptions.Start,
				Content = new BoxView { Color = Colors.Red },
			};
			var root = new VerticalStackLayout { Children = { border } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 400);
				var nativeBorder = Assert.IsAssignableFrom<System.Windows.Controls.Border>(Native(border));
				var clip = Assert.IsType<System.Windows.Media.PathGeometry>(((WElement)nativeBorder.Child).Clip);
				output.WriteLine(string.Join(" | ", clip.Figures.Select(f => $"start={f.StartPoint} segs={f.Segments.Count} closed={f.IsClosed}")));

				Assert.Equal(2, clip.Figures.Count);
				// The arc spans x 60..100; a connector from the square's start (0,0) would put
				// the second figure's start outside that range.
				Assert.InRange(clip.Figures[1].StartPoint.X, 59.5, 100.5);
				Assert.False(clip.FillContains(new System.Windows.Point(50, 2)));
			});
		});
	}

	[Fact]
	public void Margin_NegativeInNestedStack_KeepsSiblingOverlap()
	{
		Run(context =>
		{
			var reference = new Label { Text = "Reference" };
			var label = new Label { Text = "Overlapped", Margin = new Thickness(0, 0, 0, -15) };
			var sibling = new Label { Text = "Sibling" };
			var inner = new VerticalStackLayout { Children = { label } };
			var root = new VerticalStackLayout { Children = { reference, inner, sibling } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 800);
				var labelHeight = Native(label).ActualHeight;
				var siblingY = Native(sibling).TranslatePoint(default, panel).Y;
				var expected = reference.Frame.Height + labelHeight - 15;
				output.WriteLine($"label height={labelHeight}, inner={inner.Frame}, sibling Y={siblingY} (expected {expected})");
				Assert.InRange(siblingY, expected - 0.1, expected + 0.1);
			});
		});
	}

	[Theory(Skip = "Requires #968's ContentPanel remeasure; un-skip when #969 is rebased on merged #968.")]
	[InlineData(false)]
	[InlineData(true)]
	public void Margin_NegativeInContentView_KeepsMauiMeasurement(bool useBorder)
	{
		Run(context =>
		{
			var first = new Label { Text = "Wrapping words that need more than the hundred units", LineBreakMode = LineBreakMode.WordWrap };
			var next = new Label { Text = "Next" };
			var stack = new VerticalStackLayout { Margin = new Thickness(0, 0, -30, 0), Children = { first, next } };
			View contentView = useBorder
				? new Border { StrokeThickness = 0, WidthRequest = 100, HorizontalOptions = LayoutOptions.Start, Content = stack }
				: new ContentView { WidthRequest = 100, HorizontalOptions = LayoutOptions.Start, Content = stack };
			var root = new VerticalStackLayout { Children = { contentView } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 800);
				var nextBottom = Native(next).TranslatePoint(new System.Windows.Point(0, Native(next).ActualHeight), Native(contentView));
				output.WriteLine($"stack={stack.Frame}, first={first.Frame}, next={next.Frame}, contentView={contentView.Frame}, next bottom in view={nextBottom}");
				Assert.InRange(stack.Frame.Width, 129.9, 130.1);
				Assert.InRange(nextBottom.Y, 0, contentView.Frame.Height + 0.1);
			});
		});
	}

	[Fact]
	public void Margin_NegativeLargerThanIntrinsicContent_DoesNotInflateMeasure()
	{
		Run(context =>
		{
			var reference = new Label { Text = "Intrinsic", HorizontalOptions = LayoutOptions.Start };
			var label = new Label { Text = "Intrinsic", HorizontalOptions = LayoutOptions.Start, Margin = new Thickness(-200, 0, 0, 0) };
			var wide = new Label { Text = "A much wider label that exceeds fifty", LineBreakMode = LineBreakMode.NoWrap, Margin = new Thickness(-60, 0, 0, 0) };
			var root = new VerticalStackLayout { Children = { reference, label, wide } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 800);
				var expected = reference.Handler!.GetDesiredSize(800, double.PositiveInfinity);
				var actual = label.Handler!.GetDesiredSize(800, double.PositiveInfinity);
				var constrained = wide.Handler!.GetDesiredSize(50, double.PositiveInfinity);
				MeasureAndArrange(panel, 800);
				var nativeReference = Native(reference);
				var nativeLabel = Native(label);
				var origin = nativeLabel.TranslatePoint(default, panel);
				output.WriteLine($"Reference={expected}, negative margin={actual}, constrained to 50={constrained}; arranged width={nativeLabel.ActualWidth} (reference {nativeReference.ActualWidth}), origin={origin}");
				Assert.InRange(actual.Width, expected.Width - 0.1, expected.Width + 0.1);
				Assert.InRange(actual.Height, expected.Height - 0.1, expected.Height + 0.1);
				Assert.InRange(constrained.Width, 0, 50.1);

				// The arranged element keeps its own size and is shifted by the negative margin.
				Assert.InRange(nativeLabel.ActualWidth, nativeReference.ActualWidth - 0.1, nativeReference.ActualWidth + 0.1);
				Assert.InRange(origin.X, -200.1, -199.9);
			});
		});
	}

	[Fact]
	public void Margin_ReusedHandler_FollowsNewHostAfterReparenting()
	{
		Run(context =>
		{
			var reference = new Label { Text = "Intrinsic", HorizontalOptions = LayoutOptions.Start };
			var label = new Label { Text = "Intrinsic", HorizontalOptions = LayoutOptions.Start, Margin = new Thickness(-200, 0, 0, 0) };
			var handler = label.ToHandler(context);
			Assert.Equal(-200, Native(label).Margin.Left);

			var root = new VerticalStackLayout { Children = { reference, label } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 800);
				Assert.Same(handler, label.Handler);
				Assert.Equal(0, Native(label).Margin.Left);
				var expected = reference.Handler!.GetDesiredSize(800, double.PositiveInfinity);
				var actual = label.Handler!.GetDesiredSize(800, double.PositiveInfinity);
				Assert.InRange(actual.Width, expected.Width - 0.1, expected.Width + 0.1);

				root.Remove(label);
				var scroll = new ScrollView { Content = label };
				Assert.Same(handler, label.Handler);
				Assert.Equal(-200, Native(label).Margin.Left);
				GC.KeepAlive(scroll);
			});
		});
	}

	[Fact]
	public void Margin_QueuedWorkerThreadUpdate_DoesNotUndoNewerReparent()
	{
		Run(context =>
		{
			var label = new Label { Text = "Intrinsic", HorizontalOptions = LayoutOptions.Start };
			label.ToHandler(context);
			Task.Run(() => label.Margin = new Thickness(-200, 0, 0, 0)).Wait();

			var root = new VerticalStackLayout { Children = { label } };
			WithNativeLayout(root, context, panel =>
			{
				Assert.Equal(0, Native(label).Margin.Left);
				System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
				Assert.Equal(0, Native(label).Margin.Left);
			});
		});
	}

	[Fact]
	public void Margin_MappedBeforeParentHandler_FollowsParentHandlerOnceConnected()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>()
				.ConfigureMauiHandlers(handlers => handlers.AddHandler<NativeHostView, NativeHostViewHandler>())
				.Build();
			var context = new WPFMauiContext(app.Services);

			var label = new Label { Text = "Intrinsic", Margin = new Thickness(-20, 0, 0, 0) };
			label.ToHandler(context);
			var host = new NativeHostView { Content = label };
			// No host handler yet: the ContentView type guess frames the label, so the native margin is clamped.
			Assert.Equal(0, Native(label).Margin.Left);

			host.ToHandler(context);
			// The real host handler places the label natively, so the label keeps its signed margin.
			Assert.Equal(-20, Native(label).Margin.Left);
		});
	}

	[Fact]
	public void Margin_ParentHandlerReplaced_FollowsNewParentHandler()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);

			var label = new Label { Text = "Intrinsic", Margin = new Thickness(-20, 0, 0, 0) };
			var host = new NativeHostView { Content = label };
			var framing = new Microsoft.Maui.Handlers.WPF.ContentViewHandler();
			framing.SetMauiContext(context);
			host.Handler = framing;
			Assert.Equal(0, Native(label).Margin.Left);

			var nativeHost = new NativeHostViewHandler();
			nativeHost.SetMauiContext(context);
			host.Handler = nativeHost;
			// A handler that hosts the label natively replaced the framing ContentViewHandler.
			Assert.Equal(-20, Native(label).Margin.Left);
		});
	}

	[Fact]
	public void Margin_DetachedFromHandlerlessParent_IsNotRetainedByOldParent()
	{
		Run(context =>
		{
			var parent = new ContentView();
			var weak = AttachAndDetach(parent, context);
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			Assert.False(weak.TryGetTarget(out _));
			GC.KeepAlive(parent);
		});

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		static WeakReference<Label> AttachAndDetach(ContentView parent, IMauiContext context)
		{
			var label = new Label { Text = "Intrinsic", Margin = new Thickness(-20, 0, 0, 0) };
			label.ToHandler(context);
			parent.Content = label;
			parent.Content = null;
			return new WeakReference<Label>(label);
		}
	}

	[Fact]
	public void Margin_TrackedChild_DoesNotRetainParent()
	{
		Run(context =>
		{
			var label = new Label { Text = "Intrinsic", Margin = new Thickness(-20, 0, 0, 0) };
			label.ToHandler(context);
			var weakParent = Attach(label);
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			Assert.False(weakParent.TryGetTarget(out _));
			GC.KeepAlive(label);
		});

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		static WeakReference<ContentView> Attach(Label label) => new(new ContentView { Content = label });
	}

	[Fact]
	public void Margin_WorkerTrackingRacingReparent_FollowsNewParent()
	{
		WpfApplicationHost.Run(_ =>
		{
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var context = new WPFMauiContext(app.Services);

			var label = new Label { Text = "Intrinsic", Margin = new Thickness(-20, 0, 0, 0) };
			label.ToHandler(context);
			var oldParent = new ContentView { Content = label };
			var newParent = new NativeHostView();

			var table = typeof(Microsoft.Maui.Controls.Hosting.WPF.AppHostBuilderExtensions)
				.GetField("s_marginParentTracking", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
				.GetValue(null)!;
			object?[] args = [label, null];
			Assert.True((bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, args)!);
			var tracking = args[1]!;

			// Hold the tracking lock so a worker-thread margin update blocks inside tracking while the UI
			// thread reparents the label (Monitor is reentrant, so the UI thread's own tracking proceeds).
			Thread? worker = null;
			Task update;
			lock (tracking)
			{
				update = Task.Run(() =>
				{
					worker = Thread.CurrentThread;
					label.Handler!.UpdateValue(nameof(IView.Margin));
				});
				var timeout = System.Diagnostics.Stopwatch.StartNew();
				while ((worker is null || (worker.ThreadState & ThreadState.WaitSleepJoin) == 0) && timeout.Elapsed < TimeSpan.FromSeconds(10))
					Thread.Sleep(5);
				Assert.NotNull(worker);
				oldParent.Content = null;
				newParent.Content = label;
			}
			Assert.True(update.Wait(TimeSpan.FromSeconds(10)));
			System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

			var nativeHost = new NativeHostViewHandler();
			nativeHost.SetMauiContext(context);
			newParent.Handler = nativeHost;
			// The worker must not have re-subscribed the old parent in place of the new one.
			Assert.Equal(-20, Native(label).Margin.Left);
		});
	}

	sealed class NativeHostView : ContentView;

	sealed class NativeHostViewHandler() : Microsoft.Maui.Handlers.WPFViewHandler<NativeHostView, System.Windows.Controls.ContentControl>(Microsoft.Maui.Handlers.ViewHandler.ViewMapper)
	{
		protected override System.Windows.Controls.ContentControl CreatePlatformView() => new();
	}

	[Fact]
	public void Border_StrokeMiterLimit_IsNormalizedForWpfPen()
	{
		Run(context =>
		{
			Border Make(double miter) => new()
			{
				StrokeThickness = 2,
				Stroke = Colors.Blue,
				StrokeMiterLimit = miter,
				WidthRequest = 50,
				HeightRequest = 20,
				HorizontalOptions = LayoutOptions.Start,
			};
			var small = Make(0.5);
			var nan = Make(double.NaN);
			var infinite = Make(double.PositiveInfinity);
			var root = new VerticalStackLayout { Children = { small, nan, infinite } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 400);
				var limits = new[] { small, nan, infinite }.Select(b => RenderedPen(Native(b))?.MiterLimit).ToArray();
				output.WriteLine($"Miter limits: {string.Join(", ", limits)}");
				Assert.Equal(new double?[] { 1, 10, 10 }, limits);
			});
		});
	}

	[Fact]
	public void Border_RoundRectangleClip_FollowsShapeAspect()
	{
		Run(context =>
		{
			// A shape that has its own size keeps it under Aspect=None instead of filling the border.
			var shape = new RoundRectangle { CornerRadius = 12, Aspect = Stretch.None, Frame = new Rect(0, 0, 100, 50) };
			var border = new Border
			{
				StrokeThickness = 10,
				Stroke = Colors.Blue,
				BackgroundColor = Colors.Red,
				StrokeShape = shape,
				WidthRequest = 200,
				HeightRequest = 100,
				HorizontalOptions = LayoutOptions.Start,
				Content = new BoxView { Color = Colors.Orange },
			};
			var root = new VerticalStackLayout { Children = { border } };
			WithNativeLayout(root, context, panel =>
			{
				MeasureAndArrange(panel, 400);
				var nativeBorder = Assert.IsAssignableFrom<System.Windows.Controls.Border>(Native(border));
				var clip = Assert.IsAssignableFrom<System.Windows.Media.Geometry>(((System.Windows.UIElement)nativeBorder.Child).Clip);
				var shapeGeometry = RenderedFillGeometry(nativeBorder);
				output.WriteLine($"Shape size={shape.Width}x{shape.Height}, shape bounds={shapeGeometry?.Bounds}, clip bounds={clip.Bounds}");
				Assert.NotNull(shapeGeometry);
				var outer = shapeGeometry!.Bounds;
				Assert.InRange(outer.Width, 99.5, 100.5);

				// The clip is the shape's inside edge of the stroke: the path bounds deflated by half the stroke.
				Assert.InRange(clip.Bounds.X, outer.X + 5 - 0.5, outer.X + 5 + 0.5);
				Assert.InRange(clip.Bounds.Y, outer.Y + 5 - 0.5, outer.Y + 5 + 0.5);
				Assert.InRange(clip.Bounds.Width, outer.Width - 10 - 0.5, outer.Width - 10 + 0.5);
				Assert.InRange(clip.Bounds.Height, outer.Height - 10 - 0.5, outer.Height - 10 + 0.5);
				Assert.True(clip.FillContains(new System.Windows.Point(outer.X + outer.Width / 2, outer.Y + outer.Height / 2)));
				Assert.False(clip.FillContains(new System.Windows.Point(outer.Right - 2, outer.Y + outer.Height / 2)), "Content must not cover the right stroke.");
				Assert.False(clip.FillContains(new System.Windows.Point(outer.X + outer.Width / 2, outer.Bottom - 2)), "Content must not cover the bottom stroke.");
			});
		});
	}

	static System.Windows.Media.Pen? RenderedPen(WElement element)
		=> Drawings(System.Windows.Media.VisualTreeHelper.GetDrawing(element)).Select(g => g.Pen).FirstOrDefault(p => p != null);

	static System.Windows.Media.Geometry? RenderedFillGeometry(WElement element)
		=> Drawings(System.Windows.Media.VisualTreeHelper.GetDrawing(element)).FirstOrDefault(g => g.Brush != null)?.Geometry;

	static IEnumerable<System.Windows.Media.GeometryDrawing> Drawings(System.Windows.Media.Drawing? drawing)
	{
		if (drawing is System.Windows.Media.GeometryDrawing geometry)
			yield return geometry;
		else if (drawing is System.Windows.Media.DrawingGroup group)
			foreach (var child in group.Children)
				foreach (var nested in Drawings(child))
					yield return nested;
	}

	sealed class ClosedSquareThenArcShape : IShape
	{
		public PathF PathForBounds(Rect bounds)
		{
			var path = new PathF();
			path.MoveTo(0, 0).LineTo(40, 0).LineTo(40, 40).LineTo(0, 40).Close();
			path.AddArc(60, 0, 100, 40, 0, 360, true);
			return path;
		}
	}

	static string? RenderedFill(WElement element)
	{
		static string? Find(System.Windows.Media.Drawing? drawing) => drawing switch
		{
			System.Windows.Media.GeometryDrawing g when g.Brush is System.Windows.Media.SolidColorBrush b => b.Color.ToString(),
			System.Windows.Media.DrawingGroup group => group.Children.Select(Find).FirstOrDefault(c => c != null),
			_ => null,
		};
		return Find(System.Windows.Media.VisualTreeHelper.GetDrawing(element));
	}
	static WElement Native(IView view) => Assert.IsAssignableFrom<WElement>(view.Handler!.PlatformView);

	static void MeasureAndArrange(LayoutPanel panel, double width)
	{
		panel.Measure(new WSize(width, double.PositiveInfinity));
		panel.Arrange(new WRect(0, 0, width, panel.DesiredSize.Height));
	}

	static void WithNativeLayout(Layout layout, IMauiContext context, Action<LayoutPanel> test)
	{
		var page = new ContentPage { Content = layout };
		try
		{
			test(Assert.IsType<LayoutPanel>(layout.ToPlatform(context)));
		}
		finally
		{
			Disconnect(layout);
			GC.KeepAlive(page);
		}
	}

	static void Disconnect(IView view)
	{
		if (view is Layout layout)
			foreach (var child in layout.Children)
				Disconnect(child);
		if (view is IContentView { PresentedContent: IView content })
			Disconnect(content);
		view.Handler?.DisconnectHandler();
	}

	static void Run(Action<IMauiContext> test) => WpfApplicationHost.Run(_ =>
	{
		DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
		using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
		test(new WPFMauiContext(app.Services));
	});
}
