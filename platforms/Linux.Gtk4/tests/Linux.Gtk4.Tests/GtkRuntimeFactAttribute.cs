namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

internal sealed class GtkRuntimeFactAttribute : FactAttribute
{
	public GtkRuntimeFactAttribute(bool requiresGtk420 = false)
	{
		if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("RUN_GTK_RUNTIME_TESTS") != "1")
			Skip = "Requires Linux, GTK 4.12+, a display, and RUN_GTK_RUNTIME_TESTS=1.";
		else if (requiresGtk420)
		{
			Gtk.Module.Initialize();
			if (Gtk.Functions.GetMajorVersion() < 4 ||
				(Gtk.Functions.GetMajorVersion() == 4 && Gtk.Functions.GetMinorVersion() < 20))
				Skip = "WebKitGTK color-scheme regression requires GTK 4.20+; Ubuntu 24.04's GTK 4.14 cannot exercise the fix.";
		}
	}
}

internal sealed class GtkX11PointerFactAttribute : FactAttribute
{
	public GtkX11PointerFactAttribute()
	{
		if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("RUN_GTK_RUNTIME_TESTS") != "1")
			Skip = "Requires Linux and RUN_GTK_RUNTIME_TESTS=1.";
		else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) ||
			(Environment.GetEnvironmentVariable("GDK_BACKEND") is { Length: > 0 } backend && backend != "x11") ||
			(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GDK_BACKEND")) &&
			 !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))))
			Skip = "Requires an X11 display.";
		else if (!(Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
			.Any(dir => File.Exists(Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, "xdotool")) &&
				(File.GetUnixFileMode(Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, "xdotool")) &
					(UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0))
			Skip = "Requires xdotool on PATH.";
	}
}

[CollectionDefinition("GTK runtime", DisableParallelization = true)]
public sealed class GtkRuntimeCollection;

// MauiAppBuilder.UseMauiApp remaps static handler mappers, which is not thread-safe,
// so tests that build a MauiApp must not run in parallel with each other.
[CollectionDefinition("MAUI app builder", DisableParallelization = true)]
public sealed class MauiAppBuilderCollection;
