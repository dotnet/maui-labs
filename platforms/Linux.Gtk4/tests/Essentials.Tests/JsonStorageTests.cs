using System.Text.Json;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.AppModel;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Storage;

namespace Essentials.Tests;

// Preferences and version tracking keep JSON files; these run the same with System.Text.Json reflection off
// (trimmed and Native AOT apps)
public class JsonStorageTests : IDisposable
{
	readonly string _directory = Path.Combine(Path.GetTempPath(), "maui-linux-essentials-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		if (Directory.Exists(_directory))
			Directory.Delete(_directory, true);
	}

	[Fact]
	public void Preferences_RoundTripEverySupportedType()
	{
		var preferences = new LinuxPreferences(_directory);
		var date = new DateTime(2026, 12, 17, 10, 30, 0, DateTimeKind.Utc);
		var offset = new DateTimeOffset(2026, 12, 17, 10, 30, 0, TimeSpan.FromHours(-5));

		preferences.Set("string", "text", null);
		preferences.Set("bool", true, null);
		preferences.Set("int", 42, null);
		preferences.Set("long", 1L << 40, null);
		preferences.Set("float", 1.5f, null);
		preferences.Set("double", 2.25, null);
		preferences.Set("date", date, null);
		preferences.Set("offset", offset, null);

		var reopened = new LinuxPreferences(_directory);
		Assert.Equal("text", reopened.Get("string", "", null));
		Assert.True(reopened.Get("bool", false, null));
		Assert.Equal(42, reopened.Get("int", 0, null));
		Assert.Equal(1L << 40, reopened.Get("long", 0L, null));
		Assert.Equal(1.5f, reopened.Get("float", 0f, null));
		Assert.Equal(2.25, reopened.Get("double", 0d, null));
		Assert.Equal(date, reopened.Get("date", DateTime.MinValue, null));
		Assert.Equal(offset, reopened.Get("offset", DateTimeOffset.MinValue, null));
	}

	[Fact]
	public void Preferences_SharedNamesAreSeparate()
	{
		var preferences = new LinuxPreferences(_directory);
		preferences.Set("key", "default", null);
		preferences.Set("key", "shared", "other");

		Assert.Equal("default", preferences.Get("key", "", null));
		Assert.Equal("shared", preferences.Get("key", "", "other"));
		Assert.True(File.Exists(Path.Combine(_directory, "preferences.other.json")));

		preferences.Remove("key", "other");
		Assert.False(preferences.ContainsKey("key", "other"));
		Assert.True(preferences.ContainsKey("key", null));

		preferences.Clear(null);
		Assert.False(preferences.ContainsKey("key", null));
	}

	[Fact]
	public void Preferences_ReadExistingFiles()
	{
		Directory.CreateDirectory(_directory);
		File.WriteAllText(Path.Combine(_directory, "preferences.json"), """
			{
			  "name": "Ada",
			  "count": 3,
			  "enabled": true,
			  "when": "2026-12-17T10:30:00Z",
			  "nothing": null
			}
			""");

		var preferences = new LinuxPreferences(_directory);
		Assert.Equal("Ada", preferences.Get("name", "", null));
		Assert.Equal(3, preferences.Get("count", 0, null));
		Assert.True(preferences.Get("enabled", false, null));
		Assert.Equal(new DateTime(2026, 12, 17, 10, 30, 0, DateTimeKind.Utc), preferences.Get("when", DateTime.MinValue, null));
		Assert.Equal("fallback", preferences.Get("nothing", "fallback", null));
		Assert.Equal("fallback", preferences.Get("missing", "fallback", null));
		// a value of another type gives the default rather than throwing
		Assert.Equal(-1, preferences.Get("name", -1, null));
	}

	[Fact]
	public void Preferences_WriteIndentedJson()
	{
		new LinuxPreferences(_directory).Set("name", "Ada", null);

		var json = File.ReadAllText(Path.Combine(_directory, "preferences.json"));
		Assert.Contains(Environment.NewLine + "  \"name\": \"Ada\"", json);
	}

	[Fact]
	public void Preferences_CorruptFileReadsAsEmpty()
	{
		Directory.CreateDirectory(_directory);
		File.WriteAllText(Path.Combine(_directory, "preferences.json"), "{ not json");

		var preferences = new LinuxPreferences(_directory);
		Assert.Equal("fallback", preferences.Get("name", "fallback", null));
		preferences.Set("name", "Ada", null);
		Assert.Equal("Ada", preferences.Get("name", "", null));
	}

	[Fact]
	public void Preferences_OtherTypesNeedReflection()
	{
		var preferences = new LinuxPreferences(_directory);
		var value = new Custom("x", 1);

		if (JsonSerializer.IsReflectionEnabledByDefault)
		{
			preferences.Set("custom", value, null);
			Assert.Equal(value, preferences.Get<Custom?>("custom", null, null));
		}
		else
		{
			Assert.Throws<NotSupportedException>(() => preferences.Set("custom", value, null));
		}
	}

	public record Custom(string Name, int Number);

	[Fact]
	public void VersionTracking_RemembersLaunches()
	{
		var first = new LinuxVersionTracking(_directory);
		Assert.True(first.IsFirstLaunchEver);
		Assert.True(first.IsFirstLaunchForCurrentVersion);
		Assert.Equal(first.CurrentVersion, first.FirstInstalledVersion);

		var second = new LinuxVersionTracking(_directory);
		Assert.False(second.IsFirstLaunchEver);
		Assert.False(second.IsFirstLaunchForCurrentVersion);
		Assert.Equal([first.CurrentVersion], second.VersionHistory);
	}

	[Fact]
	public void VersionTracking_ReadsExistingFile()
	{
		Directory.CreateDirectory(_directory);
		File.WriteAllText(Path.Combine(_directory, "version_tracking.json"), """
			{
			  "IsFirstLaunchEver": true,
			  "FirstInstalledVersion": "0.0.1",
			  "FirstInstalledBuild": "0.0.1-build",
			  "VersionHistory": [ "0.0.1" ],
			  "BuildHistory": [ "0.0.1-build" ]
			}
			""");

		var tracking = new LinuxVersionTracking(_directory);
		Assert.False(tracking.IsFirstLaunchEver);
		Assert.True(tracking.IsFirstLaunchForCurrentVersion);
		Assert.Equal("0.0.1", tracking.PreviousVersion);
		Assert.Equal("0.0.1", tracking.FirstInstalledVersion);
		Assert.Equal(["0.0.1", tracking.CurrentVersion], tracking.VersionHistory);

		var json = File.ReadAllText(Path.Combine(_directory, "version_tracking.json"));
		Assert.Contains(Environment.NewLine + "  \"FirstInstalledVersion\": \"0.0.1\"", json);
	}
}
