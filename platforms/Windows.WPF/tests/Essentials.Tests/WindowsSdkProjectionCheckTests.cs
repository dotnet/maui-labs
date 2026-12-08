using System.Diagnostics;

namespace Microsoft.Maui.Platforms.Windows.WPF.Essentials.Tests;

public sealed class WindowsSdkProjectionCheckTests
{
	const string RequiredVersion = "10.0.26100.87";

	[Theory]
	[InlineData("10.0.17763.87", null, true)]
	[InlineData("10.0.26100.38", null, true)]
	[InlineData("10.0.26100.87", null, false)]
	[InlineData("10.0.26100.87-preview", null, false)]
	[InlineData("10.0.26100.100", null, false)]
	[InlineData("10.0.17763.87", "true", false)]
	public void ProjectionOlderThanEssentialsBuildFailsUnlessOptedOut(string resolvedVersion, string? skipCheck, bool expectError)
	{
		var (exitCode, output) = RunCheck(resolvedVersion, skipCheck);

		if (expectError)
		{
			Assert.NotEqual(0, exitCode);
			Assert.Contains("MAUIWPF0001", output);
			Assert.Contains($"<WindowsSdkPackageVersion>{RequiredVersion}</WindowsSdkPackageVersion>", output);
		}
		else
		{
			Assert.True(exitCode == 0, output);
			Assert.DoesNotContain("MAUIWPF0001", output);
		}
	}

	static (int ExitCode, string Output) RunCheck(string resolvedVersion, string? skipCheck)
	{
		var dir = Directory.CreateTempSubdirectory("wpf-essentials-sdk-check-").FullName;
		try
		{
			var source = Path.Combine(AppContext.BaseDirectory, "BuildContracts",
				"Microsoft.Maui.Platforms.Windows.WPF.Essentials.targets");
			File.WriteAllText(Path.Combine(dir, "check.targets"),
				File.ReadAllText(source).Replace("__WINDOWS_SDK_VERSION__", RequiredVersion));
			File.WriteAllText(Path.Combine(dir, "probe.proj"), $"""
				<Project>
				  <ItemGroup>
				    <TargetingPack Include="Microsoft.NETCore.App" NuGetPackageVersion="11.0.0" />
				    <TargetingPack Include="Microsoft.Windows.SDK.NET.Ref" NuGetPackageVersion="{resolvedVersion}" />
				  </ItemGroup>
				  <Target Name="ProcessFrameworkReferences" />
				  <Import Project="check.targets" />
				</Project>
				""");

			var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
			{
				WorkingDirectory = dir,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			foreach (var arg in new[] { "msbuild", "probe.proj", "-t:ProcessFrameworkReferences", "-nologo", "-nodeReuse:false" })
				psi.ArgumentList.Add(arg);
			if (skipCheck is not null)
				psi.ArgumentList.Add($"-p:MauiWpfSkipWindowsSdkVersionCheck={skipCheck}");

			using var process = Process.Start(psi)!;
			var stdout = process.StandardOutput.ReadToEndAsync();
			var stderr = process.StandardError.ReadToEndAsync();
			Assert.True(process.WaitForExit(120_000), "dotnet msbuild timed out");
			return (process.ExitCode, stdout.Result + stderr.Result);
		}
		finally
		{
			Directory.Delete(dir, recursive: true);
		}
	}
}
