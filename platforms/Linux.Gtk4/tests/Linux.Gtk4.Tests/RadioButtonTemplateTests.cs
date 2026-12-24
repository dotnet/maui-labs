using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class RadioButtonTemplateTests
{
	[GtkRuntimeFact]
	public void CustomTemplate_AndViewContent_RenderAndUpdate()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);
		var radio = new RadioButton { Content = "First" };
		var native = (Gtk.CheckButton)radio.ToPlatform(context);
		try
		{
			var templateRoot = new Border { WidthRequest = 92, HeightRequest = 92 };
			radio.ControlTemplate = new ControlTemplate(() => templateRoot);
			Assert.NotNull(templateRoot.Handler);
			Assert.Same(templateRoot.Handler.PlatformView, native.GetChild());
			Assert.False(native.GetFirstChild()!.GetVisible());
			radio.IsChecked = true;
			Assert.True(native.GetActive());

			radio.ControlTemplate = null;
			Assert.Null(native.GetChild());
			Assert.True(native.GetFirstChild()!.GetVisible());
			Assert.Equal("First", native.GetLabel());

			var viewContent = new Label { Text = "View content" };
			radio.Content = viewContent;
			Assert.NotNull(viewContent.Handler);
			Assert.NotNull(native.GetChild());
			Assert.False(native.GetFirstChild()!.GetVisible());
			Assert.True(native.GetActive());
		}
		finally
		{
			radio.Handler?.DisconnectHandler();
		}
	}
}
