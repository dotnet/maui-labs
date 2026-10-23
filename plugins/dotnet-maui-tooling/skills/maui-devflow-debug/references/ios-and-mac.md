# iOS, tvOS & Mac Catalyst Reference

## Table of Contents
- [Simulator Management](#simulator-management)
- [tvOS (Apple TV)](#tvos-apple-tv)
- [Building and Deploying](#building-and-deploying)
- [Apple CLI Tool](#apple-cli-tool)
- [xcrun simctl Reference](#xcrun-simctl-reference)
- [Troubleshooting](#troubleshooting)

## Simulator Management

### Avoiding multi-project conflicts

When multiple projects (or AI agents) may deploy to iOS or tvOS simulators simultaneously,
each project should use its own dedicated simulator. Sharing a simulator can interrupt
another project's foreground app and automation.

**Before creating or booting a simulator, check what's already in use:**
```bash
maui devflow list                             # shows agents with platform + port
xcrun simctl list devices booted              # shows all booted simulators
```

If a booted simulator is already running another project's agent, create a new one:
```bash
xcrun simctl create "ProjectName-iPhone17Pro" "iPhone 17 Pro" "iOS 26.2"
# Use the returned UDID in your build command
```

**Naming convention:** Use `<ProjectName>-<DeviceType>` (e.g. `TodoApp-iPhone17Pro`) so
it's clear which simulator belongs to which project.

### List simulators
```bash
maui apple simulator list                     # formatted table (State column shows Booted/Shutdown); add --json for agents
xcrun simctl list devices booted              # raw: filter to only booted
xcrun simctl list devices available           # raw: filter to only available
```

### Create simulator
```bash
# List available device types and runtimes first (identifiers, not friendly names)
xcrun simctl list devicetypes                 # e.g. com.apple.CoreSimulator.SimDeviceType.iPhone-16-Pro
xcrun simctl list runtimes                    # e.g. com.apple.CoreSimulator.SimRuntime.iOS-18-2

# Preferred: unified maui CLI (device-type is positional; --name/--runtime optional).
# --if-not-exists makes it idempotent: returns the existing UDID instead of failing.
maui apple simulator create com.apple.CoreSimulator.SimDeviceType.iPhone-16-Pro \
  --name "My iPhone" --runtime com.apple.CoreSimulator.SimRuntime.iOS-18-2 --if-not-exists

# Raw simctl equivalent (name, device-type, runtime are all positional)
xcrun simctl create "My iPhone" "iPhone 16 Pro" "iOS 18.2"
```

### Boot / shutdown
```bash
# Preferred: unified maui CLI (accepts a name or UDID; `start` also opens the Simulator UI)
maui apple simulator start <name-or-UDID>     # add --no-open to boot headless
maui apple simulator stop <name-or-UDID>      # or `stop all`

# Raw simctl fallback
xcrun simctl boot <UDID>
xcrun simctl shutdown <UDID>
```

### Install and launch app
```bash
# Preferred: unified maui CLI (JSON output; structured errors where supported)
maui apple simulator install <UDID> /path/to/App.app
maui apple simulator launch <UDID> com.company.appid

# Raw simctl fallback
xcrun simctl install <UDID> /path/to/App.app
xcrun simctl launch <UDID> com.company.appid
```

### Screenshots (iOS Simulator)
```bash
# Preferred: unified maui CLI (output path is positional — no --output flag)
maui apple simulator screenshot <UDID> output.png

# Raw simctl fallback
xcrun simctl io <UDID> screenshot output.png
```

### Screenshots (Mac Catalyst)

**Use `maui devflow ui screenshot`** for Mac Catalyst apps — it captures the UI in-process
and does NOT require the app to be in the foreground. Never use `osascript` to bring the window
to the front or `screencapture` for Mac Catalyst screenshots; they are unnecessary and unreliable.

```bash
maui devflow ui screenshot --output screen.png
```

### Delete / erase
```bash
xcrun simctl erase <UDID>                     # factory reset
xcrun simctl delete <UDID>                    # permanently remove
xcrun simctl delete unavailable               # clean up old sims
```

## tvOS (Apple TV)

MAUI tvOS apps use a community backend such as `Platform.Maui.TvOS`, with the standard
`Microsoft.Maui.DevFlow.Agent` package registered in the backend's `CreateMauiApp`.
Inspect the app's TFM; the agent provides both `net10.0-tvos` and `net11.0-tvos` targets.
The repository sample uses .NET 11 and Platform.Maui.TvOS 0.5.0, including the scene
lifecycle required by tvOS 27.

Choose an available Apple TV that is not running another investigation. Use its explicit
UDID, never the unqualified `booted` target when iPhones and Apple TVs coexist:

```bash
maui device list --platform tvos --json
maui apple runtime list --platform tvOS --json
maui apple simulator start <UDID>
xcrun simctl bootstatus <UDID> -b
dotnet build <project.csproj> -f <tvos-tfm> -p:RuntimeIdentifier=tvossimulator-arm64
maui apple simulator install <UDID> <built-app.app>
maui apple simulator launch <UDID> <bundle-id>
maui devflow list
```

Use `tvossimulator-x64` instead on an Intel Mac. Simulators share the host network;
no adb forwarding is needed. From the agent list, identify the tvOS app and use its
port explicitly when other agents are connected:

```bash
maui devflow agent status --agent-port <port>
maui devflow ui tree --agent-port <port> --depth 3
maui devflow ui query --agent-port <port> --automationId <automation-id>
maui devflow ui tap --agent-port <port> <element-id-from-query>
maui devflow ui screenshot --agent-port <port> --output tv.png
maui devflow recording start --platform tvos --device <UDID> --output tv.mp4
maui devflow recording stop
maui devflow theme set dark --scope app --agent-port <port>
```

Unscoped CLI/MCP screenshots use the selected simulator's entire display, including
system overlays. Element, explicit non-default window, and capture-bound screenshots
stay with the agent; physical devices use in-app capture. Recording requires a simulator:
CLI start takes `--platform tvos --device <UDID>`, while `maui_recording_start` resolves the
selected agent's UDID. Stop uses the saved recording target even if agent selection changes.
Do not interrupt another session's recording. Shut down only simulators you started.

**Input limits:** element tap invokes the control's action; fill and back operate on app
state. These do not prove that the real focus-navigation path works. In Simulator, a human
can use arrow keys to move focus, Return to select, and Escape to go back
([Apple keyboard shortcuts](https://developer.apple.com/documentation/xcode/interacting-with-your-app-in-the-tvos-simulator)).
DevFlow's key action (`maui_key` over MCP) edits supported text controls; it does not inject those
simulator keyboard events or Siri Remote buttons. Directional remote automation, synthetic
touch gestures, and native system-dialog automation are unsupported. Ask for manual input
when a test requires the real remote/focus path or a system dialog.

**Theme and Essentials limits:** tvOS does not support `simctl ui appearance`. Use app
scope (also the auto default for tvOS), not system scope. Essentials-backed endpoints
require an implementation supplied by the app/backend; do not assume sensors or device
services work just because the agent is reachable.

## Building and Deploying

### Mac Catalyst

**⚠️ Entitlements required:** Mac Catalyst apps are sandboxed by default and need the
`com.apple.security.network.server` entitlement for MAUI DevFlow's in-app HTTP server.
Without it, the agent fails to bind its port and the app may crash silently.

**Quick fix (disable sandbox for Debug):** Create `Platforms/MacCatalyst/Entitlements.Debug.plist`:
```xml
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN"
  "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
  <dict>
    <key>com.apple.security.app-sandbox</key>
    <false/>
    <key>com.apple.security.network.client</key>
    <true/>
  </dict>
</plist>
```

Then reference it in `.csproj` for Debug only:
```xml
<PropertyGroup Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)'))
    == 'maccatalyst' and '$(Configuration)' == 'Debug'">
  <CodeSignEntitlements>Platforms/MacCatalyst/Entitlements.Debug.plist</CodeSignEntitlements>
</PropertyGroup>
```

If sandbox must stay enabled (e.g. testing App Store builds), add `network.server` explicitly.
See [setup.md Step 5](setup.md#5-mac-catalyst-entitlements) for the full sandbox-enabled plist.

```bash
dotnet build -f net11.0-maccatalyst                          # build only
dotnet build -f net11.0-maccatalyst -t:Run                   # build + run
open path/to/bin/Debug/net11.0-maccatalyst/maccatalyst-arm64/AppName.app  # run existing
```

### iOS Simulator
```bash
# Choose the intended iOS simulator, not the first booted iPhone or Apple TV.
maui apple simulator list --json

# Build and deploy
dotnet build -f net11.0-ios -t:Run -p:_DeviceName=:v2:udid=<UDID>
```

The `-t:Run` target keeps the process alive while the app runs — it **blocks until the app exits**.
Always run in an async/background shell, then poll `maui devflow ui status` to detect when the
app is ready. Do NOT wait for the process to finish.

### iOS Physical Device (USB)
The agent on a physical iPhone/iPad can only dial its own loopback, so it never reaches the Mac
broker by itself. After deploying a Debug build, attach the USB-connected device so the broker
bridges to the agent's device port over usbmux (macOS only, Mac loopback only):

```bash
maui device list --platform ios --json                     # find the UDID
maui devflow ios attach --device <UDID> --project App.csproj --tfm net11.0-ios
maui devflow list                                          # the app appears once its agent runs
maui devflow ios detach --device <UDID>                    # stop bridging
```

The broker keeps retrying until the app's agent answers, and removes it when the app exits.
Use `--device-port` if the app sets a custom agent port.

### Determining the correct TFM
Check the project file for `<TargetFrameworks>`:
```bash
grep -i TargetFramework *.csproj
```
Common values: `net9.0-ios`, `net9.0-maccatalyst`, `net11.0-ios`, `net11.0-maccatalyst`.

## Apple CLI Tool

The `apple` command (from `appledev.tools` NuGet) provides higher-level wrappers.

> **Prefer `maui apple simulator …`** (unified CLI) for new automation — it adds
> `--json` output and structured errors where supported. Some operations,
> including failed `start`, `stop`, or `delete` attempts, can instead return a
> command-specific `{ "status": "warning", "message": "…" }` result. The
> standalone `apple` syntax below differs from `maui`: it uses
> `boot`/`shutdown` (maui: `start`/`stop`), supports `list --booted` (maui has no
> such flag), and takes `create <name> --device-type …` (maui inverts this:
> `create <device-type> --name …`). Don't blindly prefix these with `maui`.

### Simulator commands
```
apple simulator list [--booted|--available|--unavailable|--name "..."]
apple simulator create <name> --device-type "..." [--runtime "..."]
apple simulator boot <target>
apple simulator shutdown <target>
apple simulator erase <target>
apple simulator delete <target>
apple simulator screenshot <target> [--output path.png]
apple simulator app install <target> <app-path>
apple simulator app launch <target> <bundle-id>
apple simulator app uninstall <target> <bundle-id>
apple simulator open [<target>]
apple simulator open-url <target> <url>
apple simulator logs <target> [--filter "..."]
apple simulator push <target> <bundle-id> [--payload "..."]
apple simulator location set <target> --lat <lat> --lon <lon>
apple simulator privacy grant <target> <service> <bundle-id>
```

### Device commands
```
apple device list
apple xcode list                                # installed Xcode versions
```

## xcrun simctl Reference

Key subcommands beyond the basics. Several of these are now wrapped by the
`maui` CLI (`maui apple simulator …`) — prefer the wrapper when available for
machine-readable output and consistent command discovery:

| Command | Use | `maui` equivalent |
|---------|-----|-------------------|
| `simctl boot <UDID>` | Boot a simulator | `maui apple simulator start <name-or-UDID>` |
| `simctl shutdown <UDID>` | Shut down | `maui apple simulator stop <name-or-UDID>` (or `stop all`) |
| `simctl create "name" "type" "runtime"` | Create | `maui apple simulator create <device-type> --name "name" --runtime <runtime>` |
| `simctl erase <UDID>` | Factory reset | `maui apple simulator erase <UDID>` |
| `simctl delete <UDID>` | Remove permanently | `maui apple simulator delete <name-or-UDID>` |
| `simctl addmedia <UDID> file.jpg` | Add photos/videos to sim | `maui apple simulator add-media <UDID> file.jpg` |
| `simctl openurl <UDID> "url"` | Open URL / deep link | `maui apple simulator openurl <UDID> "url"` |
| `simctl push <UDID> bundle payload.json` | Simulate push notification | `maui apple simulator push <UDID> bundle payload.json` |
| `simctl privacy <UDID> grant location bundle` | Grant permissions | `maui apple simulator privacy grant <UDID> location --bundle-id bundle` |
| `simctl location <UDID> set 37.33,-122.03` | Set GPS location | `maui apple simulator location set <UDID> 37.33 -122.03` |
| `simctl status_bar <UDID> override --time 9:41` | Override status bar | `maui apple simulator status-bar override <UDID> --time 9:41` |
| `simctl ui <UDID> appearance dark` | Set light/dark appearance | `maui apple simulator appearance dark <UDID>` |
| `simctl io <UDID> screenshot out.png` | Capture screenshot | `maui apple simulator screenshot <UDID> out.png` |
| `simctl pbcopy <UDID>` | Copy stdin to clipboard | — |
| `simctl pbpaste <UDID>` | Read clipboard | — |
| `simctl get_app_container <UDID> bundle` | App container path | `maui apple simulator get-app-container <UDID> bundle` |
| `simctl listapps <UDID>` | Installed apps | — |

## Troubleshooting

- **Mac Catalyst blank/white screen after crash**: macOS shows a "reopen windows" dialog after
  a crash, blocking the app from rendering. All MAUI elements appear as `[hidden] [disabled]`
  with `-1x-1` sizes. Fix: clear saved state before launch:
  ```bash
  rm -rf ~/Library/Saved\ Application\ State/<bundle-id>.savedState
  ```
  If the "Reopen windows?" dialog is already on screen, ask the user to dismiss it manually,
  then relaunch. Do not use AppleScript here by default — it steals focus from the user's
  desktop session.
- **"Unable to lookup in current state: Shutdown"**: Simulator not booted. Run `xcrun simctl boot <UDID>`.
- **Build error NETSDK1005 "Assets file doesn't have a target"**: Wrong TFM. Check
  `<TargetFrameworks>` in .csproj and use matching version (e.g. `net11.0-ios` not `net9.0-ios`).
- **Agent not connecting after deploy**: The app may still be launching. Poll
  `maui devflow ui status` every few seconds. If it hasn't connected after ~60-90s, read the
  async shell output from `dotnet build -t:Run` for build/launch errors.
- **Mac Catalyst app name vs binary name**: The `.app` bundle name may differ from the project
  name (e.g. `MauiTodo.app` vs `SampleMauiApp`). Check the `ApplicationTitle` in .csproj.
  Find the bundle: `find bin/Debug/net11.0-maccatalyst -name "*.app" -maxdepth 3`

## Permission & Dialog Handling

### Pre-grant permissions (prevents dialogs from appearing)

**Prefer the `maui` CLI** — `maui apple simulator privacy` now wraps `simctl privacy`
(the `bundle-id` is optional, so you can grant for all apps). For
`maui devflow ui permission`, pass both `--udid` and `--bundle-id` when they
are known. Without `--udid`, the command uses the selected Apple simulator agent's
UDID when available; otherwise it requires an unambiguous matching booted simulator.
Physical Apple agents are not silently substituted with a simulator. Omitting
`--bundle-id` applies the permission change to all apps on that simulator.
```bash
maui apple simulator privacy grant <UDID> location --bundle-id com.company.appid
maui apple simulator privacy grant <UDID> photos          # all apps (no bundle id)
maui devflow ui permission grant location --udid <UDID> --bundle-id com.company.appid
```

> If `maui devflow ui permission` reports `'ui' was not matched`, your installed
> `maui` CLI predates that subcommand. Use the `maui apple simulator privacy`
> path above (it needs only a UDID — no running agent) or update the CLI with
> `dotnet tool update --global Microsoft.Maui.Cli` (see setup.md → "Checking for
> Updates").

Raw `xcrun simctl` fallback (only if the `maui` CLI is unavailable):
```bash
# Grant specific permission before the app requests it
xcrun simctl privacy <UDID> grant location com.company.appid
xcrun simctl privacy <UDID> grant photos com.company.appid
xcrun simctl privacy <UDID> grant contacts com.company.appid
xcrun simctl privacy <UDID> grant microphone com.company.appid

# Grant all permissions at once
xcrun simctl privacy <UDID> grant all com.company.appid

# Revoke (deny) a permission
xcrun simctl privacy <UDID> revoke location com.company.appid

# Reset (next request will show dialog again)
xcrun simctl privacy <UDID> reset all com.company.appid

# Via apple CLI
apple simulator privacy grant <UDID> location com.company.appid
```

Available services: `all`, `calendar`, `contacts`, `contacts-limited`, `location`, `location-always`, `photos`, `photos-add`, `media-library`, `microphone`, `motion`, `reminders`, `siri`.

### Using MAUI DevFlow Driver for permissions
```csharp
var driver = new iOSSimulatorAppDriver();
driver.DeviceUdid = "<UDID>";
driver.BundleId = "com.company.appid";

// Pre-grant before running the app
await driver.GrantPermissionAsync(PermissionService.Location);
await driver.GrantPermissionAsync(PermissionService.Camera);

// Reset to test the dialog flow
await driver.ResetPermissionAsync(PermissionService.Location);
```

### Detecting and dismissing alerts (accessibility tree + HID tap)
When a dialog appears unexpectedly (permission prompt, app alert, action sheet), the driver can
detect it via the iOS accessibility tree and tap a button to dismiss it:

```csharp
// Check if an alert is currently showing
var alert = await driver.DetectAlertAsync();
if (alert is not null)
{
    Console.WriteLine($"Alert: {alert.Title}");
    foreach (var btn in alert.Buttons)
        Console.WriteLine($"  Button: {btn.Label} at ({btn.CenterX},{btn.CenterY})");
}

// Dismiss by tapping the first "accept" button (Allow, OK, etc.)
await driver.DismissAlertAsync();

// Dismiss by tapping a specific button
await driver.DismissAlertAsync("Don't Allow");

// Convenience: detect + dismiss if present, no-op if not
await driver.HandleAlertIfPresentAsync();
```

### Example workflow: permission dialog handling
```
1. App requests location → system shows "Allow location?" dialog
2. Agent detects dialog via DetectAlertAsync()
3. Agent sees buttons: ["Allow While Using App", "Allow Once", "Don't Allow"]
4. Agent taps "Allow While Using App" via DismissAlertAsync("Allow While Using App")
5. App receives permission grant, continues normal flow
```

### Dialog test page in SampleMauiApp
The SampleMauiApp includes a **Dialogs** tab with buttons that trigger:
- **Permission dialogs**: Location, Camera, Photos, Contacts, Microphone, Notifications
- **App alerts**: OK-only, OK/Cancel, custom buttons (Delete/Keep)
- **Action sheets**: Multiple options with cancel/destructive
- **Prompt dialogs**: Text input with OK/Cancel

Use these to test and validate dialog detection and dismissal workflows.

## Dark Mode Testing

### Toggle dark mode

Prefer the unified `maui` CLI. Use an **app-scoped** theme so the host desktop
is unaffected; fall back to simulator-wide appearance when you need the OS to
change too:
```bash
# App-scoped theme via the DevFlow agent (does not touch the host or OS)
maui devflow theme set dark --scope app
maui devflow theme set light --scope app
maui devflow theme get                          # read the current app theme

# iOS Simulator appearance (affects the simulator only)
maui apple simulator appearance dark <UDID>
maui apple simulator appearance light <UDID>

# Raw simctl fallback
xcrun simctl ui <UDID> appearance dark
```

For **Mac Catalyst**, changing system appearance affects the user's entire macOS desktop. Only do
that with explicit user approval; otherwise prefer app-level theme controls and verify via
`maui devflow ui property` / WebView inspection.

### Verify dark mode via inspection
Use `maui devflow` to verify colors without relying on screenshots:
```bash
maui devflow ui property <elementId> BackgroundColor   # check MAUI element colors
maui devflow webview Runtime evaluate "window.matchMedia('(prefers-color-scheme: dark)').matches"  # Blazor
```
