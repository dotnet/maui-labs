# DevFlow platform differences and limits

DevFlow commands look the same on every platform, but some results differ.
Know these before treating a DevFlow result as an app bug. Items marked
**Observed** were seen with DevFlow 0.1.0-preview builds and may change; recheck
with the current agent.

## Before you trust a result

- **Check the agent version and capabilities first.** The CLI and MCP server can
  be newer than the agent package in the app. A tool the agent doesn't implement
  fails with a generic "Route not found" or 404. Run `maui devflow agent status`
  (or the `maui_capabilities` MCP tool) and compare the agent version with the
  CLI version (`maui devflow version`). If the app's agent is older, update the
  `Microsoft.Maui.DevFlow.*` package references or use another tool.
- **After changing the agent package version, clean `bin` and `obj`.** An
  incremental build after a version swap can crash the app at startup (Observed:
  SIGSEGV during startup registration on iOS).
- **A hung UI thread looks like a connection failure.** If `wait` or
  `agent status` succeeded earlier but commands now time out with "could not be
  reached", check the app (logs, a native screenshot) before debugging ports.
- **One controller at a time.** Newer agents allow one mutating session per
  app ("Another DevFlow session is driving this app"). Read-only commands still
  work. Over MCP, use `maui_control_status`, then `maui_take_control`, and
  `maui_release_control` when done. Close other controllers (for example an open
  DevFlow Inspector) or wait for the lease to expire.

## Element geometry

- `bounds` (the default `--fields bounds` projection) is the element's MAUI
  `Frame`, **relative to its parent**.
- `windowBounds` is **window-absolute** and is the right value for comparing an
  element with the window edge, a tab bar or a keyboard. Get it from the full
  element JSON: `maui devflow ui element <id> --json`, or the `maui_element` /
  `maui_query` MCP tools.
- To check safe-area or inset problems, compare the list's
  `windowBounds.y + height` with the window height and with the tab bar's
  `windowBounds.y`. Use screenshots to confirm, not to measure.

## Selectors

- Shell keeps pages it has already created. Queries by `AutomationId` or text
  can match elements on pages that aren't visible. After navigating, check
  `isVisible` and use AutomationIds that are unique per page (for example a page
  prefix).

## Scrolling

- `maui devflow ui scroll --dy` doesn't have one sign convention. For a MAUI
  `ScrollView`, a **positive** value moves toward the end (the agent adds it to
  `ScrollY`). For `CollectionView` and native scroll views, a **negative** value
  moves toward the end, as the CLI help says. Check with a screenshot or
  `windowBounds` after the first scroll.
- For lists, prefer `--item-index` (CollectionView) or `--element <id>` (scroll
  an element into view) over pixel deltas.

## Gestures (iOS / Mac Catalyst)

- Element `tap` invokes the control's action; it doesn't send a real touch.
  Native controls that handle their own touches (`UISearchBar` text field, map,
  web view content) may not react.
- Point taps and drags that need a real touch require
  `builder.AddMauiDevFlowAgent(o => o.EnableSyntheticTouch = true)` in **Debug
  builds only** (it uses private UIKit API). `maui devflow agent status` reports
  `capabilities.syntheticTouch`.
- A drag inside a `UIScrollView` (ScrollView, CollectionView) can't be driven:
  scroll views track touches themselves, and `ui gesture drag` refuses them.
  `ui gesture swipe` / `pan` on a scroll view set its offset directly, so they
  move the content but don't behave like a finger: for example they don't
  trigger keyboard dismissal on drag. Use `ui scroll` to move content.
- The DevFlow key action can't press Search/Return on a `SearchBar`; to test
  `SearchButtonPressed`, use real input or invoke the command the handler calls.
- Content in a `HybridWebView` or other web view is reachable through the CDP
  commands (`maui devflow webview ...`) for Blazor WebViews, or through a
  `[DevFlowAction]` that the app exposes (see `devflow-automation`).
- When you need real touches on the iOS simulator (for example to verify
  keyboard dismissal on drag, or the Search key), use an XCUITest-based driver
  such as Appium with the XCUITest driver (WebDriverAgent). Its touches go
  through the system like a finger. Give it its own ports when other sessions
  share the machine.

## Screenshots (Observed)

| Platform | Behavior | Fallback |
|---|---|---|
| Mac Catalyst | A window wider than the screen is cropped at the screen width; an inactive window renders dimmed; a locked screen can stop layout | `screencapture -l <windowid>` with the app active on an unlocked Mac |
| Android | A screenshot can be stale right after navigation | Wait for the expected element first; `adb -s <serial> exec-out screencap -p > shot.png` |
| Windows | The title bar is missing and the Mica backdrop renders black | Compare with a desktop screenshot when chrome matters |
| Element screenshots | Transparent background on iOS/Mac; cropped from the full screen on Android | Don't compare element screenshots across platforms pixel for pixel |

Prefer `maui devflow ui screenshot --output file.png` from the CLI when the MCP
screenshot looks wrong.

## Shared machines and ports

- The agent asks the broker for a port. Without a broker it uses the
  configured port (`-p:MauiDevFlowPort`, `.mauidevflow`) or the default 9223.
- A leftover `adb forward tcp:9223 ...` holds that port on the host machine. A Mac or iOS
  app that falls back to 9223 can then be shadowed by the Android app: commands
  meant for the Mac app go to Android. If `maui devflow logs` shows the wrong
  platform, list forwards with `adb forward --list`, remove only the stale one
  (`adb -s <serial> forward --remove tcp:9223`; other sessions may own the
  rest), and relaunch.
- When several projects or agents share a machine: give each project its own
  simulator/emulator (named after the project), set a unique `MauiDevFlowPort`
  per project, wait with
  `maui devflow wait --project <app.csproj> --wait-platform <platform>` (without
  filters it returns the first matching agent), and pass the port it reports to
  every command with `--agent-port`. A broker-assigned port takes precedence
  over `MauiDevFlowPort`. Agent platform names are `Android`,
  `iOS`, `MacCatalyst`, `WinUI` and `macOS`.
- Under heavy host load, emulators and simulators time out or ANR. Check the
  host load before treating timeouts as app bugs.
