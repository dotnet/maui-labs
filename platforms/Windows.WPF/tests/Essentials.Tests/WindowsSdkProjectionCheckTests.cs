using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;

namespace Microsoft.Maui.Platforms.Windows.WPF.Essentials.Tests;

public sealed class WindowsSdkProjectionCheckTests
{
	// Essentials built against projection package 10.0.26100.87 references assembly version 10.0.26100.86;
	// package 10.0.26100.86 ships the same assembly version, so it must not be rejected.
	const string RequiredAssemblyVersion = "10.0.26100.86";
	const string PackageVersion = "10.0.26100.87";

	[Theory]
	[InlineData("10.0.17763.38", null, true)]
	[InlineData("10.0.26100.38", null, true)]
	[InlineData("10.0.26100.86", null, false)]
	[InlineData("10.0.26100.100", null, false)]
	[InlineData("10.0.17763.38", "MauiWpfSkipWindowsSdkVersionCheck=true", false)]
	[InlineData("10.0.17763.38", "DesignTimeBuild=true", false)]
	[InlineData("10.0.17763.38", "OutputType=Library", false)]
	[InlineData("10.0.17763.38", "OutputType=Exe", true)]
	[InlineData(null, null, false)]
	public void ProjectionOlderThanEssentialsReferenceFailsOnlyForAppBuilds(string? resolvedAssemblyVersion, string? property, bool expectError)
	{
		var (exitCode, output) = RunCheck(resolvedAssemblyVersion, property);

		if (expectError)
		{
			Assert.NotEqual(0, exitCode);
			Assert.Contains("MAUIWPF0001", output);
			Assert.Contains($"resolves {resolvedAssemblyVersion}", output);
			Assert.Contains($"<WindowsSdkPackageVersion>{PackageVersion}</WindowsSdkPackageVersion>", output);
		}
		else
		{
			Assert.True(exitCode == 0, output);
			Assert.DoesNotContain("MAUIWPF0001", output);
		}
	}

	// Only the projection that survives reference resolution decides what the app loads; an older
	// candidate @(Reference) that lost conflict resolution must not fail the build, and vice versa.
	[Theory]
	[InlineData("10.0.17763.38", "10.0.26100.86", false)]
	[InlineData("10.0.26100.86", "10.0.17763.38", true)]
	public void CheckUsesResolvedReferencePathNotCandidateReference(string candidateVersion, string resolvedVersion, bool expectError)
	{
		var (exitCode, output) = RunCheck(resolvedVersion, property: null, candidateVersion);

		Assert.Equal(expectError, output.Contains("MAUIWPF0001"));
		Assert.Equal(expectError, exitCode != 0);
	}

	static (int ExitCode, string Output) RunCheck(string? resolvedAssemblyVersion, string? property, string? candidateAssemblyVersion = null)
	{
		var dir = Directory.CreateTempSubdirectory("wpf-essentials-sdk-check-").FullName;
		try
		{
			var source = Path.Combine(AppContext.BaseDirectory, "BuildContracts",
				"Microsoft.Maui.Platforms.Windows.WPF.Essentials.targets");
			File.WriteAllText(Path.Combine(dir, "check.targets"), File.ReadAllText(source)
				.Replace("__WINDOWS_SDK_ASSEMBLY_VERSION__", RequiredAssemblyVersion)
				.Replace("__WINDOWS_SDK_VERSION__", PackageVersion));

			var items = "";
			if (resolvedAssemblyVersion is not null)
			{
				var projection = Path.Combine(dir, "resolved", "Microsoft.Windows.SDK.NET.dll");
				WriteEmptyAssembly(projection, "Microsoft.Windows.SDK.NET", Version.Parse(resolvedAssemblyVersion));
				items += $"""<ReferencePath Include="{projection}" />""";
			}
			if (candidateAssemblyVersion is not null)
			{
				var candidate = Path.Combine(dir, "candidate", "Microsoft.Windows.SDK.NET.dll");
				WriteEmptyAssembly(candidate, "Microsoft.Windows.SDK.NET", Version.Parse(candidateAssemblyVersion));
				items += $"""<Reference Include="{candidate}" />""";
			}

			File.WriteAllText(Path.Combine(dir, "probe.proj"), $"""
				<Project>
				  <PropertyGroup>
				    <OutputType>WinExe</OutputType>
				  </PropertyGroup>
				  <ItemGroup>
				    {items}
				  </ItemGroup>
				  <Target Name="ResolveAssemblyReferences" />
				  <Import Project="check.targets" />
				</Project>
				""");

			var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
			{
				WorkingDirectory = dir,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			foreach (var arg in new[] { "msbuild", "probe.proj", "-t:ResolveAssemblyReferences", "-nologo", "-nodeReuse:false" })
				psi.ArgumentList.Add(arg);
			if (property is not null)
				psi.ArgumentList.Add($"-p:{property}");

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

	static void WriteEmptyAssembly(string path, string name, Version version)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		var builder = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = version }, typeof(object).Assembly);
		builder.DefineDynamicModule(name);
		builder.Save(path);
	}
}
