using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32.SafeHandles;
#if IOS || MACCATALYST
using Foundation;
using UIKit;
#endif

namespace Microsoft.Maui.Testing;

internal static class MauiTestAppleHost
{
    private static readonly TimeSpan WindowSceneTimeLimit = TimeSpan.FromSeconds(30);

#if IOS || MACCATALYST
    // Call on the UI thread: a scene can't connect between the observer and the first check.
    public static Task ObserveWindowScene(UIApplication application)
    {
        // Asynchronous continuations keep the tests off the UI thread, which posts the notification.
        var connectedSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        NSNotificationCenter.DefaultCenter.AddObserver(UIScene.WillConnectNotification, _ => CompleteIfConnected());
        // Already there when called from WillConnect, or on iOS 26 and earlier without a scene manifest.
        CompleteIfConnected();
        return connectedSource.Task;

        // Not the notification's scene: Mac Catalyst also posts it for scenes that never join the app.
        void CompleteIfConnected()
        {
            if (application.ConnectedScenes.ToArray().OfType<UIWindowScene>().Any())
            {
                connectedSource.TrySetResult();
            }
        }
    }
#endif

    public static void Run(MauiTestApp application, Task windowSceneTask)
    {
        var consumer = new MauiTestResultConsumer();
        consumer.TestCompleted += result =>
            Console.WriteLine($"[{result.Outcome.ToUpperInvariant()}] {result.Name}");

        _ = Task.Run(async () =>
        {
            try
            {
                await WaitForWindowSceneAsync(windowSceneTask, WindowSceneTimeLimit);
                var documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                var options = application.Services.GetRequiredService<MauiTestAppOptions>();
                var resultsPath = Path.Combine(documentsPath, options.ResultsDirectoryName);
                var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
                var result = await application.RunAsync(args, resultsPath, consumer);
                Console.WriteLine(
                    $"Results: passed={result.Passed}, failed={result.Failed}, skipped={result.Skipped}");
                Console.WriteLine($"TRX report: {result.TrxReportPath}");
                // Console adds a log prefix on Apple platforms, and the test launcher then misses the line.
                using (var standardOutput = new FileStream(new SafeFileHandle(1, ownsHandle: false), FileAccess.Write))
                {
                    WriteResultsPathForTestLauncher(standardOutput, result.TrxReportPath);
                }

                Environment.Exit(result.ExitCode);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error running tests: {ex}");
                Environment.Exit(1);
            }
        });
    }

    internal static async Task WaitForWindowSceneAsync(Task windowSceneTask, TimeSpan timeLimit)
    {
        try
        {
            await windowSceneTask.WaitAsync(timeLimit);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"No window scene connected within {timeLimit.TotalSeconds} seconds, so no tests ran."),
                ex);
        }
    }

    internal static void WriteResultsPathForTestLauncher(Stream standardOutput, string? trxReportPath)
    {
        if (trxReportPath is not null)
        {
            standardOutput.Write(Encoding.UTF8.GetBytes($"TEST_RESULT: resultsPath={trxReportPath}\n"));
        }
    }
}
