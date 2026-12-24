using MauiHandler = Microsoft.Maui.Handlers;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

// Only pair mappers whose typed delegates accept the actual backend handler. Some MAUI
// mappers use a concrete handler, even when the exposed field is typed to an interface.
internal static class MauiMapperBridge<TView> where TView : IView
{
	static readonly Sources? Stock = GetSources();

	internal static IPropertyMapper Properties(IPropertyMapper platform) =>
		Stock is { } stock ? new PropertyBridge(platform, stock) : platform;

	internal static CommandMapper Commands(CommandMapper platform) =>
		Stock is { Commands: { } commands } stock ? new CommandBridge(platform, commands, stock.Accepts) : platform;

	static Sources? GetSources()
	{
		var type = typeof(TView);
		if (type == typeof(IEntry))
			return For<MauiHandler.IEntryHandler>(() => MauiHandler.EntryHandler.Mapper, () => MauiHandler.EntryHandler.CommandMapper,
				nameof(IEntry.Text));
		if (type == typeof(ISlider))
			return For<MauiHandler.ISliderHandler>(() => MauiHandler.SliderHandler.Mapper, () => MauiHandler.SliderHandler.CommandMapper,
				nameof(ISlider.Value));
		if (type == typeof(ILabel))
			return For<MauiHandler.ILabelHandler>(() => MauiHandler.LabelHandler.Mapper, () => MauiHandler.LabelHandler.CommandMapper);
		if (type == typeof(ISwitch))
			return For<MauiHandler.ISwitchHandler>(() => MauiHandler.SwitchHandler.Mapper, () => MauiHandler.SwitchHandler.CommandMapper);
		if (type == typeof(IActivityIndicator))
			return For<MauiHandler.IActivityIndicatorHandler>(() => MauiHandler.ActivityIndicatorHandler.Mapper,
				() => MauiHandler.ActivityIndicatorHandler.CommandMapper);
		if (type == typeof(IEditor))
			return For<MauiHandler.IEditorHandler>(() => MauiHandler.EditorHandler.Mapper, () => MauiHandler.EditorHandler.CommandMapper);
		// CheckBox commands require the concrete stock handler. DatePicker commands expect IPicker.
		if (type == typeof(ICheckBox))
			return For<MauiHandler.ICheckBoxHandler>(() => MauiHandler.CheckBoxHandler.Mapper,
				redirectKey: nameof(Controls.CheckBox.Color));
		if (type == typeof(IDatePicker))
			return For<MauiHandler.IDatePickerHandler>(() => MauiHandler.DatePickerHandler.Mapper);
		if (type == typeof(ITimePicker))
			return For<MauiHandler.ITimePickerHandler>(() => MauiHandler.TimePickerHandler.Mapper, () => MauiHandler.TimePickerHandler.CommandMapper);
		if (type == typeof(IRadioButton))
			return For<MauiHandler.IRadioButtonHandler>(() => MauiHandler.RadioButtonHandler.Mapper, () => MauiHandler.RadioButtonHandler.CommandMapper);
		return null;
	}

	static Sources For<THandler>(Func<IPropertyMapper> properties, Func<CommandMapper>? commands = null,
		string? standardNoOp = null, string? redirectKey = null)
		where THandler : IElementHandler =>
		new(properties, commands, static handler => handler is THandler, standardNoOp, redirectKey);

	sealed record Sources(Func<IPropertyMapper> Properties, Func<CommandMapper>? Commands,
		Func<IElementHandler, bool> Accepts, string? StandardNoOp, string? RedirectKey);

	sealed class ForegroundFilteredMapper(IPropertyMapper platform) : PropertyMapper(platform)
	{
		public override IEnumerable<string> GetKeys() =>
			base.GetKeys().Where(key => key != nameof(ICheckBox.Foreground));
	}

	sealed class PropertyBridge(IPropertyMapper platform, Sources stock) : IPropertyMapper
	{
		IElementHandler? _bulkColorHandler;
		bool _foregroundInitialized;
		// These audited standard mappings are no-ops on AppKit and GTK. The platform
		// mapping must still run once, even when an app omits the MAUI previous delegate.
		bool CanForward(string key) => key == stock.StandardNoOp || platform.GetProperty(key) is null;

		public IEnumerable<string> GetKeys() => platform.GetKeys().Concat(stock.Properties().GetKeys()).Distinct();

		public Action<IElementHandler, IElement>? GetProperty(string key)
		{
			var native = platform.GetProperty(key);
			if (!CanForward(key) || stock.Properties().GetProperty(key) is null)
				return native;

			return (handler, view) =>
			{
				native?.Invoke(handler, view);
				Forward(stock.Properties(), handler, view, key);
			};
		}

		public void UpdateProperties(IElementHandler handler, IElement view)
		{
			var source = stock.Properties();
			if (stock.RedirectKey is { } redirectKey)
			{
				// Let Controls' Color redirect initialize Foreground instead of applying
				// it twice. App callbacks, including explicit UpdateValue calls, still run.
				// A real bulk pass also deduplicates Controls' Background and Semantics redirects.
				new ForegroundFilteredMapper(platform).UpdateProperties(handler, view);
				var previous = _bulkColorHandler;
				var wasInitialized = _foregroundInitialized;
				try
				{
					_bulkColorHandler = handler;
					_foregroundInitialized = false;
					Forward(source, handler, view, redirectKey);
					// A replacement Color callback need not invoke MAUI's previous delegate.
					if (!_foregroundInitialized)
						platform.UpdateProperty(handler, view, nameof(ICheckBox.Foreground));
				}
				finally
				{
					_bulkColorHandler = previous;
					_foregroundInitialized = wasInitialized;
				}
			}
			else
				platform.UpdateProperties(handler, view);

			foreach (var key in source.GetKeys().Where(key => key != stock.RedirectKey).Where(CanForward).Distinct().ToArray())
				Forward(source, handler, view, key);
		}

		public void UpdateProperty(IElementHandler handler, IElement view, string key)
		{
			if (ReferenceEquals(_bulkColorHandler, handler) && key == nameof(ICheckBox.Foreground))
				_foregroundInitialized = true;
			if (platform.GetProperty(key) is not null)
				platform.UpdateProperty(handler, view, key);
			if (CanForward(key))
				Forward(stock.Properties(), handler, view, key);
		}

		void Forward(IPropertyMapper source, IElementHandler handler, IElement view, string key)
		{
			if (stock.Accepts(handler) && view is TView)
				source.UpdateProperty(handler, view, key);
		}
	}

	sealed class CommandBridge(CommandMapper platform, Func<CommandMapper> commands,
		Func<IElementHandler, bool> accepts) : CommandMapper
	{
		public override Action<IElementHandler, IElement, object?>? GetCommand(string key)
		{
			var native = platform.GetCommand(key);
			if (native is not null)
				return native;

			var command = commands().GetCommand(key);
			return command is null ? null : (handler, view, args) =>
			{
				if (accepts(handler) && view is TView)
					command(handler, view, args);
			};
		}
	}
}
