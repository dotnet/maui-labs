using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.AppModel;
using static Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.AppModel.GtkSystemTheme;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

/// <summary>
/// Theme/dark mode support for GTK4.
/// Maps MAUI AppTheme to GTK4 settings.
/// </summary>
public static class GtkThemeManager
{
	static bool _monitoring;
	static bool _suppressNotify;
	static bool _hasAppThemeOverride;

	internal static Func<string?>? DesktopThemeNameProviderOverride
	{
		get => GtkSystemTheme.DesktopThemeNameProviderOverride;
		set => GtkSystemTheme.DesktopThemeNameProviderOverride = value;
	}

	/// <summary>
	/// Sets the GTK4 application theme based on MAUI AppTheme.
	/// Switches the color scheme, prefer-dark-theme flag, and actual GTK theme name
	/// (e.g., Adwaita ↔ Adwaita-dark, Yaru ↔ Yaru-dark).
	/// </summary>
	public static void SetTheme(AppTheme theme)
	{
		var settings = Gtk.Settings.GetDefault();
		if (settings == null) return;

		CaptureSystemTheme(settings);

		_suppressNotify = true;
		try
		{
			_hasAppThemeOverride = true;
			settings.GtkApplicationPreferDarkTheme = theme == AppTheme.Dark;
			// WebKitGTK built against GTK 4.20+ observes this instead of the legacy prefer-dark-theme flag.
			if (SupportsInterfaceColorScheme)
				settings.GtkInterfaceColorScheme = theme == AppTheme.Dark
					? Gtk.InterfaceColorScheme.Dark : Gtk.InterfaceColorScheme.Light;

			var baseName = (GtkSystemTheme.Name ?? "Adwaita").Replace("-dark", "", StringComparison.OrdinalIgnoreCase);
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
		if (!_hasAppThemeOverride) return;

		var settings = Gtk.Settings.GetDefault();
		if (settings == null) return;

		_suppressNotify = true;
		try
		{
			_hasAppThemeOverride = false;
			settings.ResetProperty("gtk-theme-name");
			settings.ResetProperty("gtk-application-prefer-dark-theme");
			GtkSystemTheme.Name = TryGetDesktopThemeName(out var themeName)
				? themeName : GtkSystemTheme.Name;
			if (GtkSystemTheme.Name is { } systemName)
				settings.GtkThemeName = systemName;
			if (!SupportsInterfaceColorScheme)
				settings.GtkApplicationPreferDarkTheme = DetectThemeFromName(GtkSystemTheme.Name) == AppTheme.Dark;
			if (SupportsInterfaceColorScheme)
			{
				settings.ResetProperty("gtk-interface-color-scheme");
				if (TryGetDesktopColorScheme(out var scheme))
				{
					GtkSystemTheme.ColorScheme = scheme;
					MirrorDesktopColorScheme(settings, scheme);
				}
				else
					GtkSystemTheme.ColorScheme = settings.GtkInterfaceColorScheme;
			}

			GtkSystemTheme.Theme = DetectTheme(GtkSystemTheme.Name, GtkSystemTheme.ColorScheme);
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
	public static AppTheme GetCurrentTheme() => GtkSystemTheme.GetCurrentTheme();

	internal static GObject.Value CreateDesktopColorSchemeValue() => GtkSystemTheme.CreateDesktopColorSchemeValue();

	internal static void ApplyDesktopThemeName(string themeName)
	{
		var settings = Gtk.Settings.GetDefault();
		if (settings == null)
			return;

		GtkSystemTheme.Name = themeName;
		GtkSystemTheme.Theme = DetectTheme(themeName, GtkSystemTheme.ColorScheme);
		if (!_hasAppThemeOverride)
		{
			_suppressNotify = true;
			try
			{
				settings.GtkThemeName = themeName;
				if (!SupportsInterfaceColorScheme)
					settings.GtkApplicationPreferDarkTheme = DetectThemeFromName(themeName) == AppTheme.Dark;
			}
			finally
			{
				_suppressNotify = false;
			}
		}
		NotifyThemeChanged();
	}

	static void MirrorDesktopColorScheme(Gtk.Settings settings, Gtk.InterfaceColorScheme scheme)
	{
		if (scheme == Gtk.InterfaceColorScheme.Unsupported)
			settings.ResetProperty("gtk-interface-color-scheme");
		else
			settings.GtkInterfaceColorScheme = scheme;
	}

	internal static void ApplyDesktopColorScheme(Gtk.InterfaceColorScheme scheme)
	{
		var settings = Gtk.Settings.GetDefault();
		if (settings == null)
			return;

		GtkSystemTheme.ColorScheme = scheme;
		GtkSystemTheme.Theme = DetectTheme(GtkSystemTheme.Name, scheme);
		if (!_hasAppThemeOverride)
		{
			_suppressNotify = true;
			try
			{
				MirrorDesktopColorScheme(settings, scheme);
			}
			finally
			{
				_suppressNotify = false;
			}
		}
		NotifyThemeChanged();
	}

	static void NotifyThemeChanged()
	{
		var app = IPlatformApplication.Current as GtkMauiApplication;
		(app?.Application as IApplication)?.ThemeChanged();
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

		if (Gdk.Display.GetDefault() is { } display)
		{
			display.OnSettingChanged += (_, args) =>
			{
				if (args.Setting == "gtk-theme-name" && TryGetDesktopThemeName(out var themeName))
					ApplyDesktopThemeName(themeName!);
				else if (SupportsInterfaceColorScheme && args.Setting == "gtk-interface-color-scheme")
					ApplyDesktopColorScheme(TryGetDesktopColorScheme(out var scheme)
						? scheme : Gtk.InterfaceColorScheme.Unsupported);
			};
		}

		settings.OnNotify += (sender, args) =>
		{
			if (_suppressNotify || _hasAppThemeOverride) return;

			if (args.Pspec.GetName() is "gtk-application-prefer-dark-theme" or "gtk-theme-name" or "gtk-interface-color-scheme")
			{
				// System theme actually changed (not our override) — update cached value
				GtkSystemTheme.Name = TryGetDesktopThemeName(out var themeName)
					? themeName : settings.GtkThemeName;
				if (SupportsInterfaceColorScheme)
					GtkSystemTheme.ColorScheme = TryGetDesktopColorScheme(out var scheme)
						? scheme : settings.GtkInterfaceColorScheme;
				GtkSystemTheme.Theme = DetectTheme(GtkSystemTheme.Name, GtkSystemTheme.ColorScheme);

				NotifyThemeChanged();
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
