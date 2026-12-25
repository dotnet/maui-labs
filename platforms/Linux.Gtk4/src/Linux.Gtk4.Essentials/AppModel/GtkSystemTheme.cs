using Microsoft.Maui.ApplicationModel;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.AppModel;

internal static class GtkSystemTheme
{
	internal static string? Name { get; set; }
	internal static Gtk.InterfaceColorScheme ColorScheme { get; set; }
	internal static AppTheme Theme { get; set; } = AppTheme.Unspecified;

	static Func<string?>? _desktopThemeNameProviderOverride;

	// A different desktop provider makes the previous snapshot stale.
	internal static Func<string?>? DesktopThemeNameProviderOverride
	{
		get => _desktopThemeNameProviderOverride;
		set
		{
			_desktopThemeNameProviderOverride = value;
			Name = null;
			ColorScheme = default;
			Theme = AppTheme.Unspecified;
		}
	}

	internal static bool SupportsInterfaceColorScheme =>
		Gtk.Functions.GetMajorVersion() > 4 ||
		(Gtk.Functions.GetMajorVersion() == 4 && Gtk.Functions.GetMinorVersion() >= 20);

	internal static AppTheme GetCurrentTheme()
	{
		if (Theme != AppTheme.Unspecified)
			return Theme;

		var settings = Gtk.Settings.GetDefault();
		if (settings == null)
			return AppTheme.Unspecified;

		CaptureSystemTheme(settings);
		return Theme;
	}

	internal static void CaptureSystemTheme(Gtk.Settings settings)
	{
		if (Name != null)
			return;

		Name = TryGetDesktopThemeName(out var themeName) ? themeName : settings.GtkThemeName;
		if (SupportsInterfaceColorScheme)
			ColorScheme = TryGetDesktopColorScheme(out var scheme) ? scheme : settings.GtkInterfaceColorScheme;
		Theme = DetectTheme(Name, ColorScheme);
	}

	internal static AppTheme DetectTheme(string? themeName, Gtk.InterfaceColorScheme scheme)
	{
		if (SupportsInterfaceColorScheme)
		{
			if (scheme == Gtk.InterfaceColorScheme.Dark)
				return AppTheme.Dark;
			if (scheme == Gtk.InterfaceColorScheme.Light)
				return AppTheme.Light;
		}
		return DetectThemeFromName(themeName);
	}

	internal static AppTheme DetectThemeFromName(string? themeName)
	{
		if (string.IsNullOrEmpty(themeName))
			return AppTheme.Light;

		return themeName.EndsWith("-dark", StringComparison.OrdinalIgnoreCase)
			? AppTheme.Dark
			: AppTheme.Light;
	}

	internal static bool TryGetDesktopColorScheme(out Gtk.InterfaceColorScheme scheme)
	{
		scheme = Gtk.InterfaceColorScheme.Unsupported;
		var display = Gdk.Display.GetDefault();
		if (display == null)
			return false;

		using var value = CreateDesktopColorSchemeValue();
		if (!display.GetSetting("gtk-interface-color-scheme", value))
			return false;

		scheme = value.GetEnum<Gtk.InterfaceColorScheme>();
		return true;
	}

	// Value(Enum) initializes the abstract G_TYPE_ENUM, which GDK cannot populate.
	internal static GObject.Value CreateDesktopColorSchemeValue() =>
		new(GObject.Functions.TypeFromName("GtkInterfaceColorScheme"));

	internal static bool TryGetDesktopThemeName(out string? themeName)
	{
		themeName = null;
		if (DesktopThemeNameProviderOverride is { } provider)
		{
			themeName = provider();
			return !string.IsNullOrEmpty(themeName);
		}

		var display = Gdk.Display.GetDefault();
		if (display == null)
			return false;

		using var value = new GObject.Value(string.Empty);
		if (!display.GetSetting("gtk-theme-name", value))
			return false;

		themeName = value.GetString();
		return !string.IsNullOrEmpty(themeName);
	}
}
