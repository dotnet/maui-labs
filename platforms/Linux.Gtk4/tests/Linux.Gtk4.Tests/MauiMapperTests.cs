using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using MauiEntryHandler = Microsoft.Maui.Handlers.EntryHandler;
using MauiSliderHandler = Microsoft.Maui.Handlers.SliderHandler;
using GtkEntryHandler = Microsoft.Maui.Platforms.Linux.Gtk4.Handlers.EntryHandler;
using GtkSliderHandler = Microsoft.Maui.Platforms.Linux.Gtk4.Handlers.SliderHandler;
using GtkCheckBoxHandler = Microsoft.Maui.Platforms.Linux.Gtk4.Handlers.CheckBoxHandler;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class MauiMapperTests
{
	[GtkRuntimeFact]
	public void PlatformColorMapping_TakesPrecedenceOnConnectAndUpdates()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var checkBox = new CheckBox { Color = Colors.Red };
		var calls = new List<string>();
		var originalMapper = GtkCheckBoxHandler.Mapper;
		GtkCheckBoxHandler.Mapper = new PropertyMapper<ICheckBox, GtkCheckBoxHandler>(originalMapper);
		GtkCheckBoxHandler.Mapper.AppendToMapping(nameof(ICheckBox.Foreground), (_, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				calls.Add("foreground");
		});
		GtkCheckBoxHandler.Mapper.AppendToMapping(nameof(CheckBox.Color), (_, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				calls.Add("platform-color");
		});
		CheckBoxHandler.Mapper.AppendToMapping(nameof(CheckBox.Color), (_, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				calls.Add("stock-color");
		});
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		_ = checkBox.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			Assert.Equal(["foreground", "platform-color"], calls);
			calls.Clear();
			checkBox.Color = Colors.Blue;
			Assert.Equal(["platform-color"], calls);
		}
		finally
		{
			checkBox.Handler?.DisconnectHandler();
			GtkCheckBoxHandler.Mapper = originalMapper;
		}
	}

	[GtkRuntimeFact]
	public void StockColorReplacement_OmittingPrevious_IsPreservedOnConnectAndUpdates()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var checkBox = new CheckBox { Color = Colors.Red };
		var calls = new List<string>();
		GtkCheckBoxHandler.Mapper.AppendToMapping(nameof(ICheckBox.Foreground), (_, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				calls.Add("foreground");
		});
		CheckBoxHandler.Mapper.ModifyMapping(nameof(CheckBox.Color), (handler, view, previous) =>
		{
			if (ReferenceEquals(view, checkBox))
				calls.Add("replacement");
			else
				previous?.Invoke(handler, view);
		});
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		_ = checkBox.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			Assert.Equal(["replacement"], calls);
			calls.Clear();
			checkBox.Color = Colors.Blue;
			Assert.Equal(["replacement"], calls);
		}
		finally
		{
			checkBox.Handler?.DisconnectHandler();
		}
	}

#if NET11_0_OR_GREATER
	[GtkRuntimeFact]
	public void CheckBoxConnect_BulkRedirectsMapBackgroundAndSemanticsOnce()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var checkBox = new CheckBox { BackgroundColor = Colors.Red };
		SemanticProperties.SetDescription(checkBox, "Checkbox bulk mapping");
		var backgroundCalls = 0;
		var semanticsCalls = 0;
		GtkCheckBoxHandler.Mapper.AppendToMapping(nameof(IView.Background), (_, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				backgroundCalls++;
		});
		GtkCheckBoxHandler.Mapper.AppendToMapping(nameof(IView.Semantics), (_, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				semanticsCalls++;
		});
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		_ = checkBox.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			Assert.Equal((1, 1), (backgroundCalls, semanticsCalls));
		}
		finally
		{
			checkBox.Handler?.DisconnectHandler();
		}
	}
#endif

	[GtkRuntimeFact]
	public void InitialColorCallback_CanExplicitlyUpdateForeground()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var checkBox = new CheckBox();
		var foregroundCalls = 0;
		GtkCheckBoxHandler.Mapper.AppendToMapping(nameof(ICheckBox.Foreground), (_, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				foregroundCalls++;
		});
		CheckBoxHandler.Mapper.AppendToMapping(nameof(CheckBox.Color), (handler, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				handler.UpdateValue(nameof(ICheckBox.Foreground));
		});
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		_ = checkBox.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			// One built-in initialization and one explicit request from the app callback.
			Assert.Equal(2, foregroundCalls);
		}
		finally
		{
			checkBox.Handler?.DisconnectHandler();
		}
	}

	[GtkRuntimeFact]
	public void StandardMappers_RunCustomCallbacksOnceAroundNativeUpdates()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		const string decoration = nameof(MauiMapperTests) + ".Decoration";
		const string command = nameof(MauiMapperTests) + ".Command";
		const string lateKey = nameof(MauiMapperTests) + ".Late";
		var entry = new Entry { Text = "initial", IsPassword = true };
		var slider = new Slider { Value = 0.25 };
		var checkBox = new CheckBox();
		var observedText = new List<string>();
		var probes = new List<(VisualElement View, List<IElementHandler> Calls)>();
		var probeHandlers = new List<IElementHandler>();
		Gtk.Entry? decoratedField = null;
		var decorationSawPassword = false;
		var decorationCalls = 0;
		var afterHostCalls = 0;
		var commandCalls = 0;
		var valueCalls = 0;
		var baseCalls = 0;
		var overlappingCalls = 0;
		var foregroundCalls = 0;
		var colorCalls = 0;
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
				decoratedField = field;
				decorationSawPassword = !field.GetVisibility();
				field.SetHasFrame(false);
			}
		});
		GtkCheckBoxHandler.Mapper.AppendToMapping(nameof(ICheckBox.Foreground), (_, view) =>
		{
			if (ReferenceEquals(view, checkBox))
				foregroundCalls++;
		});
		CheckBoxHandler.Mapper.AppendToMapping(nameof(CheckBox.Color), (handler, view) =>
		{
			if (ReferenceEquals(view, checkBox))
			{
				Assert.IsType<GtkCheckBoxHandler>(handler);
				colorCalls++;
			}
		});
		Probe(LabelHandler.Mapper, new Label());
		Probe(SwitchHandler.Mapper, new Switch());
		Probe(EditorHandler.Mapper, new Editor());
		Probe(ActivityIndicatorHandler.Mapper, new ActivityIndicator());
		Probe(CheckBoxHandler.Mapper, checkBox);
		Probe(DatePickerHandler.Mapper, new DatePicker());
		Probe(TimePickerHandler.Mapper, new TimePicker());
		Probe(RadioButtonHandler.Mapper, new RadioButton { Content = "Choice" });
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
		MauiEntryHandler.Mapper.AppendToMapping(nameof(IEntry.Text), (handler, view) =>
		{
			if (ReferenceEquals(view, entry) && handler.PlatformView is Gtk.Entry field)
				observedText.Add(field.GetText());
		});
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
			Assert.True(decorationSawPassword);
			Assert.Same(decoratedField, entryHandler.PlatformView);
			Assert.Equal(["initial"], observedText);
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
			Assert.Equal(["initial", "changed"], observedText);
			entry.IsPassword = false;
			Assert.Same(decoratedField, entryHandler.PlatformView);
			Assert.True(entryHandler.PlatformView.GetVisibility());
			Assert.False(entryHandler.PlatformView.GetHasFrame());
			Assert.Equal(2, decorationCalls);
			Assert.Equal(1, valueCalls);
			Assert.Equal(0.25, observedValue);
			slider.Value = 0.75;
			Assert.Equal(2, valueCalls);
			Assert.Equal(0.75, observedValue);
			foreach (var (view, calls) in probes)
			{
				var handler = view.ToHandler(context);
				probeHandlers.Add(handler);
				Assert.IsAssignableFrom<Gtk.Widget>(handler.PlatformView);
				Assert.Same(handler, Assert.Single(calls));
			}
			Assert.Equal(1, foregroundCalls);
			Assert.Equal(1, colorCalls);
			checkBox.Color = Colors.Red;
			Assert.Equal(2, foregroundCalls);
			Assert.Equal(2, colorCalls);
		}
		finally
		{
			foreach (var handler in probeHandlers)
				handler.DisconnectHandler();
			((IElementHandler)sliderHandler).DisconnectHandler();
			((IElementHandler)entryHandler).DisconnectHandler();
		}

		void Probe<TView, THandler>(IPropertyMapper<TView, THandler> mapper, VisualElement target)
			where TView : IElement
			where THandler : IElementHandler
		{
			var calls = new List<IElementHandler>();
			mapper.AppendToMapping(nameof(MauiMapperTests) + ".Probe", (handler, view) =>
			{
				if (ReferenceEquals(view, target))
					calls.Add(handler);
			});
			probes.Add((target, calls));
		}
	}
}
