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

	static Type? HandlerFor(MauiAppBuilder builder)
	{
		using var app = builder.Build();
		return app.Services.GetRequiredService<IMauiHandlersFactory>().GetHandlerType(typeof(MauiBlazorWebView));
	}
}
