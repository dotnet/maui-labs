using Microsoft.Maui.Platforms.MacOS.Hosting;

namespace MauiMacOSApp;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder.UseMauiAppMacOS<App>();

		return builder.Build();
	}
}
