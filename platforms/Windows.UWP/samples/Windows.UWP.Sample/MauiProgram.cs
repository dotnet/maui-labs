using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.UWP;
using Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;
using Microsoft.Maui.Platforms.Windows.UWP.Essentials;

namespace UwpSample;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp() =>
        MauiApp.CreateBuilder()
            .UseMauiAppUwp<SampleApplication>()
            .UseUwpEssentials()
            .UseUwpBlazorWebView()
            .ConfigureFonts(fonts => fonts.AddFont("OpenSans-Regular.ttf", "OpenSans"))
            .Build();
}
