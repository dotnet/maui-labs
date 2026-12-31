using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using GtkBlazorWebViewHandler = Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView.BlazorWebViewHandler;
using MauiBlazorWebView = Microsoft.AspNetCore.Components.WebView.Maui.BlazorWebView;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("MAUI app builder")]
public sealed class BlazorWebViewRegistrationTests
{
	[Fact]
	public void EarlierInitializer_ResolvesGtkHandlerBeforeFactoryCachesResult()
	{
		var builder = MauiApp.CreateBuilder();
		Type? earlyType = null;
		builder.Services.AddSingleton<IMauiInitializeService>(new HandlerProbe(type => earlyType = type));
		builder.UseMauiAppLinuxGtk4<Application>();
		builder.Services.AddMauiBlazorWebView();

		using var app = builder.Build();

		Assert.Equal(typeof(GtkBlazorWebViewHandler), earlyType);
		Assert.Equal(typeof(GtkBlazorWebViewHandler),
			app.Services.GetRequiredService<IMauiHandlersFactory>().GetHandlerType(typeof(MauiBlazorWebView)));
	}

	sealed class HandlerProbe(Action<Type?> record) : IMauiInitializeService
	{
		public void Initialize(IServiceProvider services) =>
			record(services.GetRequiredService<IMauiHandlersFactory>().GetHandlerType(typeof(MauiBlazorWebView)));
	}

	[Fact]
	public void AddLinuxGtk4BlazorWebView_RegistersSharedServicesAndGtkHandler()
	{
		var builder = MauiApp.CreateBuilder()
			.UseMauiAppLinuxGtk4<Application>();
		builder.Services.AddLinuxGtk4BlazorWebView();

		using var app = builder.Build();
		var handlers = app.Services.GetRequiredService<IMauiHandlersFactory>();

		Assert.Equal(typeof(GtkBlazorWebViewHandler), handlers.GetHandlerType(typeof(MauiBlazorWebView)));
	}

	[Fact]
	public void AddMauiBlazorWebView_AfterUseMauiApp_SelectsGtkHandler()
	{
		var builder = MauiApp.CreateBuilder()
			.UseMauiAppLinuxGtk4<Application>();
		builder.Services.AddMauiBlazorWebView();

		Assert.Equal(typeof(GtkBlazorWebViewHandler), HandlerFor(builder));
	}

	[Fact]
	public void AddMauiBlazorWebView_BeforeUseMauiApp_SelectsGtkHandler()
	{
		var builder = MauiApp.CreateBuilder();
		builder.Services.AddMauiBlazorWebView();
		builder.UseMauiAppLinuxGtk4<Application>();

		Assert.Equal(typeof(GtkBlazorWebViewHandler), HandlerFor(builder));
	}

#if NET11_0_OR_GREATER
	[Fact]
	public void UsePlatformHandler_WithGtkHandler_StillSelectsGtkHandler()
	{
		var builder = MauiApp.CreateBuilder()
			.UseMauiAppLinuxGtk4<Application>();
		builder.Services.AddMauiBlazorWebView().UsePlatformHandler<GtkBlazorWebViewHandler>();

		Assert.Equal(typeof(GtkBlazorWebViewHandler), HandlerFor(builder));
	}
#endif

	public sealed class CustomHandler : GtkBlazorWebViewHandler;

	public static TheoryData<string, bool> AppOverrides => new()
	{
		{ "type", true }, { "type", false },
		{ "factory", true }, { "factory", false },
		{ "concrete", true }, { "concrete", false },
	};

	// The app's own handler, registered as MAUI documents it (right after AddMauiBlazorWebView()), must stay
	// whichever of that pair and UseMauiAppLinuxGtk4() comes first.
	[Theory]
	[MemberData(nameof(AppOverrides))]
	public void AppHandlerOverride_IsKept(string kind, bool backendFirst)
	{
		var builder = MauiApp.CreateBuilder();
		if (backendFirst)
			builder.UseMauiAppLinuxGtk4<Application>();
		builder.Services.AddMauiBlazorWebView();
		builder.ConfigureMauiHandlers(handlers =>
		{
			switch (kind)
			{
				case "type": handlers.AddHandler(typeof(IBlazorWebView), typeof(CustomHandler)); break;
				case "factory": handlers.AddHandler<IBlazorWebView>(_ => new CustomHandler()); break;
				default: handlers.AddHandler(typeof(MauiBlazorWebView), typeof(CustomHandler)); break;
			}
		});
		if (!backendFirst)
			builder.UseMauiAppLinuxGtk4<Application>();

		using var app = builder.Build();
		var handler = app.Services.GetRequiredService<IMauiHandlersFactory>().GetHandler(typeof(MauiBlazorWebView));
		Assert.IsType<CustomHandler>(handler);
	}

	static Type? HandlerFor(MauiAppBuilder builder)
	{
		using var app = builder.Build();
		return app.Services.GetRequiredService<IMauiHandlersFactory>().GetHandlerType(typeof(MauiBlazorWebView));
	}
}
