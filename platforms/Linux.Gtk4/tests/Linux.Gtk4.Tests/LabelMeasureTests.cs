using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class LabelMeasureTests(ITestOutputHelper output)
{
	[GtkRuntimeFact]
	public void GetDesiredSize_WrappingLabels_UsesAvailableWidthForHeight()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var label = new Label { Text = "Text", FontSize = 11, CharacterSpacing = 1, LineHeight = 1 };
		var context = new GtkMauiContext(app.Services);
		using var native = (Gtk.Label)label.ToPlatform(context);
		try
		{
			var singleLine = label.Handler!.GetDesiredSize(240, double.PositiveInfinity);
			label.Text = "Design guidance";
			var multipleWords = label.Handler.GetDesiredSize(240, double.PositiveInfinity);
			native.Measure(Gtk.Orientation.Horizontal, -1, out var min, out var nat, out _, out _);
			output.WriteLine($"Text={singleLine}; Design guidance={multipleWords}; native min/natural={min}/{nat}");
			Assert.Equal(singleLine.Height, multipleWords.Height);

			var narrow = label.Handler.GetDesiredSize(65, double.PositiveInfinity);
			Assert.True(narrow.Height > multipleWords.Height, $"narrow={narrow}, wide={multipleWords}");
			Assert.Equal(multipleWords, label.Handler.GetDesiredSize(240, double.PositiveInfinity));
			Assert.Equal(multipleWords.Height, label.Handler.GetDesiredSize(double.PositiveInfinity, double.PositiveInfinity).Height);

			label.WidthRequest = 65;
			Assert.Equal(narrow.Height, label.Handler.GetDesiredSize(240, double.PositiveInfinity).Height);
			label.WidthRequest = -1;
			label.MaximumWidthRequest = 65;
			Assert.Equal(narrow.Height, label.Handler.GetDesiredSize(240, double.PositiveInfinity).Height);
			label.MaximumWidthRequest = double.PositiveInfinity;
			label.HeightRequest = 40;
			Assert.Equal(40, label.Handler.GetDesiredSize(240, double.PositiveInfinity).Height);
			label.HeightRequest = -1;
			label.MaximumHeightRequest = 10;
			Assert.Equal(10, label.Handler.GetDesiredSize(240, double.PositiveInfinity).Height);
			label.MaximumHeightRequest = double.PositiveInfinity;
			Assert.Equal(8, label.Handler.GetDesiredSize(240, 8).Height);

			label.Padding = new Thickness(7, 3, 9, 5);
			var padded = label.Handler.GetDesiredSize(240, double.PositiveInfinity);
			Assert.Equal(multipleWords.Height + 8, padded.Height);
			Assert.Equal(multipleWords.Width + 16, padded.Width);
			label.Padding = new Thickness(0);
			label.FormattedText = new FormattedString
			{
				Spans =
				{
					new Span { Text = "Design ", FontSize = 11 },
					new Span { Text = "guidance", FontSize = 11 }
				}
			};
			var formatted = label.Handler.GetDesiredSize(240, double.PositiveInfinity);
			Assert.True(label.Handler.GetDesiredSize(65, double.PositiveInfinity).Height > formatted.Height);
			Assert.Equal(formatted.Height, label.Handler.GetDesiredSize(double.PositiveInfinity, double.PositiveInfinity).Height);
			label.FormattedText.Spans[0].Text = "Text";
			label.FormattedText.Spans.RemoveAt(1);
			label.Handler.UpdateValue("FormattedText");
			Assert.Equal(formatted.Height, label.Handler.GetDesiredSize(240, double.PositiveInfinity).Height);

			// These native configurations also support custom handlers; measurement
			// must preserve wrapping and line limits rather than resetting them.
			native.SetText("Many words that wrap across several lines in a narrow label");
			native.SetWrap(false);
			var noWrap = label.Handler.GetDesiredSize(65, double.PositiveInfinity);
			Assert.Equal(noWrap.Height, label.Handler.GetDesiredSize(240, double.PositiveInfinity).Height);
			native.SetWrap(true);
			native.SetEllipsize(Pango.EllipsizeMode.End);
			native.SetLines(1);
			Assert.Equal(noWrap.Height, label.Handler.GetDesiredSize(65, double.PositiveInfinity).Height);
			native.SetLines(2);
			var twoLines = label.Handler.GetDesiredSize(65, double.PositiveInfinity);
			Assert.True(twoLines.Height > noWrap.Height);
			Assert.True(twoLines.Height <= noWrap.Height * 2);
			Assert.Equal(2, native.GetLines());
			Assert.True(native.GetWrap());
			Assert.Equal(Pango.EllipsizeMode.End, native.GetEllipsize());

			native.SetSizeRequest(80, 45);
			label.Handler.GetDesiredSize(240, double.PositiveInfinity);
			native.GetSizeRequest(out var requestedWidth, out var requestedHeight);
			Assert.Equal(80, requestedWidth);
			Assert.Equal(45, requestedHeight);

			VerifySidebarHeader(context);
		}
		finally
		{
			label.Handler?.DisconnectHandler();
		}

		void VerifySidebarHeader(GtkMauiContext context)
		{
			var heading = new Label { Text = "Text", FontSize = 11, CharacterSpacing = 1, LineHeight = 1 };
			var grid = new Grid
			{
				ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
				Padding = new Thickness(12, 12, 8, 4),
				Children = { heading }
			};
			using var native = (Gtk.Widget)grid.ToPlatform(context);
			try
			{
				var singleWord = ((IView)grid).Measure(264, double.PositiveInfinity);
				heading.Text = "Design guidance";
				var multipleWords = ((IView)grid).Measure(264, double.PositiveInfinity);
				output.WriteLine($"Grid Text={singleWord}; Design guidance={multipleWords}");
				Assert.Equal(singleWord.Height, multipleWords.Height);
			}
			finally
			{
				heading.Handler?.DisconnectHandler();
				grid.Handler?.DisconnectHandler();
			}
		}
	}
}
