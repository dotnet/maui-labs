using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

/// <summary>
/// Theme/dark mode support for GTK4.
/// Maps MAUI AppTheme to GTK4 settings.
/// </summary>
public static class GtkThemeManager
{
	static bool _monitoring;
	static string? _systemThemeName;
	static Gtk.InterfaceColorScheme _systemColorScheme;
	static AppTheme _systemTheme = AppTheme.Unspecified;
	static bool _suppressNotify;

	static bool SupportsInterfaceColorScheme =>
		Gtk.Functions.GetMajorVersion() > 4 ||
		(Gtk.Functions.GetMajorVersion() == 4 && Gtk.Functions.GetMinorVersion() >= 20);

	/// <summary>
	/// Sets the GTK4 application theme based on MAUI AppTheme.
	/// Switches the color scheme, prefer-dark-theme flag, and actual GTK theme name
	/// (e.g., Adwaita ↔ Adwaita-dark, Yaru ↔ Yaru-dark).
	/// </summary>
	public static void SetTheme(AppTheme theme)
	{
		var settings = Gtk.Settings.GetDefault();
		if (settings == null) return;

		// Save original system theme on first call
		if (_systemThemeName == null)
		{
			_systemThemeName = settings.GtkThemeName;
			if (SupportsInterfaceColorScheme)
				_systemColorScheme = settings.GtkInterfaceColorScheme;
			_systemTheme = DetectTheme(settings);
		}

		_suppressNotify = true;
		try
		{
			settings.GtkApplicationPreferDarkTheme = theme == AppTheme.Dark;
			// WebKitGTK built against GTK 4.20+ observes this instead of the legacy prefer-dark-theme flag.
			if (SupportsInterfaceColorScheme)
				settings.GtkInterfaceColorScheme = theme == AppTheme.Dark
					? Gtk.InterfaceColorScheme.Dark : Gtk.InterfaceColorScheme.Light;

			var baseName = (_systemThemeName ?? "Adwaita").Replace("-dark", "", StringComparison.OrdinalIgnoreCase);
			var targetTheme = theme == AppTheme.Dark ? $"{baseName}-dark" : baseName;
			settings.GtkThemeName = targetTheme;
		}
		finally
		{
			_suppressNotify = false;
		}
	}

	/// <summary>
	/// Reverts to the system default theme.
	/// </summary>
	public static void RevertToSystemTheme()
	{
		if (_systemThemeName == null) return;

		var settings = Gtk.Settings.GetDefault();
		if (settings == null) return;

		_suppressNotify = true;
		try
		{
			settings.GtkThemeName = _systemThemeName;
			settings.GtkApplicationPreferDarkTheme = _systemThemeName.Contains("-dark", StringComparison.OrdinalIgnoreCase);
			if (SupportsInterfaceColorScheme)
				settings.GtkInterfaceColorScheme = _systemColorScheme;
		}
		finally
		{
			_suppressNotify = false;
		}
	}

	/// <summary>
	/// Gets the current SYSTEM theme as a MAUI AppTheme.
	/// Always returns the system/desktop theme, not any app-level override.
	/// This is used by AppInfo.RequestedTheme so MAUI's PlatformAppTheme
	/// always reflects the OS preference (same pattern as iOS/macOS/Windows).
	/// </summary>
	public static AppTheme GetCurrentTheme()
	{
		// If we've captured the system theme, return it.
		// It only changes via StartMonitoring when the desktop theme changes.
		if (_systemTheme != AppTheme.Unspecified)
			return _systemTheme;

		// First call — detect from GTK settings
		var settings = Gtk.Settings.GetDefault();
		if (settings == null)
			return AppTheme.Unspecified;

		_systemThemeName ??= settings.GtkThemeName;
		if (SupportsInterfaceColorScheme)
			_systemColorScheme = settings.GtkInterfaceColorScheme;
		_systemTheme = DetectTheme(settings);
		return _systemTheme;
	}

	static AppTheme DetectTheme(Gtk.Settings settings)
	{
		if (SupportsInterfaceColorScheme)
		{
			if (settings.GtkInterfaceColorScheme == Gtk.InterfaceColorScheme.Dark)
				return AppTheme.Dark;
			if (settings.GtkInterfaceColorScheme == Gtk.InterfaceColorScheme.Light)
				return AppTheme.Light;
		}
		return DetectThemeFromName(settings.GtkThemeName);
	}

	static AppTheme DetectThemeFromName(string? themeName)
	{
		if (string.IsNullOrEmpty(themeName))
			return AppTheme.Light;

		return themeName.EndsWith("-dark", StringComparison.OrdinalIgnoreCase)
			? AppTheme.Dark
			: AppTheme.Light;
	}

	/// <summary>
	/// Starts monitoring GTK settings for system theme changes.
	/// Fires IApplication.ThemeChanged() when the system theme switches.
	/// </summary>
	public static void StartMonitoring()
	{
		if (_monitoring) return;
		_monitoring = true;

		var settings = Gtk.Settings.GetDefault();
		if (settings == null) return;

		settings.OnNotify += (sender, args) =>
		{
			if (_suppressNotify) return;

			if (args.Pspec.GetName() is "gtk-application-prefer-dark-theme" or "gtk-theme-name" or "gtk-interface-color-scheme")
			{
				// System theme actually changed (not our override) — update cached value
				_systemThemeName = settings.GtkThemeName;
				if (SupportsInterfaceColorScheme)
					_systemColorScheme = settings.GtkInterfaceColorScheme;
				_systemTheme = DetectTheme(settings);

				var app = IPlatformApplication.Current as GtkMauiApplication;
				(app?.Application as IApplication)?.ThemeChanged();
			}
		};
	}

	/// <summary>
	/// Applies custom CSS to the entire application.
	/// </summary>
	public static void ApplyCustomCss(string css)
	{
		var provider = Gtk.CssProvider.New();
		provider.LoadFromString(css);
		var display = Gdk.Display.GetDefault();
		if (display != null)
		{
			Gtk.StyleContext.AddProviderForDisplay(display, provider, 800);
		}
	}
}
