// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Maui.Cli.Errors;
using Microsoft.Maui.Cli.Utils;

namespace Microsoft.Maui.Cli.Providers.Android;

public partial class SdkManager
{
	/// <summary>
	/// Adds each package's license id and dependencies from the manifest feed. The feed describes a
	/// curated subset of what sdkmanager lists; other packages are returned unchanged.
	/// </summary>
	public async Task<List<SdkPackage>> AddLicenseInfoAsync(IEnumerable<SdkPackage> packages,
		CancellationToken cancellationToken = default)
	{
		var manifest = await LoadManifestAsync(cancellationToken).ConfigureAwait(false);
		return packages
			.Select(package => manifest.TryGetPackage(package.Path, out var info)
				? package with { License = info.License, Dependencies = info.Dependencies }
				: package)
			.ToList();
	}

	/// <summary>
	/// Lists licenses with their text and whether this SDK already accepted them. Scoped to the licenses
	/// the given packages and their dependencies need, or every known license when <paramref name="packages"/> is null.
	/// </summary>
	public async Task<List<AndroidLicense>> GetLicensesAsync(IEnumerable<string>? packages = null,
		CancellationToken cancellationToken = default)
	{
		var manifest = await LoadManifestAsync(cancellationToken).ConfigureAwait(false);
		var sdkPath = _getSdkPath();
		var ids = packages is null ? manifest.Licenses.Keys : manifest.LicenseIdsFor(packages);

		return ids
			.Order(StringComparer.Ordinal)
			.Select(id => new AndroidLicense(id, manifest.Licenses[id], AndroidLicenseFiles.IsAccepted(sdkPath, id, manifest.Licenses[id])))
			.ToList();
	}

	/// <summary>
	/// Records licenses (all of them when <paramref name="licenseIds"/> is null) as accepted by writing the
	/// same hash files sdkmanager does, without prompting. Returns the accepted license ids.
	/// </summary>
	public async Task<List<string>> AcceptLicensesByIdAsync(IEnumerable<string>? licenseIds,
		CancellationToken cancellationToken = default)
	{
		var manifest = await LoadManifestAsync(cancellationToken).ConfigureAwait(false);
		var ids = (licenseIds ?? manifest.Licenses.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

		var unknown = ids.Where(id => !manifest.Licenses.ContainsKey(id)).ToList();
		if (unknown.Count > 0)
		{
			throw new MauiToolException(
				ErrorCodes.InvalidArgument,
				$"Unknown Android SDK license id: {string.Join(", ", unknown)}. Run 'maui android sdk licenses --json' to list the valid ids.");
		}

		var sdkPath = _getSdkPath() ?? PlatformDetector.Paths.DefaultAndroidSdkPath;
		foreach (var id in ids)
			AndroidLicenseFiles.Accept(sdkPath, id, manifest.Licenses[id]);

		return ids;
	}

	/// <summary>
	/// The error for a non-interactive install that needs licenses nobody accepted yet. Accepting a license
	/// is the user's consent, so the remediation is a user action rather than something the CLI does itself.
	/// <paramref name="licenseIds"/> is unknown when sdkmanager declined a package the manifest feed doesn't describe.
	/// </summary>
	internal static MauiToolException LicensesNotAccepted(IReadOnlyCollection<string> packages,
		IReadOnlyCollection<string>? licenseIds = null)
	{
		var context = new Dictionary<string, object> { ["packages"] = packages };
		if (licenseIds is { Count: > 0 })
			context["licenses"] = licenseIds;

		var licenses = licenseIds is { Count: > 0 } ? $" ({string.Join(", ", licenseIds)})" : string.Empty;
		const string AcceptForInstall = "Accept them for a single install: add --accept-licenses to the install command";
		return MauiToolException.UserActionRequired(
			ErrorCodes.AndroidLicensesNotAccepted,
			$"Android SDK licenses{licenses} must be accepted before installing {string.Join(", ", packages)}.",
			licenseIds is { Count: > 0 }
				?
				[
					"List the licenses and their text: maui android sdk licenses <packages> --json",
					"Accept them after the user has reviewed the text: maui android sdk accept-licenses --id <license-id>",
					AcceptForInstall,
				]
				: [AcceptForInstall],
			context);
	}

	Task<AndroidSdkManifest> LoadManifestAsync(CancellationToken cancellationToken)
		=> _loadManifest(_sdkManager.ManifestFeedUrl, cancellationToken);
}
