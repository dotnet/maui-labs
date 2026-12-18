using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Maui.Storage;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Storage;

public partial class LinuxPreferences : IPreferences
{
	private readonly object _lock = new();
	private readonly string? _directory;

	public LinuxPreferences()
	{
	}

	// tests: keep the files somewhere other than the user's config folder
	internal LinuxPreferences(string directory) => _directory = directory;

	private string GetFilePath(string? sharedName)
	{
		var appDir = _directory;
		if (appDir is null)
		{
			var configDir = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
			if (string.IsNullOrEmpty(configDir))
				configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
			appDir = Path.Combine(configDir, AppDomain.CurrentDomain.FriendlyName);
		}
		Directory.CreateDirectory(appDir);
		var fileName = string.IsNullOrEmpty(sharedName) ? "preferences.json" : $"preferences.{sharedName}.json";
		return Path.Combine(appDir, fileName);
	}

	private Dictionary<string, JsonElement> Load(string? sharedName)
	{
		var path = GetFilePath(sharedName);
		if (!File.Exists(path))
			return new();
		try
		{
			var json = File.ReadAllText(path);
			return JsonSerializer.Deserialize(json, PreferencesJsonContext.Default.DictionaryStringJsonElement) ?? new();
		}
		catch { return new(); }
	}

	private void Save(string? sharedName, Dictionary<string, JsonElement> data)
	{
		var path = GetFilePath(sharedName);
		var json = JsonSerializer.Serialize(data, PreferencesJsonContext.Default.DictionaryStringJsonElement);
		File.WriteAllText(path, json);
	}

	public bool ContainsKey(string key, string? sharedName)
	{
		lock (_lock)
			return Load(sharedName).ContainsKey(key);
	}

	public void Remove(string key, string? sharedName)
	{
		lock (_lock)
		{
			var data = Load(sharedName);
			if (data.Remove(key))
				Save(sharedName, data);
		}
	}

	public void Clear(string? sharedName)
	{
		lock (_lock)
			Save(sharedName, new());
	}

	public void Set<T>(string key, T value, string? sharedName)
	{
		lock (_lock)
		{
			var data = Load(sharedName);
			data[key] = JsonSerializer.SerializeToElement(value, GetTypeInfo<T>());
			Save(sharedName, data);
		}
	}

	public T Get<T>(string key, T defaultValue, string? sharedName)
	{
		lock (_lock)
		{
			var data = Load(sharedName);
			if (!data.TryGetValue(key, out var element))
				return defaultValue;
			try { return element.Deserialize(GetTypeInfo<T>()) ?? defaultValue; }
			catch { return defaultValue; }
		}
	}

	// The types MAUI's Preferences supports come from the source-generated context, so they work with trimming and
	// Native AOT. Any other type still goes through reflection where it's enabled, as before.
	private static JsonTypeInfo<T> GetTypeInfo<T>()
	{
		if (PreferencesJsonContext.Default.GetTypeInfo(typeof(T)) is JsonTypeInfo<T> typeInfo)
			return typeInfo;
		if (JsonSerializer.IsReflectionEnabledByDefault && RuntimeFeature.IsDynamicCodeSupported)
			return (JsonTypeInfo<T>)JsonSerializerOptions.Default.GetTypeInfo(typeof(T));
		throw new NotSupportedException($"Preferences of type {typeof(T)} are not supported.");
	}

	[JsonSourceGenerationOptions(WriteIndented = true)]
	[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
	[JsonSerializable(typeof(string))]
	[JsonSerializable(typeof(bool))]
	[JsonSerializable(typeof(int))]
	[JsonSerializable(typeof(long))]
	[JsonSerializable(typeof(float))]
	[JsonSerializable(typeof(double))]
	[JsonSerializable(typeof(DateTime))]
	[JsonSerializable(typeof(DateTimeOffset))]
	private partial class PreferencesJsonContext : JsonSerializerContext
	{
	}
}
