// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using Microsoft.Maui.Cli.Errors;
using Microsoft.Maui.Cli.Providers.Android;
using Xunit;

namespace Microsoft.Maui.Cli.UnitTests;

public class AndroidSdkLicenseTests : IDisposable
{
	// A real license and the hash the Android SDK tools wrote for it. Its inner double spaces, single line
	// breaks and blank lines have to be normalized exactly like the SDK tools do, or sdkmanager ignores the file.
	const string IntelExtraLicense = """
		Intel (R) Hardware Accelerated Execution Manager
		End-User License Agreement

		Copyright (c) 2012 Intel Corporation.
		All rights reserved.

		Redistribution. Redistribution and use in binary form, without modification, are permitted provided that the following conditions are met:

		1.Redistributions must reproduce the above copyright notice and the following disclaimer in the  documentation and/or other materials provided with the distribution.

		2.Neither the name of Intel Corporation nor the names of its suppliers may be used to endorse or promote  products derived from this software without specific prior written permission.

		3.No reverse engineering, de-compilation, or disassembly of this software is permitted. Limited patent license. Intel Corporation grants a world-wide, royalty-free, non-exclusive license under  patents it now or hereafter owns or controls to make, have made, use, import, offer to sell and sell ("Utilize") this software, but solely to the extent that any such patent is necessary to Utilize the  software alone. The patent license shall not apply to any combinations which include this software. No  hardware per se is licensed hereunder.

		DISCLAIMER.
		THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR  IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR  A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY  DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,  PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION)  HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING  NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE  POSSIBILITY OF SUCH DAMAGE.
		""";

	const string IntelExtraLicenseHash = "d975f751698a77b662f1254ddbeed3901e976f5a";

	const string ManifestFeed = """
		<xamarin-android>
		  <licenses>
		    <license id="android-sdk-license" type="text">SDK terms</license>
		    <license id="extra-license" type="text">Extra terms</license>
		    <license id="../unsafe" type="text">Not a plain file name</license>
		  </licenses>
		  <cmdline-tools path="cmdline-tools;21.0" filesystem-path="cmdline-tools/latest" revision="21.0" license="android-sdk-license" />
		  <platform-tools path="platform-tools" revision="9" license="extra-license" />
		  <platform-tools path="platform-tools" revision="10" license="android-sdk-license" />
		  <emulator path="emulator" revision="1" license="extra-license" />
		  <system-image path="system-images;android-34;default;x86_64" revision="1" license="android-sdk-license">
		    <dependencies><dependency path="emulator" /></dependencies>
		  </system-image>
		  <tool path="tool-without-license" />
		</xamarin-android>
		""";

	readonly string _sdkPath = Path.Combine(Path.GetTempPath(), $"maui sdk {Guid.NewGuid():N}");

	public void Dispose()
	{
		if (Directory.Exists(_sdkPath))
			Directory.Delete(_sdkPath, recursive: true);
	}

	[Fact]
	public void ComputeHash_RealLicense_MatchesHashWrittenBySdkTools()
	{
		Assert.Equal(IntelExtraLicenseHash, AndroidLicenseFiles.ComputeHash(IntelExtraLicense));
	}

	// Expected forms follow AOSP's TrimStringAdapter, which sdkmanager hashes.
	[Theory]
	[InlineData("a \nb", "a b")]
	[InlineData("a\n  b", "a b")]
	[InlineData("a\n \nb", "a\n\nb")]
	public void ComputeHash_NormalizesWhitespaceLikeTheSdkTools(string text, string normalized)
	{
		Assert.Equal(Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(normalized))), AndroidLicenseFiles.ComputeHash(text));
	}

	[Fact]
	public void Accept_AddsHashWithoutDroppingEarlierOnes_AndIsIdempotent()
	{
		var file = Path.Combine(_sdkPath, "licenses", "extra-license");
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		File.WriteAllText(file, "\nearlier-revision-hash");

		Assert.False(AndroidLicenseFiles.IsAccepted(_sdkPath, "extra-license", IntelExtraLicense));

		AndroidLicenseFiles.Accept(_sdkPath, "extra-license", IntelExtraLicense);
		AndroidLicenseFiles.Accept(_sdkPath, "extra-license", IntelExtraLicense);

		Assert.Equal(["", "earlier-revision-hash", IntelExtraLicenseHash], File.ReadAllLines(file));
		Assert.True(AndroidLicenseFiles.IsAccepted(_sdkPath, "extra-license", IntelExtraLicense));
		Assert.False(AndroidLicenseFiles.IsAccepted(_sdkPath, "extra-license", IntelExtraLicense + " changed"));
	}

	[Fact]
	public void Parse_ReadsLicensesAndPackageLicenseAndDependencies()
	{
		var manifest = AndroidSdkManifest.Parse(ManifestFeed);

		Assert.Equal(["android-sdk-license", "extra-license"], manifest.Licenses.Keys.Order());
		Assert.Equal("SDK terms", manifest.Licenses["android-sdk-license"]);

		// A package is listed once per revision, in no reliable order: the newest revision's license wins (10 > 9).
		Assert.Equal("android-sdk-license", GetPackage(manifest, "platform-tools").License);
		Assert.Equal(["emulator"], GetPackage(manifest, "system-images;android-34;default;x86_64").Dependencies!);
		Assert.Equal("android-sdk-license", GetPackage(manifest, "cmdline-tools;latest").License);

		var withoutLicense = GetPackage(manifest, "tool-without-license");
		Assert.Null(withoutLicense.License);
		Assert.Null(withoutLicense.Dependencies);
		Assert.False(manifest.TryGetPackage("not-in-the-feed", out _));
	}

	[Fact]
	public void Parse_DocumentWithoutLicenses_Throws()
	{
		Assert.Throws<XmlException>(() => AndroidSdkManifest.Parse("<html><body>Sign in to the network</body></html>"));
	}

	[Fact]
	public async Task LoadAsync_UnreachableFeed_ThrowsNetworkError()
	{
		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		listener.Stop();

		var error = await Assert.ThrowsAsync<MauiToolException>(
			() => AndroidSdkManifest.LoadAsync($"http://127.0.0.1:{port}/manifest.xml", CancellationToken.None));

		Assert.Equal(ErrorCodes.NetworkRequestFailed, error.Code);
	}

	[Fact]
	public async Task GetLicensesAsync_ReportsAcceptedLicensesAndScopesToPackagesAndDependencies()
	{
		using var upstream = new Xamarin.Android.Tools.SdkManager();
		using var manager = CreateManager(upstream);
		AndroidLicenseFiles.Accept(_sdkPath, "android-sdk-license", "SDK terms");

		var all = await manager.GetLicensesAsync();
		var forPlatformTools = await manager.GetLicensesAsync(["platform-tools"]);
		var forSystemImage = await manager.GetLicensesAsync(["system-images;android-34;default;x86_64"]);

		Assert.Equal([("android-sdk-license", true), ("extra-license", false)], all.Select(l => (l.Id, l.Accepted)));
		Assert.Equal("Extra terms", all[1].Text);
		Assert.Equal(["android-sdk-license"], forPlatformTools.Select(l => l.Id));
		// The system image needs the license of the emulator it depends on as well.
		Assert.Equal(["android-sdk-license", "extra-license"], forSystemImage.Select(l => l.Id));
	}

	[Fact]
	public async Task AcceptLicensesByIdAsync_WritesLicenseFiles_AndRejectsUnknownIdsWithoutWritingAny()
	{
		using var upstream = new Xamarin.Android.Tools.SdkManager();
		using var manager = CreateManager(upstream);

		var unknown = await Assert.ThrowsAsync<MauiToolException>(
			() => manager.AcceptLicensesByIdAsync(["extra-license", "no-such-license"]));
		Assert.Equal(ErrorCodes.InvalidArgument, unknown.Code);
		Assert.False(Directory.Exists(Path.Combine(_sdkPath, "licenses")));

		Assert.Equal(["extra-license"], await manager.AcceptLicensesByIdAsync(["extra-license"]));
		Assert.True(AndroidLicenseFiles.IsAccepted(_sdkPath, "extra-license", "Extra terms"));
		Assert.False(File.Exists(Path.Combine(_sdkPath, "licenses", "android-sdk-license")));

		Assert.Equal(["android-sdk-license", "extra-license"], await manager.AcceptLicensesByIdAsync(null));
		Assert.True(AndroidLicenseFiles.IsAccepted(_sdkPath, "android-sdk-license", "SDK terms"));
	}

	[Fact]
	public async Task AddLicenseInfoAsync_AddsLicenseAndDependencies_AndLeavesUnlistedPackagesUnchanged()
	{
		using var upstream = new Xamarin.Android.Tools.SdkManager();
		using var manager = CreateManager(upstream);

		var packages = await manager.AddLicenseInfoAsync(
		[
			new SdkPackage { Path = "system-images;android-34;default;x86_64", Version = "14" },
			new SdkPackage { Path = "build-tools;1.0.0", Version = "1.0.0" },
		]);

		Assert.Equal("android-sdk-license", packages[0].License);
		Assert.Equal(["emulator"], packages[0].Dependencies!);
		Assert.Equal("14", packages[0].Version);
		Assert.Null(packages[1].License);
		Assert.Null(packages[1].Dependencies);
	}

	[Theory]
	[InlineData("Skipping following packages as the license is not accepted:", false)]
	[InlineData("The following packages can not be installed since their licenses or those of the packages they depend on were not accepted:", false)]
	[InlineData("Skipping following packages as the license is not accepted:", true)]
	public async Task InstallPackagesAsync_LicenseNotAccepted_FailsInsteadOfWaitingOnStdin(string sdkManagerOutput, bool onStderr)
	{
		using var upstream = new Xamarin.Android.Tools.SdkManager();
		using var manager = CreateManager(upstream, sdkManagerOutput, onStderr);

		// The fake sdkmanager only prints once stdin reaches EOF, so this hangs if the install leaves stdin open.
		var error = await Assert.ThrowsAsync<MauiToolException>(
			() => manager.InstallPackagesAsync(["platform-tools"], acceptLicenses: false, CancellationToken.None)
				.WaitAsync(TimeSpan.FromSeconds(60)));

		Assert.Equal(ErrorCodes.AndroidLicensesNotAccepted, error.Code);
		Assert.Equal(["platform-tools"], Assert.IsAssignableFrom<IEnumerable<string>>(error.Context!["packages"]));
	}

	[Fact]
	public async Task InstallPackagesAsync_ReportsProgressForEachPackageAndMarksItInstalled()
	{
		using var upstream = new Xamarin.Android.Tools.SdkManager();
		using var manager = CreateManager(upstream, "[=====     ] 50% Downloading package");
		var events = new List<AndroidPackageInstallProgress>();

		await manager.InstallPackagesAsync(["platform-tools", "emulator"], acceptLicenses: false, events.Add)
			.WaitAsync(TimeSpan.FromSeconds(60));

		Assert.Equal(
			[
				("platform-tools", 1, "", -1), ("platform-tools", 1, "Downloading", 50), ("platform-tools", 1, "Installed", 100),
				("emulator", 2, "", -1), ("emulator", 2, "Downloading", 50), ("emulator", 2, "Installed", 100),
			],
			events.Select(e => (e.Package, e.PackageIndex, e.Phase, e.Percent)));
	}

	static AndroidSdkManifest.PackageInfo GetPackage(AndroidSdkManifest manifest, string path)
	{
		Assert.True(manifest.TryGetPackage(path, out var info), $"{path} is not in the manifest");
		return info;
	}

	/// <summary>
	/// A manager over a temp SDK whose manifest feed is <see cref="ManifestFeed"/> and whose sdkmanager
	/// waits for stdin to close, then prints <paramref name="sdkManagerOutput"/> (to stderr when
	/// <paramref name="onStderr"/>) and exits 0.
	/// </summary>
	SdkManager CreateManager(Xamarin.Android.Tools.SdkManager upstream, string sdkManagerOutput = "", bool onStderr = false)
	{
		var toolRoot = Path.Combine(_sdkPath, "cmdline-tools", "latest");
		var binPath = Path.Combine(toolRoot, "bin");
		Directory.CreateDirectory(binPath);
		File.WriteAllText(Path.Combine(toolRoot, "source.properties"), "Pkg.Revision=23.0\n");
		File.WriteAllText(Path.Combine(binPath, "output.txt"), sdkManagerOutput);

		var toolPath = Path.Combine(binPath, OperatingSystem.IsWindows() ? "sdkmanager.bat" : "sdkmanager");
		var stream = onStderr ? " 1>&2" : "";
		File.WriteAllText(toolPath, OperatingSystem.IsWindows()
			? $"@echo off\r\nfindstr \"^\" >nul\r\ntype \"%~dp0output.txt\"{stream}\r\nexit /b 0\r\n"
			: $"#!/bin/sh\ncat >/dev/null\ncat \"$(dirname \"$0\")/output.txt\"{stream}\nexit 0\n");
		if (!OperatingSystem.IsWindows())
			File.SetUnixFileMode(toolPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

		return new SdkManager(() => _sdkPath, () => null, upstream,
			(_, _) => Task.FromResult(AndroidSdkManifest.Parse(ManifestFeed)));
	}
}
