using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class BorderHandlerTests(ITestOutputHelper output)
{
	[GtkRuntimeFact]
	public void EmptyBorders_RespectRequestsAndConstraints_InSwatchLayout()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var swatches = Enumerable.Range(0, 6).Select(i => new Border
		{
			WidthRequest = 28,
			HeightRequest = 28,
			BackgroundColor = Colors.Red,
			Stroke = Colors.Blue,
			StrokeThickness = i == 0 ? 3 : 0,
			StrokeShape = new Ellipse(),
			Scale = i == 0 ? 1.1 : 1
		}).ToArray();
		var row = new HorizontalStackLayout { Spacing = 8 };
		foreach (var swatch in swatches)
			row.Add(swatch);
		var host = (Gtk.Widget)row.ToPlatform(context);
		try
		{
			Assert.Equal(new Size(208, 28), ((IView)row).Measure(400, 100));
			((IView)row).Arrange(new Rect(0, 0, 400, 100));
			host.Allocate(400, 100, -1, null);
			for (int i = 0; i < swatches.Length; i++)
			{
				Assert.Equal(new Rect(i * 36, 36, 28, 28), swatches[i].Frame);
				var widget = (Gtk.Widget)swatches[i].Handler!.PlatformView!;
				Assert.Equal(28, widget.GetAllocatedWidth());
				Assert.Equal(28, widget.GetAllocatedHeight());
			}

			var border = swatches[0];
			border.MinimumWidthRequest = 40;
			border.MaximumHeightRequest = 20;
			Assert.Equal(new Size(40, 20), ((IView)border).Measure(100, 100));
			border.MinimumWidthRequest = -1;
			border.MaximumWidthRequest = 20;
			Assert.Equal(new Size(20, 20), ((IView)border).Measure(100, 100));
			Assert.Equal(new Size(12, 14), ((IView)border).Measure(12, 14));
			border.WidthRequest = border.HeightRequest = -1;
			border.MaximumWidthRequest = border.MaximumHeightRequest = double.PositiveInfinity;
			border.Padding = 4;
			border.Content = new BoxView { WidthRequest = 30, HeightRequest = 18 };
			Assert.Equal(new Size(44, 32), ((IView)border).Measure(100, 100));
			border.Content.Handler?.DisconnectHandler();
			var label = new Label { Text = "A fixed-width border must measure its wrapping content at that width." };
			border.Content = label;
			border.Padding = 0;
			border.StrokeThickness = 0;
			border.WidthRequest = 80;
			var requested = ((IView)border).Measure(double.PositiveInfinity, double.PositiveInfinity);
			var singleLine = ((IView)label).Measure(double.PositiveInfinity, double.PositiveInfinity);
			Assert.Equal(80, requested.Width);
			Assert.True(requested.Height > singleLine.Height);
			border.WidthRequest = -1;
			border.MaximumWidthRequest = 80;
			Assert.Equal(requested, ((IView)border).Measure(double.PositiveInfinity, double.PositiveInfinity));
			border.WidthRequest = 200;
			Assert.Equal(requested, ((IView)border).Measure(double.PositiveInfinity, double.PositiveInfinity));
			border.MaximumWidthRequest = double.PositiveInfinity;
			Assert.Equal(requested, ((IView)border).Measure(80, double.PositiveInfinity));
			label.IsVisible = false;
			Assert.Equal(new Size(80, 0), ((IView)border).Measure(80, double.PositiveInfinity));
		}
		finally
		{
			foreach (var swatch in swatches)
			{
				swatch.Content?.Handler?.DisconnectHandler();
				swatch.Handler?.DisconnectHandler();
			}
			row.Handler?.DisconnectHandler();
			host.Dispose();
		}
	}

	[GtkRuntimeFact]
	public void EllipseBorder_PaintsRoundBackground_AndClearsZeroWidthStroke()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var border = new Border
		{
			WidthRequest = 28,
			HeightRequest = 28,
			BackgroundColor = Colors.Red,
			Stroke = Colors.Blue,
			StrokeThickness = 0,
			StrokeShape = new Ellipse()
		};
		var host = (Gtk.Widget)border.ToPlatform(context);
		using var root = Gtk.Fixed.New();
		using var background = Gtk.DrawingArea.New();
		background.SetContentWidth(300);
		background.SetContentHeight(200);
		background.SetDrawFunc((_, cr, width, height) =>
		{
			cr.SetSourceRgba(1, 1, 1, 1);
			cr.Paint();
		});
		root.Put(background, 0, 0);
		root.Put(host, 30, 30);
		using var window = Gtk.Window.New();
		window.SetChild(root);
		window.SetDefaultSize(300, 200);
		((IView)border).Measure(28, 28);
		border.Handler!.PlatformArrange(new Rect(0, 0, 28, 28));
		window.Present();
		try
		{
			AssertPaint("ellipse-no-stroke", round: true, stroked: false);
			border.StrokeThickness = 3;
			AssertPaint("ellipse-stroke", round: true, stroked: true);
			border.StrokeThickness = 0;
			AssertPaint("ellipse-cleared-stroke", round: true, stroked: false);
			border.StrokeShape = new Rectangle();
			AssertPaint("rectangle-after-ellipse", round: false, stroked: false);
			border.StrokeShape = new RoundRectangle { CornerRadius = 12 };
			AssertPaint("round-rectangle", round: true, stroked: false);
		}
		finally
		{
			window.SetChild(null);
			window.Destroy();
			root.Remove(host);
			border.Handler?.DisconnectHandler();
			host.Dispose();
		}

		void AssertPaint(string phase, bool round, bool stroked)
		{
			var timer = Stopwatch.StartNew();
			using var paintable = Gtk.WidgetPaintable.New(root);
			var bounds = Graphene.Rect.Alloc();
			bounds.Init(0, 0, 300, 200);
			byte[]? pixels = null;
			bool matches = false;
			while (timer.Elapsed < TimeSpan.FromSeconds(5))
			{
				g_main_context_iteration(IntPtr.Zero, false);
				using var snapshot = Gtk.Snapshot.New();
				paintable.Snapshot(snapshot, 300, 200);
				var node = snapshot.ToNode();
				var renderer = root.GetNative()?.GetRenderer();
				if (node == null || renderer == null)
					continue;
				using var texture = renderer.RenderTexture(node, bounds);
				if (texture.GetWidth() != 300 || texture.GetHeight() != 200)
					continue;
				pixels = new byte[300 * 200 * 4];
				gdk_texture_download(texture.Handle.DangerousGetHandle(), pixels, 1200);
				matches = IsColor(pixels, 44, 44, 255, 0, 0) &&
					IsColor(pixels, 31, 31, 255, round ? 255 : 0, round ? 255 : 0) &&
					IsColor(pixels, 44, 31, stroked ? 0 : 255, 0, stroked ? 255 : 0);
				if (matches || timer.Elapsed > TimeSpan.FromSeconds(4.5))
				{
					var artifacts = Environment.GetEnvironmentVariable("GTK_TEST_ARTIFACTS");
					if (!string.IsNullOrEmpty(artifacts))
					{
						Directory.CreateDirectory(artifacts);
						Assert.True(texture.SaveToPng(System.IO.Path.Combine(artifacts, phase + ".png")));
					}
				}
				if (matches)
					break;
				Thread.Sleep(1);
			}
			output.WriteLine($"{phase}: corner={Pixel(pixels, 31, 31)}, center={Pixel(pixels, 44, 44)}, edge={Pixel(pixels, 44, 31)}, allocation={host.GetAllocatedWidth()}x{host.GetAllocatedHeight()}");
			Assert.True(matches, $"Incorrect native Border pixels during {phase}.");
			Assert.Equal(28, host.GetAllocatedWidth());
			Assert.Equal(28, host.GetAllocatedHeight());
		}
	}

	static bool IsColor(byte[] pixels, int x, int y, int r, int g, int b)
	{
		int offset = (y * 300 + x) * 4;
		return Math.Abs(pixels[offset] - b) < 20 && Math.Abs(pixels[offset + 1] - g) < 20 &&
			Math.Abs(pixels[offset + 2] - r) < 20 && pixels[offset + 3] > 240;
	}

	static string Pixel(byte[]? pixels, int x, int y) =>
		pixels == null ? "no snapshot" : Convert.ToHexString(pixels.AsSpan((y * 300 + x) * 4, 4));

	[DllImport("libgtk-4.so.1")]
	static extern void gdk_texture_download(IntPtr texture, [Out] byte[] data, nuint stride);

	[DllImport("libglib-2.0.so.0")]
	[return: MarshalAs(UnmanagedType.Bool)]
	static extern bool g_main_context_iteration(IntPtr context, [MarshalAs(UnmanagedType.Bool)] bool mayBlock);
}
