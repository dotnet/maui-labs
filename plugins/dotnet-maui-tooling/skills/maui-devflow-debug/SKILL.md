---
name: maui-devflow-debug
description: >-
  Run DevFlow inspect-and-fix loops for MAUI apps. USE FOR: launch, device
  selection (including tvOS/Apple TV), Windows/WinUI, agent recovery,
  broker/port/adb, "Route not found" from an older agent, "Another DevFlow
  session is driving this app", measuring element windowBounds, scroll
  direction, per-platform screenshot and gesture limits, tree/screenshot,
  Blazor CDP, and iterative UI debugging. DO NOT USE FOR: first-time setup or non-MAUI
  automation. INVOKES: DevFlow `maui_*` MCP tools when available; `maui
  devflow` CLI as fallback; `dotnet`, `adb`, and `simctl` for build, deployment,
  and connectivity work.
---

# DevFlow Debug

Use this skill for the active debugging loop after a MAUI app has DevFlow
packages and `builder.AddMauiDevFlowAgent()` registered.

## When to Use

- Build and run a MAUI app on Android, iOS, tvOS (community backend), Mac Catalyst, macOS, Windows, or GTK.
- Choose or create a simulator/emulator for a project.
- Wait for a DevFlow agent, inspect the visual tree, tap/fill UI, or capture screenshots.
- Recover from DevFlow connection failures after the app is integrated, including broker, port, and Android adb forwarding issues.
- Debug Blazor Hybrid content through DevFlow WebView/CDP commands.
- Read app logs, network captures, preferences, device info, or recordings through DevFlow.
- Iterate on an app bug with a build -> deploy -> inspect -> fix loop.

## Route Elsewhere

- If DevFlow packages or `MauiProgram.cs` registration are missing, use `maui-devflow-onboard`.
- If the failure is a generic build or SDK issue with no DevFlow angle, use normal .NET/MAUI diagnostics.

## Optional Session Feedback Nudge

If you have retried the same MAUI DevFlow workflow several times, tried multiple
workarounds, or are ending a long DevFlow-assisted debugging session, ask
whether the user wants to run `maui-devflow-session-review` to summarize friction
for MAUI DevFlow product feedback. Do not run it automatically.

## Core Loop

1. Confirm the app is already integrated:

   ```bash
   grep -rl "Microsoft.Maui.DevFlow" --include="*.csproj" .
   ```

   If no project has DevFlow package references, stop and switch to `maui-devflow-onboard`.

2. Pick the target framework and launch target. Do not assume `net11.0`; inspect the project first.

   ```bash
   grep -i "TargetFramework" *.csproj Directory.Build.props 2>/dev/null
   ```

3. Start or select the device/emulator. For Android, iOS, and tvOS, avoid reusing a simulator/emulator that is already running another app under investigation.

4. Launch the app and keep the launch process alive when required.

   - iOS and Android `dotnet build -t:Run` usually block for the app lifetime.
   - Mac Catalyst `dotnet build -t:Run` launches the app with `open` and returns
     immediately. If an instance is already running, `open` brings that instance
     to the front instead of starting the new build. Quit the old instance first,
     or pass `-p:WaitForExit=true` to block for the app lifetime.
   - GTK `dotnet run` blocks for the app lifetime.
   - macOS AppKit builds can exit after compiling; launch the `.app` separately.
   - Windows (WinUI): see `references/windows.md`.

5. Wait for the DevFlow agent before inspecting UI:

   ```bash
   maui devflow wait
   maui devflow agent status
   maui devflow ui tree --depth 3 --fields "id,type,text,automationId"
   ```

   Treat `agent status` as the runtime truth for reachability and app identity.
   `diagnose` is broader environment state; it can report broker/project details
   without proving the current app is reachable.

   If `wait`, `list`, or `ui tree` cannot connect after the app is running, load `references/connectivity.md` and recover the broker/agent connection before continuing.

6. Prefer AutomationId-first validation for UI flows:

   ```bash
   maui devflow ui query --automationId save-button
   maui devflow ui tap <element-id-from-query>
   ```

   If important controls do not have stable `AutomationId`s, add them before
   relying on text, coordinates, screenshots, or brittle tree positions.

7. Inspect, interact, capture evidence, then edit the app and repeat from launch.
   For layout and inset bugs, measure instead of eyeballing screenshots:
   `maui devflow ui element <id> --json` returns `windowBounds` (window-absolute),
   while `--fields bounds` is relative to the parent. Before relying on a result,
   read `references/platform-differences.md` for the target platform.

## Critical Anti-patterns

- Do not treat an empty `maui devflow list` as proof the project is not integrated. `list` is runtime state; project files are source of truth.
- Do not use arbitrary sleeps after launch. Use `maui devflow wait` to gate on the actual agent connection.
- Do not kill an async `dotnet build -t:Run` or `dotnet run` shell while you still need the app; that often kills the app.
- Do not treat "Route not found" or a 404 from a DevFlow tool as an app bug. The CLI/MCP server can be newer than the agent package in the app; compare versions with `maui devflow agent status` and `maui devflow version`, and check `maui_capabilities`.
- Do not keep an incremental build after changing the DevFlow agent package version; delete `bin` and `obj` first.
- Do not share the default port 9223 between an Android `adb forward` and a Mac/iOS/Windows app on the same machine; see `references/platform-differences.md`.
- Do not reuse a busy simulator/emulator when multiple MAUI apps or agents may be running.
- Do not debug Blazor WebView DOM issues through the native visual tree alone; use the WebView/CDP commands.
- Do not drive key app flows by coordinates when AutomationIds are available or can be added.
- For tvOS, use element tap/fill/back for app automation. The MCP `maui_key` tool does not inject Siri Remote navigation; arrow/Return/Escape are manual Simulator shortcuts, not DevFlow key events. Read the tvOS section in `references/ios-and-mac.md` before deploying or recording.

## Stop Signals

- Stop and switch to `maui-devflow-onboard` when package references or `AddMauiDevFlowAgent()` are absent.
- Stop and ask which project, device, or agent to target when multiple candidates match.
- Stop rebuilding after two identical failures until you inspect the first meaningful build/runtime error.
- Stop using screenshots for exact property values; query the visual tree or properties instead.

## Reference Map

Load these only when needed:

- `references/setup.md` - detailed integration, package, entitlement, and update notes.
- `references/connectivity.md` - broker, agent, port, Android forwarding, and "no agents connected" recovery.
- `references/android.md` - Android SDK, emulator, adb, build, deploy, and port forwarding details.
- `references/ios-and-mac.md` - iOS/tvOS simulators, Apple TV capture/recording and input limits, Mac Catalyst, permissions, entitlements, and Apple tooling.
- `references/macos.md` - macOS AppKit project shape, launch model, and troubleshooting.
- `references/windows.md` - Windows (WinUI) launch, `WinUI` platform filter, and Windows-specific differences.
- `references/linux.md` - GTK/Linux launch, packages, and WebKitGTK notes.
- `references/platform-differences.md` - agent/CLI version skew, `bounds` vs `windowBounds`, scroll direction, gesture limits, per-platform screenshot behavior, shared-machine port clashes, and mutation leases.
- `references/batch.md` - batching multiple DevFlow UI/WebView operations.
- `references/troubleshooting.md` - build, connection, CDP, and platform-specific failure recovery.
