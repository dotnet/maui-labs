using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using MauiEntryHandler = Microsoft.Maui.Handlers.EntryHandler;
using MauiSliderHandler = Microsoft.Maui.Handlers.SliderHandler;
using GtkEntryHandler = Microsoft.Maui.Platforms.Linux.Gtk4.Handlers.EntryHandler;
using GtkSliderHandler = Microsoft.Maui.Platforms.Linux.Gtk4.Handlers.SliderHandler;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class MauiMapperTests
{
	[GtkRuntimeFact]
	public void StandardMappers_RunCustomCallbacksOnceAroundNativeUpdates()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		const string decoration = nameof(MauiMapperTests) + ".Decoration";
		const string command = nameof(MauiMapperTests) + ".Command";
		const string lateKey = nameof(MauiMapperTests) + ".Late";
		var entry = new Entry { Text = "initial" };
		var slider = new Slider { Value = 0.25 };
		var decorationCalls = 0;
		var afterHostCalls = 0;
		var commandCalls = 0;
		var valueCalls = 0;
		var baseCalls = 0;
		var overlappingCalls = 0;
		var observedValue = double.NaN;
		ViewHandler.ViewMapper.AppendToMapping(nameof(MauiMapperTests) + ".Base", (_, view) =>
		{
			if (ReferenceEquals(view, entry))
				baseCalls++;
		});
		MauiEntryHandler.Mapper.AppendToMapping(decoration, (handler, view) =>
		{
			if (ReferenceEquals(view, entry) && handler.PlatformView is Gtk.Entry field)
			{
				decorationCalls++;
				field.SetHasFrame(false);
			}
		});
		MauiSliderHandler.Mapper.ModifyMapping(nameof(ISlider.Value), (handler, view, previous) =>
		{
			previous?.Invoke(handler, view);
			if (ReferenceEquals(view, slider) && handler.PlatformView is Gtk.Scale scale)
			{
				valueCalls++;
				observedValue = scale.GetValue();
			}
		});
		var builder = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>();
		MauiEntryHandler.Mapper.AppendToMapping(nameof(IEntry.Placeholder), (_, view) =>
		{
			if (ReferenceEquals(view, entry))
				overlappingCalls++;
		});
		MauiEntryHandler.Mapper.AppendToMapping(decoration, (_, view) =>
		{
			if (ReferenceEquals(view, entry))
				afterHostCalls++;
		});
		MauiEntryHandler.CommandMapper.Add(command, (handler, view, arg) =>
		{
			if (ReferenceEquals(view, entry) && handler is GtkEntryHandler && arg is true)
				commandCalls++;
		});
		using var app = builder.Build();
		var context = new GtkMauiContext(app.Services);
		var entryHandler = new GtkEntryHandler();
		var sliderHandler = new GtkSliderHandler();
		entryHandler.SetMauiContext(context);
		sliderHandler.SetMauiContext(context);
		entryHandler.SetVirtualView(entry);
		sliderHandler.SetVirtualView(slider);

		try
		{
			Assert.Equal(1, decorationCalls);
			Assert.Equal(1, afterHostCalls);
			Assert.False(entryHandler.PlatformView.GetHasFrame());
			Assert.Equal(1, baseCalls);
			entry.Placeholder = "Backend placeholder";
			Assert.Equal("Backend placeholder", entryHandler.PlatformView.GetPlaceholderText());
			Assert.Equal(0, overlappingCalls);
			entryHandler.UpdateValue(decoration);
			Assert.Equal(2, decorationCalls);
			Assert.Equal(2, afterHostCalls);
			entryHandler.UpdateValue(lateKey);
			var lateCalls = 0;
			MauiEntryHandler.Mapper.AppendToMapping(lateKey, (_, view) =>
			{
				if (ReferenceEquals(view, entry))
					lateCalls++;
			});
			entryHandler.UpdateValue(lateKey);
			Assert.Equal(1, lateCalls);
			entryHandler.Invoke(command, true);
			Assert.Equal(1, commandCalls);
			entry.Text = "changed";
			Assert.Equal("changed", entryHandler.PlatformView.GetText());
			Assert.Equal(1, valueCalls);
			Assert.Equal(0.25, observedValue);
			slider.Value = 0.75;
			Assert.Equal(2, valueCalls);
			Assert.Equal(0.75, observedValue);
		}
		finally
		{
			((IElementHandler)sliderHandler).DisconnectHandler();
			((IElementHandler)entryHandler).DisconnectHandler();
		}
	}
}
