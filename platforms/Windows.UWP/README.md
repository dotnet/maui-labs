# .NET MAUI backend for UWP (experimental)

> **Not usable yet.** This folder holds the Xbox compatibility analyzer and a single-handler
> probe project. Hosting, controls, navigation and Essentials are not implemented, and the
> UWP projects have not been built.

## Compatibility probe

MAUI's `windows10.0.19041` assemblies target WinUI 3, which UWP cannot use. The backend project
targets `windows10.0.17763.0` so that NuGet selects MAUI's platform-neutral assemblies instead.
Apps that use this backend must also target a Windows version below `10.0.19041.0`.

Whether UWP builds with this target is unproven. Verify on Windows before adding more handlers:

```powershell
dotnet build platforms/Windows.UWP/src/Windows.UWP/Windows.UWP.csproj
```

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
