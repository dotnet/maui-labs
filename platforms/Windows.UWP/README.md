# .NET MAUI backend for UWP (experimental)

> **Early prototype.** Only hosting, content pages, layouts and labels are implemented, and
> nothing has been verified at runtime. Other controls, navigation and Essentials are missing.

## Run the sample

Open `Windows.UWP.slnx` in Visual Studio with the UWP workload, set `Windows.UWP.Sample` as the
startup project, choose the `x64` platform and the `Windows.UWP.Sample (Package)` launch profile,
and press F5. It should show two lines of text. After deployment you can also start **MAUI UWP Sample**
from the Start menu.

`dotnet run` is not supported: it does not register the app package, and a UWP app needs package
identity to open a window.

Startup exceptions are written to the debug output and to `maui-uwp-sample.log` in
`%LOCALAPPDATA%\Packages\<package family name>\LocalState` (or `%TEMP%` if the exe ran without a
package). Crashes before managed code starts appear only in Event Viewer.

If F5 breaks with `NotSupportedException: Built-in COM has been disabled` but the app runs from
the Start menu, turn off XAML Hot Reload and the in-app XAML diagnostic tools in Visual Studio's
debugging options. The suspected cause is that tooling; this is unconfirmed. Do not enable
`BuiltInComInteropSupport`, because Native AOT does not support built-in COM.

Install Visual Studio's modern .NET UWP tooling and Windows SDK **10.0.26100.0 or newer**,
including its UWP debugging components. Both backend targets and the sample compile
against SDK 26100. The declared minimum OS version remains 17763; that is not the SDK
version used to compile or debug. Runtime compatibility with that minimum is unverified.

```csharp
MauiApp.CreateBuilder().UseMauiAppUwp<App>().Build();
```

See the sample's `App.cs` for the UWP entry point.

## MAUI assemblies

MAUI's Windows assemblies target WinUI 3, which UWP cannot use. Targeting an older
Windows SDK avoided those assemblies in CLI builds, but Visual Studio's modern UWP
tooling rejects that configuration.

`Windows.UWP.MauiDependencies` resolves MAUI in portable `net10.0` and `net11.0`
projects. Its packages are private so Windows projects do not reselect WinUI assets.
`NeutralMauiReferences.targets` supplies the resolved managed assemblies and localized
resources to the backend and sample, which target `windows10.0.26100.0`.

For a project-reference consumer, follow the sample: reference the backend and import
`src/Windows.UWP/buildTransitive/NeutralMauiReferences.targets`. Do not add a direct
`Microsoft.Maui.Controls` package reference to the UWP app, since that would select
WinUI again. This source-tree integration is experimental; the backend is not packable
and these dependency targets are not yet a standalone NuGet consumer solution.

If Visual Studio still reports a missing `Microsoft.UniversalCRT.Debug` SDK after
retargeting, check the selected Windows SDK installation and its debugging components
in Visual Studio Installer. Do not disable UWP validation or enable mixed WinUI/UWP
projections to hide the error.

## Xbox warnings

The analyzer reports C# usage of MAUI APIs that may not work on Xbox. Usage that appears only
in XAML is not detected. The list is a starting point and has not been verified on a console.

| ID | Area |
|----|------|
| `MAUIXBOX001` | Clipboard and sharing |
| `MAUIXBOX002` | Media and file pickers |
| `MAUIXBOX003` | Email, SMS, phone dialer and contacts |
| `MAUIXBOX004` | Geolocation and geocoding |
| `MAUIXBOX005` | Motion and environment sensors |
| `MAUIXBOX006` | Vibration, haptics and flashlight |
| `MAUIXBOX007` | App actions |
| `MAUIXBOX008` | Window sizing, position and multiple windows |
| `MAUIXBOX009` | Pointer and drag-and-drop gestures |

To silence all of them:

```xml
<PropertyGroup>
  <IgnoreXboxWarnings>true</IgnoreXboxWarnings>
</PropertyGroup>
```

To silence one, use `NoWarn`, `.editorconfig` or `#pragma warning disable`.

The property comes from the package's `buildTransitive` targets. A project that uses a
`ProjectReference` instead must import those targets and reference the analyzer itself.
