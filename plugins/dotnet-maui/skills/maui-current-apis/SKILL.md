---
name: maui-current-apis
description: >-
  Keep MAUI guidance target-framework-safe. USE FOR: checking TFM, net8/net9/net10/net11 API choices, .NET 11 XAML source generation, implicit XAML namespaces, XAML C# expressions, `DisplayAlertAsync`, `SafeAreaEdges` defaults, replacing `Application.Current.MainPage`, Xamarin.Forms namespaces, Shell/window APIs, avoiding newer-only APIs on older targets. DO NOT USE FOR: workload discovery, runtime inspection, migration planning, non-obvious control behavior (use maui-pitfalls).
---

# MAUI Current APIs

Use this skill before changing MAUI app code when API currency matters. The goal
is to inspect the project target first, then select APIs that match that target
instead of generating stale Xamarin.Forms or early MAUI patterns.

## Workflow

1. Inspect the target frameworks and package versions before recommending APIs:

   ```bash
   grep -R -n --include="*.csproj" --include="Directory.Build.props" "<TargetFramework" . 2>/dev/null
   grep -R -n --include="*.csproj" --include="Directory.Build.props" --include="Directory.Packages.props" \
     "Microsoft.Maui.Controls\\|UseMaui\\|MauiVersion" . 2>/dev/null
   ```

2. Identify whether the project targets .NET 8, .NET 9, .NET 10, .NET 11, or
   multiple versions. Do not assume a version. For `net11.0*` targets, load
   `references/net11.md` before writing XAML or changing app startup.
3. Prefer APIs from `Microsoft.Maui.*` namespaces. Do not add `Xamarin.Forms` or
   `Xamarin.Essentials` namespaces to MAUI projects.
4. If replacing an obsolete API, explain the replacement and why it matches the
   detected target.
5. Keep platform-specific code behind `#if ANDROID`, `#if IOS`, `#if
   MACCATALYST`, `#if WINDOWS`, or an injected platform service.
6. Build the changed project for the relevant target framework.

## Common Agent Traps

| Avoid | Prefer |
| --- | --- |
| `using Xamarin.Forms;` | `using Microsoft.Maui.Controls;` |
| `using Xamarin.Essentials;` | `using Microsoft.Maui.ApplicationModel`, `Microsoft.Maui.Devices`, `Microsoft.Maui.Storage`, or the specific MAUI namespace |
| `Device.BeginInvokeOnMainThread(...)` | `MainThread.BeginInvokeOnMainThread(...)` |
| `Device.StartTimer(...)` | `Dispatcher.StartTimer(...)` or `IDispatcherTimer` |
| `Device.RuntimePlatform` for platform behavior | `DeviceInfo.Platform`, `OnPlatform`, or compile-time platform services |
| `MessagingCenter` for new app architecture | `WeakReferenceMessenger`, events, interfaces, or another explicit messaging abstraction |
| Old Xamarin.Forms custom renderers for new code | MAUI handlers, property mappers, or platform services |
| Hard-coded safe area padding | `SafeAreaEdges` / safe area APIs for the detected MAUI version |
| Coordinate-based UI automation | Stable `AutomationId` plus DevFlow queries |
| `Application.Current.MainPage = ...` for routine navigation | Shell navigation with registered routes, or set `Window.Page` explicitly for intentional app reset flows |
| `DisplayAlert(...)` / `DisplayActionSheet(...)` (obsolete in .NET 10+) | `DisplayAlertAsync(...)` / `DisplayActionSheetAsync(...)` |
| `MediaPicker.PickPhotoAsync` / `PickVideoAsync` (obsolete in .NET 10+) | `PickPhotosAsync` / `PickVideosAsync`; set `MediaPickerOptions.SelectionLimit = 1` for a single item (not enforced on Windows or by every Android picker, so still take the first result) |

## Safe Area Guidance

For .NET 10+ safe area work, prefer `SafeAreaEdges` over legacy iOS-only
patterns such as `ios:Page.UseSafeArea` or hard-coded padding. Confirm the
target framework before changing safe area code.

Layouts (`Grid`, `StackLayout`, ...) default to `Container`, which keeps them out
of the bars, notch and home indicator. Pages, `ContentView` and `Border` default
to `None`, and `ScrollView` uses platform automatic insets. Most pages are
therefore already safe through their root layout, and the common fix is to opt
*out* of an edge, not in:

```xml
<!-- left, top, right, bottom: let a list run behind the iOS floating tab bar -->
<Grid SafeAreaEdges="Container,Container,Container,None">
    ...
</Grid>
```

See `maui-controls-deep-dive` for the value meanings, per-control defaults, and
the "list under a floating tab bar" recipe.

Use platform-specific fallbacks only when the app targets an older MAUI version
where the newer API is unavailable.

## Window and Shell Guidance

- In multi-window code, do not blindly rely on a global main page or on
  `Shell.Current` (ambiguous when several windows are open). Use the current
  `Window` (for example `this.Window` from a page) or an injected navigation
  abstraction that matches the app's architecture. See `maui-desktop` for
  multi-window details.
- For Shell apps, use registered routes and `GoToAsync` instead of manually
  replacing root pages unless the app intentionally owns the full window flow.
- For navigation parameters, prefer `IQueryAttributable` or `[QueryProperty]`
  and URL-encode route values when building URI strings.

## Validation Checklist

- The edited project target framework was inspected.
- No `Xamarin.Forms` or `Xamarin.Essentials` namespace was introduced.
- Replacements are compatible with the detected MAUI version.
- Platform-specific code is isolated behind target-specific files, partial
  classes, DI abstractions, or `#if` guards.
- The changed target framework builds.
