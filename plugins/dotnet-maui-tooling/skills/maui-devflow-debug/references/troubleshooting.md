# Troubleshooting

## Table of Contents
- [Reading machine-readable output and errors](#reading-machine-readable-output-and-errors)
- [Connection Refused](#connection-refused--cannot-connect)
- [Android UI Thread Exceptions](#android-ui-thread-exceptions)
- [Build Failures](#build-failures)
- [CDP Not Connecting](#cdp-not-connecting-blazor-hybrid)
- [Mac Catalyst Permission Dialogs](#mac-catalyst-repeated-permission-dialogs-on-rebuild)

## Reading machine-readable output and errors

Pass `--json` to commands an agent will parse, and `--ci` for unattended setup
where supported. Interactive license review is an exception: see
[Android license guidance](android.md#license-prompts-and-unattended-setup).

The full `--json` error envelope contract (schema, code categories, worked examples, PowerShell and Bash consumers) is documented in
[`src/Cli/README.md` — Error envelope](https://github.com/dotnet/maui-labs/blob/main/src/Cli/README.md#error-envelope).

> **Which commands this applies to.** Most non-DevFlow command failures
> (`maui android`, `maui apple`, `maui device`, …) use the flat stdout envelope
> below. Some commands also have command-specific warning or result shapes, so
> parse the documented output for the exact command rather than assuming every
> nonzero operation includes `code`. Two major surfaces differ:
>
> - `maui doctor --json` emits a `DoctorReport` (top-level `status` plus
>   `checks[].fix`).
> - `maui devflow` keeps data on stdout and errors on stderr, but its error
>   format varies by command. Most action commands use the structured
>   `{ "error", "type", "retryable", "suggestions" }` shape; `wait` currently
>   writes plain-text broker/timeout errors, while `diagnose --json` reports
>   unavailable brokers and agents in its stdout health report.
>
> See [connectivity.md](connectivity.md) for DevFlow-specific recovery.

### Error envelope

When a command using the standard error formatter fails with `--json`, it writes a structured error object
at the **top level** of stdout (there is no enclosing `"error"` wrapper).
Property names are `snake_case`:

```json
{
  "code": "E2106",
  "category": "platform",
  "severity": "error",
  "message": "Android emulator not installed",
  "remediation": {
    "type": "autofixable",
    "command": "maui android sdk install emulator"
  },
  "context": { "sdk_path": "/Users/me/Library/Android/sdk" },
  "native_error": "..."
}
```

Optional fields (`remediation`, `context`, `native_error`, `docs_url`,
`correlation_id`) are **omitted entirely** when null — agents must null-check
before dereferencing.

### Code categories

| Prefix | Category | Examples |
|--------|----------|----------|
| `E1xxx` | Tool error (likely an internal bug) | `E1001` InternalError, `E1004` InvalidArgument, `E1006` DeviceNotFound, `E1007` PlatformNotSupported |
| `E2xxx` | Platform / SDK | `E2001` JdkNotFound, `E2101` AndroidSdkNotFound, `E2106` AndroidEmulatorNotFound, `E2110` AndroidAdbNotFound, `E2201` AppleXcodeNotFound, `E2204` AppleSimulatorNotFound, `E2402` MauiWorkloadMissing. `E2103` currently appears as a `maui doctor --json` fix `issue_id` for unaccepted Android licenses. |
| `E3xxx` | User action required | (e.g., choose a target when multiple match) |
| `E4xxx` | Network | (download / fetch failures) |
| `E5xxx` | Permission | (sandbox / elevation issues) |

### Remediation

When present, `remediation.type` is a **lowercase** string, one of:

- `autofixable` — inspect `remediation.command`, obtain any required approval,
  then run it and retry the original command.
- `useraction` — present `remediation.manual_steps` to the user.
- `terminal` — cannot be fixed (e.g., unsupported OS); abort.
- `unknown` — fall back to displaying `message`.

If `remediation` is missing from the envelope, the failure has no auto-fix
hint — surface `message` (and `native_error` if present) and stop retrying.

### Worked example

`maui android emulator start <name>` will throw `E2106` *with* an
`autofixable` remediation when the Android emulator binary is not installed:

```bash
maui android emulator start Pixel8 --json
# → { "code": "E2106",
#     "category": "platform",
#     "message": "Android emulator not installed",
#     "remediation": { "type": "autofixable",
#                      "command": "maui android sdk install emulator" } }

# Auto-fix path:
maui android sdk install emulator --json
maui android emulator start Pixel8 --json   # retry original
```

Other E2106 throw sites (e.g., "no AVD with that name") emit the same code
**without** a `remediation` block — that's the case where the agent should
stop and surface the message instead of looping.

## Connection Refused / Cannot Connect

If `maui devflow ui status` fails with connection refused:

1. **App not running?** Verify the app launched: check the build output for errors.
2. **Run the diagnostic first:** `maui devflow diagnose` separates broker
   startup, project integration, no running app, and target-device networking.
3. **Check the broker:** Run `maui devflow list` to see if the agent registered. If the list
   is empty, the app may not have connected to the broker yet (wait a few seconds and retry).
4. **Wrong port?** If using `.mauidevflow`, ensure the port matches between build and CLI.
   Run CLI from the project directory so it auto-detects the config file.
5. **Port already in use?** Another process may hold the port. Check with:
   ```bash
   maui port check <port> --json
   ```
   With the broker, this is less common since ports are auto-assigned.
6. **Android?** `maui devflow wait --wait-platform android --json`
   sets up the broker reverse (tcp:19223) and agent forward automatically; re-run
   `list` after each deploy to repair the agent forward. If broker/list is empty,
   the direct `.mauidevflow` port is the one forward the CLI does *not* auto-set —
   do it manually and check direct status:
   ```bash
   maui device list --platform android --json
   maui android port forward 9223 --device <serial> --json
   maui devflow agent status --agent-host localhost --agent-port 9223 --json
   ```
   Substitute the actual `.mauidevflow` port if it is not 9223.
7. **Mac Catalyst?** Check entitlements include `network.server` (see setup.md step 5).
8. **macOS (AppKit)?** Ensure the app uses `UseMauiAppMacOS()` and the app window appeared.
   See [references/macos.md](macos.md) for troubleshooting.
9. **Linux/GTK?** No special network setup needed — runs directly on localhost. Check if the app started successfully.
10. **Broker issues?** Check `maui devflow broker status --json`. If a restart is
    needed, run `maui devflow broker stop --json`, then explicitly run
    `maui devflow broker start --json`. Use
    `maui devflow wait --project <csproj-path> --json` to wait for the intended
    app to re-register before retrying the original agent command. Agent/UI
    commands do not start a stopped broker.

## Android UI Thread Exceptions

If `maui devflow ui tap`, `fill`, `focus`, or other UI actions fail on Android
with `CalledFromWrongThreadException`, treat it as likely DevFlow agent action
dispatch trouble rather than an app logic bug, especially when manual input or
ADB taps work.

Capture evidence before changing app code:

```bash
maui devflow agent status --agent-host localhost --agent-port <port> --json
maui devflow ui query --automationId <control-id> --agent-host localhost --agent-port <port> --json
adb logcat -d -t 300 | grep -i "CalledFromWrongThreadException\\|DevFlow\\|DOTNET"
```

Report the DevFlow command, target platform, agent version from `agent status`,
the queried element id/AutomationId, and the logcat exception. Do not work
around this with coordinate-only automation unless you only need a temporary
validation fallback.

## Build Failures

**Missing workloads:**
```
error NETSDK1147: To build this project, the following workloads must be installed: maui-ios
```
Fix: `dotnet workload install maui` (installs all MAUI workloads).
Error code via `maui` JSON: `E2402` MauiWorkloadMissing (often `autofixable`).

**SDK version mismatch:**
```
error : The current .NET SDK does not support targeting .NET 11.0
```
Fix: Install the required .NET SDK version, or check `global.json` for version pins.

**Android SDK not found:**
```
error XA0000: Could not find Android SDK
```
Fix: Bootstrap a missing SDK with `maui android install`, or set `$ANDROID_HOME`
to an existing SDK. For an installed SDK missing a platform package, use
`maui android sdk install "platforms;android-35" --json` with the API required
by the project.
Error code via `maui` JSON: `E2101` AndroidSdkNotFound.

**iOS provisioning / signing errors:**
Fix: For simulators, ensure no signing is configured (default). For devices, set up provisioning
profiles via your Apple Developer account.

**General build failure recovery:**
1. `dotnet clean` then retry the build
2. Delete `bin/` and `obj/` directories: `rm -rf bin obj` then rebuild
3. Check the full build output (not just the last error) — earlier warnings often reveal the root cause

## CDP Not Connecting (Blazor Hybrid)

If `maui devflow webview status` fails but `ui status` works:

1. **Chobitsu not loading?** Check logs for `[BlazorDevFlow]` messages. If auto-injection failed, add `<script src="chobitsu.js"></script>` manually to `wwwroot/index.html`
2. **Blazor not initialized?** Navigate to a Blazor page first, then retry
3. Check app logs: `maui devflow logs --limit 20` — look for `[BlazorDevFlow]` errors

## Mac Catalyst: Repeated Permission Dialogs on Rebuild

If macOS prompts "App would like to access your Documents folder" on every rebuild:

**Cause:** TCC permissions are tied to the app's code signature. Ad-hoc Debug builds produce a
different signature each rebuild → macOS forgets the grant and re-prompts. This happens even
with App Sandbox disabled.

**Fix:** Don't access TCC-protected directories (`~/Documents`, `~/Downloads`, `~/Desktop`,
or dotfiles like `~/.myapp/` in the home root) programmatically. Instead use:
- `Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)` → `~/Library/Application Support/` (not TCC-protected)
- `NSOpenPanel`/`NSSavePanel` for user-initiated file access (grants automatic TCC exemption)

If you can't avoid TCC paths, sign Debug builds with a stable Apple Development certificate
so the code signature stays consistent across rebuilds.

## macOS (AppKit) Issues

For detailed macOS (AppKit) troubleshooting, see [references/macos.md](macos.md#troubleshooting).

Common issues:
- **No window appears** → Check the startup log and [AppKit setup](macos.md)
- **SIGKILL on launch** → Don't re-sign manually; clean rebuild instead
- **Blazor stuck on "Loading..."** → Use `MacOSBlazorWebView`, not standard `BlazorWebView`
- **No sidebar content** → Add `MacOSShell.SetUseNativeSidebar(shell, true)` + `FlyoutBehavior.Locked`
