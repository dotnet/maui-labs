// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Maui.Cli.Models;
using Microsoft.Maui.Cli.Providers.Android;

namespace Microsoft.Maui.Cli.UnitTests.Fakes;

/// <summary>
/// Hand-written fake for <see cref="IAndroidProvider"/> used in unit tests.
/// Set the public properties to control return values; inspect the tracking
/// lists to verify which methods were called and with what arguments.
/// </summary>
public class FakeAndroidProvider : IAndroidProvider
{
	// --- Configurable return values ---

	public string? SdkPath { get; set; }
	public string? JdkPath { get; set; }
	public bool IsSdkInstalled { get; set; }
	public bool IsJdkInstalled { get; set; }
	public bool SdkPathRequiresElevation { get; set; }

	public List<HealthCheck> HealthChecks { get; set; } = new();
	public List<Device> Devices { get; set; } = new();

	/// <summary>
	/// Platforms this fake claims to serve. Settable so tests can simulate a provider that has
	/// been extended to a new platform and assert the device manager follows it.
	/// </summary>
	public IReadOnlyList<string> SupportedPlatforms { get; set; } = [Platforms.Android];
	public List<AvdInfo> Avds { get; set; } = new();
	public List<string> DeviceProfiles { get; set; } = new();
	public List<SdkPackage> InstalledPackages { get; set; } = new();
	public List<SdkPackage> AvailablePackages { get; set; } = new();
	public string? MostRecentSystemImage { get; set; }
	public bool LicensesAccepted { get; set; }
	public (string Command, string Arguments)? LicenseAcceptanceCommand { get; set; }

	/// <summary>Licenses returned by <see cref="GetLicensesAsync"/>.</summary>
	public List<AndroidLicense> Licenses { get; set; } = new();

	/// <summary>License id and dependencies <see cref="AddLicenseInfoAsync"/> adds, keyed by package path.</summary>
	public Dictionary<string, (string? License, string[]? Dependencies)> PackageLicenseInfo { get; } = new();

	/// <summary>When set, <see cref="AddLicenseInfoAsync"/> and <see cref="GetLicensesAsync"/> throw it (e.g. an unreachable manifest feed).</summary>
	public Exception? ManifestFeedException { get; set; }

	/// <summary>When set, <see cref="InstallAsync"/>, the streaming <c>InstallPackagesAsync</c> overload and <see cref="AcceptLicensesByIdAsync"/> throw it (e.g. access denied).</summary>
	public Exception? SdkWriteException { get; set; }

	/// <summary>Events the streaming <c>InstallPackagesAsync</c> overload reports instead of one 100% event per package.</summary>
	public List<AndroidPackageInstallProgress>? InstallProgressEvents { get; set; }

	/// <summary>
	/// Optional delegate for <see cref="CreateAvdAsync"/>. When set, the delegate
	/// produces the return value; otherwise a default <see cref="AvdInfo"/> is built
	/// from the supplied arguments.
	/// </summary>
	public Func<string, string, string, bool, AvdInfo>? CreateAvdFunc { get; set; }

	/// <summary>
	/// Optional delegate for <see cref="GetMostRecentSystemImageAsync"/>. When set
	/// it is called instead of returning <see cref="MostRecentSystemImage"/>.
	/// </summary>
	public Func<CancellationToken, Task<string?>>? GetMostRecentSystemImageFunc { get; set; }

	/// <summary>
	/// Optional delegate invoked by <see cref="InstallAsync"/> so tests can simulate
	/// progress reporting.
	/// </summary>
	public Action<string?, string?, int?, IEnumerable<string>?, IProgress<string>?, CancellationToken>? InstallCallback { get; set; }

	// --- Call tracking ---

	public List<string> DeletedAvds { get; } = new();
	public List<(string Name, bool ColdBoot, bool Wait, bool NoWindow)> StartedAvds { get; } = new();
	public List<(string Name, string DeviceProfile, string SystemImage, bool Force)> CreatedAvds { get; } = new();
	public List<List<string>> InstalledPackageSets { get; } = new();

	/// <summary>The <c>acceptLicenses</c> argument of each <c>InstallPackagesAsync</c> call.</summary>
	public List<bool> InstallPackagesAcceptLicenses { get; } = new();

	/// <summary>The package scope of each <see cref="GetLicensesAsync"/> call (null = all licenses).</summary>
	public List<List<string>?> GetLicensesRequests { get; } = new();

	/// <summary>The ids of each <see cref="AcceptLicensesByIdAsync"/> call (null = all licenses).</summary>
	public List<List<string>?> AcceptedLicenseIds { get; } = new();
	public List<string> StoppedEmulators { get; } = new();
	public List<List<string>> UninstalledPackageSets { get; } = new();
	public int AcceptLicensesCalled { get; private set; }
	public List<(string? SdkPath, string? JdkPath, int? JdkVersion, List<string>? AdditionalPackages)> InstallCalls { get; } = new();
	public List<string> InstallSdkToolsCalls { get; } = new();
	public List<string> EnsureLatestSdkToolsCalls { get; } = new();
	public string? EnsureLatestSdkToolsRevision { get; set; }
	public List<int?> InstallJdkCalls { get; } = new();
	public bool Disposed { get; private set; }

	/// <summary>Number of times <see cref="GetDevicesAsync"/> was invoked.</summary>
	public int GetDevicesCallCount { get; private set; }

	/// <summary>Number of times <see cref="GetAvdsAsync"/> was invoked.</summary>
	public int GetAvdsCallCount { get; private set; }

	// --- Port management: configurable return values + call tracking ---

	public List<AndroidPortMapping> ForwardPorts { get; set; } = new();
	public List<AndroidPortMapping> ReversePorts { get; set; } = new();

	public List<(string Serial, int HostPort, int DevicePort)> AddedForwardPorts { get; } = new();
	public List<(string Serial, int DevicePort, int HostPort)> AddedReversePorts { get; } = new();
	public List<string> ClearedForwardPorts { get; } = new();
	public List<string> ClearedReversePorts { get; } = new();

	// --- IAndroidProvider implementation ---

	public Task<List<HealthCheck>> CheckHealthAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult(HealthChecks);

	public Task<List<Device>> GetDevicesAsync(CancellationToken cancellationToken = default)
	{
		GetDevicesCallCount++;
		return Task.FromResult(Devices);
	}

	public Task<List<AvdInfo>> GetAvdsAsync(CancellationToken cancellationToken = default)
	{
		GetAvdsCallCount++;
		return Task.FromResult(Avds);
	}

	public Task<List<string>> GetDeviceProfilesAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult(DeviceProfiles);

	public Task<AvdInfo> CreateAvdAsync(string name, string deviceProfile, string systemImage, bool force = false, CancellationToken cancellationToken = default)
	{
		CreatedAvds.Add((name, deviceProfile, systemImage, force));

		var result = CreateAvdFunc != null
			? CreateAvdFunc(name, deviceProfile, systemImage, force)
			: new AvdInfo { Name = name, DeviceProfile = deviceProfile, SystemImage = systemImage };

		return Task.FromResult(result);
	}

	public Task DeleteAvdAsync(string name, CancellationToken cancellationToken = default)
	{
		DeletedAvds.Add(name);
		return Task.CompletedTask;
	}

	public Task StartAvdAsync(string name, bool coldBoot = false, bool wait = false,
		CancellationToken cancellationToken = default, bool noWindow = false)
	{
		StartedAvds.Add((name, coldBoot, wait, noWindow));
		return Task.CompletedTask;
	}

	public Task StopEmulatorAsync(string deviceSerial, CancellationToken cancellationToken = default)
	{
		StoppedEmulators.Add(deviceSerial);
		return Task.CompletedTask;
	}

	public Task<IReadOnlyList<AndroidPortMapping>> ListForwardPortsAsync(string deviceSerial, CancellationToken cancellationToken = default)
		=> Task.FromResult<IReadOnlyList<AndroidPortMapping>>(ForwardPorts);

	public Task<IReadOnlyList<AndroidPortMapping>> ListReversePortsAsync(string deviceSerial, CancellationToken cancellationToken = default)
		=> Task.FromResult<IReadOnlyList<AndroidPortMapping>>(ReversePorts);

	public Task AddForwardPortAsync(string deviceSerial, int hostPort, int devicePort, CancellationToken cancellationToken = default)
	{
		AddedForwardPorts.Add((deviceSerial, hostPort, devicePort));
		return Task.CompletedTask;
	}

	public Task AddReversePortAsync(string deviceSerial, int devicePort, int hostPort, CancellationToken cancellationToken = default)
	{
		AddedReversePorts.Add((deviceSerial, devicePort, hostPort));
		return Task.CompletedTask;
	}

	public Task ClearForwardPortsAsync(string deviceSerial, CancellationToken cancellationToken = default)
	{
		ClearedForwardPorts.Add(deviceSerial);
		return Task.CompletedTask;
	}

	public Task ClearReversePortsAsync(string deviceSerial, CancellationToken cancellationToken = default)
	{
		ClearedReversePorts.Add(deviceSerial);
		return Task.CompletedTask;
	}

	public Task<List<SdkPackage>> GetInstalledPackagesAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult(InstalledPackages);

	public Task<List<SdkPackage>> GetAvailablePackagesAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult(AvailablePackages);

	public Task<List<SdkPackage>> AddLicenseInfoAsync(IEnumerable<SdkPackage> packages, CancellationToken cancellationToken = default)
	{
		if (ManifestFeedException is not null)
			throw ManifestFeedException;

		return Task.FromResult(packages
			.Select(p => PackageLicenseInfo.TryGetValue(p.Path, out var info)
				? p with { License = info.License, Dependencies = info.Dependencies }
				: p)
			.ToList());
	}

	public Task<string?> GetMostRecentSystemImageAsync(CancellationToken cancellationToken = default)
	{
		if (GetMostRecentSystemImageFunc != null)
			return GetMostRecentSystemImageFunc(cancellationToken);

		return Task.FromResult(MostRecentSystemImage);
	}

	public Task InstallPackagesAsync(IEnumerable<string> packages, bool acceptLicenses = false, CancellationToken cancellationToken = default)
	{
		InstalledPackageSets.Add(packages.ToList());
		InstallPackagesAcceptLicenses.Add(acceptLicenses);
		return Task.CompletedTask;
	}

	public Task InstallPackagesAsync(IEnumerable<string> packages, bool acceptLicenses, Action<string, int, int>? onProgress, CancellationToken cancellationToken = default)
	{
		var pkgList = packages.ToList();
		InstalledPackageSets.Add(pkgList);
		InstallPackagesAcceptLicenses.Add(acceptLicenses);
		if (onProgress is not null)
		{
			for (var i = 0; i < pkgList.Count; i++)
				onProgress(pkgList[i], i + 1, pkgList.Count);
		}
		return Task.CompletedTask;
	}

	public Task InstallPackagesAsync(IEnumerable<string> packages, bool acceptLicenses, Action<AndroidPackageInstallProgress>? onProgress, CancellationToken cancellationToken = default)
	{
		if (SdkWriteException is not null)
			throw SdkWriteException;

		var pkgList = packages.ToList();
		InstalledPackageSets.Add(pkgList);
		InstallPackagesAcceptLicenses.Add(acceptLicenses);
		if (onProgress is not null)
		{
			if (InstallProgressEvents is not null)
			{
				foreach (var progress in InstallProgressEvents)
					onProgress(progress);
			}
			else
			{
				for (var i = 0; i < pkgList.Count; i++)
					onProgress(new AndroidPackageInstallProgress(pkgList[i], i + 1, pkgList.Count, "Installing", 100));
			}
		}
		return Task.CompletedTask;
	}

	public Task UninstallPackagesAsync(IEnumerable<string> packages, CancellationToken cancellationToken = default)
	{
		UninstalledPackageSets.Add(packages.ToList());
		return Task.CompletedTask;
	}

	public Task AcceptLicensesAsync(CancellationToken cancellationToken = default)
	{
		AcceptLicensesCalled++;
		return Task.CompletedTask;
	}

	public Task AcceptLicensesAsync(Action<string>? onProgress, CancellationToken cancellationToken = default)
	{
		AcceptLicensesCalled++;
		return Task.CompletedTask;
	}

	public Task<List<AndroidLicense>> GetLicensesAsync(IEnumerable<string>? packages = null, CancellationToken cancellationToken = default)
	{
		GetLicensesRequests.Add(packages?.ToList());
		if (ManifestFeedException is not null)
			throw ManifestFeedException;

		return Task.FromResult(Licenses);
	}

	public Task<List<string>> AcceptLicensesByIdAsync(IEnumerable<string>? licenseIds, CancellationToken cancellationToken = default)
	{
		if (SdkWriteException is not null)
			throw SdkWriteException;

		var ids = licenseIds?.ToList();
		AcceptedLicenseIds.Add(ids);
		return Task.FromResult(ids ?? Licenses.Select(l => l.Id).ToList());
	}

	public Task<bool> AreLicensesAcceptedAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult(LicensesAccepted);

	public (string Command, string Arguments)? GetLicenseAcceptanceCommand()
		=> LicenseAcceptanceCommand;

	public Task InstallJdkAsync(int? version = null, string? installPath = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
	{
		InstallJdkCalls.Add(version);
		return Task.CompletedTask;
	}

	public Task InstallAsync(string? sdkPath = null, string? jdkPath = null, int? jdkVersion = null, IEnumerable<string>? additionalPackages = null, bool acceptLicenses = false, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
	{
		InstallCalls.Add((sdkPath, jdkPath, jdkVersion, additionalPackages?.ToList()));
		if (SdkWriteException is not null)
			throw SdkWriteException;

		InstallCallback?.Invoke(sdkPath, jdkPath, jdkVersion, additionalPackages, progress, cancellationToken);
		return Task.CompletedTask;
	}

	public Task InstallSdkToolsAsync(string targetPath, Action<string, int, string>? onProgress = null, CancellationToken cancellationToken = default)
	{
		InstallSdkToolsCalls.Add(targetPath);
		return Task.CompletedTask;
	}

	public Task<string?> EnsureLatestSdkToolsAsync(string targetPath, Action<string, int, string>? onProgress = null, CancellationToken cancellationToken = default)
	{
		EnsureLatestSdkToolsCalls.Add(targetPath);
		return Task.FromResult(EnsureLatestSdkToolsRevision);
	}

	public void OverrideSdkPath(string path) => SdkPath = path;

	public void OverrideJdkPath(string path) => JdkPath = path;

	public void Dispose()
	{
		Disposed = true;
	}
}
