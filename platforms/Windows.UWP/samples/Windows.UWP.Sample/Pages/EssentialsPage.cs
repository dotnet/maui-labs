using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;

namespace UwpSample.Pages;

public sealed class EssentialsPage : ContentPage
{
    public EssentialsPage()
    {
        Title = "Essentials";
        const string preferencesContainer = "UwpSample.Essentials";
        const string preferenceKey = "sample-text";
        var info = new Label { Text = "Show app, device and display information" };
        var show = new Button { Text = "Show Essentials information" };
        show.Clicked += (_, _) =>
        {
            try
            {
                var display = DeviceDisplay.Current.MainDisplayInfo;
                info.Text = $"{AppInfo.Current.Name} {AppInfo.Current.VersionString}\n" +
                    $"{DeviceInfo.Current.Platform} / {DeviceInfo.Current.Idiom} / {DeviceInfo.Current.VersionString}\n" +
                    $"{display.Width} x {display.Height}, density {display.Density:F2}\n" +
                    $"App data: {FileSystem.Current.AppDataDirectory}";
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException
                or UnauthorizedAccessException or InvalidOperationException)
            {
                info.Text = $"Essentials error: {exception.Message}";
            }
        };
        var preference = new Entry
        {
            Placeholder = "Preference (persists across restarts)",
            Text = Preferences.Default.Get(preferenceKey, string.Empty, preferencesContainer),
        };
        var save = new Button { Text = "Save preference" };
        save.Clicked += (_, _) =>
        {
            Preferences.Default.Set(preferenceKey, preference.Text, preferencesContainer);
            info.Text = "Preference saved. Restart the app to check persistence.";
        };
        var clear = new Button { Text = "Remove preference" };
        clear.Clicked += (_, _) =>
        {
            Preferences.Default.Remove(preferenceKey, preferencesContainer);
            preference.Text = string.Empty;
            info.Text = "Preference removed.";
        };
        Content = SamplePageLayout.Scroll(show, info, preference, save, clear);
    }
}
