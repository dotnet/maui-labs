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

				// A negative margin larger than the view cannot be expressed as a WPF arrange slot;
				// it must not throw (the inflated slot is clamped to zero).
				box.Margin = new Thickness(-60, 0, 0, 0);
				MeasureAndArrange(panel, 400);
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
