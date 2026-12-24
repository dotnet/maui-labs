using BindableObject = Microsoft.Maui.Controls.BindableObject;
using PropertyChangingEventArgs = Microsoft.Maui.Controls.PropertyChangingEventArgs;
using MauiHandler = Microsoft.Maui.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

// Only pair mappers whose typed delegates accept the actual backend handler. Some MAUI
// mappers use a concrete handler, even when the exposed field is typed to an interface.
internal static class MauiMapperBridge<TView> where TView : IView
{
    static readonly Sources? Stock = GetSources();

    internal static IPropertyMapper Properties(IPropertyMapper platform) =>
        Stock is { } stock ? new PropertyBridge(platform, stock) : platform;

    internal static CommandMapper Commands(CommandMapper platform) =>
        Stock is { Commands: { } commands } stock ? new CommandBridge(platform, commands, stock.Accepts) : platform;

    internal static void ReplayForwardedProperties(IPropertyMapper platform, IElementHandler handler, TView view)
    {
        if (Stock is { } stock)
            UpdateForwardedProperties(platform, stock, handler, view);
    }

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
                redirectKey: nameof(Microsoft.Maui.Controls.CheckBox.Color));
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

    // RedirectKey: Controls maps CheckBox.Color by updating Foreground.
    sealed record Sources(Func<IPropertyMapper> Properties, Func<CommandMapper>? Commands,
        Func<IElementHandler, bool> Accepts, string? StandardNoOp, string? RedirectKey);

    // These audited standard mappings are no-ops on AppKit and GTK. The platform
    // mapping must still run once, even when an app omits the MAUI previous delegate.
    static bool CanForward(IPropertyMapper platform, Sources stock, string key) =>
        key == stock.StandardNoOp || platform.GetProperty(key) is null;

    static void UpdateForwardedProperties(IPropertyMapper platform, Sources stock, IElementHandler handler, IElement view)
    {
        if (!stock.Accepts(handler) || view is not TView)
            return;

        var source = stock.Properties();
        foreach (var key in source.GetKeys().Where(key => key != stock.RedirectKey && CanForward(platform, stock, key))
            .Distinct().ToArray())
            source.UpdateProperty(handler, view, key);
    }

    sealed class PropertyBridge(IPropertyMapper platform, Sources stock) : IPropertyMapper
    {
        IElementHandler? _bulkRedirectHandler;
        bool _redirectPending;

        // A redirect key is reached through its target, so callers enumerating keys do not map the target twice.
        public IEnumerable<string> GetKeys() =>
            platform.GetKeys().Concat(stock.Properties().GetKeys().Where(key => key != stock.RedirectKey)).Distinct();

        public Action<IElementHandler, IElement>? GetProperty(string key)
        {
            var native = platform.GetProperty(key);
            if (!CanForward(platform, stock, key) || stock.Properties().GetProperty(key) is null)
                return native;

            return (handler, view) =>
            {
                native?.Invoke(handler, view);
                Forward(stock.Properties(), handler, view, key);
            };
        }

        public void UpdateProperties(IElementHandler handler, IElement view)
        {
            platform.UpdateProperties(handler, view);
            if (stock.RedirectKey is { } key && CanForward(platform, stock, key) && stock.Accepts(handler) &&
                view is ICheckBox and BindableObject bindable)
            {
                // Controls maps CheckBox.Color by asking for Foreground, which the bulk pass has just mapped. That request,
                // issued by the Color mapping before it changes anything, is the one skipped. Any Foreground request after
                // a property change (a Color callback that checks the box or recolors it) maps as usual. Changes are only
                // observable on a BindableObject, so another ICheckBox runs the stock Color mapping unfiltered.
                var previous = (_bulkRedirectHandler, _redirectPending);
                (_bulkRedirectHandler, _redirectPending) = (handler, true);
                bindable.PropertyChanging += OnViewPropertyChanging;
                try
                {
                    stock.Properties().UpdateProperty(handler, view, key);
                }
                finally
                {
                    bindable.PropertyChanging -= OnViewPropertyChanging;
                    (_bulkRedirectHandler, _redirectPending) = previous;
                }
            }
            else if (stock.RedirectKey is { } other && CanForward(platform, stock, other))
            {
                Forward(stock.Properties(), handler, view, other);
            }
            UpdateForwardedProperties(platform, stock, handler, view);
        }

        public void UpdateProperty(IElementHandler handler, IElement view, string key)
        {
            if (_redirectPending && ReferenceEquals(_bulkRedirectHandler, handler) && key == nameof(ICheckBox.Foreground))
            {
                _redirectPending = false;
                return;
            }
            if (platform.GetProperty(key) is not null)
                platform.UpdateProperty(handler, view, key);
            if (CanForward(platform, stock, key))
                Forward(stock.Properties(), handler, view, key);
        }

        void OnViewPropertyChanging(object? sender, PropertyChangingEventArgs e) => _redirectPending = false;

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
