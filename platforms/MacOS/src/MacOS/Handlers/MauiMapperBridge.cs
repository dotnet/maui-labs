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
        Stock is { } stock ? new CommandBridge(platform, stock) : platform;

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
        return null;
    }

    static Sources For<THandler>(Func<IPropertyMapper> properties, Func<CommandMapper> commands, string? standardNoOp = null)
        where THandler : IElementHandler =>
        new(properties, commands, static handler => handler is THandler, standardNoOp);

    sealed record Sources(Func<IPropertyMapper> Properties, Func<CommandMapper> Commands,
        Func<IElementHandler, bool> Accepts, string? StandardNoOp);

    sealed class PropertyBridge(IPropertyMapper platform, Sources stock) : IPropertyMapper
    {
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
            platform.UpdateProperties(handler, view);
            var source = stock.Properties();
            foreach (var key in source.GetKeys().Where(CanForward).Distinct().ToArray())
                Forward(source, handler, view, key);
        }

        public void UpdateProperty(IElementHandler handler, IElement view, string key)
        {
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

    sealed class CommandBridge(CommandMapper platform, Sources stock) : CommandMapper
    {
        public override Action<IElementHandler, IElement, object?>? GetCommand(string key)
        {
            var native = platform.GetCommand(key);
            if (native is not null)
                return native;

            var command = stock.Commands().GetCommand(key);
            return command is null ? null : (handler, view, args) =>
            {
                if (stock.Accepts(handler) && view is TView)
                    command(handler, view, args);
            };
        }
    }
}
