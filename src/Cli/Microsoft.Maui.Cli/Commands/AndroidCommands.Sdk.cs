// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using System.CommandLine.Parsing;
using Microsoft.Maui.Cli.Errors;
using Microsoft.Maui.Cli.Models;
using Microsoft.Maui.Cli.Output;
using Microsoft.Maui.Cli.Providers.Android;
using Microsoft.Maui.Cli.Utils;
using Spectre.Console;

namespace Microsoft.Maui.Cli.Commands;

public static partial class AndroidCommands
{
	static Command CreateSdkCommand()
	{
		var command = new Command("sdk", "Manage Android SDK");

		// sdk check
		var checkCommand = new Command("check", "Check Android SDK installation status");
		checkCommand.SetAction(async (ParseResult parseResult, CancellationToken cancellationToken) =>
		{
			var androidProvider = GetAndroidProvider(parseResult);

			var useJson = parseResult.GetValue(GlobalOptions.JsonOption);
			var formatter = Program.GetFormatter(parseResult);

			var checks = await androidProvider.CheckHealthAsync(cancellationToken);
			var sdkCheck = checks.FirstOrDefault(c => c.Name == "Android SDK");

			if (sdkCheck != null)
			{
				if (useJson)
				{
					formatter.Write(sdkCheck);
				}
				else
				{
					var statusIcon = sdkCheck.Status == Models.CheckStatus.Ok ? "✓" :
									 sdkCheck.Status == Models.CheckStatus.Warning ? "⚠" : "✗";
					formatter.WriteInfo($"{statusIcon} {sdkCheck.Message ?? "Android SDK"}");

					if (sdkCheck.Details?.TryGetPropertyValue("path", out var path) == true)
						formatter.WriteProgress($"Path: {path}");

					if (sdkCheck.Details?.TryGetPropertyValue("requiresElevation", out var elevation) == true
						&& elevation?.GetValue<bool>() == true)
					{
						formatter.WriteWarning("Administrator access is required at this SDK location. " +
							"Run as administrator or set ANDROID_HOME or ANDROID_SDK_ROOT to a user-writable path.");
					}
				}
			}
		});

		// sdk install
		var sdkInstallPkgsArg = new Argument<string[]>("packages")
		{
			Description = "SDK packages to install (prompted interactively if omitted)",
			Arity = ArgumentArity.ZeroOrMore,
			DefaultValueFactory = _ => Array.Empty<string>()
		};
		var sdkInstallAcceptLicensesOption = new Option<bool>("--accept-licenses")
		{
			Description = "Accept the licenses these packages require without prompting (with --ci, licenses must already be accepted unless this is set)"
		};
		var installCommand = new Command("install", "Install SDK packages")
		{
			sdkInstallPkgsArg,
			sdkInstallAcceptLicensesOption
		};
		installCommand.SetAction(async (ParseResult parseResult, CancellationToken cancellationToken) =>
		{
			var androidProvider = GetAndroidProvider(parseResult);

			var useJson = parseResult.GetValue(GlobalOptions.JsonOption);
			var dryRun = parseResult.GetValue(GlobalOptions.DryRunOption);
			var packages = parseResult.GetValue(sdkInstallPkgsArg);
			var formatter = Program.GetFormatter(parseResult);

			try
			{
				var isCi = Program.IsCiMode(parseResult);

				// Interactive selection if no packages specified
				if ((packages == null || packages.Length == 0) && !useJson && !isCi && formatter is SpectreOutputFormatter spectre)
				{
					var (installed, available) = await spectre.StatusAsync("Fetching available packages...", async () =>
					{
						var inst = await androidProvider.GetInstalledPackagesAsync(cancellationToken);
						var avail = await androidProvider.GetAvailablePackagesAsync(cancellationToken);
						return (inst, avail);
					});

					var installedPaths = new HashSet<string>(installed.Select(p => p.Path), StringComparer.OrdinalIgnoreCase);

					// Merge and dedup
					var allPackages = installed.Concat(available)
						.GroupBy(p => p.Path)
						.Select(g => g.FirstOrDefault(p => p.IsInstalled) ?? g.First())
						.ToList();

					// Step 1: Pick API level
					var platforms = allPackages
						.Where(p => p.Path.StartsWith("platforms;android-", StringComparison.Ordinal))
						.OrderByDescending(p =>
						{
							var apiStr = p.Path.Substring("platforms;android-".Length);
							if (Version.TryParse(apiStr, out var v))
								return v;
							if (int.TryParse(apiStr, out var n))
								return new Version(n, 0);
							return new Version(0, 0);
						})
						.ToList();

					if (platforms.Count == 0)
					{
						throw new InvalidOperationException("No Android platforms found. Run 'maui android install' for full setup.");
					}

					var selectedPlatform = spectre.Prompt(
						new SelectionPrompt<SdkPackage>()
							.Title("[bold]Select an Android API level[/]")
							.PageSize(15)
							.HighlightStyle(new Style(Color.DodgerBlue1))
							.UseConverter(p =>
							{
								var apiStr = p.Path.Substring("platforms;android-".Length);
								var status = installedPaths.Contains(p.Path) ? "[green]✓ Installed[/]" : "[dim]Not installed[/]";
								return $"[bold]Android {Markup.Escape(apiStr)}[/]  {Markup.Escape(p.Description ?? "")}  {status}";
							})
							.AddChoices(platforms));

					var apiLevel = selectedPlatform.Path.Substring("platforms;android-".Length);

					// Step 2: Pick components for that API level
					var componentChoices = new List<(string Label, string Path, bool Installed)>
					{
						($"Platform (platforms;android-{apiLevel})", $"platforms;android-{apiLevel}", installedPaths.Contains($"platforms;android-{apiLevel}")),
						($"Platform Tools", "platform-tools", installedPaths.Contains("platform-tools")),
					};

					// Find matching build-tools
					var matchingBuildTools = allPackages
						.Where(p => p.Path.StartsWith($"build-tools;{apiLevel}.", StringComparison.Ordinal)
							|| p.Path == $"build-tools;{apiLevel}.0.0")
						.OrderByDescending(p => p.Version)
						.FirstOrDefault();
					var buildToolsPath = matchingBuildTools?.Path ?? $"build-tools;{apiLevel}.0.0";
					componentChoices.Add(($"Build Tools ({buildToolsPath})", buildToolsPath, installedPaths.Contains(buildToolsPath)));

					componentChoices.Add(("Emulator", "emulator", installedPaths.Contains("emulator")));

					// Find system images for this API level
					var sysImages = allPackages
						.Where(p => p.Path.StartsWith($"system-images;android-{apiLevel};", StringComparison.Ordinal))
						.ToList();
					foreach (var img in sysImages)
					{
						var parts = img.Path.Split(';');
						var variant = parts.Length > 2 ? parts[2] : "";
						var arch = parts.Length > 3 ? parts[3] : "";
						componentChoices.Add(($"System Image ({variant}/{arch})", img.Path, installedPaths.Contains(img.Path)));
					}

					// If no system images found in available list, add a default
					if (!sysImages.Any())
					{
						var defaultArch = PlatformDetector.IsArm64 ? "arm64-v8a" : "x86_64";
						var defaultImg = $"system-images;android-{apiLevel};google_apis;{defaultArch}";
						componentChoices.Add(($"System Image (google_apis/{defaultArch})", defaultImg, false));
					}

					var selectedComponents = spectre.Prompt(
						new MultiSelectionPrompt<(string Label, string Path, bool Installed)>()
							.Title("[bold]Select components to install[/]")
							.PageSize(15)
							.HighlightStyle(new Style(Color.DodgerBlue1))
							.InstructionsText("[grey](Press [blue]<space>[/] to toggle, [green]<enter>[/] to accept)[/]")
							.UseConverter(c =>
							{
								var status = c.Installed ? " [green]✓[/]" : "";
								return $"{Markup.Escape(c.Label)}{status}";
							})
							.AddChoices(componentChoices));

					packages = selectedComponents.Select(c => c.Path).ToArray();

					if (packages.Length == 0)
					{
						spectre.WriteWarning("No components selected. Nothing to install.");
						return 0;
					}

					spectre.WriteInfo($"Will install: {string.Join(", ", packages)}");
				}

				if (packages == null || packages.Length == 0)
				{
					throw new InvalidOperationException(
						"No packages specified. Provide package names or run interactively.");
				}

				// --ci never accepts licenses on the user's behalf: they must already be accepted
				// (see 'sdk licenses' and 'sdk accept-licenses') unless --accept-licenses is passed.
				// Checked before asking for elevation: a pending license fails the install either way.
				var acceptLicenses = !isCi || parseResult.GetValue(sdkInstallAcceptLicensesOption);
				if (!acceptLicenses && !dryRun)
					await EnsureLicensesAcceptedAsync(androidProvider, packages, cancellationToken);

				// Proactively detect if SDK is in a protected location and request elevation
				if (TryRequestElevation(parseResult, androidProvider, formatter, useJson))
				{
					if (useJson)
						formatter.Write(new CliCommandResult
						{
							Success = true,
							Installed = packages,
							Elevated = true
						});
					else
						formatter.WriteSuccess("Packages installed successfully (elevated)");
					return 0;
				}

				if (dryRun)
				{
					formatter.WriteInfo($"[dry-run] Would install: {string.Join(", ", packages)}");
					return 0;
				}

				if (!useJson && formatter is SpectreOutputFormatter spectreInstall)
				{
					var total = packages.Length;
					for (var i = 0; i < total; i++)
					{
						var pkg = packages[i];
						var counter = $"[dim]({i + 1}/{total})[/]";
						await spectreInstall.Console.Status()
							.AutoRefresh(true)
							.Spinner(Spinner.Known.Dots)
							.SpinnerStyle(new Style(Color.Blue))
							.StartAsync($"[blue]Installing:[/] {Markup.Escape(pkg)}  {counter}", async _ =>
							{
								await androidProvider.InstallPackagesAsync(new[] { pkg }, acceptLicenses, cancellationToken);
							});
						spectreInstall.Console.MarkupLine($"  [green]✓[/] {Markup.Escape(pkg)}");
					}
				}
				else
				{
					await androidProvider.InstallPackagesAsync(packages, acceptLicenses, CreateJsonInstallProgress(formatter), cancellationToken);
				}

				if (useJson)
				{
					formatter.Write(new CliCommandResult
					{
						Success = true,
						Installed = packages
					});
				}
				else
				{
					formatter.WriteSuccess($"Installed: {string.Join(", ", packages)}");
				}
				return 0;
			}
			catch (UnauthorizedAccessException ex) when (ElevationForbidden(parseResult))
			{
				return Program.HandleCommandException(formatter, AdministratorAccessRequired(null, ex.Message));
			}
			catch (Exception ex)
			{
				return Program.HandleCommandException(formatter, ex);
			}
		});

		// sdk list
		var listCommand = new Command("list", "List SDK packages")
		{
			new Option<bool>("--available") { Description = "List packages available for installation" },
			new Option<bool>("--all") { Description = "List both installed and available packages" }
		};
		listCommand.SetAction(async (ParseResult parseResult, CancellationToken cancellationToken) =>
		{
			var androidProvider = GetAndroidProvider(parseResult);

			var useJson = parseResult.GetValue(GlobalOptions.JsonOption);
			var showAvailable = parseResult.GetOption<bool>("available");
			var showAll = parseResult.GetOption<bool>("all");
			var formatter = Program.GetFormatter(parseResult);

			try
			{
				var packages = new List<SdkPackage>();

				if (showAll)
				{
					// Get both installed and available
					var installed = await androidProvider.GetInstalledPackagesAsync(cancellationToken);
					var available = await androidProvider.GetAvailablePackagesAsync(cancellationToken);
					packages.AddRange(installed);
					packages.AddRange(available);
				}
				else if (showAvailable)
				{
					var available = await androidProvider.GetAvailablePackagesAsync(cancellationToken);
					var installed = await androidProvider.GetInstalledPackagesAsync(cancellationToken);
					var installedPaths = new HashSet<string>(installed.Select(p => p.Path), StringComparer.OrdinalIgnoreCase);

					// Mark available packages that are already installed
					packages = available.Select(p => installedPaths.Contains(p.Path) ? p with { IsInstalled = true } : p).ToList();
				}
				else
				{
					packages = await androidProvider.GetInstalledPackagesAsync(cancellationToken);
				}

				if (useJson)
				{
					formatter.Write(await AddLicenseInfoIfAvailableAsync(androidProvider, packages, cancellationToken));
				}
				else
				{
					if (!packages.Any())
					{
						formatter.WriteWarning(showAvailable ? "No packages available." : "No packages installed.");
						return 0;
					}

					var spectre = formatter as SpectreOutputFormatter;

					void WriteGroupedPackages(IEnumerable<SdkPackage> pkgs, string title)
					{
						if (!pkgs.Any())
						{
							formatter.WriteWarning($"No {title.ToLowerInvariant()}.");
							return;
						}

						formatter.WriteInfo($"{title}:");

						// Group by category (part before first ';')
						var groups = pkgs
							.GroupBy(p => p.Path.Contains(';', StringComparison.Ordinal) ? p.Path.Substring(0, p.Path.IndexOf(';', StringComparison.Ordinal)) : p.Path)
							.OrderBy(g => g.Key);

						foreach (var group in groups)
						{
							var items = group.OrderByDescending(p => p.Version).ToList();
							if (items.Count == 1)
							{
								var p = items[0];
								spectre?.WriteMarkupLine($"  {Markup.Escape(p.Path)}  [dim]{Markup.Escape(p.Version ?? "")}[/]  [dim italic]{Markup.Escape(p.Description ?? "")}[/]");
							}
							else
							{
								// Sub-group by major version and show only latest per major
								var byMajor = items
									.GroupBy(p =>
									{
										var ver = p.Path.Contains(';', StringComparison.Ordinal) ? p.Path.Substring(p.Path.LastIndexOf(';') + 1) : p.Version ?? "";
										var dot = ver.IndexOf('.', StringComparison.Ordinal);
										return dot > 0 ? ver.Substring(0, dot) : ver;
									})
									.OrderByDescending(g => int.TryParse(g.Key, out var n) ? n : 0)
									.ToList();

								spectre?.WriteMarkupLine($"  [bold]{Markup.Escape(group.Key)}[/]  [dim]({byMajor.Count} major, {items.Count} total)[/]");
								foreach (var major in byMajor)
								{
									var latest = major.First();
									var latestVer = latest.Path.Contains(';', StringComparison.Ordinal) ? latest.Path.Substring(latest.Path.LastIndexOf(';') + 1) : latest.Version ?? "";
									var others = major.Count() - 1;
									var suffix = others > 0 ? $" [dim](+{others} older)[/]" : "";
									spectre?.WriteMarkupLine($"    {Markup.Escape(latestVer),-20} [dim]{Markup.Escape(latest.Description ?? "")}[/]{suffix}");
								}
							}
						}
					}

					if (showAll)
					{
						WriteGroupedPackages(packages.Where(p => p.IsInstalled), "Installed packages");
						WriteGroupedPackages(packages.Where(p => !p.IsInstalled), "Available packages");
					}
					else
					{
						WriteGroupedPackages(packages, showAvailable ? "Available packages" : "Installed packages");
					}
				}
				return 0;
			}
			catch (Exception ex)
			{
				return Program.HandleCommandException(formatter, ex);
			}
		});

		// sdk licenses
		var licensesPackagesArg = new Argument<string[]>("packages")
		{
			Description = "Only the licenses these packages (and their dependencies) require",
			Arity = ArgumentArity.ZeroOrMore,
			DefaultValueFactory = _ => Array.Empty<string>()
		};
		var licensesPendingOption = new Option<bool>("--pending") { Description = "Only list licenses that are not accepted yet" };
		var licensesCommand = new Command("licenses", "List Android SDK licenses with their text and whether they are accepted")
		{
			licensesPackagesArg,
			licensesPendingOption
		};
		licensesCommand.SetAction(async (ParseResult parseResult, CancellationToken cancellationToken) =>
		{
			var androidProvider = GetAndroidProvider(parseResult);

			var useJson = parseResult.GetValue(GlobalOptions.JsonOption);
			var packages = parseResult.GetValue(licensesPackagesArg);
			var pendingOnly = parseResult.GetValue(licensesPendingOption);
			var formatter = Program.GetFormatter(parseResult);

			try
			{
				var licenses = await androidProvider.GetLicensesAsync(packages is { Length: > 0 } ? packages : null, cancellationToken);
				if (pendingOnly)
					licenses = licenses.Where(license => !license.Accepted).ToList();

				if (useJson)
				{
					formatter.Write(licenses);
				}
				else if (licenses.Count == 0)
				{
					formatter.WriteInfo(pendingOnly ? "No pending Android SDK licenses." : "No Android SDK licenses found.");
				}
				else
				{
					formatter.WriteTable(licenses,
						("License", license => license.Id),
						("Status", license => license.Accepted ? "accepted" : "pending"));
					formatter.WriteInfo("Use --json to get the license text.");
				}
				return 0;
			}
			catch (Exception ex)
			{
				return Program.HandleCommandException(formatter, ex);
			}
		});

		// sdk accept-licenses
		var acceptLicenseIdsOption = new Option<string[]>("--id")
		{
			Description = "Accept this license without prompting (repeat for several; ids come from 'sdk licenses')"
		};
		var acceptAllLicensesOption = new Option<bool>("--all") { Description = "Accept every Android SDK license without prompting" };
		var acceptLicensesCommand = new Command("accept-licenses",
			"Accept Android SDK licenses interactively, or without prompting with --id or --all")
		{
			acceptLicenseIdsOption,
			acceptAllLicensesOption
		};
		acceptLicensesCommand.Validators.Add(result =>
		{
			if (result.GetValue(acceptLicenseIdsOption) is { Length: > 0 } && result.GetValue(acceptAllLicensesOption))
				result.AddError("Specify either --id or --all, not both.");
		});
		acceptLicensesCommand.SetAction(async (ParseResult parseResult, CancellationToken cancellationToken) =>
		{
			var androidProvider = GetAndroidProvider(parseResult);

			var useJson = parseResult.GetValue(GlobalOptions.JsonOption);
			var dryRun = parseResult.GetValue(GlobalOptions.DryRunOption);
			var licenseIds = parseResult.GetValue(acceptLicenseIdsOption) ?? [];
			var acceptAll = parseResult.GetValue(acceptAllLicensesOption);
			var formatter = Program.GetFormatter(parseResult);

			try
			{
				// Non-interactive: the caller has already shown the license text to the user.
				if (licenseIds.Length > 0 || acceptAll)
				{
					if (dryRun)
					{
						formatter.WriteInfo($"[dry-run] Would accept Android SDK licenses: {(acceptAll ? "all" : string.Join(", ", licenseIds))}");
						return 0;
					}

					List<string> acceptedIds;
					try
					{
						acceptedIds = await androidProvider.AcceptLicensesByIdAsync(acceptAll ? null : licenseIds, cancellationToken);
					}
					// Ids are validated and already accepted licenses skipped before anything is written, so only ask
					// for elevation once writing to a protected <sdk>/licenses was actually denied.
					catch (UnauthorizedAccessException) when (androidProvider.SdkPathRequiresElevation)
					{
						if (!TryRequestElevation(parseResult, androidProvider, formatter, useJson))
							throw;

						if (useJson)
							formatter.Write(new CliCommandResult { Success = true, Status = "accepted", Elevated = true });
						else
							formatter.WriteSuccess("Android SDK licenses accepted (elevated)");
						return 0;
					}

					if (useJson)
						formatter.Write(new CliCommandResult { Success = true, Status = "accepted", Accepted = acceptedIds.ToArray() });
					else
						formatter.WriteSuccess($"Accepted Android SDK licenses: {string.Join(", ", acceptedIds)}");
					return 0;
				}

				// Check if licenses already accepted
				var accepted = await androidProvider.AreLicensesAcceptedAsync(cancellationToken);
				if (accepted)
				{
					if (useJson)
					{
						formatter.Write(new CliCommandResult
						{
							Success = true,
							Status = "already_accepted",
							Message = "SDK licenses are already accepted"
						});
					}
					else
					{
						formatter.WriteSuccess("SDK licenses are already accepted");
					}
					return 0;
				}

				// Get the command for interactive license acceptance
				var licenseCommand = androidProvider.GetLicenseAcceptanceCommand();
				if (licenseCommand == null)
				{
					if (useJson)
					{
						formatter.Write(new CliCommandResult
						{
							Success = false,
							Status = "sdk_not_found",
							Message = "Android SDK not found. Run 'maui android install' first."
						});
					}
					else
					{
						formatter.WriteError(new Exception("Android SDK not found. Run 'maui android install' first."));
					}
					return 1;
				}

				if (useJson)
				{
					// For IDE integration: return the command to run in a terminal
					formatter.Write(new CliCommandResult
					{
						Success = true,
						Status = "requires_interaction",
						Message = "Run the following command in a terminal to accept licenses interactively",
						Command = licenseCommand.Value.Command,
						Arguments = licenseCommand.Value.Arguments,
						FullCommand = $"{licenseCommand.Value.Command} {licenseCommand.Value.Arguments}"
					});
				}
				else
				{
					// For CLI: run interactively
					formatter.WriteInfo("Starting interactive license acceptance...");
					formatter.WriteInfo("Review each license and type 'y' to accept.\n");

					_ = await RunInteractiveLicenseAcceptanceAsync(androidProvider, cancellationToken);

					// sdkmanager exits 0 even when the user declines; trust only the on-disk license file.
					var interactiveLicensesAccepted = await androidProvider.AreLicensesAcceptedAsync(cancellationToken);
					if (interactiveLicensesAccepted)
					{
						formatter.WriteSuccess("License acceptance completed");
						return 0;
					}

					formatter.WriteWarning("Licenses were not accepted");
					return 1;
				}
				return 0;
			}
			catch (UnauthorizedAccessException ex) when (ElevationForbidden(parseResult))
			{
				return Program.HandleCommandException(formatter, AdministratorAccessRequired(null, ex.Message));
			}
			catch (Exception ex)
			{
				return Program.HandleCommandException(formatter, ex);
			}
		});

		// sdk update-tools
		var updateToolsCommand = new Command("update-tools",
			"Ensure the latest Android SDK command-line tools (cmdline-tools;latest) are installed");
		updateToolsCommand.SetAction(async (ParseResult parseResult, CancellationToken cancellationToken) =>
		{
			var androidProvider = GetAndroidProvider(parseResult);

			var useJson = parseResult.GetValue(GlobalOptions.JsonOption);
			var dryRun = parseResult.GetValue(GlobalOptions.DryRunOption);
			var formatter = Program.GetFormatter(parseResult);

			var targetPath = androidProvider.SdkPath ?? PlatformDetector.Paths.DefaultAndroidSdkPath;

			try
			{
				if (string.IsNullOrWhiteSpace(targetPath))
					throw MauiToolException.AutoFixable(
						ErrorCodes.AndroidSdkNotFound,
						"No Android SDK path configured. Run 'maui android install' first.",
						"maui android install");

				if (dryRun)
				{
					formatter.WriteInfo($"[dry-run] Would ensure latest command-line tools at: {targetPath}");
					return 0;
				}

				string? revision = null;
				if (!useJson && formatter is SpectreOutputFormatter spectre)
				{
					await spectre.LiveProgressAsync(async (ctx) =>
					{
						var task = ctx.AddTask("Updating command-line tools");
						revision = await androidProvider.EnsureLatestSdkToolsAsync(targetPath,
							onProgress: (phase, pct, msg) =>
							{
								var label = phase switch
								{
									"CheckingForUpdates" => "Checking for updates...",
									"Downloading" => $"Downloading: {msg}",
									"Verifying" => "Verifying checksum...",
									"Extracting" => "Extracting...",
									"Installing" => "Installing...",
									"Complete" => "Command-line tools ready",
									_ => msg
								};
								if (pct < 0)
									task.SetIndeterminate(label);
								else
									task.Update(Math.Clamp(pct, 0, 100), label);
							},
							cancellationToken);
						task.Complete(revision is null ? "Command-line tools ready" : $"cmdline-tools {revision}");
					});
				}
				else
				{
					revision = await androidProvider.EnsureLatestSdkToolsAsync(targetPath, onProgress: null, cancellationToken);
				}

				if (useJson)
				{
					formatter.Write(new CliCommandResult
					{
						Success = true,
						Status = "ready",
						Message = revision is null ? "Command-line tools are ready" : $"Command-line tools {revision} are ready",
						Path = targetPath
					});
				}
				else
				{
					formatter.WriteSuccess(revision is null
						? "Command-line tools are ready"
						: $"Command-line tools {revision} are ready");
				}
				return 0;
			}
			catch (Exception ex)
			{
				return Program.HandleCommandException(formatter, ex);
			}
		});

		command.Add(checkCommand);
		command.Add(installCommand);
		command.Add(listCommand);
		command.Add(licensesCommand);
		command.Add(acceptLicensesCommand);
		command.Add(updateToolsCommand);
		command.Add(CreateSdkUninstallCommand());

		return command;
	}

	/// <summary>
	/// Fails with <see cref="ErrorCodes.AndroidLicensesNotAccepted"/> when the packages, or the packages
	/// they depend on, need a license that is not accepted yet.
	/// </summary>
	static async Task EnsureLicensesAcceptedAsync(IAndroidProvider androidProvider, string[] packages, CancellationToken cancellationToken)
	{
		List<AndroidLicense> licenses;
		try
		{
			licenses = await androidProvider.GetLicensesAsync(packages, cancellationToken);
		}
		catch (MauiToolException ex) when (ex.Code == ErrorCodes.NetworkRequestFailed)
		{
			// As for packages the feed doesn't describe, sdkmanager itself then declines a license that isn't accepted.
			return;
		}

		var pending = licenses
			.Where(license => !license.Accepted)
			.Select(license => license.Id)
			.ToList();

		if (pending.Count > 0)
			throw SdkManager.LicensesNotAccepted(packages, pending);
	}

	/// <summary>
	/// Lists packages with their license ids and dependencies. The listing itself must keep working when the
	/// manifest feed is unreachable, so the packages are returned as listed in that case.
	/// </summary>
	static async Task<List<SdkPackage>> AddLicenseInfoIfAvailableAsync(IAndroidProvider androidProvider, List<SdkPackage> packages, CancellationToken cancellationToken)
	{
		try
		{
			return await androidProvider.AddLicenseInfoAsync(packages, cancellationToken);
		}
		catch (MauiToolException ex) when (ex.Code == ErrorCodes.NetworkRequestFailed)
		{
			return packages;
		}
	}

	/// <summary>
	/// Writes <c>progress</c> records with the package id and percentage. sdkmanager reports a percentage
	/// per phase, so records are limited to one per package, phase and 10% step instead of one per update.
	/// </summary>
	static Action<AndroidPackageInstallProgress> CreateJsonInstallProgress(IOutputFormatter formatter)
	{
		(string Package, string Phase, int Step)? last = null;
		return progress =>
		{
			var current = (progress.Package, progress.Phase, Step: progress.Percent < 0 ? -1 : progress.Percent / 10);
			if (current == last)
				return;

			last = current;
			formatter.Write(new StatusMessageResult
			{
				Status = "progress",
				Message = $"{(progress.Phase.Length > 0 ? progress.Phase : "Installing")} {progress.Package}",
				Package = progress.Package,
				Percentage = progress.Percent < 0 ? null : progress.Percent
			});
		};
	}

	static Command CreateSdkUninstallCommand()
	{
		var command = new Command("uninstall", "Uninstall SDK packages")
		{
			new Argument<string[]>("packages") { Description = "Package names to uninstall", Arity = ArgumentArity.OneOrMore }
		};

		command.SetAction(async (ParseResult parseResult, CancellationToken cancellationToken) =>
		{
			var androidProvider = GetAndroidProvider(parseResult);

			var useJson = parseResult.GetValue(GlobalOptions.JsonOption);
			var dryRun = parseResult.GetValue(GlobalOptions.DryRunOption);
			var packages = parseResult.GetValue(
				(Argument<string[]>)parseResult.CommandResult.Command.Arguments.First())!;
			var formatter = Program.GetFormatter(parseResult);

			try
			{
				if (dryRun)
				{
					formatter.WriteInfo($"[dry-run] Would uninstall: {string.Join(", ", packages)}");
					return 0;
				}

				await androidProvider.UninstallPackagesAsync(packages, cancellationToken);

				if (useJson)
				{
					formatter.Write(new CliCommandResult
					{
						Success = true,
						Uninstalled = packages
					});
				}
				else
				{
					formatter.WriteSuccess($"Uninstalled: {string.Join(", ", packages)}");
				}
				return 0;
			}
			catch (Exception ex)
			{
				return Program.HandleCommandException(formatter, ex);
			}
		});

		return command;
	}

}
