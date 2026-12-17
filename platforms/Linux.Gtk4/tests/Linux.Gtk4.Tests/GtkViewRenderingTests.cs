using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class GtkViewRenderingTests(ITestOutputHelper output)
{
	[GtkRuntimeFact]
	public void ScrollView_WithoutVerticalScrolling_ReportsContentHeight()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var content = new BoxView { Color = Colors.Red, WidthRequest = 600, HeightRequest = 120 };
		var scrollView = new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = content };
		scrollView.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			Assert.Equal(120, scrollView.Handler!.GetDesiredSize(400, 1000).Height, 1);
			Assert.Equal(90, scrollView.Handler.GetDesiredSize(400, 90).Height, 1);

			scrollView.Orientation = ScrollOrientation.Neither;
			Assert.Equal(120, scrollView.Handler.GetDesiredSize(400, 1000).Height, 1);

			// A vertical ScrollView still reports a small height so it doesn't inflate its parent.
			scrollView.Orientation = ScrollOrientation.Vertical;
			Assert.Equal(50, scrollView.Handler.GetDesiredSize(400, 1000).Height, 1);
		}
		finally
		{
			scrollView.Handler?.DisconnectHandler();
			content.Handler?.DisconnectHandler();
		}
	}

	[GtkRuntimeFact]
	public void BoxView_WithoutColor_ShowsBackgroundBrush()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var boxView = new BoxView
		{
			Background = new SolidColorBrush(Colors.Red),
			WidthRequest = 100,
			HeightRequest = 80,
		};
		var widget = (Gtk.Widget)boxView.ToPlatform(new GtkMauiContext(app.Services));
		using var root = Gtk.Fixed.New();
		using var background = Gtk.DrawingArea.New();
		background.SetContentWidth(200);
		background.SetContentHeight(150);
		background.SetDrawFunc((area, cr, width, height) =>
		{
			cr.SetSourceRgba(1, 1, 1, 1);
			cr.Rectangle(0, 0, width, height);
			cr.Fill();
		});
		root.Put(background, 0, 0);
		root.Put(widget, 50, 40);
		using var window = Gtk.Window.New();
		window.SetChild(root);
		window.SetDefaultSize(200, 150);
		((IView)boxView).Measure(100, 80);
		boxView.Handler!.PlatformArrange(new Rect(0, 0, 100, 80));
		window.Present();

		try
		{
			AssertCenterPixel("background-brush", IsRed);
			boxView.Color = Colors.Blue;
			AssertCenterPixel("color", IsBlue);
			boxView.Color = null;
			AssertCenterPixel("background-brush-after-clearing-color", IsRed);
		}
		finally
		{
			window.SetChild(null);
			window.Destroy();
			boxView.Handler?.DisconnectHandler();
			root.Remove(widget);
			widget.Dispose();
		}

		void AssertCenterPixel(string phase, Func<byte[], int, int, int, bool> expected)
		{
			const int width = 200, height = 150, x = 100, y = 80;
			var timer = Stopwatch.StartNew();
			using var paintable = Gtk.WidgetPaintable.New(root);
			var bounds = Graphene.Rect.Alloc();
			bounds.Init(0, 0, width, height);
			byte[]? pixels = null;
			var matches = false;
			while (!matches && timer.Elapsed < TimeSpan.FromSeconds(5))
			{
				g_main_context_iteration(IntPtr.Zero, false);
				using var snapshot = Gtk.Snapshot.New();
				paintable.Snapshot(snapshot, width, height);
				var node = snapshot.ToNode();
				var renderer = root.GetNative()?.GetRenderer();
				if (node != null && renderer != null)
				{
					using var texture = renderer.RenderTexture(node, bounds);
					if (texture.GetWidth() == width && texture.GetHeight() == height)
					{
						pixels = new byte[width * height * 4];
						gdk_texture_download(texture.Handle.DangerousGetHandle(), pixels, (nuint)(width * 4));
						matches = expected(pixels, width, x, y);
						if (matches || timer.Elapsed > TimeSpan.FromSeconds(4.5))
							SaveArtifact(texture, $"boxview-{phase}.png");
					}
				}
				Thread.Sleep(1);
			}

			var pixel = pixels == null ? "no snapshot" : Convert.ToHexString(pixels.AsSpan((y * width + x) * 4, 4));
			output.WriteLine($"{phase}: center={pixel}");
			Assert.True(matches, $"BoxView did not paint the expected color during {phase}; center={pixel}.");
		}
	}

	[GtkRuntimeFact]
	public void LetterSpacingAndBorderWidth_ParseInCultureWithCommaDecimalsAndUnicodeMinus()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var culture = (CultureInfo)CultureInfo.GetCultureInfo("sv-SE").Clone();
		culture.NumberFormat.NumberDecimalSeparator = ",";
		culture.NumberFormat.NegativeSign = "\u2212";
		var previous = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = culture;
		var label = new Label { Text = "Label", CharacterSpacing = -0.5 };
		var button = new Button { Text = "Button", CharacterSpacing = 1.5, BorderWidth = 2.5 };
		var imageButton = new ImageButton { BorderColor = Colors.Red, BorderWidth = 1.5 };
		try
		{
			label.ToPlatform(context);
			button.ToPlatform(context);
			imageButton.ToPlatform(context);

			// GTK drops declarations it can't parse, so the serialized provider shows what GTK accepted.
			var labelCss = ParsedCss(label.Handler!);
			var buttonCss = ParsedCss(button.Handler!);
			var imageButtonCss = ParsedCss(imageButton.Handler!);
			output.WriteLine($"Label:\n{labelCss}\nButton:\n{buttonCss}\nImageButton:\n{imageButtonCss}");
			Assert.Contains("letter-spacing: -0.5px", labelCss);
			Assert.Contains("letter-spacing: 1.5px", buttonCss);
			Assert.Contains("border-top-width: 2.5px", buttonCss);
			Assert.Contains("border-top-width: 1.5px", imageButtonCss);
		}
		finally
		{
			CultureInfo.CurrentCulture = previous;
			label.Handler?.DisconnectHandler();
			button.Handler?.DisconnectHandler();
			imageButton.Handler?.DisconnectHandler();
		}
	}

	[GtkRuntimeFact]
	public void Button_DefaultPadding_MatchesPlainGtkButton_AndExplicitPaddingReplacesIt()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var plain = Gtk.Button.NewWithLabel("Click me");
		var button = new Button { Text = "Click me" };
		var padded = new Button { Text = "Click me", Padding = new Thickness(20, 10, 30, 12) };
		try
		{
			var buttonWidget = (Gtk.Button)button.ToPlatform(context);
			var paddedWidget = (Gtk.Button)padded.ToPlatform(context);

			// What a plain GTK button gets from the theme: label size plus border and padding.
			// MAUI's default 14px font makes the label slightly larger, so the vertical
			// inset can differ by a pixel while the button height (theme min-height) matches.
			var plainInsets = Insets(plain);
			var insets = Insets(buttonWidget);
			output.WriteLine($"plain insets={plainInsets} maui insets={insets} Padding=({button.Padding.Left},{button.Padding.Top})");
			Assert.True(plainInsets.Horizontal > 0 && plainInsets.Vertical > 0);
			Assert.Equal(plainInsets.Horizontal, insets.Horizontal);
			Assert.Equal(NaturalSize(plain).Height, NaturalSize(buttonWidget).Height);
			var measured = ((IView)button).Measure(double.PositiveInfinity, double.PositiveInfinity);
			Assert.Equal(NaturalSize(buttonWidget).Width, measured.Width, 1);
			Assert.Equal(NaturalSize(buttonWidget).Height, measured.Height, 1);

			// An explicit Padding replaces the theme padding, and Measure includes it.
			padded.Padding = new Thickness(0);
			var zero = NaturalSize(paddedWidget);
			padded.Padding = new Thickness(20, 10, 30, 12);
			var explicitSize = NaturalSize(paddedWidget);
			output.WriteLine($"zero={zero} explicit={explicitSize}");
			Assert.Equal(zero.Width + 50, explicitSize.Width);
			Assert.Equal(zero.Height + 22, explicitSize.Height);
			Assert.True(zero.Width < NaturalSize(buttonWidget).Width);
			var paddedSize = ((IView)padded).Measure(double.PositiveInfinity, double.PositiveInfinity);
			Assert.Equal(explicitSize.Width, paddedSize.Width, 1);
			Assert.Equal(explicitSize.Height, paddedSize.Height, 1);
		}
		finally
		{
			button.Handler?.DisconnectHandler();
			padded.Handler?.DisconnectHandler();
		}
	}

	static (int Width, int Height) NaturalSize(Gtk.Widget widget)
	{
		widget.Measure(Gtk.Orientation.Horizontal, -1, out _, out var width, out _, out _);
		widget.Measure(Gtk.Orientation.Vertical, -1, out _, out var height, out _, out _);
		return (width, height);
	}

	// Space the button adds around its label (border + padding), from the natural sizes.
	static (int Horizontal, int Vertical) Insets(Gtk.Button button)
	{
		var size = NaturalSize(button);
		var label = NaturalSize(button.GetChild()!);
		return (size.Width - label.Width, size.Height - label.Height);
	}

	static void SaveArtifact(Gdk.Texture texture, string fileName)
	{
		var artifacts = Environment.GetEnvironmentVariable("GTK_TEST_ARTIFACTS");
		if (string.IsNullOrEmpty(artifacts))
			return;
		Directory.CreateDirectory(artifacts);
		Assert.True(texture.SaveToPng(Path.Combine(artifacts, fileName)));
	}

	static string ParsedCss(IElementHandler handler)
	{
		FieldInfo? field = null;
		for (var type = handler.GetType(); type != null && field == null; type = type.BaseType)
			field = type.GetField("_cssProviders", BindingFlags.Instance | BindingFlags.NonPublic);
		var providers = (IDictionary)field!.GetValue(handler)!;
		var css = new List<string>();
		foreach (var style in providers.Values)
		{
			var provider = (Gtk.CssProvider)style!.GetType().GetField("Item2")!.GetValue(style)!;
			var serialized = gtk_css_provider_to_string(provider.Handle.DangerousGetHandle());
			try
			{
				css.Add(Marshal.PtrToStringUTF8(serialized) ?? string.Empty);
			}
			finally
			{
				g_free(serialized);
			}
		}
		return string.Join("\n", css);
	}

	[DllImport("libgtk-4.so.1")]
	static extern IntPtr gtk_css_provider_to_string(IntPtr provider);

	[DllImport("libglib-2.0.so.0")]
	static extern void g_free(IntPtr memory);

	// GDK downloads textures as BGRA on little-endian machines.
	static bool IsRed(byte[] pixels, int width, int x, int y)
	{
		int offset = (y * width + x) * 4;
		return pixels[offset + 2] > 240 && pixels[offset + 1] < 15 && pixels[offset] < 15 && pixels[offset + 3] > 240;
	}

	static bool IsBlue(byte[] pixels, int width, int x, int y)
	{
		int offset = (y * width + x) * 4;
		return pixels[offset] > 240 && pixels[offset + 1] < 15 && pixels[offset + 2] < 15 && pixels[offset + 3] > 240;
	}

	[DllImport("libgtk-4.so.1")]
	static extern void gdk_texture_download(IntPtr texture, [Out] byte[] data, nuint stride);

	[DllImport("libglib-2.0.so.0")]
	[return: MarshalAs(UnmanagedType.Bool)]
	static extern bool g_main_context_iteration(IntPtr context, [MarshalAs(UnmanagedType.Bool)] bool mayBlock);
}
