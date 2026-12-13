"""Exercise the shipped GTK4 Linux packaging targets without GTK or a real publish.

The NuGet package can be packed from a Windows checkout, so the buildTransitive
targets must produce LF-only Linux files even when they themselves contain CRLF
(dotnet/maui-labs#1018).
"""

import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile

BUILD_TRANSITIVE = Path("platforms/Linux.Gtk4/src/Linux.Gtk4/buildTransitive")
CR = bytes([13])


def read_lf(repo, name):
    path = repo / BUILD_TRANSITIVE / f"Microsoft.Maui.Platforms.Linux.Gtk4.{name}.targets"
    return path.read_bytes().replace(b"\r\n", b"\n")


def msbuild(dotnet, root, targets):
    # SecurityElement.Escape (used by the AppStream targets) is not on the
    # property-function allowlist of every SDK; that is unrelated to line endings.
    env = {**os.environ, "MSBUILDENABLEALLPROPERTYFUNCTIONS": "1"}
    subprocess.run(
        [dotnet, "msbuild", "test.proj", f"-t:{targets}", "-nologo", "-v:quiet"],
        cwd=root, check=True, env=env,
    )


def check_appimage_desktop(dotnet, repo):
    source = read_lf(repo, "AppImage")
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
                msbuild(dotnet, root, "_GenerateAppImageDesktopFile")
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
                            f"CR={actual.count(CR)}, LF={actual.count(bytes([10]))}\n"
                            f"Expected: {expected!r}\nActual: {actual!r}"
                        )
                print(f"PASS: {ending} targets, optional={optional}, AppImage desktop files are exact")


GENERATED = [
    "obj/AppImage/Example.AppDir/AppRun",
    "obj/AppImage/Example.AppDir/com.example.app.desktop",
    "obj/AppImage/Example.AppDir/usr/share/applications/com.example.app.desktop",
    "obj/AppImage/Example.AppDir/usr/share/metainfo/com.example.app.appdata.xml",
    "obj/Deb/example_1.2.3_amd64/DEBIAN/control",
    "obj/Deb/example_1.2.3_amd64/usr/bin/example",
    "obj/Deb/example_1.2.3_amd64/usr/share/applications/com.example.app.desktop",
    "obj/Flatpak/com.example.app.json",
    "obj/Flatpak/publish/share/applications/com.example.app.desktop",
    "obj/Flatpak/publish/share/metainfo/com.example.app.appdata.xml",
]


def check_all_outputs(dotnet, repo):
    sources = {name: read_lf(repo, name) for name in ("AppImage", "Deb", "Flatpak")}
    for ending, newline in (("LF", b"\n"), ("CRLF", b"\r\n")):
        with tempfile.TemporaryDirectory(prefix="gtk-packaging-") as directory:
            root = Path(directory)
            for name, data in sources.items():
                (root / f"{name}.targets").write_bytes(data.replace(b"\n", newline))
            (root / "publish").mkdir()
            (root / "test.proj").write_text(
                """<Project>
  <PropertyGroup>
    <CreateAppImage>true</CreateAppImage>
    <CreateDeb>true</CreateDeb>
    <CreateFlatpak>true</CreateFlatpak>
    <RuntimeIdentifier>linux-x64</RuntimeIdentifier>
    <SelfContained>true</SelfContained>
    <AssemblyName>Example</AssemblyName>
    <ApplicationId>com.example.app</ApplicationId>
    <ApplicationTitle>Example</ApplicationTitle>
    <ApplicationDisplayVersion>1.2.3</ApplicationDisplayVersion>
    <AppImageComment>Example app</AppImageComment>
    <DebPackageName>example</DebPackageName>
    <DebDescription>Example app</DebDescription>
    <DebHomepage>https://example.com</DebHomepage>
    <FlatpakDescription>Example app</FlatpakDescription>
    <PublishDir>$(MSBuildThisFileDirectory)publish/</PublishDir>
  </PropertyGroup>
  <!-- Stand-in for the SDK target the AppImage dependency detection hooks. -->
  <Target Name="ResolvePackageAssets" />
  <Import Project="AppImage.targets" />
  <Import Project="Deb.targets" />
  <Import Project="Flatpak.targets" />
</Project>""",
                encoding="utf-8",
            )
            msbuild(dotnet, root, ";".join([
                "_PrepareAppImageDir", "_GenerateAppImageDesktopFile", "_GenerateAppImageAppRun",
                "_GenerateAppImageAppStreamMetadata", "_PrepareDebStagingDir",
                "_GenerateDebControlFile", "_GenerateDebLauncher", "_GenerateDebDesktopFile",
                "_PrepareFlatpakPublishDir", "_GenerateFlatpakManifest",
                "_GenerateFlatpakMetadata", "_FinalizeFlatpakManifest",
            ]))
            for relative in GENERATED:
                data = (root / relative).read_bytes()
                if CR in data or not data.endswith(b"\n"):
                    raise AssertionError(
                        f"{ending} targets, {relative}: CR={data.count(CR)}\n{data!r}"
                    )
            json.loads((root / "obj/Flatpak/com.example.app.json").read_text(encoding="utf-8"))
            print(f"PASS: {ending} targets, {len(GENERATED)} generated packaging files are LF-only")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet", help="Path to the dotnet host")
    args = parser.parse_args()
    repo = Path(__file__).resolve().parents[2]
    check_appimage_desktop(args.dotnet, repo)
    check_all_outputs(args.dotnet, repo)


if __name__ == "__main__":
    main()