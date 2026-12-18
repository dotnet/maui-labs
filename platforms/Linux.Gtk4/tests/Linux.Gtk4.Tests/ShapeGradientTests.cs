using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Shapes = Microsoft.Maui.Controls.Shapes;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class ShapeGradientTests
{
	const int Width = 160;
	const int Height = 80;

	[GtkRuntimeFact]
	public void Rectangle_GradientStrokeUsesPathBounds()
	{
		var shape = new Shapes.Rectangle
		{
			Fill = MakeLinearBrush(),
			Stroke = MakeRadialBrush(new Point(0.25, 0), Colors.Lime),
			StrokeThickness = 8,
		};

		AssertPaint(shape,
			(20, 40, 'R'), (140, 40, 'B'),
			(42, 4, 'G'), (144, 4, 'B'));
	}

	[GtkRuntimeFact]
	public void Ellipse_RadialFillUsesRelativeCenterAndRadius()
	{
		AssertPaint(new Shapes.Ellipse
		{
			Fill = MakeRadialBrush(new Point(0.25, 0.5), Colors.Red),
		}, (40, 40, 'R'), (85, 40, 'B'));
	}

	[GtkRuntimeFact]
	public void Line_StrokeGradientUsesOffsetPathBounds()
	{
		AssertPaint(new Shapes.Line
		{
			X1 = 30,
			X2 = 110,
			Y1 = 40,
			Y2 = 40,
			StrokeThickness = 8,
			Stroke = MakeLinearBrush(),
		}, (51, 40, 'R'), (90, 40, 'B'));
	}

	[GtkRuntimeFact]
	public void VerticalLine_StrokeGradientUsesStrokeBoundsAcrossItsWidth()
	{
		AssertPaint(new Shapes.Line
		{
			X1 = 80,
			X2 = 80,
			Y1 = 10,
			Y2 = 70,
			StrokeThickness = 24,
			Stroke = new LinearGradientBrush
			{
				StartPoint = new Point(0, 0),
				EndPoint = new Point(1, 0),
				GradientStops = [new(Colors.Red, 0), new(Colors.Blue, 1)],
			},
		}, (68, 40, 'R'), (91, 40, 'B'));
	}

	[GtkRuntimeFact]
	public void Ellipse_GradientFillPreservesStopAlpha()
	{
		AssertPaint(new Shapes.Ellipse
		{
			Fill = new LinearGradientBrush
			{
				StartPoint = new Point(0.25, 0),
				EndPoint = new Point(0.75, 0),
				GradientStops = [new(Colors.Red.WithAlpha(0.5f), 0), new(Colors.Blue, 1)],
			},
		}, (20, 40, 'P'));
	}

	[GtkRuntimeFact]
	public void GraphicsView_GlobalAlphaMultipliesGradientStopAlpha()
	{
		AssertPaint(new GraphicsView { Drawable = new GlobalAlphaGradientDrawable() }, (20, 40, 'Q'));
	}

	[GtkRuntimeFact]
	public void Ellipse_RadialFillWithZeroRadiusUsesTerminalStopColor()
	{
		AssertPaint(new Shapes.Ellipse
		{
			Fill = MakeRadialBrush(new Point(0.5, 0.5), Colors.Red, radius: 0),
		}, (40, 40, 'B'), (85, 40, 'B'));
	}

	static LinearGradientBrush MakeLinearBrush() => new()
	{
		StartPoint = new Point(0.25, 0),
		EndPoint = new Point(0.75, 0),
		GradientStops = [new(Colors.Red, 0), new(Colors.Blue, 1)],
	};

	static RadialGradientBrush MakeRadialBrush(Point center, Color first, float radius = 0.25f) => new()
	{
		Center = center,
		Radius = radius,
		GradientStops = [new(first, 0), new(Colors.Blue, 1)],
	};

	static void AssertPaint(VisualElement view, params (int X, int Y, char Channel)[] samples)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		using var window = Gtk.Window.New();
		view.WidthRequest = Width;
		view.HeightRequest = Height;
		view.BackgroundColor = Colors.White;
		var widget = (Gtk.Widget)view.ToPlatform(new GtkMauiContext(app.Services));
		((IView)view).Arrange(new Rect(0, 0, Width, Height));

		try
		{
			window.SetDefaultSize(Width, Height);
			window.SetChild(widget);
			window.Present();

			using var paintable = Gtk.WidgetPaintable.New(widget);
			var bounds = Graphene.Rect.Alloc();
			bounds.Init(0, 0, Width, Height);
			var timer = Stopwatch.StartNew();
			byte[]? pixels = null;
			while (timer.Elapsed < TimeSpan.FromSeconds(4))
			{
				while (GLib.MainContext.Default().Pending())
					GLib.MainContext.Default().Iteration(false);

				using var snapshot = Gtk.Snapshot.New();
				paintable.Snapshot(snapshot, Width, Height);
				var renderer = widget.GetNative()?.GetRenderer();
				var node = snapshot.ToNode();
				if (renderer != null && node != null)
				{
					using var texture = renderer.RenderTexture(node, bounds);
					pixels = new byte[Width * Height * 4];
					gdk_texture_download(texture.Handle.DangerousGetHandle(), pixels, Width * 4);
					if (samples.All(s => Matches(pixels, s.X, s.Y, s.Channel)))
						return;
				}
				Thread.Sleep(10);
			}

			Assert.Fail($"{view.GetType().Name} gradient did not paint the expected colors: " +
				string.Join("; ", samples.Select(s => $"{s.X},{s.Y} expected {s.Channel}, got " +
					(pixels == null ? "no snapshot" : Convert.ToHexString(pixels.AsSpan((s.Y * Width + s.X) * 4, 4))))));
		}
		finally
		{
			window.SetChild(null);
			view.DisconnectHandlers();
			window.Destroy();
		}
	}

	static bool Matches(byte[] pixels, int x, int y, char channel)
	{
		var bgra = pixels.AsSpan((y * Width + x) * 4, 4);
		if (channel == 'P')
			return bgra[3] > 245 && bgra[2] > 245 &&
				bgra[1] is > 115 and < 140 && bgra[0] is > 115 and < 140;
		if (channel == 'Q')
			return bgra[3] > 245 && bgra[2] > 245 &&
				bgra[1] is > 180 and < 200 && bgra[0] is > 180 and < 200;

		int dominant = channel == 'R' ? 2 : channel == 'G' ? 1 : 0;
		return bgra[3] > 245 && bgra[dominant] > 235 &&
			bgra[(dominant + 1) % 3] < 20 && bgra[(dominant + 2) % 3] < 20;
	}

	[DllImport("libgtk-4.so.1")]
	static extern void gdk_texture_download(IntPtr texture, [Out] byte[] data, nuint stride);

	sealed class GlobalAlphaGradientDrawable : IDrawable
	{
		public void Draw(ICanvas canvas, RectF dirtyRect)
		{
			canvas.Alpha = 0.5f;
			canvas.SetFillPaint(new LinearGradientPaint
			{
				StartPoint = new Point(0.25, 0),
				EndPoint = new Point(0.75, 0),
				GradientStops = [new(0, Colors.Red.WithAlpha(0.5f)), new(1, Colors.Blue)],
			}, dirtyRect);
			canvas.FillRectangle(dirtyRect);
		}
	}
}
