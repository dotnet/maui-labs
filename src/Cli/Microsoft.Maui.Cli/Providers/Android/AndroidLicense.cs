// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Microsoft.Maui.Cli.Providers.Android;

/// <summary>
/// An Android SDK license that packages reference by id and that must be accepted before they install.
/// </summary>
/// <param name="Id">License id, which is also the file name under <c>licenses/</c> (for example <c>android-sdk-license</c>).</param>
/// <param name="Text">Full license text, suitable for showing to the user.</param>
/// <param name="Accepted">Whether the SDK already records this exact license text as accepted.</param>
public record AndroidLicense(string Id, string Text, bool Accepted);

/// <summary>
/// Reads and writes the <c>licenses/&lt;id&gt;</c> files sdkmanager uses to remember accepted licenses.
/// Each line is the SHA-1 of the whitespace-normalized license text, so a changed license text is
/// no longer treated as accepted.
/// </summary>
internal static partial class AndroidLicenseFiles
{
	/// <summary>
	/// Hashes a license the way the Android SDK tools do (AOSP <c>TrimStringAdapter</c>): spaces and tabs after
	/// whitespace are dropped, a line break inside a paragraph becomes a space, blank lines between paragraphs
	/// are kept. The upstream <c>Xamarin.Android.Tools</c> helper skips this normalization, so its hashes are
	/// not recognized by sdkmanager.
	/// </summary>
	public static string ComputeHash(string text)
	{
		var normalized = HorizontalWhitespaceAfterWhitespace().Replace(text.Replace("\r\n", "\n"), "");
		normalized = SingleLineBreak().Replace(normalized, " ");
		normalized = RepeatedSpaces().Replace(normalized, " ").Trim();
		return Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(normalized)));
	}

	public static bool IsAccepted(string? sdkPath, string id, string text)
	{
		if (string.IsNullOrEmpty(sdkPath))
			return false;

		var file = Path.Combine(sdkPath, "licenses", id);
		if (!File.Exists(file))
			return false;

		var hash = ComputeHash(text);
		return File.ReadLines(file).Any(line => line.Trim() == hash);
	}

	public static void Accept(string sdkPath, string id, string text)
	{
		if (IsAccepted(sdkPath, id, text))
			return;

		var directory = Path.Combine(sdkPath, "licenses");
		Directory.CreateDirectory(directory);

		// Appending keeps the hashes of earlier license revisions that installed packages still rely on.
		File.AppendAllText(Path.Combine(directory, id), "\n" + ComputeHash(text));
	}

	// Java's \s, not .NET's, which also matches Unicode spaces.
	[GeneratedRegex(@"(?<=[ \t\n\v\f\r])[ \t]*")]
	private static partial Regex HorizontalWhitespaceAfterWhitespace();

	[GeneratedRegex(@"(?<!\n)\n(?!\n)")]
	private static partial Regex SingleLineBreak();

	[GeneratedRegex(" +")]
	private static partial Regex RepeatedSpaces();
}
