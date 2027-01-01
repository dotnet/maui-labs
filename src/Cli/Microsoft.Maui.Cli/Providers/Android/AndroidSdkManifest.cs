// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Maui.Cli.Errors;

namespace Microsoft.Maui.Cli.Providers.Android;

/// <summary>
/// License texts, per-package license ids and dependencies from the Android manifest feed, the same
/// catalog the upstream <c>Xamarin.Android.Tools.SdkManager</c> bootstraps from. sdkmanager only
/// prints them during an interactive session, and the upstream parser keeps none of them.
/// </summary>
internal sealed partial class AndroidSdkManifest
{
	static readonly HttpClient s_httpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

	readonly Dictionary<string, string> _licenses = new(StringComparer.Ordinal);
	readonly Dictionary<string, PackageInfo> _packages = new(StringComparer.OrdinalIgnoreCase);

	internal readonly record struct PackageInfo(string? License, string[]? Dependencies, Version? Revision = null);

	/// <summary>License text by license id.</summary>
	public IReadOnlyDictionary<string, string> Licenses => _licenses;

	public bool TryGetPackage(string path, out PackageInfo package) => _packages.TryGetValue(path, out package);

	public static async Task<AndroidSdkManifest> LoadAsync(string url, CancellationToken cancellationToken)
	{
		try
		{
			var xml = await s_httpClient.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
			return Parse(xml);
		}
		catch (Exception ex) when (ex is HttpRequestException or XmlException
			|| (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
		{
			throw new MauiToolException(
				ErrorCodes.NetworkRequestFailed,
				$"Could not read the Android SDK manifest from {url}: {ex.Message}",
				nativeError: ex.Message);
		}
	}

	internal static AndroidSdkManifest Parse(string xml)
	{
		var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
		using var reader = XmlReader.Create(new StringReader(xml), settings);
		var root = XDocument.Load(reader).Root!;

		var manifest = new AndroidSdkManifest();

		foreach (var license in root.Elements("licenses").Elements("license"))
		{
			// The id becomes a file name under licenses/, so only accept plain names.
			var id = (string?)license.Attribute("id");
			if (id is not null && LicenseId().IsMatch(id))
				manifest._licenses.TryAdd(id, license.Value);
		}

		// Well-formed XML that is not the manifest (an error page, say) must not look like an empty catalog.
		if (manifest._licenses.Count == 0)
			throw new XmlException("The document does not list any Android SDK licenses.");

		foreach (var component in root.Elements().Where(element => element.Name != "licenses"))
		{
			var path = (string?)component.Attribute("path");
			if (string.IsNullOrEmpty(path))
				continue;

			var license = (string?)component.Attribute("license");
			var dependencies = component.Elements("dependencies").Elements("dependency")
				.Select(dependency => (string?)dependency.Attribute("path"))
				.OfType<string>()
				.Where(dependency => dependency.Length > 0)
				.Distinct()
				.ToArray();
			var package = new PackageInfo(
				string.IsNullOrEmpty(license) ? null : license,
				dependencies.Length > 0 ? dependencies : null,
				ParseRevision((string?)component.Attribute("revision")));

			manifest.AddNewest(path, package);

			// "cmdline-tools;latest" is published as the newest "cmdline-tools;<revision>" with filesystem-path "cmdline-tools/latest".
			var fileSystemPath = ((string?)component.Attribute("filesystem-path"))?.Replace('/', ';');
			if (!string.IsNullOrEmpty(fileSystemPath))
				manifest.AddNewest(fileSystemPath, package);
		}

		return manifest;
	}

	// A package is listed once per revision, in no reliable order, and the license can change between revisions.
	void AddNewest(string path, PackageInfo package)
	{
		if (!_packages.TryGetValue(path, out var known) || Comparer<Version?>.Default.Compare(package.Revision, known.Revision) > 0)
			_packages[path] = package;
	}

	// Revisions are 1 to 4 numeric components ("8", "21.0", "36.0.0"); System.Version needs at least two.
	static Version? ParseRevision(string? revision) =>
		!string.IsNullOrEmpty(revision) && Version.TryParse(revision.Contains('.') ? revision : revision + ".0", out var version)
			? version
			: null;

	/// <summary>
	/// The ids of the licenses (with a known text) the given packages and their dependencies require.
	/// Packages the manifest does not describe contribute nothing.
	/// </summary>
	public IReadOnlyCollection<string> LicenseIdsFor(IEnumerable<string> packagePaths)
	{
		var ids = new HashSet<string>(StringComparer.Ordinal);
		var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var pending = new Stack<string>(packagePaths);

		while (pending.TryPop(out var path))
		{
			if (!visited.Add(path) || !_packages.TryGetValue(path, out var package))
				continue;

			if (package.License is { } license && _licenses.ContainsKey(license))
				ids.Add(license);

			foreach (var dependency in package.Dependencies ?? [])
				pending.Push(dependency);
		}

		return ids;
	}

	[GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*\z")]
	private static partial Regex LicenseId();
}
