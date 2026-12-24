using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class LabelTextTransformTests
{
	[GtkRuntimeFact]
	public void TextTransform_PlainAndFormattedText_UpdatesNativeTextWithoutChangingSource()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var label = new Label { Text = "Design guidance", TextTransform = TextTransform.Uppercase };
		using var native = (Gtk.Label)label.ToPlatform(new GtkMauiContext(app.Services));
		var culture = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
			Assert.Equal("DESIGN GUIDANCE", native.GetText());
			Assert.Equal("Design guidance", label.Text);

			label.TextTransform = TextTransform.Lowercase;
			Assert.Equal("design guidance", native.GetText());
			label.Text = "Mixed INPUT";
			Assert.Equal("mixed input", native.GetText());
			label.TextTransform = TextTransform.None;
			Assert.Equal("Mixed INPUT", native.GetText());
			label.Text = null;
			Assert.Equal(string.Empty, native.GetText());

			var inherited = new Span { Text = "Mixed & <text>", FontAttributes = FontAttributes.Bold };
			var unchanged = new Span { Text = " Keep Case", TextTransform = TextTransform.None };
			var lower = new Span { Text = " LOWER", TextTransform = TextTransform.Lowercase };
			label.FormattedText = new FormattedString { Spans = { inherited, unchanged, lower } };
			label.TextTransform = TextTransform.Uppercase;
			Assert.Equal("MIXED & <TEXT> Keep Case lower", native.GetText());
			Assert.True(native.GetUseMarkup());
			Assert.Equal("Mixed & <text>", inherited.Text);

			label.TextTransform = TextTransform.Lowercase;
			Assert.Equal("mixed & <text> Keep Case lower", native.GetText());
			inherited.Text = "Changed";
			Assert.Equal("changed Keep Case lower", native.GetText());
			lower.TextTransform = TextTransform.Uppercase;
			Assert.Equal("changed Keep Case LOWER", native.GetText());
			label.Text = "Plain again";
			Assert.Equal("plain again", native.GetText());
		}
		finally
		{
			CultureInfo.CurrentCulture = culture;
			label.Handler?.DisconnectHandler();
		}
	}
}
