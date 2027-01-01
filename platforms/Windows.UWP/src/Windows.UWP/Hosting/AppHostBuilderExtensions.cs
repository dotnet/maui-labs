using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Maui.Animations;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Controls.Shapes;
#if !NET10_0
using Microsoft.Maui.Controls.Platform;
#endif
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;

namespace Microsoft.Maui.Platforms.Windows.UWP;

public static class AppHostBuilderExtensions
{
    public static MauiAppBuilder UseMauiAppUwp<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TApp>(this MauiAppBuilder builder)
        where TApp : class, IApplication
    {
        builder.UseMauiApp<TApp>();

        builder.Services.Replace(ServiceDescriptor.Singleton<IDispatcherProvider>(new UWPDispatcherProvider()));
        builder.Services.Replace(ServiceDescriptor.Scoped<IDispatcher>(services =>
            services.GetRequiredService<IDispatcherProvider>().GetForCurrentThread()!));

        builder.Services.Replace(ServiceDescriptor.Singleton<IFontRegistrar>(new UWPFontRegistrar()));
        builder.Services.RemoveAll<ITicker>();
        builder.Services.AddScoped<ITicker>(_ => new UWPTicker());

#if NET10_0
        UWPAlertProxy.Register(builder.Services);
#else
        builder.Services.TryAddSingleton<IAlertManagerSubscription, UWPAlertSubscription>();
        builder.Services.TryAddSingleton<IModalNavigationPlatformFactory, UWPModalNavigationPlatformFactory>();
#endif

        // Registered after UseMauiApp so these replace MAUI's platform-neutral handlers.
        builder.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<Application, ApplicationHandler>();
            handlers.AddHandler<Window, WindowHandler>();
            handlers.AddHandler<ContentPage, PageHandler>();
            handlers.AddHandler<ContentView, PageHandler>();
            handlers.AddHandler<NavigationPage, NavigationPageHandler>();
            handlers.AddHandler<TabbedPage, TabbedPageHandler>();
            handlers.AddHandler<FlyoutPage, FlyoutPageHandler>();
            handlers.AddHandler<Shell, ShellHandler>();
            handlers.AddHandler<Layout, LayoutHandler>();
            handlers.AddHandler<Label, LabelHandler>();
            handlers.AddHandler<Button, ButtonHandler>();
            handlers.AddHandler<Entry, EntryHandler>();
            handlers.AddHandler<Editor, EditorHandler>();
            handlers.AddHandler<Picker, PickerHandler>();
            handlers.AddHandler<CollectionView, CollectionViewHandler>();
            handlers.AddHandler<DatePicker, DatePickerHandler>();
            handlers.AddHandler<TimePicker, TimePickerHandler>();
            handlers.AddHandler<Microsoft.Maui.Controls.WebView, WebViewHandler>();
            handlers.AddHandler<Switch, SwitchHandler>();
            handlers.AddHandler<CheckBox, CheckBoxHandler>();
            handlers.AddHandler<Slider, SliderHandler>();
            handlers.AddHandler<ProgressBar, ProgressBarHandler>();
            handlers.AddHandler<ActivityIndicator, ActivityIndicatorHandler>();
            handlers.AddHandler<ScrollView, ScrollViewHandler>();
            handlers.AddHandler<Image, ImageHandler>();
            handlers.AddHandler<Border, BorderHandler>();
            handlers.AddHandler<Ellipse, ShapeViewHandler>();
            handlers.AddHandler<Line, ShapeViewHandler>();
            handlers.AddHandler<Polygon, ShapeViewHandler>();
            handlers.AddHandler<Polyline, ShapeViewHandler>();
            handlers.AddHandler<Rectangle, ShapeViewHandler>();
            handlers.AddHandler<RoundRectangle, ShapeViewHandler>();
            handlers.AddHandler<Microsoft.Maui.Controls.Shapes.Path, ShapeViewHandler>();
        });

        return builder;
    }
}
