// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Maui.Cli.Models;

namespace Microsoft.Maui.Cli.Providers.Android;

/// <summary>
/// Interface for Android SDK and device operations.
/// </summary>
public interface IAndroidProvider : IDisposable
{
	/// <summary>
	/// Gets the Android SDK path.
	/// </summary>
	string? SdkPath { get; }

	/// <summary>
	/// Gets the JDK path.
	/// </summary>
	string? JdkPath { get; }

	/// <summary>
	/// Checks if the Android SDK is installed.
	/// </summary>
	bool IsSdkInstalled { get; }

	/// <summary>
	/// Checks if a compatible JDK is installed.
	/// </summary>
	bool IsJdkInstalled { get; }

	/// <summary>
	/// Checks if the SDK is in a protected location that requires administrator access.
	/// </summary>
	bool SdkPathRequiresElevation { get; }

	/// <summary>
	/// Gets the health status of Android tooling.
	/// </summary>
	Task<List<HealthCheck>> CheckHealthAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// The platforms <see cref="GetDevicesAsync"/> can currently produce devices for.
	/// </summary>
	/// <remarks>
	/// Declared by the provider rather than by its callers so the two cannot drift: a device
	/// manager uses this to decide whether to query this provider at all, and then filters the
	/// results on the same platform. If an implementation starts tagging devices with a new
	/// platform it must list it here, otherwise those devices are never asked for.
	/// </remarks>
	IReadOnlyList<string> SupportedPlatforms { get; }

	/// <summary>
	/// Lists connected Android devices and running emulators.
	/// </summary>
	/// <remarks>
	/// Every returned device must be tagged with a platform listed in
	/// <see cref="SupportedPlatforms"/>, or it will be filtered out downstream.
	/// </remarks>
	Task<List<Device>> GetDevicesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Lists available AVDs.
	/// </summary>
	Task<List<AvdInfo>> GetAvdsAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Lists available AVD device profile ids (e.g. "pixel_6", "Nexus 10") that can be
	/// used as the device profile when creating an AVD. Returns an empty list if the
	/// SDK's avdmanager is unavailable or the query fails.
	/// </summary>
	Task<List<string>> GetDeviceProfilesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Creates a new AVD.
	/// </summary>
	Task<AvdInfo> CreateAvdAsync(string name, string deviceProfile, string systemImage, bool force = false, CancellationToken cancellationToken = default);

	/// <summary>
	/// Deletes an AVD.
	/// </summary>
	Task DeleteAvdAsync(string name, CancellationToken cancellationToken = default);

	/// <summary>
	/// Starts an AVD.
	/// </summary>
	Task StartAvdAsync(string name, bool coldBoot = false, bool wait = false, CancellationToken cancellationToken = default, bool noWindow = false);

	/// <summary>
	/// Stops a running emulator.
	/// </summary>
	Task StopEmulatorAsync(string deviceSerial, CancellationToken cancellationToken = default);

	/// <summary>
	/// Lists active <c>adb forward</c> (host → device) port rules for a device.
	/// </summary>
	Task<IReadOnlyList<AndroidPortMapping>> ListForwardPortsAsync(string deviceSerial, CancellationToken cancellationToken = default);

	/// <summary>
	/// Lists active <c>adb reverse</c> (device → host) port rules for a device.
	/// </summary>
	Task<IReadOnlyList<AndroidPortMapping>> ListReversePortsAsync(string deviceSerial, CancellationToken cancellationToken = default);

	/// <summary>
	/// Adds an <c>adb forward tcp:hostPort tcp:devicePort</c> rule.
	/// </summary>
	Task AddForwardPortAsync(string deviceSerial, int hostPort, int devicePort, CancellationToken cancellationToken = default);

	/// <summary>
	/// Adds an <c>adb reverse tcp:devicePort tcp:hostPort</c> rule.
	/// </summary>
	Task AddReversePortAsync(string deviceSerial, int devicePort, int hostPort, CancellationToken cancellationToken = default);

	/// <summary>
	/// Removes all <c>adb forward</c> rules for a device.
	/// </summary>
	Task ClearForwardPortsAsync(string deviceSerial, CancellationToken cancellationToken = default);

	/// <summary>
	/// Removes all <c>adb reverse</c> rules for a device.
	/// </summary>
	Task ClearReversePortsAsync(string deviceSerial, CancellationToken cancellationToken = default);

	/// <summary>
	/// Lists installed SDK packages.
	/// </summary>
	Task<List<SdkPackage>> GetInstalledPackagesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Lists SDK packages available for installation.
	/// </summary>
	Task<List<SdkPackage>> GetAvailablePackagesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Adds each package's license id and dependency package paths from the Android manifest feed.
	/// The feed covers a subset of the packages sdkmanager lists; the others are returned unchanged.
	/// </summary>
	Task<List<SdkPackage>> AddLicenseInfoAsync(IEnumerable<SdkPackage> packages, CancellationToken cancellationToken = default);

	/// <summary>
	/// Gets the most recent installed system image for AVD creation.
	/// Returns the system image path (e.g., "system-images;android-35;google_apis;arm64-v8a") or null if none found.
	/// </summary>
	Task<string?> GetMostRecentSystemImageAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Installs SDK packages.
	/// </summary>
	Task InstallPackagesAsync(IEnumerable<string> packages, bool acceptLicenses = false, CancellationToken cancellationToken = default);

	/// <summary>
	/// Installs SDK packages with per-package progress reporting.
	/// </summary>
	Task InstallPackagesAsync(IEnumerable<string> packages, bool acceptLicenses, Action<string, int, int>? onProgress, CancellationToken cancellationToken = default);

	/// <summary>
	/// Installs SDK packages with live per-package progress (phase + percent) streamed from
	/// <c>sdkmanager</c> so large downloads/extractions surface real progress instead of appearing to hang.
	/// </summary>
	Task InstallPackagesAsync(IEnumerable<string> packages, bool acceptLicenses, Action<AndroidPackageInstallProgress>? onProgress, CancellationToken cancellationToken = default);

	/// <summary>
	/// Uninstalls SDK packages.
	/// </summary>
	Task UninstallPackagesAsync(IEnumerable<string> packages, CancellationToken cancellationToken = default);

	/// <summary>
	/// Accepts all SDK licenses.
	/// </summary>
	Task AcceptLicensesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Accepts all SDK licenses with progress reporting.
	/// </summary>
	Task AcceptLicensesAsync(Action<string>? onProgress, CancellationToken cancellationToken = default);

	/// <summary>
	/// Lists SDK licenses with their text and whether they are already accepted. Scoped to the licenses
	/// the given packages (and their dependencies) need, or every known license when <paramref name="packages"/> is null.
	/// </summary>
	Task<List<AndroidLicense>> GetLicensesAsync(IEnumerable<string>? packages = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Accepts SDK licenses by id without prompting (all of them when <paramref name="licenseIds"/> is null)
	/// and returns the accepted ids.
	/// </summary>
	Task<List<string>> AcceptLicensesByIdAsync(IEnumerable<string>? licenseIds, CancellationToken cancellationToken = default);

	/// <summary>
	/// Checks if SDK licenses have been accepted.
	/// </summary>
	Task<bool> AreLicensesAcceptedAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Gets the command and arguments to run for interactive license acceptance.
	/// Returns (command, arguments) tuple for IDE terminal integration.
	/// </summary>
	(string Command, string Arguments)? GetLicenseAcceptanceCommand();

	/// <summary>
	/// Installs JDK if not present. When <paramref name="version"/> is null,
	/// <see cref="JdkManager.DefaultJdkVersion"/> is used.
	/// </summary>
	Task InstallJdkAsync(int? version = null, string? installPath = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Installs the Android development environment. When <paramref name="jdkVersion"/> is null,
	/// <see cref="JdkManager.DefaultJdkVersion"/> is used.
	/// </summary>
	Task InstallAsync(string? sdkPath = null, string? jdkPath = null, int? jdkVersion = null, IEnumerable<string>? additionalPackages = null, bool acceptLicenses = false, IProgress<string>? progress = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Installs Android SDK command-line tools with structured progress reporting.
	/// </summary>
	Task InstallSdkToolsAsync(string targetPath, Action<string, int, string>? onProgress = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Ensures the Android SDK at <paramref name="targetPath"/> contains the latest
	/// <c>cmdline-tools;latest</c> package, bootstrapping and/or updating from the Google
	/// catalog as needed. Returns the resolved command-line tools revision, or
	/// <see langword="null"/> when the revision could not be determined.
	/// </summary>
	Task<string?> EnsureLatestSdkToolsAsync(string targetPath, Action<string, int, string>? onProgress = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Overrides the Android SDK path for the current session.
	/// Rebuilds downstream tool wrappers (SdkManager, AvdManager, Adb) to use the new path.
	/// </summary>
	void OverrideSdkPath(string path);

	/// <summary>
	/// Overrides the JDK path for the current session.
	/// Rebuilds downstream tool wrappers so JAVA_HOME reflects the new path.
	/// </summary>
	void OverrideJdkPath(string path);

}

/// <summary>
/// Information about an Android Virtual Device.
/// </summary>
public record AvdInfo
{
	public required string Name { get; init; }
	public string? DeviceProfile { get; init; }

	/// <summary>
	/// Device manufacturer as configured in the AVD (e.g. "Google", "Samsung").
	/// Read from <c>hw.device.manufacturer</c> in config.ini.
	/// </summary>
	public string? Manufacturer { get; init; }

	public string? SystemImage { get; init; }
	public string? Target { get; init; }
	public string? Path { get; init; }

	/// <summary>
	/// True when the AVD directory contains a runtime lock file
	/// (e.g. <c>hardware-qemu.ini.lock</c>), indicating that an
	/// emulator instance is currently starting, booting, or running
	/// for this AVD.
	/// </summary>
	public bool IsLocked { get; init; }
}

/// <summary>
/// Information about an SDK package (installed or available).
/// </summary>
public record SdkPackage
{
	public required string Path { get; init; }
	public string? Version { get; init; }
	public string? Description { get; init; }
	public string? Location { get; init; }
	public bool IsInstalled { get; init; }

	/// <summary>
	/// Id of the license that must be accepted to install this package, or <see langword="null"/> when
	/// there is none or the Android manifest feed does not describe the package.
	/// </summary>
	public string? License { get; init; }

	/// <summary>
	/// Paths of the packages this one depends on, when the Android manifest feed lists them.
	/// </summary>
	public string[]? Dependencies { get; init; }
}

/// <summary>
/// Live progress for a single SDK package install, surfaced from the streamed
/// <c>sdkmanager</c> stdout so long downloads/extractions don't appear to hang.
/// </summary>
/// <param name="Package">The package being installed (e.g. <c>system-images;android-37.0;google_apis_ps16k;arm64-v8a</c>).</param>
/// <param name="PackageIndex">1-based index of this package within the overall batch.</param>
/// <param name="PackageTotal">Total number of packages in the batch.</param>
/// <param name="Phase">Human-readable phase parsed from sdkmanager output (e.g. <c>Downloading</c>, <c>Unzipping</c>), <c>Installed</c> once the package finished, or empty when unknown.</param>
/// <param name="Percent">Percent (0-100) for the current package, or -1 when sdkmanager has not reported a percentage yet.</param>
public record AndroidPackageInstallProgress(
	string Package,
	int PackageIndex,
	int PackageTotal,
	string Phase,
	int Percent);
