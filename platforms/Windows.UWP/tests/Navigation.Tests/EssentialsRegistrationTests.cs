using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.UWP.Essentials;
using Microsoft.Maui.Storage;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

[CollectionDefinition("Essentials facade tests", DisableParallelization = true)]
public sealed class EssentialsFacadeCollection;

[Collection("Essentials facade tests")]
public class EssentialsRegistrationTests
{
    [Fact]
    public void UseUwpEssentials_BridgesFacadesAndPreservesOverrides()
    {
        var existing = new UWPPreferences();
        var builder = MauiApp.CreateBuilder();
        builder.Services.AddSingleton<IPreferences>(existing);
        builder.UseUwpEssentials().UseUwpEssentials();
        using var app = builder.Build();

        Assert.Same(existing, app.Services.GetRequiredService<IPreferences>());
        Assert.Same(existing, Preferences.Default);
        Assert.Same(app.Services.GetRequiredService<IAppInfo>(), AppInfo.Current);
        Assert.Same(app.Services.GetRequiredService<IDeviceInfo>(), DeviceInfo.Current);
        Assert.Same(app.Services.GetRequiredService<IDeviceDisplay>(), DeviceDisplay.Current);
        Assert.Same(app.Services.GetRequiredService<IFileSystem>(), FileSystem.Current);
    }
}
