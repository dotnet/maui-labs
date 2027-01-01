using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Maui.ApplicationModel;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Core;
using Windows.UI.Xaml;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

public sealed class UWPAppInfo : IAppInfo
{
    public string PackageName => Package.Current.Id.Name;
    public string Name => Package.Current.DisplayName;
    public Version Version
    {
        get
        {
            var value = Package.Current.Id.Version;
            return new Version(value.Major, value.Minor, value.Build, value.Revision);
        }
    }
    public string VersionString => Version.ToString();
    public string BuildString => Version.Revision.ToString(CultureInfo.InvariantCulture);
    public AppPackagingModel PackagingModel => AppPackagingModel.Packaged;
    public LayoutDirection RequestedLayoutDirection =>
        CultureInfo.CurrentCulture.TextInfo.IsRightToLeft ? LayoutDirection.RightToLeft : LayoutDirection.LeftToRight;
    public AppTheme RequestedTheme
    {
        get
        {
            if (!CoreApplication.MainView.CoreWindow.Dispatcher.HasThreadAccess)
                return AppTheme.Unspecified;
            return Application.Current.RequestedTheme == ApplicationTheme.Dark ? AppTheme.Dark : AppTheme.Light;
        }
    }

    public async void ShowSettingsUI()
    {
        try
        {
            if (!await global::Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:appsfeatures-app")))
                Trace.TraceWarning("Windows could not open the app settings page.");
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException)
        {
            Trace.TraceError("Windows could not open the app settings page: {0}", exception);
        }
    }
}
