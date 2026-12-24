using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Components.WebView;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

public sealed class BlazorStaticAssetsBuildTests
{
	[Fact]
	public void BlazorWebViewScript_IsCopiedNextToTheApp()
	{
		var script = Path.Combine(AppContext.BaseDirectory, "wwwroot", "_framework", "blazor.webview.js");
		Assert.True(File.Exists(script), "The build output must carry _framework/blazor.webview.js in wwwroot.");
		Assert.True(new FileInfo(script).Length > 10_000);
	}

	[Fact]
	public async Task ClassLibrariesWithSameNamedAssets_DoNotBreakTheAppsPublish()
	{
		// The Razor class libraries import the targets as a library that references the BlazorWebView package would.
		// They must leave their assets to the app's own static web assets pipeline, which puts them under _content/<library>.
		var work = Path.Combine(Path.GetTempPath(), "gtk-blazor-rcl-" + Guid.NewGuid().ToString("N"));
		try
		{
			var targets = Path.Combine(AppContext.BaseDirectory, "BuildContracts",
				"Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView.targets");
			Assert.True(File.Exists(targets));
			var webView = typeof(WebViewManager).Assembly;
			var tfm = $"net{Environment.Version.Major}.0";
			var version = webView.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
			// The test project restored this package, so the global packages folder is itself a valid feed and the
			// nested restore needs no network or user feed.
			var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
				?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
			Assert.True(Directory.Exists(Path.Combine(packages, "microsoft.aspnetcore.components.webview", version)),
				$"Microsoft.AspNetCore.Components.WebView {version} is not in {packages}.");
			Directory.CreateDirectory(work);
			File.WriteAllText(Path.Combine(work, "NuGet.config"),
				"<configuration><packageSources><clear />" +
				$"<add key=\"packages\" value=\"{packages}\" />" +
				"</packageSources></configuration>");
			foreach (var library in new[] { "LibA", "LibB" })
			{
				Directory.CreateDirectory(Path.Combine(work, library, "wwwroot", "css"));
				File.WriteAllText(Path.Combine(work, library, "wwwroot", "css", "site.css"), $"/* {library} */");
				File.WriteAllText(Path.Combine(work, library, $"{library}.csproj"),
					$"<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><PropertyGroup><TargetFramework>{tfm}</TargetFramework></PropertyGroup>" +
					$"<Import Project=\"{targets}\" /></Project>");
			}
			Directory.CreateDirectory(Path.Combine(work, "App", "wwwroot"));
			File.WriteAllText(Path.Combine(work, "App", "wwwroot", "index.html"), "<html></html>");
			File.WriteAllText(Path.Combine(work, "App", "Program.cs"), "sealed class Program { static void Main() { } }");
			File.WriteAllText(Path.Combine(work, "App", "App.csproj"),
				$"<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><PropertyGroup><TargetFramework>{tfm}</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>" +
				$"<ItemGroup><PackageReference Include=\"Microsoft.AspNetCore.Components.WebView\" Version=\"{version}\" /></ItemGroup>" +
				"<ItemGroup><ProjectReference Include=\"../LibA/LibA.csproj\" /><ProjectReference Include=\"../LibB/LibB.csproj\" /></ItemGroup>" +
				$"<Import Project=\"{targets}\" /></Project>");

			var output = Path.Combine(work, "out");
			var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
			{
				WorkingDirectory = Path.Combine(work, "App"),
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			// No apphost: only the published wwwroot matters, and the offline feed may lack the host pack for this TFM.
			foreach (var argument in new[] { "publish", "-o", output, "-nologo", "-v:q", "-p:UseAppHost=false" })
				info.ArgumentList.Add(argument);
			// A test host started by `dotnet test` leaks MSBuild settings that must not steer this nested build.
			foreach (var name in info.Environment.Keys.Where(key => key.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
				info.Environment.Remove(name);
			info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

			using var process = Process.Start(info)!;
			var text = process.StandardOutput.ReadToEndAsync();
			var errors = process.StandardError.ReadToEndAsync();
			Assert.True(process.WaitForExit(TimeSpan.FromMinutes(5)), "dotnet publish did not finish.");
			var standardOutput = await text;
			var standardError = await errors;
			Assert.True(process.ExitCode == 0, $"dotnet publish failed:{Environment.NewLine}{standardOutput}{standardError}");

			Assert.Equal("/* LibA */", File.ReadAllText(Path.Combine(output, "wwwroot", "_content", "LibA", "css", "site.css")));
			Assert.Equal("/* LibB */", File.ReadAllText(Path.Combine(output, "wwwroot", "_content", "LibB", "css", "site.css")));
			Assert.True(File.Exists(Path.Combine(output, "wwwroot", "_framework", "blazor.webview.js")));
		}
		finally
		{
			if (Directory.Exists(work))
				Directory.Delete(work, recursive: true);
		}
	}
}

[Collection("GTK runtime")]
public sealed class BlazorStaticAssetsRuntimeTests
{
	[GtkRuntimeFact]
	public void RelocatedWwwroot_ServesBlazorWebViewScript()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		// Only the copied wwwroot moves: no build manifest of absolute paths can point back at the build output.
		var root = Path.Combine(Path.GetTempPath(), "gtk-blazor-relocated-" + Guid.NewGuid().ToString("N"));
		var source = Path.Combine(AppContext.BaseDirectory, "wwwroot");
		Assert.True(Directory.Exists(source), "The build output must carry a wwwroot folder.");
		CopyDirectory(source, root);
		File.WriteAllText(Path.Combine(root, "index.html"),
			"<html><body><div id='app'>Loading...</div><script src='_framework/blazor.webview.js' autostart='false'></script></body></html>");
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		using var view = new GtkBlazorWebView(app.Services);
		using var window = Gtk.Window.New();
		var webView = Assert.IsType<WebKit.WebView>(view.Widget);
		view.Widget.SetSizeRequest(300, 200);
		window.SetChild(webView);
		window.Present();
		try
		{
			view.HostPage = Path.Combine(root, "index.html");
			Until(() => Evaluate(webView, "typeof Blazor") == "object");
		}
		finally
		{
			window.SetChild(null);
			window.Destroy();
			Directory.Delete(root, recursive: true);
		}
	}

	static void CopyDirectory(string source, string target)
	{
		Directory.CreateDirectory(target);
		foreach (var file in Directory.GetFiles(source))
			File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
		foreach (var directory in Directory.GetDirectories(source))
			CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
	}

	static string? Evaluate(WebKit.WebView webView, string script)
	{
		try
		{
			var evaluation = webView.EvaluateJavaScriptToStringAsync(script);
			Until(() => evaluation.IsCompleted);
			return evaluation.GetAwaiter().GetResult();
		}
		catch (InvalidOperationException)
		{
			return null;
		}
	}

	static void Until(Func<bool> condition)
	{
		var timer = Stopwatch.StartNew();
		while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(20))
		{
			g_main_context_iteration(IntPtr.Zero, false);
			Thread.Sleep(1);
		}
		Assert.True(condition(), "The relocated BlazorWebView did not load blazor.webview.js.");
	}

	[DllImport("libglib-2.0.so.0")]
	static extern bool g_main_context_iteration(IntPtr context, bool mayBlock);
}
