"""Exercise the shipped AppImage desktop-file target without GTK or a publish."""

import argparse
from pathlib import Path
import subprocess
import tempfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet", help="Path to the dotnet host")
    args = parser.parse_args()
    repo = Path(__file__).resolve().parents[2]
    source = (
        repo / "platforms/Linux.Gtk4/src/Linux.Gtk4/buildTransitive"
        / "Microsoft.Maui.Platforms.Linux.Gtk4.AppImage.targets"
    ).read_bytes().replace(b"\r\n", b"\n")

    for ending, newline in (("LF", b"\n"), ("CRLF", b"\r\n")):
        for optional in (False, True):
            with tempfile.TemporaryDirectory(prefix="gtk-appimage-desktop-") as directory:
                root = Path(directory)
                (root / "AppImage.targets").write_bytes(source.replace(b"\n", newline))
                (root / "test.proj").write_text(
                    """<Project>
  <PropertyGroup>
    <CreateAppImage>true</CreateAppImage>
    <AssemblyName>Example</AssemblyName>
    <ApplicationId>com.example.app</ApplicationId>
    <ApplicationTitle>Example Caf&#xE9;</ApplicationTitle>
    <ApplicationDisplayVersion>1.2.3</ApplicationDisplayVersion>
"""
                    + (
                        """    <AppImageCategories>Utility;Development;</AppImageCategories>
    <AppImageComment>Example comment</AppImageComment>
    <AppImageGenericName>Example utility</AppImageGenericName>
"""
                        if optional else ""
                    )
                    + """  </PropertyGroup>
  <Import Project="AppImage.targets" />
</Project>""",
                    encoding="utf-8",
                )
                appdir = root / "obj/AppImage/Example.AppDir"
                applications = appdir / "usr/share/applications"
                applications.mkdir(parents=True)
                subprocess.run(
                    [args.dotnet, "msbuild", "test.proj",
                     "-t:_GenerateAppImageDesktopFile", "-nologo", "-v:quiet"],
                    cwd=root, check=True,
                )
                expected = (
                    "[Desktop Entry]\nType=Application\nName=Example Caf\u00e9\n"
                    "Exec=Example\nIcon=com.example.app\nTerminal=false\n"
                    "StartupWMClass=com.example.app\nX-GNOME-WMClass=com.example.app\n"
                    + ("Categories=Utility;Development;\n" if optional else "Categories=Utility;\n")
                    + "X-AppImage-Version=1.2.3\n"
                    + ("Comment=Example comment\nGenericName=Example utility\n" if optional else "")
                ).encode("utf-8")
                for parent in (appdir, applications):
                    desktop = parent / "com.example.app.desktop"
                    actual = desktop.read_bytes()
                    if actual != expected:
                        raise AssertionError(
                            f"{ending}, optional={optional}, {desktop.relative_to(root)}: "
                            f"CR={actual.count(bytes([13]))}, LF={actual.count(bytes([10]))}\n"
                            f"Expected: {expected!r}\nActual: {actual!r}"
                        )
                print(f"PASS: {ending} targets, optional={optional}, both desktop files are LF-only")


if __name__ == "__main__":
    main()
