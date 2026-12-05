using Foundation;
using LiteRtLm.CApi;
using UIKit;

namespace LiteRtLm.CatalystProbe;

public static class Program
{
	public static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}

[Register("AppDelegate")]
public class AppDelegate : UIApplicationDelegate
{
	public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
	{
		var home = Environment.GetEnvironmentVariable("LITERTLM_MODELS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "litert-spike");
		var backend = Enum.TryParse<LiteRtLmBackend>(Environment.GetEnvironmentVariable("LITERTLM_BACKEND"), true, out var b) ? b : LiteRtLmBackend.Default;
		var scenarios = Environment.GetEnvironmentVariable("LITERTLM_SCENARIOS")?.Split(',') ?? ["hello", "stream", "tools", "embed"];
		Task.Run(async () =>
		{
			try
			{
				Console.WriteLine($"START process={System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}");
				await Scenarios.RunAsync(Path.Combine(home, "models", "Qwen3.5-0.8B.litertlm"),
					Path.Combine(home, "embedding-models", "embeddinggemma-2-text-270m.litertlm"), backend, scenarios, Console.Out);
				Console.WriteLine("DONE");
			}
			catch (Exception e)
			{
				Console.WriteLine($"FAILED {e}");
			}
			Environment.Exit(0);
		});
		return true;
	}
}

[Register("SceneDelegate")]
public class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
	[Export("window")]
	public UIWindow? Window { get; set; }

	[Export("scene:willConnectToSession:options:")]
	public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
	{
		Window = new UIWindow((UIWindowScene)scene) { RootViewController = new UIViewController() };
		Window.MakeKeyAndVisible();
	}
}
