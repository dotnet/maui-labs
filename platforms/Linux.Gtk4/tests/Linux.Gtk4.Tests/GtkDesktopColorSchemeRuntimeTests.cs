using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

// GTK 4.20+ only; Ubuntu CI has GTK 4.14. For real desktop values run on a Wayland
// session with GTK_DESKTOP_EXPECTED_SCHEME=Dark (or Light) and RUN_GTK_RUNTIME_TESTS=1.
[Collection("GTK runtime")]
public sealed class GtkDesktopColorSchemeRuntimeTests
{
	readonly ITestOutputHelper _output;

	public GtkDesktopColorSchemeRuntimeTests(ITestOutputHelper output) => _output = output;

	[GtkRuntimeFact(requiresGtk420: true)]
	public void DisplaySetting_UsesConcreteEnumType_AndUpdatesRequestedTheme()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var settings = Gtk.Settings.GetDefault()!;
		using var value = GtkThemeManager.CreateDesktopColorSchemeValue();
		var display = Gdk.Display.GetDefault()!;
		var hasDesktopScheme = display.GetSetting("gtk-interface-color-scheme", value);
		_output.WriteLine($"GDK desktop setting present: {hasDesktopScheme}");
		var nativeType = (nuint)Marshal.ReadIntPtr(value.Handle.DangerousGetHandle());
		Assert.Equal("GtkInterfaceColorScheme", Marshal.PtrToStringUTF8(g_type_name(nativeType)));

		var expected = Environment.GetEnvironmentVariable("GTK_DESKTOP_EXPECTED_SCHEME");
		if (expected is "Dark" or "Light")
		{
			Assert.True(hasDesktopScheme, "The desktop must provide gtk-interface-color-scheme.");
			var scheme = expected == "Dark" ? Gtk.InterfaceColorScheme.Dark : Gtk.InterfaceColorScheme.Light;
			var actual = value.GetEnum<Gtk.InterfaceColorScheme>();
			_output.WriteLine($"GDK desktop color scheme: {actual}");
			Assert.Equal(scheme, actual);
			using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
			var theme = expected == "Dark" ? AppTheme.Dark : AppTheme.Light;
			var requested = app.Services.GetRequiredService<IAppInfo>().RequestedTheme;
			_output.WriteLine($"MAUI IAppInfo.RequestedTheme: {requested}");
			Assert.Equal(theme, requested);
			Assert.Equal(theme, GtkThemeManager.GetCurrentTheme());
			Assert.Equal(theme, ((Application)app.Services.GetRequiredService<IApplication>()).RequestedTheme);
		}
		else if (hasDesktopScheme)
		{
			Assert.Contains(value.GetEnum<Gtk.InterfaceColorScheme>(),
				new[] { Gtk.InterfaceColorScheme.Default, Gtk.InterfaceColorScheme.Dark, Gtk.InterfaceColorScheme.Light });
		}
		else
		{
			// X11 doesn't export this setting; still verify the real GDK read path
			// and a value round-trip with the same concrete enum GType.
			value.SetEnum(Gtk.InterfaceColorScheme.Dark);
			Assert.Equal(Gtk.InterfaceColorScheme.Dark, value.GetEnum<Gtk.InterfaceColorScheme>());
		}
	}

	[DllImport("libgobject-2.0.so.0")]
	static extern nint g_type_name(nuint type);
}
