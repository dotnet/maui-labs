using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Maps MAUI font aliases to the "uri#family name" strings that UWP XAML loads.</summary>
internal sealed class UWPFontRegistrar : IFontRegistrar
{
    readonly ConcurrentDictionary<string, Lazy<string?>> _fonts = new(StringComparer.Ordinal);

    public void Register(string filename, string? alias) =>
        Add(filename, alias, () => FindPackaged(filename));

    public void Register(string filename, string? alias, Assembly assembly) =>
        Add(filename, alias, () => Extract(filename, assembly));

    public string? GetFont(string font) => _fonts.TryGetValue(font, out var source) ? source.Value : null;

    void Add(string filename, string? alias, Func<string?> resolve)
    {
        var source = new Lazy<string?>(() =>
        {
            try
            {
                return resolve();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                System.Diagnostics.Debug.WriteLine($"Unable to load font '{filename}': {ex.Message}");
                return null;
            }
        });

        _fonts[filename] = source;
        if (!string.IsNullOrEmpty(alias))
            _fonts[alias] = source;
    }

    static string? FindPackaged(string filename)
    {
        string[] candidates = [filename, $"Assets/Fonts/{filename}", $"Resources/Fonts/{filename}", $"Assets/{filename}"];
        foreach (var candidate in candidates)
        {
            var path = Path.Combine(AppContext.BaseDirectory, candidate);
            if (File.Exists(path))
                return ToSource($"ms-appx:///{candidate.Replace('\\', '/')}", File.ReadAllBytes(path));
        }

        System.Diagnostics.Debug.WriteLine($"Font '{filename}' was not found in the app package.");
        return null;
    }

    static string? Extract(string filename, Assembly assembly)
    {
        var name = assembly.GetManifestResourceNames().FirstOrDefault(
            n => n == filename || n.EndsWith("." + filename, StringComparison.OrdinalIgnoreCase));
        if (name is null)
            return null;

        using var content = new MemoryStream();
        using (var stream = assembly.GetManifestResourceStream(name)!)
            stream.CopyTo(content);
        var bytes = content.ToArray();

        var directory = Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalFolder.Path, "MauiFonts");
        Directory.CreateDirectory(directory);
        var file = Path.GetFileName(filename);
        File.WriteAllBytes(Path.Combine(directory, file), bytes);

        return ToSource($"ms-appdata:///local/MauiFonts/{file}", bytes);
    }

    static string? ToSource(string uri, byte[] font) =>
        ReadFamilyName(font) is { } family ? $"{uri}#{family}" : null;

    // XAML needs the family name stored in the font's OpenType 'name' table, not the file name.
    static string? ReadFamilyName(ReadOnlySpan<byte> font)
    {
        if (font.Length < 12)
            return null;

        var tables = BinaryPrimitives.ReadUInt16BigEndian(font[4..]);
        for (var i = 0; i < tables && 12 + (i * 16) + 16 <= font.Length; i++)
        {
            var record = font.Slice(12 + (i * 16), 16);
            if (!record[..4].SequenceEqual("name"u8))
                continue;

            var table = font[(int)BinaryPrimitives.ReadUInt32BigEndian(record[8..])..];
            var count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
            var strings = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
            for (var n = 0; n < count; n++)
            {
                var entry = table.Slice(6 + (n * 12), 12);
                // Windows platform (3), font family name (1), stored as UTF-16BE.
                if (BinaryPrimitives.ReadUInt16BigEndian(entry) != 3 || BinaryPrimitives.ReadUInt16BigEndian(entry[6..]) != 1)
                    continue;

                var length = BinaryPrimitives.ReadUInt16BigEndian(entry[8..]);
                var offset = BinaryPrimitives.ReadUInt16BigEndian(entry[10..]);
                return Encoding.BigEndianUnicode.GetString(table.Slice(strings + offset, length));
            }
        }

        return null;
    }
}
