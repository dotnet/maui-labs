---
name: maui-devflow-debug
description: >-
  Run DevFlow inspect-and-fix loops for MAUI apps. USE FOR: launch, device
  selection (including tvOS/Apple TV), agent recovery, broker/port/adb,
  tree/screenshot, Blazor CDP, and
  iterative UI debugging. DO NOT USE FOR: first-time setup or non-MAUI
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

   - iOS, Android, and Mac Catalyst `dotnet build -t:Run` usually block for the app lifetime.
   - GTK `dotnet run` blocks for the app lifetime.
   - macOS AppKit builds can exit after compiling; launch the `.app` separately.

5. Wait for the DevFlow agent before inspecting UI:

   ```bash
   maui devflow wait --json
   maui devflow agent status --json
   maui devflow ui tree --depth 3 --fields "id,type,text,automationId" --json
   ```

   Treat `agent status` as the runtime truth for reachability and app identity.
   `diagnose` is broader environment state; it can report broker/project details
   without proving the current app is reachable.

   If `wait`, `list`, or `ui tree` cannot connect after the app is running, load `references/connectivity.md` and recover the broker/agent connection before continuing.

6. Prefer AutomationId-first validation for UI flows:

   ```bash
   maui devflow ui query --automationId save-button --json
   maui devflow ui tap <element-id-from-query> --json
   ```

   If important controls do not have stable `AutomationId`s, add them before
   relying on text, coordinates, screenshots, or brittle tree positions.

7. Inspect, interact, capture evidence, then edit the app and repeat from launch.

## Reading machine-readable output

Use DevFlow MCP tools first for supported operations when available; use the
CLI as their fallback. For device prep and CLI-based DevFlow workflows, prefer
the unified `maui` CLI over legacy standalone CLIs and raw platform tools.
For programmatic CLI consumption:

- Pass `--json` to any command an agent will parse. Most `maui android`, `maui
  apple`, and `maui device` failures use a structured envelope at the **top
  level** of stdout (no `"error"` wrapper), with `snake_case` property names;
  some commands return command-specific warning/result shapes. `maui doctor
  --json` emits a `DoctorReport`, while `maui devflow` keeps data on stdout and
  errors on stderr but does not use one error shape for every command. See
  `references/troubleshooting.md`.
- Inspect `code` to branch logic. Categories: `E1xxx` tool, `E2xxx`
  platform/SDK, `E3xxx` user action, `E4xxx` network, `E5xxx` permission.
- When `remediation` is present and `remediation.type` is `autofixable`
  (lowercase), inspect `remediation.command` and obtain any required approval
  before running it and retrying. When it is `useraction`,
  follow `remediation.manual_steps`. If `remediation` is absent, surface
  `message` and stop retrying — there is no auto-fix.
- Use `--ci` for unattended setup where supported; it does not accept license
  terms or replace required arguments. Interactive-only operations are called
  out in the references.

## Critical Anti-patterns

- Do not treat an empty `maui devflow list` as proof the project is not integrated. `list` is runtime state; project files are source of truth.
- Do not use arbitrary sleeps after launch. Use `maui devflow wait` to gate on the actual agent connection.
- Do not kill an async `dotnet build -t:Run` or `dotnet run` shell while you still need the app; that often kills the app.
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
- `references/linux.md` - GTK/Linux launch, packages, and WebKitGTK notes.
- `references/batch.md` - batching multiple DevFlow UI/WebView operations.
- `references/troubleshooting.md` - build, connection, CDP, and platform-specific failure recovery.
