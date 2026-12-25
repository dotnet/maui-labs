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
	static bool _hasAppThemeOverride;

	static Func<string?>? _desktopThemeNameProviderOverride;

	// A new provider changes what the desktop reports, so what was captured from the previous one is stale.
	internal static Func<string?>? DesktopThemeNameProviderOverride
	{
		get => _desktopThemeNameProviderOverride;
		set
		{
			_desktopThemeNameProviderOverride = value;
			_systemThemeName = null;
			_systemColorScheme = default;
			_systemTheme = AppTheme.Unspecified;
		}
	}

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
		if (!_hasAppThemeOverride) return;

		var settings = Gtk.Settings.GetDefault();
		if (settings == null) return;

		_suppressNotify = true;
		try
		{
			_hasAppThemeOverride = false;
			settings.ResetProperty("gtk-theme-name");
			settings.ResetProperty("gtk-application-prefer-dark-theme");
			_systemThemeName = TryGetDesktopThemeName(out var themeName)
				? themeName : _systemThemeName;
			if (_systemThemeName != null)
				settings.GtkThemeName = _systemThemeName;
			if (!SupportsInterfaceColorScheme)
				settings.GtkApplicationPreferDarkTheme = DetectThemeFromName(_systemThemeName) == AppTheme.Dark;
			if (SupportsInterfaceColorScheme)
			{
				settings.ResetProperty("gtk-interface-color-scheme");
				if (TryGetDesktopColorScheme(out var scheme))
				{
					_systemColorScheme = scheme;
					MirrorDesktopColorScheme(settings, scheme);
				}
				else
					_systemColorScheme = settings.GtkInterfaceColorScheme;
			}

			_systemTheme = DetectTheme(_systemThemeName, _systemColorScheme);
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

		CaptureSystemTheme(settings);
		return _systemTheme;
	}

	static void CaptureSystemTheme(Gtk.Settings settings)
	{
		if (_systemThemeName != null)
			return;

		_systemThemeName = TryGetDesktopThemeName(out var themeName)
			? themeName : settings.GtkThemeName;
		if (SupportsInterfaceColorScheme)
			_systemColorScheme = TryGetDesktopColorScheme(out var scheme)
				? scheme : settings.GtkInterfaceColorScheme;
		_systemTheme = DetectTheme(_systemThemeName, _systemColorScheme);
	}

	static AppTheme DetectTheme(string? themeName, Gtk.InterfaceColorScheme scheme)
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

	static bool TryGetDesktopColorScheme(out Gtk.InterfaceColorScheme scheme)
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

	static bool TryGetDesktopThemeName(out string? themeName)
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

	internal static void ApplyDesktopThemeName(string themeName)
	{
		var settings = Gtk.Settings.GetDefault();
		if (settings == null)
			return;

		_systemThemeName = themeName;
		_systemTheme = DetectTheme(themeName, _systemColorScheme);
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

		_systemColorScheme = scheme;
		_systemTheme = DetectTheme(_systemThemeName, scheme);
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
				_systemThemeName = TryGetDesktopThemeName(out var themeName)
					? themeName : settings.GtkThemeName;
				if (SupportsInterfaceColorScheme)
					_systemColorScheme = TryGetDesktopColorScheme(out var scheme)
						? scheme : settings.GtkInterfaceColorScheme;
				_systemTheme = DetectTheme(_systemThemeName, _systemColorScheme);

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
