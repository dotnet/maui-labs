# .NET MAUI backend for UWP (experimental)

> **Early prototype.** Only hosting, content pages, layouts and labels are implemented, and
> nothing has been verified at runtime. Other controls, navigation and Essentials are missing.

## Run the sample

Open `samples/Windows.UWP.Sample/Windows.UWP.Sample.csproj` in Visual Studio with the UWP
workload, choose the `x64` platform, and press F5. It should show two lines of text.

```csharp
MauiApp.CreateBuilder().UseMauiAppUwp<App>().Build();
```

See the sample's `App.cs` for the UWP entry point.

## MAUI assemblies

MAUI's `windows10.0.19041` assemblies target WinUI 3, which UWP cannot use. The backend project
targets `windows10.0.17763.0` so that NuGet selects MAUI's platform-neutral assemblies instead.
Apps that use this backend must also target a Windows version below `10.0.19041.0`.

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
