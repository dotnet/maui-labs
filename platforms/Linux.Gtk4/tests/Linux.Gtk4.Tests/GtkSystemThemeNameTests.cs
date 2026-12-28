using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.AppModel;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public sealed class GtkSystemThemeNameTests
{
	[GtkRuntimeFact]
	public void DarkOverride_RevertToSystem_RestoresNonDefaultThemeName() =>
		VerifyDarkOverrideRestoresNonDefaultThemeName(captureFirst: false);

	// Another test or the app may have captured the system theme before this one swaps the desktop provider.
	[GtkRuntimeFact]
	public void DarkOverride_AfterAnEarlierCapture_RestoresNonDefaultThemeName() =>
		VerifyDarkOverrideRestoresNonDefaultThemeName(captureFirst: true);

	static void VerifyDarkOverrideRestoresNonDefaultThemeName(bool captureFirst)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var settings = Gtk.Settings.GetDefault()!;
		var originalName = settings.GtkThemeName;
		var originalProvider = GtkThemeManager.DesktopThemeNameProviderOverride;
		string? desktopName = null;
		try
		{
			if (captureFirst)
			{
				// An earlier capture of a known, different desktop theme, whatever the real desktop reports.
				GtkThemeManager.DesktopThemeNameProviderOverride = () => "Seeded";
				GtkThemeManager.GetCurrentTheme();
			}
			GtkThemeManager.DesktopThemeNameProviderOverride = () => desktopName;
			settings.GtkThemeName = "Yaru";
			GtkThemeManager.SetTheme(AppTheme.Dark);
			Assert.Equal("Yaru-dark", settings.GtkThemeName);

			GtkThemeManager.RevertToSystemTheme();
			Assert.Equal("Yaru", settings.GtkThemeName);

			GtkThemeManager.SetTheme(AppTheme.Dark);
			Assert.Equal("Yaru-dark", settings.GtkThemeName);
			desktopName = "Yaru-dark";
			GtkThemeManager.ApplyDesktopThemeName(desktopName);
			GtkThemeManager.SetTheme(AppTheme.Light);
			Assert.Equal("Yaru", settings.GtkThemeName);
			Assert.Equal(GtkThemeManager.GetCurrentTheme(), new LinuxAppInfo().RequestedTheme);
			GtkThemeManager.RevertToSystemTheme();
			Assert.Equal("Yaru-dark", settings.GtkThemeName);
		}
		finally
		{
			GtkThemeManager.DesktopThemeNameProviderOverride = originalProvider;
			GtkThemeManager.RevertToSystemTheme();
			settings.GtkThemeName = originalName;
		}
	}
}
