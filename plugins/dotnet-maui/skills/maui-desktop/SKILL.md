---
name: maui-desktop
description: >-
  Build .NET MAUI apps that feel right on Mac Catalyst and Windows desktops. USE FOR: Mac Catalyst iPad idiom vs Mac idiom (UIDeviceFamily 2 vs 6), `_UICatalystUnsupportedMacIdiomBehavior` crashes, 77% Catalyst scaling, window-size breakpoints with `Window.SizeChanged`, `MenuBarItems`/`KeyboardAccelerator`, multi-window `OpenWindow`, Windows `TitleBar` and Mica backdrop, deciding "desktop" when `DeviceIdiom` is Unknown, adaptive Shell for wide windows. DO NOT USE FOR: MAUI Labs AppKit/GTK/WPF backends (use maui-labs-platform-targeting), store submission (use maui-app-store-publishing), DevFlow connection problems (use maui-devflow-debug).
---

# MAUI on the Desktop

Use this skill when a MAUI app targets Mac Catalyst or Windows and should behave
like a desktop app: resizable windows, menus, keyboard shortcuts, multiple
windows, and layouts that adapt to window size rather than device type.

## Workflow

1. Inspect the target frameworks and, for Mac Catalyst,
   `Platforms/MacCatalyst/Info.plist` (`UIDeviceFamily`).
2. Decide desktop behavior by **platform and window size**, not by device idiom
   (see "Detecting desktop").
3. Drive layout breakpoints from `Window.SizeChanged`.
4. Add menus and keyboard accelerators for the main commands.
5. Test at a narrow, a medium and a wide window size on each desktop platform,
   and resize across the breakpoints while the app is running.

## Mac Catalyst idiom

`UIDeviceFamily` in `Platforms/MacCatalyst/Info.plist` selects how UIKit runs
on the Mac:

| Value | Idiom | Behavior |
|---|---|---|
| `2` (MAUI template default) | iPad | The whole UI is scaled to 77%. All MAUI controls work. |
| `6` | Mac | Native Mac sizes and controls, no scaling. Some UIKit controls aren't allowed. |

In the Mac idiom, UIKit throws `_UICatalystUnsupportedMacIdiomBehavior` for
controls that MAUI handlers still create:

- `Stepper` crashes when shown (the handler always creates a `UIStepper`).
- `RefreshView` crashes when shown (it attaches a `UIRefreshControl`).
- `Picker` crashes when opened (it presents a `UIPickerView` inside a
  `UIAlertController`).

`Button` also ignores `CornerRadius`, `BorderColor`, `BorderWidth` and transparent
backgrounds there, and `Switch` renders as a checkbox. **Stay on the iPad idiom
unless you have replaced every affected control.** If you move to the Mac
idiom, search the app for `Stepper`, `RefreshView` and `Picker` first, and run
every page once.

Because of the 77% scaling, text and touch targets look smaller on the Mac than
the same point values on an iPad. Check font sizes on a real Mac screen, not
only in screenshots.

## Detecting desktop

- `DeviceInfo.Idiom` isn't reliable for "is this a desktop". On Windows it
  returns `Desktop` or `Tablet` (tablet mode) for normal PCs, and `Unknown` for
  device families such as Windows Server. That includes many CI and cloud VMs.
- On Mac Catalyst it always returns `Desktop`, for both the iPad and the Mac
  idiom, so it can't tell you which idiom the app runs in.
- Prefer: desktop = `DeviceInfo.Platform == DevicePlatform.WinUI ||
  DeviceInfo.Platform == DevicePlatform.MacCatalyst`, then adapt to the window
  width.

## Window-size breakpoints

- Use `Window.SizeChanged` with `Window.Width` / `Window.Height` for app-level
  breakpoints (for example compact below 640, expanded from 1000). Don't rely on
  `Shell.SizeChanged`; Shell may never receive a layout size.
- Don't put an `AdaptiveTrigger` in a shared `Style`: the trigger instances are
  shared, so only one element follows resizes (see `maui-pitfalls`). Either
  declare visual states per element, or call `VisualStateManager.GoToState` from
  your `Window.SizeChanged` handler.
- Set `Window.MinimumWidth` / `MinimumHeight` so the layout never has to handle
  sizes it wasn't designed for.

```csharp
protected override Window CreateWindow(IActivationState? activationState)
{
    var window = new Window(new AppShell()) { MinimumWidth = 480, MinimumHeight = 600 };
    window.SizeChanged += (_, _) => layoutState.Update(window.Width);
    return window;
}
```

## Adaptive Shell

- For wide windows, a side flyout or a sidebar often works better than a bottom
  tab bar. Hide the tab bar with `Shell.TabBarIsVisible` and lock the flyout
  open (`FlyoutBehavior.Locked`). If you change `TabBarIsVisible` at runtime,
  also update pages already pushed in each tab (see `maui-pitfalls`).
- On Windows, `FlyoutBehavior.Locked` combined with `FlyoutIsPresented = false`
  collapses the flyout to an icon strip; it doesn't hide it.
- Test the switch both ways while the app is running, not only at startup.

## Menus and keyboard accelerators

```xml
<ContentPage.MenuBarItems>
    <MenuBarItem Text="File">
        <MenuFlyoutItem Text="New" Command="{Binding NewCommand}">
            <MenuFlyoutItem.KeyboardAccelerators>
                <!-- Cmd+N on Mac, Ctrl+N on Windows -->
                <KeyboardAccelerator Modifiers="{OnPlatform MacCatalyst=Cmd, Default=Ctrl}" Key="N" />
            </MenuFlyoutItem.KeyboardAccelerators>
        </MenuFlyoutItem>
    </MenuBarItem>
</ContentPage.MenuBarItems>
```

- Modifiers aren't translated between platforms. `Cmd` maps to ⌘ on Mac
  Catalyst and is ignored on Windows; `Ctrl` is Control on both. Pick the
  modifier per platform as above.
- Menu bar items are sorted by `MenuBarItem.Priority`. On Mac Catalyst, page
  menus are inserted after the system menus (after Help) unless you set
  `Priority`.
- Mac Catalyst doesn't refresh a menu item when its `Text` or accelerators
  change while it's shown (Windows does). To change a menu at runtime, remove
  and re-add the `MenuBarItem`. There is no checked-state API; use a
  "✓ " text prefix or a separate item.
- `FlyoutBase.ContextFlyout` works on Mac Catalyst (right-click) and Windows,
  but not on iOS or Android.

## Multiple windows

- Open windows with `Application.Current.OpenWindow(new Window(page))`.
  Use the current `Window` (not `Shell.Current`) to reach per-window state,
  because `Shell.Current` is ambiguous when several windows are open.
- On Mac Catalyst, `Width`, `Height`, `X` and `Y` set before `OpenWindow` are
  ignored, so the window opens at the system default size. Apply them in the
  window's first `Activated` handler.
- Mac Catalyst (and iPad) only open a second window when
  `UIApplicationSupportsMultipleScenes` is `true` in the scene manifest in
  `Platforms/MacCatalyst/Info.plist` (and `Platforms/iOS/Info.plist` for iPad).
  The .NET 11 template sets it to `false`:

  ```xml
  <key>UIApplicationSceneManifest</key>
  <dict>
      <key>UIApplicationSupportsMultipleScenes</key>
      <true/>
      <!-- keep the existing UISceneConfigurations -->
  </dict>
  ```
- On iOS/Mac Catalyst, `Application.UserAppTheme` updates only the current
  window's native controls (see `maui-pitfalls`).

## Windows specifics

- MAUI windows use the Mica backdrop (`MicaKind.BaseAlt`) when the OS supports
  it, so transparent page backgrounds show Mica, not your app color. Set an
  explicit page or Shell background if you need a solid color.
- Customize the title bar with `Window.TitleBar` (a `TitleBar` with
  `Title`, `Subtitle`, `Icon`, `LeadingContent`, `Content` and
  `TrailingContent`).
- `Microsoft.Maui.Controls.Maps.Map` on Windows uses the WinUI `MapControl`
  backed by Azure Maps. It needs an Azure Maps key:
  `builder.ConfigureEssentials(e => e.UseMapServiceToken("<key>"))`. Without a
  key, the map can't load its map data, so configure the key or show a fallback
  view on Windows. The same token is also used by Windows `Geocoding`
  (`Platform.MapServiceToken` and `Geocoding.SetMapServiceToken` share one
  value), and Windows geocoding still calls the Bing-backed
  `MapLocationFinder`. An Azure Maps key therefore doesn't make geocoding work;
  test both.

## Locked screens and inactive windows (Mac)

Mac Catalyst draws an inactive window's controls dimmed (grey instead of the
accent color), and a locked screen can stop layout. When verifying layout or
taking screenshots, make the app the active window on an unlocked Mac.

## Validation Checklist

- `UIDeviceFamily` is deliberate; in the Mac idiom no `Stepper`,
  `RefreshView` or `Picker` remains.
- Desktop detection uses the platform, not `DeviceInfo.Idiom` alone.
- Breakpoints come from `Window.SizeChanged` and were tested by resizing across
  them at runtime.
- Main commands have menu items with keyboard accelerators.
- Multi-window flows were tested with two windows open.
- On Windows, backgrounds look right with Mica and the title bar is legible in
  light and dark themes.
