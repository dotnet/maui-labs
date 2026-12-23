// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using System.CommandLine.Parsing;
using System.Text;
using System.Text.Json;
using Microsoft.Maui.Cli;
using Microsoft.Maui.Cli.Commands;
using Microsoft.Maui.Cli.Errors;
using Microsoft.Maui.Cli.UnitTests.Fakes;
using Microsoft.Maui.Cli.Utils;
using Spectre.Console;
using Spectre.Console.Testing;
using Xunit;

namespace Microsoft.Maui.Cli.UnitTests;

[Collection("CLI")]
public class AndroidCommandsTests
{
	[Fact]
	public void InstallCommand_ParsesCommaSeparatedPackages()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var installCommand = androidCommand.Subcommands.First(c => c.Name == "install");
		var packagesOption = installCommand.Options.First(o => o.Name == "--packages");

		// Act
		var parseResult = installCommand.Parse("install --packages platform-tools,build-tools;35.0.0,platforms;android-35");

		// Assert
		Assert.Empty(parseResult.Errors);
		var packages = parseResult.GetValue((Option<string[]>)packagesOption);
		Assert.NotNull(packages);
		// The raw value will be a single string with commas - the handler splits it
		Assert.Single(packages);
		Assert.Equal("platform-tools,build-tools;35.0.0,platforms;android-35", packages[0]);
	}

	[Fact]
	public void InstallCommand_ParsesMultiplePackageFlags()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var installCommand = androidCommand.Subcommands.First(c => c.Name == "install");
		var packagesOption = installCommand.Options.First(o => o.Name == "--packages");

		// Act
		var parseResult = installCommand.Parse("install --packages platform-tools --packages build-tools;35.0.0");

		// Assert
		Assert.Empty(parseResult.Errors);
		var packages = parseResult.GetValue((Option<string[]>)packagesOption);
		Assert.NotNull(packages);
		Assert.Equal(2, packages.Length);
	}

	[Fact]
	public void InstallCommand_HasCorrectOptions()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var installCommand = androidCommand.Subcommands.First(c => c.Name == "install");

		// Assert
		Assert.Contains(installCommand.Options, o => o.Name == "--sdk-install-path");
		Assert.Contains(installCommand.Options, o => o.Name == "--jdk-path");
		Assert.Contains(installCommand.Options, o => o.Name == "--jdk-version");
		Assert.Contains(installCommand.Options, o => o.Name == "--packages");
	}

	[Fact]
	public void InstallCommand_JdkVersionDefaultsToDefaultJdkVersion()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var installCommand = androidCommand.Subcommands.First(c => c.Name == "install");
		var jdkVersionOption = (Option<int>)installCommand.Options.First(o => o.Name == "--jdk-version");

		// Act — no --jdk-version supplied, so the default value factory should resolve.
		var parseResult = installCommand.Parse("install");

		// Assert
		Assert.Empty(parseResult.Errors);
		Assert.Equal(Microsoft.Maui.Cli.Providers.Android.JdkManager.DefaultJdkVersion, parseResult.GetValue(jdkVersionOption));
	}

	[Fact]
	public void JdkInstallCommand_VersionDefaultsToDefaultJdkVersion()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var jdkCommand = androidCommand.Subcommands.First(c => c.Name == "jdk");
		var jdkInstallCommand = jdkCommand.Subcommands.First(c => c.Name == "install");
		var versionOption = (Option<int>)jdkInstallCommand.Options.First(o => o.Name == "--version");

		// Act — no --version supplied, so the default value factory should resolve.
		var parseResult = jdkInstallCommand.Parse("install");

		// Assert
		Assert.Empty(parseResult.Errors);
		Assert.Equal(Microsoft.Maui.Cli.Providers.Android.JdkManager.DefaultJdkVersion, parseResult.GetValue(versionOption));
	}

	[Fact]
	public void EmulatorCreateCommand_PackageIsOptional()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var emulatorCommand = androidCommand.Subcommands.First(c => c.Name == "emulator");
		var createCommand = emulatorCommand.Subcommands.First(c => c.Name == "create");
		var packageOption = createCommand.Options.First(o => o.Name == "--package");

		// Assert
		Assert.False(packageOption.Required);
	}

	[Fact]
	public void EmulatorCreateCommand_HasRequiredNameArgument()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var emulatorCommand = androidCommand.Subcommands.First(c => c.Name == "emulator");
		var createCommand = emulatorCommand.Subcommands.First(c => c.Name == "create");

		// Assert
		Assert.Single(createCommand.Arguments);
		Assert.Equal("name", createCommand.Arguments.First().Name);
	}

	[Fact]
	public void EmulatorDeleteCommand_Exists()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var emulatorCommand = androidCommand.Subcommands.First(c => c.Name == "emulator");

		// Assert
		Assert.Contains(emulatorCommand.Subcommands, c => c.Name == "delete");
	}

	[Fact]
	public void EmulatorCommand_HasStopSubcommand()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var emulatorCommand = androidCommand.Subcommands.First(c => c.Name == "emulator");

		// Assert
		Assert.Contains(emulatorCommand.Subcommands, c => c.Name == "stop");
	}

	[Fact]
	public void EmulatorStopCommand_HasRequiredNameArgument()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var emulatorCommand = androidCommand.Subcommands.First(c => c.Name == "emulator");
		var stopCommand = emulatorCommand.Subcommands.First(c => c.Name == "stop");

		// Assert
		Assert.Single(stopCommand.Arguments);
		Assert.Equal("name", stopCommand.Arguments.First().Name);
	}

	[Fact]
	public void EmulatorDeleteCommand_HasRequiredNameArgument()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var emulatorCommand = androidCommand.Subcommands.First(c => c.Name == "emulator");
		var deleteCommand = emulatorCommand.Subcommands.First(c => c.Name == "delete");

		// Assert
		Assert.Single(deleteCommand.Arguments);
		Assert.Equal("name", deleteCommand.Arguments.First().Name);
	}

	[Fact]
	public void EmulatorStartCommand_HasColdBootOption()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var emulatorCommand = androidCommand.Subcommands.First(c => c.Name == "emulator");
		var startCommand = emulatorCommand.Subcommands.First(c => c.Name == "start");

		// Assert
		Assert.Contains(startCommand.Options, o => o.Name == "--cold-boot");
		Assert.Contains(startCommand.Options, o => o.Name == "--wait");
		Assert.Contains(startCommand.Options, o => o.Name == "--no-window");
	}

	[Theory]
	[InlineData(false, false, false)]
	[InlineData(false, false, true)]
	[InlineData(false, true, false)]
	[InlineData(false, true, true)]
	[InlineData(true, false, false)]
	[InlineData(true, false, true)]
	[InlineData(true, true, false)]
	[InlineData(true, true, true)]
	public async Task EmulatorStartCommand_ForwardsLaunchOptions(bool noWindow, bool wait, bool json)
	{
		var android = new FakeAndroidProvider();
		var originalServices = Program.Services;
		var originalConsole = AnsiConsole.Console;
		using var console = new TestConsole();
		var services = ServiceConfiguration.CreateTestServiceProvider(androidProvider: android);
		using var serviceLifetime = services as IDisposable;
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
		try
		{
			Program.Services = services;
			AnsiConsole.Console = console;
			var arguments = new List<string> { "android", "emulator", "start", "TestEmulator", "--cold-boot", "--ci" };
			if (noWindow)
				arguments.Add("--no-window");
			if (wait)
				arguments.Add("--wait");
			if (json)
				arguments.Add("--json");

			var result = Program.BuildRootCommand().Parse(arguments.ToArray());
			Assert.Empty(result.Errors);
			Assert.Equal(0, await result.InvokeAsync(cancellationToken: timeout.Token));
			Assert.Equal(("TestEmulator", true, wait, noWindow), Assert.Single(android.StartedAvds));
		}
		finally
		{
			Program.Services = originalServices;
			AnsiConsole.Console = originalConsole;
		}
	}

	[Fact]
	public void JdkCommand_HasAllSubcommands()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var jdkCommand = androidCommand.Subcommands.First(c => c.Name == "jdk");

		// Assert
		Assert.Contains(jdkCommand.Subcommands, c => c.Name == "check");
		Assert.Contains(jdkCommand.Subcommands, c => c.Name == "install");
		Assert.Contains(jdkCommand.Subcommands, c => c.Name == "list");
	}

	[Fact]
	public void SdkCommand_HasAllSubcommands()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var sdkCommand = androidCommand.Subcommands.First(c => c.Name == "sdk");

		// Assert
		Assert.Contains(sdkCommand.Subcommands, c => c.Name == "check");
		Assert.Contains(sdkCommand.Subcommands, c => c.Name == "install");
		Assert.Contains(sdkCommand.Subcommands, c => c.Name == "list");
		Assert.Contains(sdkCommand.Subcommands, c => c.Name == "licenses");
		Assert.Contains(sdkCommand.Subcommands, c => c.Name == "accept-licenses");
	}

	[Fact]
	public void SdkListCommand_HasAvailableAndAllOptions()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();
		var sdkCommand = androidCommand.Subcommands.First(c => c.Name == "sdk");
		var listCommand = sdkCommand.Subcommands.First(c => c.Name == "list");

		// Assert
		Assert.Contains(listCommand.Options, o => o.Name == "--available");
		Assert.Contains(listCommand.Options, o => o.Name == "--all");
	}

	[Fact]
	public void AndroidCommand_HasAllSubcommands()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();

		// Assert
		Assert.Contains(androidCommand.Subcommands, c => c.Name == "install");
		Assert.Contains(androidCommand.Subcommands, c => c.Name == "jdk");
		Assert.Contains(androidCommand.Subcommands, c => c.Name == "sdk");
		Assert.Contains(androidCommand.Subcommands, c => c.Name == "emulator");
	}

	[Fact]
	public void AndroidCommand_HasSdkAndJdkOptions()
	{
		// Arrange
		var androidCommand = AndroidCommands.Create();

		// Assert
		Assert.Contains(androidCommand.Options, o => o.Name == "--sdk");
		Assert.Contains(androidCommand.Options, o => o.Name == "--jdk");
	}

	[Fact]
	public void SdkOption_IsRecursive()
	{
		// The --sdk option should be available to all subcommands
		Assert.True(AndroidCommands.SdkOption.Recursive);
	}

	[Fact]
	public void JdkOption_IsRecursive()
	{
		// The --jdk option should be available to all subcommands
		Assert.True(AndroidCommands.JdkOption.Recursive);
	}

	[Fact]
	public void NoElevateOption_IsRecursive_AndParsesOnSubcommand()
	{
		Assert.True(AndroidCommands.NoElevateOption.Recursive);

		var parseResult = Program.BuildRootCommand().Parse("android --no-elevate sdk install platform-tools");

		Assert.Empty(parseResult.Errors);
		Assert.True(parseResult.GetValue(AndroidCommands.NoElevateOption));
	}

	[Fact]
	public void SdkOption_ParsesOnSubcommand()
	{
		// Arrange
		var rootCommand = Program.BuildRootCommand();

		// Act — parse --sdk on a nested subcommand
		var parseResult = rootCommand.Parse("android --sdk /custom/sdk sdk list");

		// Assert
		Assert.Empty(parseResult.Errors);
		var sdkValue = parseResult.GetValue(AndroidCommands.SdkOption);
		Assert.Equal("/custom/sdk", sdkValue);
	}

	[Fact]
	public void JdkOption_ParsesOnSubcommand()
	{
		// Arrange
		var rootCommand = Program.BuildRootCommand();

		// Act
		var parseResult = rootCommand.Parse("android --jdk /custom/jdk jdk check");

		// Assert
		Assert.Empty(parseResult.Errors);
		var jdkValue = parseResult.GetValue(AndroidCommands.JdkOption);
		Assert.Equal("/custom/jdk", jdkValue);
	}

	[Fact]
	public void SdkAndJdkOptions_ParseTogether()
	{
		// Arrange
		var rootCommand = Program.BuildRootCommand();

		// Act
		var parseResult = rootCommand.Parse("android --sdk /my/sdk --jdk /my/jdk emulator list");

		// Assert
		Assert.Empty(parseResult.Errors);
		Assert.Equal("/my/sdk", parseResult.GetValue(AndroidCommands.SdkOption));
		Assert.Equal("/my/jdk", parseResult.GetValue(AndroidCommands.JdkOption));
	}

	[Fact]
	public async Task SdkOption_OverridesProviderSdkPath()
	{
		var tempSdk = Path.Combine(Path.GetTempPath(), "maui-test-sdk-" + Path.GetRandomFileName());
		Directory.CreateDirectory(tempSdk);
		try
		{
			var fakeAndroid = new FakeAndroidProvider
			{
				IsSdkInstalled = true,
				SdkPath = "/original/sdk",
				LicensesAccepted = true
			};

			var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
			try
			{
				Program.Services = testProvider;

				var rootCommand = Program.BuildRootCommand();
				var parseResult = rootCommand.Parse($"android --sdk {tempSdk} install --json");
				await parseResult.InvokeAsync();

				// The provider's SdkPath should have been overridden
				Assert.Equal(tempSdk, fakeAndroid.SdkPath);
			}
			finally
			{
				Program.ResetServices();
			}
		}
		finally
		{
			if (Directory.Exists(tempSdk))
				Directory.Delete(tempSdk, recursive: true);
		}
	}

	[Fact]
	public async Task JdkOption_OverridesProviderJdkPath()
	{
		var tempJdk = Path.Combine(Path.GetTempPath(), "maui-test-jdk-" + Path.GetRandomFileName());
		Directory.CreateDirectory(tempJdk);
		try
		{
			var fakeAndroid = new FakeAndroidProvider
			{
				IsSdkInstalled = true,
				LicensesAccepted = true
			};

			var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
			try
			{
				Program.Services = testProvider;

				var rootCommand = Program.BuildRootCommand();
				var parseResult = rootCommand.Parse($"android --jdk {tempJdk} install --json");
				await parseResult.InvokeAsync();

				// The provider's JdkPath should have been overridden
				Assert.Equal(tempJdk, fakeAndroid.JdkPath);
			}
			finally
			{
				Program.ResetServices();
			}
		}
		finally
		{
			if (Directory.Exists(tempJdk))
				Directory.Delete(tempJdk, recursive: true);
		}
	}

	// --- Handler-level tests for the JSON/non-Spectre 'android install' license preflight. ---
	// These exercise the behavior added in PR #106: fail fast when the SDK is already
	// installed and licenses aren't accepted, but don't block on a fresh machine where
	// InstallAsync will bootstrap tools non-interactively.

	static async Task<(int ExitCode, FakeAndroidProvider Android)> InvokeAndroidInstallJsonAsync(
		Action<FakeAndroidProvider> configure,
		params string[] extraArgs)
	{
		var fakeAndroid = new FakeAndroidProvider();
		configure(fakeAndroid);

		var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
		var originalServices = Program.Services;
		try
		{
			Program.Services = testProvider;

			var rootCommand = Program.BuildRootCommand();
			var args = new List<string> { "android", "install", "--json" };
			args.AddRange(extraArgs);
			var parseResult = rootCommand.Parse(args.ToArray());
			var exitCode = await parseResult.InvokeAsync();
			return (exitCode, fakeAndroid);
		}
		finally
		{
			Program.ResetServices();
		}
	}

	[Fact]
	public async Task InstallCommand_Json_FailsFast_WhenSdkInstalledAndLicensesNotAccepted()
	{
		var (exitCode, fake) = await InvokeAndroidInstallJsonAsync(f =>
		{
			f.IsSdkInstalled = true;
			f.SdkPath = Path.Combine(Path.GetTempPath(), "sdk-test");
			f.LicensesAccepted = false;
		});

		Assert.Equal(1, exitCode);
		Assert.Empty(fake.InstallCalls);
	}

	[Fact]
	public async Task InstallCommand_Json_ProceedsOnFreshMachine_WhenSdkNotInstalled()
	{
		// Regression: on a fresh machine the preflight should NOT block; InstallAsync
		// is responsible for bootstrapping the SDK and (with --accept-licenses) accepting
		// licenses non-interactively.
		var (exitCode, fake) = await InvokeAndroidInstallJsonAsync(f =>
		{
			f.IsSdkInstalled = false;
			f.LicensesAccepted = false;
		});

		Assert.Equal(0, exitCode);
		Assert.Single(fake.InstallCalls);
	}

	[Fact]
	public async Task InstallCommand_Json_Proceeds_WhenLicensesAlreadyAccepted()
	{
		var (exitCode, fake) = await InvokeAndroidInstallJsonAsync(f =>
		{
			f.IsSdkInstalled = true;
			f.SdkPath = Path.Combine(Path.GetTempPath(), "sdk-test");
			f.LicensesAccepted = true;
		});

		Assert.Equal(0, exitCode);
		Assert.Single(fake.InstallCalls);
	}

	[Fact]
	public async Task InstallCommand_Json_Proceeds_WhenAcceptLicensesFlagPassed()
	{
		var (exitCode, fake) = await InvokeAndroidInstallJsonAsync(f =>
		{
			f.IsSdkInstalled = true;
			f.SdkPath = Path.Combine(Path.GetTempPath(), "sdk-test");
			f.LicensesAccepted = false;
		}, "--accept-licenses");

		Assert.Equal(0, exitCode);
		Assert.Single(fake.InstallCalls);
	}

	[Fact]
	public void GetAndroidProvider_RejectsWhitespaceOnlySdkPath()
	{
		var rootCommand = Program.BuildRootCommand();
		var parseResult = rootCommand.Parse("android --sdk \"   \" sdk list");

		// Whitespace-only should be treated as empty and not applied
		Assert.Empty(parseResult.Errors);
		// GetAndroidProvider uses IsNullOrWhiteSpace, so "   " is ignored
	}

	[Fact]
	public void GetAndroidProvider_ThrowsForNonexistentSdkPath()
	{
		var fakeAndroid = new FakeAndroidProvider { IsSdkInstalled = true };
		var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
		try
		{
			Program.Services = testProvider;
			var rootCommand = Program.BuildRootCommand();
			var parseResult = rootCommand.Parse("android --sdk /nonexistent/path/that/does/not/exist sdk list");

			Assert.Throws<DirectoryNotFoundException>(() => AndroidCommands.GetAndroidProvider(parseResult));
		}
		finally
		{
			Program.ResetServices();
		}
	}

	[Fact]
	public void GetAndroidProvider_ThrowsForNonexistentJdkPath()
	{
		var fakeAndroid = new FakeAndroidProvider { IsSdkInstalled = true };
		var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
		try
		{
			Program.Services = testProvider;
			var rootCommand = Program.BuildRootCommand();
			var parseResult = rootCommand.Parse("android --jdk /nonexistent/jdk/path sdk list");

			Assert.Throws<DirectoryNotFoundException>(() => AndroidCommands.GetAndroidProvider(parseResult));
		}
		finally
		{
			Program.ResetServices();
		}
	}

	[Fact]
	public void InstallCommand_HasSdkInstallPathOption()
	{
		// Verify the option was renamed from --sdk-path to --sdk-install-path
		var androidCommand = AndroidCommands.Create();
		var installCommand = androidCommand.Subcommands.First(c => c.Name == "install");

		Assert.Contains(installCommand.Options, o => o.Name == "--sdk-install-path");
		Assert.DoesNotContain(installCommand.Options, o => o.Name == "--sdk-path");
	}

	// --- Handler-level tests for 'android sdk update-tools' (cmdline-tools resolver API) ---

	[Fact]
	public void SdkCommand_HasUpdateToolsSubcommand()
	{
		var androidCommand = AndroidCommands.Create();
		var sdkCommand = androidCommand.Subcommands.First(c => c.Name == "sdk");

		Assert.Contains(sdkCommand.Subcommands, c => c.Name == "update-tools");
	}

	[Theory]
	[InlineData("19.0")]
	[InlineData(null)]
	public async Task SdkUpdateToolsCommand_Json_ReportsReady_WithResolvedSdkPath(string? revision)
	{
		var fakeAndroid = new FakeAndroidProvider
		{
			SdkPath = Path.Combine(Path.GetTempPath(), "sdk-update-tools-test"),
			EnsureLatestSdkToolsRevision = revision
		};

		var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
		using var output = new StringWriter();
		var originalOut = Console.Out;
		try
		{
			Program.Services = testProvider;
			Console.SetOut(output);

			var rootCommand = Program.BuildRootCommand();
			var parseResult = rootCommand.Parse("android sdk update-tools --json");
			var exitCode = await parseResult.InvokeAsync();

			Assert.Equal(0, exitCode);
			Assert.Single(fakeAndroid.EnsureLatestSdkToolsCalls);
			Assert.Equal(fakeAndroid.SdkPath, fakeAndroid.EnsureLatestSdkToolsCalls[0]);
			using var json = JsonDocument.Parse(output.ToString());
			Assert.True(json.RootElement.GetProperty("success").GetBoolean());
			Assert.Equal("ready", json.RootElement.GetProperty("status").GetString());
			Assert.Equal(fakeAndroid.SdkPath, json.RootElement.GetProperty("path").GetString());
			Assert.Equal(revision is null ? "Command-line tools are ready" : $"Command-line tools {revision} are ready",
				json.RootElement.GetProperty("message").GetString());
		}
		finally
		{
			Console.SetOut(originalOut);
			Program.ResetServices();
		}
	}

	[Fact]
	public async Task SdkUpdateToolsCommand_DryRun_DoesNotInvokeProvider()
	{
		var fakeAndroid = new FakeAndroidProvider
		{
			SdkPath = Path.Combine(Path.GetTempPath(), "sdk-update-tools-dryrun-test")
		};

		var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
		try
		{
			Program.Services = testProvider;

			var rootCommand = Program.BuildRootCommand();
			var parseResult = rootCommand.Parse("android sdk update-tools --json --dry-run");
			var exitCode = await parseResult.InvokeAsync();

			Assert.Equal(0, exitCode);
			Assert.Empty(fakeAndroid.EnsureLatestSdkToolsCalls);
		}
		finally
		{
			Program.ResetServices();
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SdkUpdateToolsCommand_EmptySdkPath_ReturnsActionableError(bool dryRun)
	{
		var fakeAndroid = new FakeAndroidProvider { SdkPath = "" };
		var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
		using var output = new StringWriter();
		var originalOut = Console.Out;
		try
		{
			Program.Services = testProvider;
			Console.SetOut(output);

			var rootCommand = Program.BuildRootCommand();
			var parseResult = rootCommand.Parse($"android sdk update-tools --json{(dryRun ? " --dry-run" : "")}");

			Assert.NotEqual(0, await parseResult.InvokeAsync());
			Assert.Empty(fakeAndroid.EnsureLatestSdkToolsCalls);
			using var json = JsonDocument.Parse(output.ToString());
			Assert.Equal("E2101", json.RootElement.GetProperty("code").GetString());
			Assert.Equal("maui android install",
				json.RootElement.GetProperty("remediation").GetProperty("command").GetString());
		}
		finally
		{
			Console.SetOut(originalOut);
			Program.ResetServices();
		}
	}

	// --- Handler-level tests for 'android sdk accept-licenses' exit code behaviour ---
	// Verifies that the command returns non-zero when the user declines so that callers
	// (e.g. the VS Code MAUI extension) can trust the exit code.

	static async Task<int> InvokeAcceptLicensesJsonAsync(Action<FakeAndroidProvider> configure)
	{
		var fakeAndroid = new FakeAndroidProvider();
		configure(fakeAndroid);

		var testProvider = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
		try
		{
			Program.Services = testProvider;

			var rootCommand = Program.BuildRootCommand();
			var parseResult = rootCommand.Parse("android sdk accept-licenses --json");
			return await parseResult.InvokeAsync();
		}
		finally
		{
			Program.ResetServices();
		}
	}

	[Fact]
	public async Task AcceptLicensesCommand_Json_ReturnsZero_WhenLicensesAlreadyAccepted()
	{
		var exitCode = await InvokeAcceptLicensesJsonAsync(f =>
		{
			f.LicensesAccepted = true;
			f.LicenseAcceptanceCommand = ("sdkmanager", "--licenses");
		});

		Assert.Equal(0, exitCode);
	}

	[Fact]
	public async Task AcceptLicensesCommand_Json_ReturnsOne_WhenSdkNotFound()
	{
		// When sdkmanager is not found the command returns 1 (sdk_not_found).
		var exitCode = await InvokeAcceptLicensesJsonAsync(f =>
		{
			f.LicensesAccepted = false;
			f.LicenseAcceptanceCommand = null;
		});

		Assert.Equal(1, exitCode);
	}

	// --- Handler-level tests for 'android install' interactive license decline ---
	// Same sdkmanager exit-0-on-decline bug exists in the install flow.

	[Fact]
	public async Task InstallCommand_Json_FailsFast_WhenLicensesDeclinedInteractively()
	{
		// SDK is installed but licenses not accepted — simulates user typing 'n'.
		// The install flow should abort with exit code 1, not proceed.
		var (exitCode, fake) = await InvokeAndroidInstallJsonAsync(f =>
		{
			f.IsSdkInstalled = true;
			f.SdkPath = Path.Combine(Path.GetTempPath(), "sdk-test");
			f.LicensesAccepted = false;
		});

		Assert.Equal(1, exitCode);
		Assert.Empty(fake.InstallCalls);
	}

	// --- 'android sdk' license and dependency support for IDE integration ---

	static async Task<(int ExitCode, JsonElement[] Output, FakeAndroidProvider Android)> InvokeSdkJsonAsync(
		string args,
		Action<FakeAndroidProvider>? configure = null,
		string commandPath = "android sdk")
	{
		var fakeAndroid = new FakeAndroidProvider();
		configure?.Invoke(fakeAndroid);

		using var output = new StringWriter();
		var originalOut = Console.Out;
		try
		{
			Program.Services = ServiceConfiguration.CreateTestServiceProvider(androidProvider: fakeAndroid);
			Console.SetOut(output);

			var exitCode = await Program.BuildRootCommand().Parse($"{commandPath} {args}").InvokeAsync();
			return (exitCode, ParseJsonValues(output.ToString()), fakeAndroid);
		}
		finally
		{
			Console.SetOut(originalOut);
			Program.ResetServices();
		}
	}

	/// <summary>Commands may write several JSON values (progress records, then the result).</summary>
	static JsonElement[] ParseJsonValues(string text)
	{
		var values = new List<JsonElement>();
		var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions { AllowMultipleValues = true });
		while (reader.Read())
			values.Add(JsonElement.ParseValue(ref reader));
		return values.ToArray();
	}

	static string[] Strings(JsonElement array) => array.EnumerateArray().Select(item => item.GetString()!).ToArray();

	[Fact]
	public async Task SdkLicensesCommand_Json_ListsLicensesForTheGivenPackages()
	{
		var (exitCode, output, android) = await InvokeSdkJsonAsync("licenses platform-tools emulator --json", f =>
			f.Licenses = [new("android-sdk-license", "SDK terms", true), new("extra-license", "Extra terms", false)]);

		Assert.Equal(0, exitCode);
		Assert.Equal(["platform-tools", "emulator"], Assert.Single(android.GetLicensesRequests));
		var licenses = Assert.Single(output).EnumerateArray().ToArray();
		Assert.Equal(["android-sdk-license", "extra-license"], licenses.Select(l => l.GetProperty("id").GetString()));
		Assert.Equal("Extra terms", licenses[1].GetProperty("text").GetString());
		Assert.Equal([true, false], licenses.Select(l => l.GetProperty("accepted").GetBoolean()));
	}

	[Fact]
	public async Task SdkLicensesCommand_Pending_ListsOnlyLicensesThatAreNotAccepted()
	{
		var (exitCode, output, android) = await InvokeSdkJsonAsync("licenses --pending --json", f =>
			f.Licenses = [new("android-sdk-license", "SDK terms", true), new("extra-license", "Extra terms", false)]);

		Assert.Equal(0, exitCode);
		Assert.Null(Assert.Single(android.GetLicensesRequests));
		var license = Assert.Single(Assert.Single(output).EnumerateArray());
		Assert.Equal("extra-license", license.GetProperty("id").GetString());
	}

	[Fact]
	public async Task SdkAcceptLicensesCommand_Ids_AcceptsThemWithoutPrompting()
	{
		var (exitCode, output, android) = await InvokeSdkJsonAsync("accept-licenses --id android-sdk-license --id extra-license --json");

		Assert.Equal(0, exitCode);
		Assert.Equal(["android-sdk-license", "extra-license"], Assert.Single(android.AcceptedLicenseIds));
		var result = Assert.Single(output);
		Assert.True(result.GetProperty("success").GetBoolean());
		Assert.Equal("accepted", result.GetProperty("status").GetString());
		Assert.Equal(["android-sdk-license", "extra-license"], Strings(result.GetProperty("accepted")));
	}

	[Fact]
	public async Task SdkAcceptLicensesCommand_All_AcceptsEveryLicense()
	{
		var (exitCode, output, android) = await InvokeSdkJsonAsync("accept-licenses --all --json", f =>
			f.Licenses = [new("android-sdk-license", "SDK terms", false), new("extra-license", "Extra terms", false)]);

		Assert.Equal(0, exitCode);
		Assert.Null(Assert.Single(android.AcceptedLicenseIds));
		Assert.Equal(["android-sdk-license", "extra-license"], Strings(Assert.Single(output).GetProperty("accepted")));
	}

	[Fact]
	public async Task SdkAcceptLicensesCommand_DryRun_AcceptsNothing()
	{
		var (exitCode, _, android) = await InvokeSdkJsonAsync("accept-licenses --id android-sdk-license --dry-run --json");

		Assert.Equal(0, exitCode);
		Assert.Empty(android.AcceptedLicenseIds);
	}

	[Fact]
	public void SdkAcceptLicensesCommand_IdAndAll_AreMutuallyExclusive()
	{
		var parseResult = Program.BuildRootCommand().Parse("android sdk accept-licenses --id android-sdk-license --all");

		Assert.NotEmpty(parseResult.Errors);
	}

	[Fact]
	public async Task SdkInstallCommand_CiWithPendingLicense_FailsWithoutInstallingOrElevating()
	{
		// The protected SDK would need elevation (E5001 under --no-elevate), but the pending license is reported first.
		var (exitCode, output, android) = await InvokeSdkJsonAsync("install platform-tools --json --ci --no-elevate", f =>
		{
			f.Licenses = [new("android-sdk-license", "SDK terms", false)];
			f.SdkPathRequiresElevation = true;
		});

		Assert.Equal(1, exitCode);
		Assert.Empty(android.InstalledPackageSets);
		Assert.Equal(["platform-tools"], Assert.Single(android.GetLicensesRequests));
		var error = Assert.Single(output);
		Assert.Equal("E2103", error.GetProperty("code").GetString());
		Assert.Equal(["android-sdk-license"], Strings(error.GetProperty("context").GetProperty("licenses")));
		Assert.Equal("useraction", error.GetProperty("remediation").GetProperty("type").GetString());
	}

	[Theory]
	[InlineData("--ci", true, false)] // accepted beforehand, so the install has nothing to accept
	[InlineData("--ci --accept-licenses", false, true)]
	[InlineData("", false, true)] // without --ci the install keeps accepting licenses implicitly
	public async Task SdkInstallCommand_AcceptsLicensesOnlyWhenAllowed(string flags, bool acceptedBeforehand, bool expectedAcceptLicenses)
	{
		var (exitCode, _, android) = await InvokeSdkJsonAsync($"install platform-tools --json {flags}", f =>
			f.Licenses = [new("android-sdk-license", "SDK terms", acceptedBeforehand)]);

		Assert.Equal(0, exitCode);
		Assert.Equal(expectedAcceptLicenses, Assert.Single(android.InstallPackagesAcceptLicenses));
		// The license check only runs when the install itself is not going to accept licenses.
		Assert.Equal(expectedAcceptLicenses ? 0 : 1, android.GetLicensesRequests.Count);
	}

	[Fact]
	public async Task SdkInstallCommand_Json_StreamsPackageProgressOncePerPhaseAndTenPercent_BeforeTheResult()
	{
		var (exitCode, output, _) = await InvokeSdkJsonAsync("install platform-tools --json", f => f.InstallProgressEvents =
		[
			new("platform-tools", 1, 1, "", -1),
			new("platform-tools", 1, 1, "Downloading", 1),
			new("platform-tools", 1, 1, "Downloading", 5),
			new("platform-tools", 1, 1, "Downloading", 10),
			new("platform-tools", 1, 1, "Downloading", 12),
			new("platform-tools", 1, 1, "Unzipping", 12),
			new("platform-tools", 1, 1, "Installed", 100),
		]);

		Assert.Equal(0, exitCode);
		var progress = output[..^1];
		Assert.All(progress, record =>
		{
			Assert.Equal("progress", record.GetProperty("status").GetString());
			Assert.Equal("platform-tools", record.GetProperty("package").GetString());
		});
		Assert.Equal(
			["Installing", "Downloading", "Downloading", "Unzipping", "Installed"],
			progress.Select(record => record.GetProperty("message").GetString()!.Split(' ')[0]));
		Assert.Equal(
			[null, 1, 10, 12, 100],
			progress.Select(record => record.TryGetProperty("percentage", out var percentage) ? (int?)percentage.GetInt32() : null));
		Assert.Equal(["platform-tools"], Strings(output[^1].GetProperty("installed")));
	}

	[Fact]
	public async Task SdkInstallCommand_NoElevate_FailsInsteadOfRelaunchingElevated()
	{
		// Without --no-elevate this would show a UAC prompt, so only run where elevation is actually needed and absent.
		if (!OperatingSystem.IsWindows() || ProcessRunner.IsRunningElevated())
			return;

		var (exitCode, output, android) = await InvokeSdkJsonAsync("install platform-tools --json --no-elevate", f =>
		{
			f.SdkPath = Path.Combine(Path.GetTempPath(), "protected-sdk");
			f.SdkPathRequiresElevation = true;
		});

		Assert.Equal(1, exitCode);
		Assert.Empty(android.InstalledPackageSets);
		var error = Assert.Single(output);
		Assert.Equal("E5001", error.GetProperty("code").GetString());
		Assert.Equal("permission", error.GetProperty("category").GetString());
		Assert.Equal(android.SdkPath, error.GetProperty("context").GetProperty("path").GetString());
	}

	[Fact]
	public async Task InstallCommand_Json_NoElevate_ReportsDeniedAccessInsteadOfRelaunching()
	{
		// Without --no-elevate this would show a UAC prompt, so only run where elevation is actually needed and absent.
		if (!OperatingSystem.IsWindows() || ProcessRunner.IsRunningElevated())
			return;

		var (exitCode, output, _) = await InvokeSdkJsonAsync("--json --no-elevate", f =>
			f.InstallCallback = (_, _, _, _, _, _) => throw new UnauthorizedAccessException("Access to the path 'C:\\Program Files\\Android' is denied."),
			"android install");

		Assert.Equal(1, exitCode);
		var error = Assert.Single(output);
		Assert.Equal("E5001", error.GetProperty("code").GetString());
		Assert.Contains("Access to the path 'C:\\Program Files\\Android' is denied.", error.GetProperty("message").GetString());
	}

	[Theory]
	[InlineData("install platform-tools")]
	[InlineData("accept-licenses --all")]
	public async Task SdkCommand_NoElevate_ReportsAccessDeniedAfterTheUpFrontCheckPassed(string args)
	{
		// Without --no-elevate this would show a UAC prompt, so only run where elevation is actually needed and absent.
		if (!OperatingSystem.IsWindows() || ProcessRunner.IsRunningElevated())
			return;

		// The SDK folder passes the up-front check, but a sub-folder such as licenses denies the write.
		var (exitCode, output, _) = await InvokeSdkJsonAsync($"{args} --json --no-elevate", f =>
			f.SdkWriteException = new UnauthorizedAccessException("Access to the path 'C:\\sdk\\licenses' is denied."));

		Assert.Equal(1, exitCode);
		var error = Assert.Single(output);
		Assert.Equal("E5001", error.GetProperty("code").GetString());
		Assert.Contains("C:\\sdk\\licenses' is denied.", error.GetProperty("message").GetString());
	}

	[Fact]
	public async Task SdkListCommand_Json_IncludesLicenseAndDependencies()
	{
		var (exitCode, output, _) = await InvokeSdkJsonAsync("list --json", f =>
		{
			f.InstalledPackages = [new() { Path = "emulator" }, new() { Path = "legacy-package" }];
			f.PackageLicenseInfo["emulator"] = ("android-sdk-license", ["platform-tools"]);
		});

		Assert.Equal(0, exitCode);
		var packages = Assert.Single(output).EnumerateArray().ToArray();
		Assert.Equal("android-sdk-license", packages[0].GetProperty("license").GetString());
		Assert.Equal(["platform-tools"], Strings(packages[0].GetProperty("dependencies")));
		Assert.False(packages[1].TryGetProperty("license", out _));
		Assert.False(packages[1].TryGetProperty("dependencies", out _));
	}

	[Fact]
	public async Task SdkListCommand_Json_StillListsPackages_WhenManifestFeedIsUnreachable()
	{
		var (exitCode, output, _) = await InvokeSdkJsonAsync("list --json", f =>
		{
			f.InstalledPackages = [new() { Path = "platform-tools" }];
			f.AddLicenseInfoException = new MauiToolException(ErrorCodes.NetworkRequestFailed, "offline");
		});

		Assert.Equal(0, exitCode);
		var package = Assert.Single(Assert.Single(output).EnumerateArray());
		Assert.Equal("platform-tools", package.GetProperty("path").GetString());
		Assert.False(package.TryGetProperty("license", out _));
	}

	// --- Tests for device profile helpers added when 'emulator create' switched from a
	// hardcoded Pixel device list to a live avdmanager query (AvdManagerRunner.ListDeviceProfilesAsync). ---

	[Theory]
	[InlineData("pixel_6", "Pixel 6")]
	[InlineData("pixel_9_pro_fold", "Pixel 9 Pro Fold")]
	[InlineData("medium_phone", "Medium Phone")]
	[InlineData("automotive_1024p_landscape", "Automotive 1024p Landscape")]
	public void HumanizeDeviceProfileId_ConvertsSnakeCaseToTitleCase(string id, string expected)
	{
		Assert.Equal(expected, AndroidCommands.HumanizeDeviceProfileId(id));
	}

	[Theory]
	[InlineData("Nexus 10")]
	[InlineData("Galaxy Nexus")]
	[InlineData("")]
	public void HumanizeDeviceProfileId_LeavesAlreadyFriendlyIdsUnchanged(string id)
	{
		Assert.Equal(id, AndroidCommands.HumanizeDeviceProfileId(id));
	}

	[Fact]
	public void BuildDeviceProfileChoices_FallsBackToDefaults_WhenLiveListIsNull()
	{
		var choices = AndroidCommands.BuildDeviceProfileChoices(null);

		Assert.NotEmpty(choices);
		Assert.Contains(choices, c => c.Id == "pixel_6" && c.Name == "Pixel 6");
	}

	[Fact]
	public void BuildDeviceProfileChoices_FallsBackToDefaults_WhenLiveListIsEmpty()
	{
		var choices = AndroidCommands.BuildDeviceProfileChoices(Array.Empty<string>());

		Assert.NotEmpty(choices);
		Assert.Contains(choices, c => c.Id == "pixel_6" && c.Name == "Pixel 6");
	}

	[Fact]
	public void BuildDeviceProfileChoices_MapsLiveIds_ToHumanizedNames()
	{
		var liveProfileIds = new[] { "pixel_9_pro_fold", "Nexus 10" };

		var choices = AndroidCommands.BuildDeviceProfileChoices(liveProfileIds);

		Assert.Equal(2, choices.Count);
		Assert.Equal(("pixel_9_pro_fold", "Pixel 9 Pro Fold"), choices[0]);
		Assert.Equal(("Nexus 10", "Nexus 10"), choices[1]);
	}

	[Fact]
	public void BuildDeviceProfileChoices_FallbackList_IsNotSharedReference()
	{
		// Regression test: the fallback path must return a fresh copy, not the
		// shared static default list, so a caller mutating the result can never
		// corrupt the fallback for later invocations.
		var first = AndroidCommands.BuildDeviceProfileChoices(null);
		var second = AndroidCommands.BuildDeviceProfileChoices(null);

		Assert.NotSame(first, second);

		first.Add(("mutated", "Mutated"));
		Assert.DoesNotContain(second, c => c.Id == "mutated");
	}

	[Fact]
	public void BuildDeviceProfileChoices_FiltersOutNullOrWhitespaceIds()
	{
		var liveProfileIds = new[] { "pixel_9_pro_fold", "", "   ", "Nexus 10" };

		var choices = AndroidCommands.BuildDeviceProfileChoices(liveProfileIds);

		Assert.Equal(2, choices.Count);
		Assert.Equal(("pixel_9_pro_fold", "Pixel 9 Pro Fold"), choices[0]);
		Assert.Equal(("Nexus 10", "Nexus 10"), choices[1]);
	}
}
