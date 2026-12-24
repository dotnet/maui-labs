using Microsoft.Maui.ApplicationModel;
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
		if (captureFirst)
			GtkThemeManager.GetCurrentTheme();
		var settings = Gtk.Settings.GetDefault()!;
		var originalName = settings.GtkThemeName;
		var originalProvider = GtkThemeManager.DesktopThemeNameProviderOverride;
		string? desktopName = null;
		GtkThemeManager.DesktopThemeNameProviderOverride = () => desktopName;
		try
		{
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
			GtkThemeManager.RevertToSystemTheme();
			Assert.Equal("Yaru-dark", settings.GtkThemeName);
			Assert.Equal(AppTheme.Dark, GtkThemeManager.GetCurrentTheme());
		}
		finally
		{
			GtkThemeManager.DesktopThemeNameProviderOverride = originalProvider;
			GtkThemeManager.RevertToSystemTheme();
			settings.GtkThemeName = originalName;
		}
	}
}
