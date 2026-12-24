using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public sealed class GtkSystemThemeNameTests
{
	[GtkRuntimeFact]
	public void DarkOverride_RevertToSystem_RestoresNonDefaultThemeName()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		var settings = Gtk.Settings.GetDefault()!;
		var originalName = settings.GtkThemeName;
		try
		{
			settings.GtkThemeName = "Yaru";
			GtkThemeManager.SetTheme(AppTheme.Dark);
			Assert.Equal("Yaru-dark", settings.GtkThemeName);

			GtkThemeManager.RevertToSystemTheme();
			Assert.Equal("Yaru", settings.GtkThemeName);

			GtkThemeManager.SetTheme(AppTheme.Dark);
			Assert.Equal("Yaru-dark", settings.GtkThemeName);
			GtkThemeManager.ApplyDesktopThemeName("Yaru-dark");
			GtkThemeManager.SetTheme(AppTheme.Light);
			Assert.Equal("Yaru", settings.GtkThemeName);
			GtkThemeManager.RevertToSystemTheme();
			Assert.Equal("Yaru-dark", settings.GtkThemeName);
			Assert.Equal(AppTheme.Dark, GtkThemeManager.GetCurrentTheme());
		}
		finally
		{
			GtkThemeManager.RevertToSystemTheme();
			settings.GtkThemeName = originalName;
		}
	}
}
