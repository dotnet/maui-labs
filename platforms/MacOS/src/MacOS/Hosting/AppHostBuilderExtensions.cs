using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Animations;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
#if NET11_0_OR_GREATER
using Microsoft.Maui.Controls.Platform;
#endif
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.MacOS.Essentials;
using Microsoft.Maui.Platforms.MacOS.Platform;
using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Hosting;

public static partial class AppHostBuilderExtensions
{
    public static MauiAppBuilder UseMauiAppMacOS<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TApp>(
        this MauiAppBuilder builder)
        where TApp : class, IApplication
    {
        MacOSViewMappings.Initialize();
        builder.UseMauiApp<TApp>();
        builder.SetupDefaults();
        builder.AddMacOSEssentials();
        builder.Services.RegisterLateHandlers();
        return builder;
    }

    // .NET MAUI's UseMauiMaps registers its own Map handlers, which have no AppKit implementation, and a later
    // registration replaces an earlier one. So the backend's are added after every ConfigureMauiHandlers delegate has
    // run, whether the app calls UseMauiMaps before or after UseMauiAppMacOS, or not at all; a handler the app registered
    // for the control or its interface stays.
    static void RegisterLateHandlers(this IServiceCollection services)
    {
        var descriptor = services.LastOrDefault(d => d.ServiceType == typeof(IMauiHandlersCollection));
        if (descriptor?.ImplementationFactory is not { } createCollection)
            return;

        services.Replace(ServiceDescriptor.Singleton<IMauiHandlersCollection>(provider =>
        {
            var handlers = (IMauiHandlersCollection)createCollection(provider);
            var maps = typeof(Microsoft.Maui.Controls.Maps.Map).Assembly;
            var mapHandlers = typeof(Microsoft.Maui.Maps.Handlers.MapHandler).Assembly;
            handlers.AddFallbackHandler<Microsoft.Maui.Controls.Maps.Map, Microsoft.Maui.Maps.IMap, MapHandler>(maps, mapHandlers);
            handlers.AddFallbackHandler<Microsoft.Maui.Controls.Maps.Pin, Microsoft.Maui.Maps.IMapPin, MapPinHandler>(maps, mapHandlers);
            handlers.AddFallbackHandler<Microsoft.Maui.Controls.Maps.MapElement, Microsoft.Maui.Maps.IMapElement, MapElementHandler>(maps, mapHandlers);
            return handlers;
        }));
    }

    static IMauiHandlersCollection AddMauiControlsHandlers(this IMauiHandlersCollection handlersCollection)
    {
        handlersCollection.AddHandler<Application, ApplicationHandler>();
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Window, WindowHandler>();
        handlersCollection.AddHandler<ContentPage, ContentPageHandler>();
        handlersCollection.AddHandler<Layout, LayoutHandler>();
        handlersCollection.AddHandler<ContentView, ContentViewHandler>();
        handlersCollection.AddHandler<ContentPresenter, ContentViewHandler>();
        // Window.TitleBar is a TemplatedView; the window handler hosts it (MacOSTitleBarController).
        handlersCollection.AddHandler<TitleBar, ContentViewHandler>();
        handlersCollection.AddHandler<Label, LabelHandler>();
        handlersCollection.AddHandler<Button, ButtonHandler>();
        handlersCollection.AddHandler<Entry, EntryHandler>();
        handlersCollection.AddHandler<Editor, EditorHandler>();
        handlersCollection.AddHandler<CheckBox, CheckBoxHandler>();
        handlersCollection.AddHandler<Switch, SwitchHandler>();
        handlersCollection.AddHandler<Slider, SliderHandler>();
        handlersCollection.AddHandler<ProgressBar, ProgressBarHandler>();
        handlersCollection.AddHandler<ActivityIndicator, ActivityIndicatorHandler>();
        handlersCollection.AddHandler(typeof(Microsoft.Maui.Controls.Image), typeof(ImageHandler));
        handlersCollection.AddHandler<ImageButton, ImageButtonHandler>();
        handlersCollection.AddHandler<Picker, PickerHandler>();
        handlersCollection.AddHandler<DatePicker, DatePickerHandler>();
        handlersCollection.AddHandler<TimePicker, TimePickerHandler>();
        handlersCollection.AddHandler<ScrollView, ScrollViewHandler>();
        handlersCollection.AddHandler<Border, BorderHandler>();
        handlersCollection.AddHandler<NavigationPage, NavigationPageHandler>();
        handlersCollection.AddHandler<Shell, ShellHandler>();
        handlersCollection.AddHandler<ShellItem, ShellItemHandler>();
        handlersCollection.AddHandler<ShellSection, ShellSectionHandler>();
        handlersCollection.AddHandler<ShellContent, ShellContentHandler>();
        handlersCollection.AddHandler<TabbedPage, TabbedPageHandler>();
        handlersCollection.AddHandler<FlyoutPage, FlyoutPageHandler>();
        handlersCollection.AddHandler<Stepper, StepperHandler>();
        handlersCollection.AddHandler<RadioButton, RadioButtonHandler>();
        handlersCollection.AddHandler<SearchBar, SearchBarHandler>();
        handlersCollection.AddHandler<CollectionView, CollectionViewHandler>();
		handlersCollection.AddHandler<CarouselView, CarouselViewHandler>();
#pragma warning disable CS0618 // Keep handlers registered for obsolete controls that MAUI still exposes.
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Frame, FrameHandler>();
        handlersCollection.AddHandler<ListView, ListViewHandler>();
        handlersCollection.AddHandler<TableView, TableViewHandler>();
#pragma warning restore CS0618
        handlersCollection.AddHandler<RefreshView, RefreshViewHandler>();
        handlersCollection.AddHandler<SwipeView, SwipeViewHandler>();
        handlersCollection.AddHandler<IndicatorView, IndicatorViewHandler>();
        handlersCollection.AddHandler<GraphicsView, GraphicsViewHandler>();
        handlersCollection.AddHandler<WebView, WebViewHandler>();
        handlersCollection.AddHandler<HybridWebView, HybridWebViewHandler>();

#pragma warning disable CS0618
        handlersCollection.AddHandler(typeof(Microsoft.Maui.IShapeView), typeof(Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler));
#pragma warning restore CS0618
        handlersCollection.AddHandler<BoxView, Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler>();

        // Register concrete Shape types to ensure our handler is used (not MAUI's built-in stub)
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Shapes.Rectangle, Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler>();
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Shapes.RoundRectangle, Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler>();
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Shapes.Ellipse, Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler>();
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Shapes.Line, Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler>();
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Shapes.Polyline, Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler>();
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Shapes.Polygon, Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler>();
        handlersCollection.AddHandler<Microsoft.Maui.Controls.Shapes.Path, Microsoft.Maui.Platforms.MacOS.Handlers.ShapeViewHandler>();

        handlersCollection.AddHandler<Controls.MapView, MapViewHandler>();

        return handlersCollection;
    }

    static MauiAppBuilder SetupDefaults(this MauiAppBuilder builder)
    {
        builder.Services.AddSingleton<IDispatcherProvider>(svc => new MacOSDispatcherProvider());
#if NET11_0_OR_GREATER
        builder.Services.AddSingleton<IGesturePlatformManagerFactory, MacOSGesturePlatformManagerFactory>();
        builder.Services.AddSingleton<IModalNavigationPlatformFactory, MacOSModalNavigationPlatformFactory>();
#endif

        // Replace the default System.Timers.Timer-based ticker with one using NSTimer on the main run loop.
        // This ensures animation property updates happen on the main thread (required for AppKit).
        builder.Services.Replace(ServiceDescriptor.Scoped<ITicker>(svc => new MacOSTicker()));

        // Register macOS embedded font loader for CTFontManager registration
        builder.Services.Replace(ServiceDescriptor.Singleton<IEmbeddedFontLoader>(svc =>
            new MacOSEmbeddedFontLoader(svc)));

        // Register macOS font registrar that finds fonts in the bundle's Fonts/ directory
        builder.Services.Replace(ServiceDescriptor.Singleton<IFontRegistrar>(svc =>
            new MacOSFontRegistrar(svc.GetRequiredService<IEmbeddedFontLoader>())));

        // Register macOS font manager for proper font resolution
        builder.Services.Replace(ServiceDescriptor.Singleton<IFontManager>(svc =>
            new MacOSFontManager(svc.GetRequiredService<IFontRegistrar>(), svc)));

        AlertManagerSubscription.Register(builder.Services);

        builder.Services.AddScoped(svc =>
        {
            var provider = svc.GetRequiredService<IDispatcherProvider>();
            if (DispatcherProvider.SetCurrent(provider))
                svc.GetService<ILogger<Dispatcher>>()?.LogWarning("Replaced an existing DispatcherProvider.");

            return Dispatcher.GetForCurrentThread()!;
        });

        builder.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddMauiControlsHandlers();
        });

        OptionalPackageExtensions.Apply(builder.Services);

        return builder;
    }
}
