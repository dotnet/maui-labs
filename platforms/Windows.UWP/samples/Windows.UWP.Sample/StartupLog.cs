using System.Diagnostics;
using ApplicationData = global::Windows.Storage.ApplicationData;

namespace UwpSample;

static class StartupLog
{
    public static void Write(Exception exception)
    {
        Debug.WriteLine(exception);

        string folder;
        try
        {
            folder = ApplicationData.Current.LocalFolder.Path;
        }
        catch (InvalidOperationException)
        {
            // The process has no package identity, for example when the exe is run directly.
            folder = Path.GetTempPath();
        }

        File.AppendAllText(Path.Combine(folder, "maui-uwp-sample.log"), $"{DateTimeOffset.Now:O} {exception}{Environment.NewLine}");
    }
}
