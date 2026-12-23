// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Maui.Cli.Errors;
using Microsoft.Maui.Cli.Providers.Android;
using Microsoft.Maui.Cli.Services;
using Microsoft.Maui.Cli.Utils;
using Xunit;

namespace Microsoft.Maui.Cli.UnitTests;

public class ProcessRunnerTests
{
	[Fact]
	public void SanitizeArg_NullInput_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ProcessRunner.SanitizeArg(null!));
	}

	[Theory]
	[InlineData(";")]
	[InlineData("&")]
	[InlineData("|")]
	[InlineData("`")]
	[InlineData("$")]
	[InlineData("\n")]
	[InlineData("\r")]
	[InlineData("\0")]
	public void SanitizeArg_ForbiddenCharacter_ThrowsArgumentException(string forbidden)
	{
		var ex = Assert.Throws<ArgumentException>(() => ProcessRunner.SanitizeArg($"test{forbidden}value"));
		Assert.Contains("forbidden characters", ex.Message);
	}

	[Fact]
	public void SanitizeArg_CommandInjection_ThrowsArgumentException()
	{
		Assert.Throws<ArgumentException>(() => ProcessRunner.SanitizeArg("test; rm -rf /"));
		Assert.Throws<ArgumentException>(() => ProcessRunner.SanitizeArg("test && evil"));
		Assert.Throws<ArgumentException>(() => ProcessRunner.SanitizeArg("test | cat /etc/passwd"));
		Assert.Throws<ArgumentException>(() => ProcessRunner.SanitizeArg("$(whoami)"));
		Assert.Throws<ArgumentException>(() => ProcessRunner.SanitizeArg("`whoami`"));
	}

	[Fact]
	public void SanitizeArg_ValueWithSpaces_ReturnsUnchanged()
	{
		var result = ProcessRunner.SanitizeArg("hello world");
		Assert.Equal("hello world", result);
	}

	[Fact]
	public void SanitizeArg_SimpleValue_ReturnsUnchanged()
	{
		Assert.Equal("emulator-5554", ProcessRunner.SanitizeArg("emulator-5554"));
		Assert.Equal("ActivityManager:I", ProcessRunner.SanitizeArg("ActivityManager:I"));
		Assert.Equal("test123", ProcessRunner.SanitizeArg("test123"));
	}

	[Fact]
	public void SanitizeArg_EmptyString_ReturnsEmpty()
	{
		Assert.Equal("", ProcessRunner.SanitizeArg(""));
	}

	// Forward slashes keep the paths valid for Path on every OS.
	[Theory]
	[InlineData("C:/Program Files/dotnet/dotnet.exe", "C:/tools/maui/maui.dll", true)] // dotnet maui.dll ...
	[InlineData("/usr/local/share/dotnet/dotnet", "/tools/maui/maui.dll", true)]
	[InlineData("C:/tools/maui.exe", "C:/tools/maui/maui.dll", false)] // apphost, .NET 8/10 report the dll
	[InlineData("C:/tools/maui.exe", "C:/tools/maui.exe", false)] // apphost, .NET 11 reports the exe
	public void GetRelaunchArguments_KeepsTheEntryAssemblyOnlyUnderTheDotnetHost(string processPath, string entryPoint, bool keepsEntryPoint)
	{
		string[] commandLine = [entryPoint, "android", "sdk", "install", "platform-tools"];

		Assert.Equal(keepsEntryPoint ? commandLine : commandLine[1..], ProcessRunner.GetRelaunchArguments(processPath, commandLine));
	}

	[Fact]
	public async Task RunAsync_CallbackException_DoesNotFailProcess()
	{
		var result = await ProcessRunner.RunAsync(
			"dotnet",
			["--version"],
			onOutputData: _ => throw new InvalidOperationException("boom"));

		Assert.True(result.Success);
		Assert.NotEmpty(result.StandardOutput);
	}

	[Fact]
	public async Task RunAsync_CallerCancellation_TerminatesChildProcess()
	{
		var marker = Path.Combine(Path.GetTempPath(), $"process-runner-survived-{Guid.NewGuid():N}.txt");
		var (fileName, args) = OperatingSystem.IsWindows()
			? (
				Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.Windows),
					"System32",
					"WindowsPowerShell",
					"v1.0",
					"powershell.exe"),
				new[]
				{
					"-NoProfile",
					"-Command",
					$"Start-Sleep -Seconds 2; Set-Content -LiteralPath '{marker.Replace("'", "''", StringComparison.Ordinal)}' -Value survived"
				})
			: (
				"/bin/sh",
				new[] { "-c", $"sleep 2; echo survived > '{marker.Replace("'", "'\\''", StringComparison.Ordinal)}'" });

		using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

		await Assert.ThrowsAnyAsync<OperationCanceledException>(
			() => ProcessRunner.RunAsync(fileName, args, cancellationToken: cancellation.Token));

		await Task.Delay(TimeSpan.FromSeconds(3));
		Assert.False(File.Exists(marker), "The cancelled child process continued running.");
	}
}

public class DoctorServiceParseCommandTests
{
	[Fact]
	public void ParseCommand_SingleWord_ReturnsFileNameOnly()
	{
		var (fileName, args) = DoctorService.ParseCommand("dotnet");
		Assert.Equal("dotnet", fileName);
		Assert.Empty(args);
	}

	[Fact]
	public void ParseCommand_MultipleWords_SplitsCorrectly()
	{
		var (fileName, args) = DoctorService.ParseCommand("dotnet workload install maui");
		Assert.Equal("dotnet", fileName);
		Assert.Equal(new[] { "workload", "install", "maui" }, args);
	}

	[Fact]
	public void ParseCommand_QuotedExecutable_SplitsCorrectly()
	{
		var (fileName, args) = DoctorService.ParseCommand("\"C:\\Program Files\\tool.exe\" --flag value");
		Assert.Equal("C:\\Program Files\\tool.exe", fileName);
		Assert.Equal(new[] { "--flag", "value" }, args);
	}

	[Fact]
	public void ParseCommand_QuotedExecutableOnly_ReturnsEmptyArgs()
	{
		var (fileName, args) = DoctorService.ParseCommand("\"my tool\"");
		Assert.Equal("my tool", fileName);
		Assert.Empty(args);
	}

	[Theory]
	[InlineData("maui android jdk install", "maui", "android,jdk,install")]
	[InlineData("maui android install --accept-licenses", "maui", "android,install,--accept-licenses")]
	[InlineData("maui android sdk install platform-tools", "maui", "android,sdk,install,platform-tools")]
	[InlineData("maui android sdk accept-licenses", "maui", "android,sdk,accept-licenses")]
	[InlineData("xcode-select --install", "xcode-select", "--install")]
	public void ParseCommand_RealFixCommands_SplitsCorrectly(string command, string expectedFile, string expectedArgs)
	{
		var (fileName, args) = DoctorService.ParseCommand(command);
		Assert.Equal(expectedFile, fileName);
		Assert.Equal(expectedArgs.Split(','), args);
	}

	[Fact]
	public void ParseCommand_WhitespaceAroundCommand_TrimsCorrectly()
	{
		var (fileName, args) = DoctorService.ParseCommand("  dotnet  build  ");
		Assert.Equal("dotnet", fileName);
		Assert.Equal(new[] { "build" }, args);
	}
}

public class JdkManagerValidateInstallPathTests
{
	[Fact]
	public void ValidateInstallPath_HomeDirectory_Throws()
	{
		var homePath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		var ex = Assert.Throws<MauiToolException>(() => JdkManager.ValidateInstallPath(homePath));
		Assert.Contains("home directory", ex.Message);
	}

	[Theory]
	[InlineData("/")]
	[InlineData("/usr")]
	[InlineData("/bin")]
	[InlineData("/etc")]
	[InlineData("/tmp")]
	public void ValidateInstallPath_SystemDirectories_Throws(string path)
	{
		if (OperatingSystem.IsWindows())
			return; // Unix paths on Windows resolve differently

		var ex = Assert.Throws<MauiToolException>(() => JdkManager.ValidateInstallPath(path));
		Assert.Contains("system directory", ex.Message, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void ValidateInstallPath_ShallowPath_Throws()
	{
		// A 2-segment path like "/Users/foo" or "C:\Users" should be rejected
		// On Windows, "C:\Users" matches a known system directory; on Unix, "/Users" is too shallow
		var shallowPath = OperatingSystem.IsWindows() ? "C:\\Users" : "/Users";
		var ex = Assert.Throws<MauiToolException>(() => JdkManager.ValidateInstallPath(shallowPath));
		Assert.True(
			ex.Message.Contains("too shallow", StringComparison.OrdinalIgnoreCase) ||
			ex.Message.Contains("system directory", StringComparison.OrdinalIgnoreCase),
			$"Expected 'too shallow' or 'system directory' in: {ex.Message}");
	}

	[Fact]
	public void ValidateInstallPath_DeepEnoughPath_DoesNotThrow()
	{
		// A 3+ segment path should be accepted
		var validPath = OperatingSystem.IsWindows()
			? "C:\\Users\\test\\jdk-17"
			: "/Users/test/jdk-17";
		JdkManager.ValidateInstallPath(validPath); // Should not throw
	}
}

public class JdkManagerTests
{
	[Theory]
	[InlineData("WINDOWS", Architecture.X64, "windows-x64.zip")]
	[InlineData("WINDOWS", Architecture.Arm64, "windows-aarch64.zip")]
	[InlineData("OSX", Architecture.X64, "macOS-x64.tar.gz")]
	[InlineData("OSX", Architecture.Arm64, "macOS-aarch64.tar.gz")]
	[InlineData("LINUX", Architecture.X64, "linux-x64.tar.gz")]
	[InlineData("LINUX", Architecture.Arm64, "linux-aarch64.tar.gz")]
	public void GetDownloadUrl_UsesMicrosoftLatestBuild(string platformName, Architecture architecture, string artifact)
	{
		var platform = OSPlatform.Create(platformName);
		foreach (var version in new[] { 17, 21 })
		{
			Assert.Equal($"https://aka.ms/download-jdk/microsoft-jdk-{version}-{artifact}",
				JdkManager.GetDownloadUrl(version, platform, architecture));
		}
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ExtractArchive_ValidatesAndNormalizesJdkHome(bool containsJava)
	{
		var root = Path.Combine(Path.GetTempPath(), "maui-jdk-tests", Guid.NewGuid().ToString("N"));
		var archivePath = Path.Combine(root, "jdk-archive");
		var targetPath = Path.Combine(root, "jdk");
		var java = OperatingSystem.IsWindows() ? "java.exe" : "java";
		var archiveHome = OperatingSystem.IsMacOS() ? "./jdk-21.0.13.1+2/Contents/Home" : "jdk-21.0.13.1+2";
		var entryName = containsJava ? $"{archiveHome}/bin/{java}" : $"{archiveHome}/release";
		Directory.CreateDirectory(root);

		try
		{
			using (var file = File.Create(archivePath))
			{
				if (OperatingSystem.IsWindows())
				{
					using var archive = new ZipArchive(file, ZipArchiveMode.Create);
					using var entry = archive.CreateEntry(entryName).Open();
					entry.WriteByte(1);
				}
				else
				{
					using var gzip = new GZipStream(file, CompressionMode.Compress);
					using var archive = new TarWriter(gzip);
					using var contents = new MemoryStream(new byte[] { 1 });
					archive.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, entryName) { DataStream = contents });
				}
			}

			if (containsJava)
			{
				await JdkManager.ExtractArchiveAsync(archivePath, targetPath, CancellationToken.None);
				Assert.True(File.Exists(Path.Combine(targetPath, "bin", java)));
			}
			else
			{
				var error = await Assert.ThrowsAsync<MauiToolException>(
					() => JdkManager.ExtractArchiveAsync(archivePath, targetPath, CancellationToken.None));
				Assert.Equal(ErrorCodes.JdkInstallFailed, error.Code);
			}
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}
}
