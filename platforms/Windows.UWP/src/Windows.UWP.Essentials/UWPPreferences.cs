using Microsoft.Maui.Storage;
using Windows.Storage;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

public sealed class UWPPreferences : IPreferences
{
    static readonly object Gate = new();

    public bool ContainsKey(string key, string? sharedName = null)
    {
        lock (Gate) return Container(sharedName).Values.ContainsKey(key);
    }

    public void Remove(string key, string? sharedName = null)
    {
        lock (Gate) Container(sharedName).Values.Remove(key);
    }

    public void Clear(string? sharedName = null)
    {
        lock (Gate) Container(sharedName).Values.Clear();
    }

    public void Set<T>(string key, T value, string? sharedName = null)
    {
        PreferenceValues.CheckType<T>();
        lock (Gate)
        {
            var values = Container(sharedName).Values;
            if (value is null)
                values.Remove(key);
            else
                values[key] = PreferenceValues.Encode(value);
        }
    }

    public T Get<T>(string key, T defaultValue, string? sharedName = null)
    {
        lock (Gate)
        {
            var values = Container(sharedName).Values;
            return values.TryGetValue(key, out var value) && value is not null
                ? PreferenceValues.Decode<T>(value)
                : defaultValue;
        }
    }

    static ApplicationDataContainer Container(string? sharedName)
    {
        var local = ApplicationData.Current.LocalSettings;
        return string.IsNullOrWhiteSpace(sharedName)
            ? local
            : local.CreateContainer(sharedName, ApplicationDataCreateDisposition.Always);
    }
}
