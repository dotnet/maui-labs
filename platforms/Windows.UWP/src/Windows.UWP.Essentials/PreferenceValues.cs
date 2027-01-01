using System.Globalization;

namespace Microsoft.Maui.Platforms.Windows.UWP.Essentials;

internal static class PreferenceValues
{
    public static void CheckType<T>()
    {
        var type = typeof(T);
        if (type != typeof(string) && type != typeof(int) && type != typeof(bool)
            && type != typeof(long) && type != typeof(double) && type != typeof(float)
            && type != typeof(DateTime) && type != typeof(DateTimeOffset))
            throw new NotSupportedException($"Preferences using '{type}' type is not supported");
    }

    public static object Encode<T>(T value) => value switch
    {
        DateTime date => date.ToBinary(),
        DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
        _ => value!,
    };

    public static T Decode<T>(object value)
    {
        if (typeof(T) == typeof(DateTime))
            return (T)(object)DateTime.FromBinary((long)value);
        if (typeof(T) == typeof(DateTimeOffset))
            return (T)(object)DateTimeOffset.ParseExact((string)value, "O", CultureInfo.InvariantCulture);
        return (T)value;
    }
}
