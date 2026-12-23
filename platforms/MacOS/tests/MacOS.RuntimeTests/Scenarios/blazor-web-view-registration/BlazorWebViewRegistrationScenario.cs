using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.MacOS.Hosting;
#if NET11_0_OR_GREATER
using MauiBlazorWebView = Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView;
#else
using MauiBlazorWebView = Microsoft.Maui.Platforms.MacOS.Controls.MacOSBlazorWebView;
#endif
using AppKitBlazorWebViewHandler = Microsoft.Maui.Platforms.MacOS.Handlers.BlazorWebViewHandler;

namespace MacOS.RuntimeTests.Scenarios;

static class BlazorWebViewRegistrationScenario
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(
        new("blazor-web-view-registration", ExpectedCases: 4, RunManaged: Run));

    static void Run(RuntimeTestContext context)
    {
        // The documented registration: nothing but the standard call (MAUI 11; MAUI 10 has its own control type).
        var standard = HandlerFor(MauiApp.CreateBuilder(), builder =>
        {
#if NET11_0_OR_GREATER
            builder.UseMauiAppMacOS<RegistrationApplication>();
            builder.Services.AddMauiBlazorWebView();
#else
            builder.UseMauiAppMacOS<RegistrationApplication>();
#endif
        });
        context.Assert(standard == typeof(AppKitBlazorWebViewHandler),
            "AddMauiBlazorWebView() alone selects the AppKit BlazorWebView handler.",
            "blazor-web-view-registration.add-maui-blazor-web-view");
        context.Pass("standard registration");

        // MAUI's registration must not win when it comes after the backend's.
        var reversed = HandlerFor(MauiApp.CreateBuilder(), builder =>
        {
#if NET11_0_OR_GREATER
            builder.Services.AddMauiBlazorWebView();
#endif
            builder.UseMauiAppMacOS<RegistrationApplication>();
        });
        context.Assert(reversed == typeof(AppKitBlazorWebViewHandler),
            "The AppKit handler is selected whichever of AddMauiBlazorWebView() and UseMauiAppMacOS() is first.",
            "blazor-web-view-registration.order");
        context.Pass("reversed order");

        // Existing apps keep calling the AppKit-specific registration, before or after the standard one.
        var legacyAfter = HandlerFor(MauiApp.CreateBuilder(), builder =>
        {
            builder.UseMauiAppMacOS<RegistrationApplication>();
#if NET11_0_OR_GREATER
            builder.Services.AddMauiBlazorWebView();
#endif
            builder.AddMacOSBlazorWebView();
        });
        var legacyBefore = HandlerFor(MauiApp.CreateBuilder(), builder =>
        {
            builder.UseMauiAppMacOS<RegistrationApplication>();
            builder.AddMacOSBlazorWebView();
#if NET11_0_OR_GREATER
            builder.Services.AddMauiBlazorWebView();
#endif
        });
        context.Assert(legacyAfter == typeof(AppKitBlazorWebViewHandler),
            "AddMacOSBlazorWebView() after AddMauiBlazorWebView() still selects the AppKit handler.",
            "blazor-web-view-registration.legacy-after");
        context.Assert(legacyBefore == typeof(AppKitBlazorWebViewHandler),
            "AddMacOSBlazorWebView() before AddMauiBlazorWebView() still selects the AppKit handler.",
            "blazor-web-view-registration.legacy-before");
        context.WriteJson("registration.json", new
        {
            standard = standard?.FullName,
            reversed = reversed?.FullName,
            legacyAfter = legacyAfter?.FullName,
            legacyBefore = legacyBefore?.FullName
        });
        context.Pass("legacy registration");

#if NET11_0_OR_GREATER
        // The app's own handler choice stays, as MAUI documents it (registered right after AddMauiBlazorWebView()),
        // whichever of that pair and UseMauiAppMacOS() comes first.
        foreach (var (name, register) in new (string, Action<MauiAppBuilder>)[]
        {
            ("IBlazorWebView handler type", b => b.ConfigureMauiHandlers(h => h.AddHandler(typeof(IBlazorWebView), typeof(CustomHandler)))),
            ("IBlazorWebView factory", b => b.ConfigureMauiHandlers(h => h.AddHandler<IBlazorWebView>(_ => new CustomHandler()))),
            ("concrete BlazorWebView handler", b => b.ConfigureMauiHandlers(h => h.AddHandler(typeof(MauiBlazorWebView), typeof(CustomHandler)))),
        })
        {
            foreach (var backendFirst in new[] { true, false })
            {
                var chosen = HandlerInstanceFor(MauiApp.CreateBuilder(), builder =>
                {
                    if (backendFirst)
                        builder.UseMauiAppMacOS<RegistrationApplication>();
                    builder.Services.AddMauiBlazorWebView();
                    register(builder);
                    if (!backendFirst)
                        builder.UseMauiAppMacOS<RegistrationApplication>();
                });
                context.Assert(chosen == typeof(CustomHandler),
                    $"The app's {name} is kept when UseMauiAppMacOS() comes {(backendFirst ? "first" : "last")} (got {chosen?.FullName}).",
                    "blazor-web-view-registration.app-override");
            }
        }
        context.Pass("app handler override");
#else
        context.Assert(true, "MAUI 10 has no standard BlazorWebView handler to override.");
        context.Pass("app handler override");
#endif
    }

    static Type? HandlerFor(MauiAppBuilder builder, Action<MauiAppBuilder> configure)
    {
        configure(builder);
        using var app = builder.Build();
        return app.Services.GetRequiredService<IMauiHandlersFactory>().GetHandlerType(typeof(MauiBlazorWebView));
    }

#if NET11_0_OR_GREATER
    static Type? HandlerInstanceFor(MauiAppBuilder builder, Action<MauiAppBuilder> configure)
    {
        configure(builder);
        using var app = builder.Build();
        return app.Services.GetRequiredService<IMauiHandlersFactory>().GetHandler(typeof(MauiBlazorWebView))?.GetType();
    }

    public sealed class CustomHandler : AppKitBlazorWebViewHandler;
#endif

    sealed class RegistrationApplication : Application;
}
