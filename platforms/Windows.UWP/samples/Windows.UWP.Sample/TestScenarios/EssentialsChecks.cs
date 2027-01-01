#if DEBUG
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.UWP;
using Microsoft.Maui.Platforms.Windows.UWP.Essentials;
using Microsoft.Maui.Storage;
using Windows.UI.Xaml;

namespace UwpSample.TestScenarios;

static class EssentialsChecks
{
    const string PersistenceContainer = "UwpSample.Essentials.Regression.Persistence";
    const string PersistenceKey = "restart-check";

    public static void RunWhenLoaded(string mode = "")
    {
        var root = (FrameworkElement)global::Windows.UI.Xaml.Window.Current.Content;
        if (root.IsLoaded)
            Run(mode);
        else
            root.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            root.Loaded -= OnLoaded;
            Run(mode);
        }
    }

    static void Run(string mode)
    {
        var report = new StringBuilder();
        var preferences = Preferences.Default;
        var testContainer = "UwpSample.Essentials.Regression." + Guid.NewGuid().ToString("N");
        try
        {
            var services = ((MauiUWPApplication)global::Windows.UI.Xaml.Application.Current).Services;
            Check(ReferenceEquals(AppInfo.Current, services.GetRequiredService<IAppInfo>()), "AppInfo facade uses DI");
            Check(ReferenceEquals(DeviceInfo.Current, services.GetRequiredService<IDeviceInfo>()), "DeviceInfo facade uses DI");
            Check(ReferenceEquals(DeviceDisplay.Current, services.GetRequiredService<IDeviceDisplay>()), "DeviceDisplay facade uses DI");
            Check(ReferenceEquals(FileSystem.Current, services.GetRequiredService<IFileSystem>()), "FileSystem facade uses DI");
            Check(ReferenceEquals(preferences, services.GetRequiredService<IPreferences>()), "Preferences facade uses DI");

            var builder = MauiApp.CreateBuilder();
            builder.Services.AddSingleton(preferences);
            builder.UseUwpEssentials();
            using (var provider = builder.Services.BuildServiceProvider())
                Check(ReferenceEquals(preferences, provider.GetRequiredService<IPreferences>()), "Explicit DI override is preserved");

            Check(!string.IsNullOrEmpty(AppInfo.Current.PackageName) && AppInfo.Current.Version.Major >= 0,
                "Package identity is available");
            Check(DeviceInfo.Current.Platform == DevicePlatform.Create("UWP"), "Device platform identifies UWP");
            Check(DeviceInfo.Current.Version.Major > 0, "Device OS version is available");
            var display = DeviceDisplay.Current.MainDisplayInfo;
            Check(display.Width > 0 && display.Height > 0 && display.Density > 0, "Display dimensions and density are available");
            EventHandler<DisplayInfoChangedEventArgs> listener = (_, _) => { };
            DeviceDisplay.Current.MainDisplayInfoChanged += listener;
            DeviceDisplay.Current.MainDisplayInfoChanged -= listener;
            var previousKeepAwake = DeviceDisplay.Current.KeepScreenOn;
            try
            {
                DeviceDisplay.Current.KeepScreenOn = true;
                DeviceDisplay.Current.KeepScreenOn = true;
                Check(DeviceDisplay.Current.KeepScreenOn, "Repeated keep-awake requests are balanced");
                DeviceDisplay.Current.KeepScreenOn = false;
                DeviceDisplay.Current.KeepScreenOn = false;
                Check(!DeviceDisplay.Current.KeepScreenOn, "Repeated keep-awake releases are balanced");
            }
            finally
            {
                DeviceDisplay.Current.KeepScreenOn = previousKeepAwake;
            }

            Check(Directory.Exists(FileSystem.Current.AppDataDirectory), "App data directory exists");
            Check(Directory.Exists(FileSystem.Current.CacheDirectory), "Cache directory exists");
            Check(FileSystem.Current.AppPackageFileExistsAsync("Assets/Picture.png").GetAwaiter().GetResult(), "Nested package asset exists");
            using (var stream = FileSystem.Current.OpenAppPackageFileAsync("Assets/Picture.png").GetAwaiter().GetResult())
                Check(stream.ReadByte() >= 0, "Package asset can be read");
            Check(!FileSystem.Current.AppPackageFileExistsAsync("Assets/missing-essentials-check.png").GetAwaiter().GetResult(),
                "Missing package asset returns false");

            preferences.Set("text", "hello", testContainer);
            preferences.Set("bool", true, testContainer);
            preferences.Set("int", 42, testContainer);
            preferences.Set("long", 1234567890123L, testContainer);
            preferences.Set("float", 1.25f, testContainer);
            preferences.Set("double", 2.5, testContainer);
            var date = new DateTime(2024, 5, 6, 12, 30, 45, DateTimeKind.Utc).AddTicks(123);
            var offset = new DateTimeOffset(2024, 5, 6, 12, 30, 45, TimeSpan.FromHours(5.5)).AddTicks(123);
            preferences.Set("date", date, testContainer);
            preferences.Set("offset", offset, testContainer);
            Check(preferences.Get("text", "", testContainer) == "hello" &&
                preferences.Get("bool", false, testContainer) &&
                preferences.Get("int", 0, testContainer) == 42 &&
                preferences.Get("long", 0L, testContainer) == 1234567890123L &&
                preferences.Get("float", 0f, testContainer) == 1.25f &&
                preferences.Get("double", 0d, testContainer) == 2.5 &&
                preferences.Get("date", DateTime.MinValue, testContainer).ToBinary() == date.ToBinary() &&
                preferences.Get("offset", DateTimeOffset.MinValue, testContainer).EqualsExact(offset),
                "Preference types round trip");
            Check(!preferences.ContainsKey("text", testContainer + ".other"), "Preference containers are isolated");
            preferences.Set<string?>("text", null, testContainer);
            Check(!preferences.ContainsKey("text", testContainer), "Null removes a string preference");

            if (mode == "write")
            {
                preferences.Set(PersistenceKey, "written-before-restart", PersistenceContainer);
                report.AppendLine("Restart and run --essentials-read-tests to check persistence.");
            }
            else if (mode == "read")
            {
                Check(preferences.Get(PersistenceKey, "", PersistenceContainer) == "written-before-restart",
                    "Preference survives restart");
                global::Windows.Storage.ApplicationData.Current.LocalSettings.DeleteContainer(PersistenceContainer);
            }

            report.AppendLine("PASS");
        }
        catch (Exception exception)
        {
            report.AppendLine($"FAIL: {exception}");
        }
        finally
        {
            try
            {
                var settings = global::Windows.Storage.ApplicationData.Current.LocalSettings;
                settings.DeleteContainer(testContainer);
                settings.DeleteContainer(testContainer + ".other");
            }
            catch (Exception exception)
            {
                report.AppendLine($"FAIL: cleanup: {exception}");
            }
        }
        File.WriteAllText(Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path,
            "essentials-checks.log"), report.ToString());

        void Check(bool condition, string name)
        {
            report.AppendLine($"{(condition ? "PASS" : "FAIL")}: {name}");
            if (!condition)
                throw new InvalidOperationException(name);
        }
    }
}
#endif
