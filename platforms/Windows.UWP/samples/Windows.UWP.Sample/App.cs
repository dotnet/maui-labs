using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.UWP;

namespace UwpSample;

public partial class App : MauiUWPApplication
{
    static void Main(string[] args)
    {
        global::WinRT.ComWrappersSupport.InitializeComWrappers();
        global::Windows.UI.Xaml.Application.Start(_ => new App());
    }

    protected override MauiApp CreateMauiApp() =>
        MauiApp.CreateBuilder().UseMauiAppUwp<SampleApplication>().Build();
}
