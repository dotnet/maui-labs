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
	public void Rectangle_PaintsLinearFillAndRadialStroke()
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

	static LinearGradientBrush MakeLinearBrush() => new()
	{
		StartPoint = new Point(0.25, 0),
		EndPoint = new Point(0.75, 0),
		GradientStops = [new(Colors.Red, 0), new(Colors.Blue, 1)],
	};

	static RadialGradientBrush MakeRadialBrush(Point center, Color first) => new()
	{
		Center = center,
		Radius = 0.25,
		GradientStops = [new(first, 0), new(Colors.Blue, 1)],
	};

	static void AssertPaint(Shapes.Shape shape, params (int X, int Y, char Channel)[] samples)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		using var window = Gtk.Window.New();
		shape.WidthRequest = Width;
		shape.HeightRequest = Height;
		shape.BackgroundColor = Colors.White;
		var widget = (Gtk.Widget)shape.ToPlatform(new GtkMauiContext(app.Services));
		((IView)shape).Arrange(new Rect(0, 0, Width, Height));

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

			Assert.Fail($"{shape.GetType().Name} gradient did not paint the expected colors: " +
				string.Join("; ", samples.Select(s => $"{s.X},{s.Y} expected {s.Channel}, got " +
					(pixels == null ? "no snapshot" : Convert.ToHexString(pixels.AsSpan((s.Y * Width + s.X) * 4, 4))))));
		}
		finally
		{
			window.SetChild(null);
			shape.DisconnectHandlers();
			window.Destroy();
		}
	}

	static bool Matches(byte[] pixels, int x, int y, char channel)
	{
		var bgra = pixels.AsSpan((y * Width + x) * 4, 4);
		int dominant = channel == 'R' ? 2 : channel == 'G' ? 1 : 0;
		return bgra[3] > 245 && bgra[dominant] > 235 &&
			bgra[(dominant + 1) % 3] < 20 && bgra[(dominant + 2) % 3] < 20;
	}

	[DllImport("libgtk-4.so.1")]
	static extern void gdk_texture_download(IntPtr texture, [Out] byte[] data, nuint stride);
}
