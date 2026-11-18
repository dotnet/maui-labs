# Connectivity Recovery

Use this when a project already has DevFlow package references and `builder.AddMauiDevFlowAgent()` registered, but the `maui` CLI cannot reach a running app.

## Quick workflow

1. Run the built-in diagnostic:

   ```bash
   maui devflow diagnose --json
   ```

   Use the result to separate broker startup, missing project integration, no running app, and target-device networking issues.

2. Verify integration before chasing ports:

   ```bash
   grep -R --include="*.csproj" "Microsoft.Maui.DevFlow.Agent" .
   grep -R "AddMauiDevFlowAgent" .
   ```

   If package references or `AddMauiDevFlowAgent()` are missing, stop and switch to `maui-devflow-onboard`.

3. Check broker health:

   ```bash
   maui devflow broker status --json
   maui devflow broker start --json
   ```

4. List and wait for agents:

   ```bash
   maui devflow list --json
   maui devflow wait --json
   maui devflow agent status --json
   maui devflow ui tree --depth 1 --json
   ```

   A successful `agent status` proves the CLI can reach the running app and
   should show the expected app name/platform. A successful `ui tree` means
   connectivity is fixed for UI automation; continue the main debug loop.

## Platform notes

### Android emulator

Android emulators run in a separate network namespace, so broker registration
and CLI-to-agent traffic need opposite forwarding directions. `maui devflow
wait` establishes the broker `reverse` before polling and the agent `forward`
once the agent registers; `list` repairs mappings for registered agents.
`wait`, `list`, and `diagnose` honor `--device <serial>`. Agent/UI status
commands also attempt forwarding repair for broker-registered agents, but do
not pass that selector to the repair path. With multiple devices, repair
explicitly with `maui android port` and target the intended `--agent-port`.
`--device` selects ADB forwarding, not the agent returned by `wait`; use
`--project <csproj-path>` to constrain that wait when multiple projects run.

```bash
maui devflow wait --wait-platform android --json  # broker reverse + agent forward
maui devflow list --json                          # repairs forward + lists agent ports
maui device list --platform android --json
maui devflow diagnose --json                      # reports mapping status
```

Inspect or manually repair mappings with `maui android port`. Use the serial
from `maui device list --platform android --json` and the agent port from
`maui devflow list --json`:

```bash
maui android port list --device <serial> --json
maui android port reverse 19223 --device <serial> --json   # app -> host broker
maui android port forward <port> --device <serial> --json  # host CLI -> app agent
```

When multiple Android devices/emulators are connected, use the same serial selection the CLI supports:

```bash
maui devflow diagnose --device <serial> --json
maui devflow list --device <serial> --json
```

One phone connected over both USB and wireless debugging appears twice in
`adb devices` (its serial and an `adb-<serial>-…._adb-tls-connect._tcp` or
`ip:port` entry). The CLI treats those entries as one device and prefers the USB
transport, so no `--device` is needed. You can still pass `--device` or
`ANDROID_SERIAL` with either transport id or the phone's serial to choose one.

If no broker is available and the app uses a direct `.mauidevflow` port, forward that port instead — this direct-port forward is the one mapping the CLI does **not** set up automatically (it only auto-forwards broker-registered agents):

```bash
maui device list --platform android --json
maui android port forward 9223 --device <serial> --json
maui devflow agent status --agent-host localhost --agent-port 9223 --json
```

Use this direct status check before declaring Android connectivity broken. It is
common for broker registration to be empty while a direct, forwarded v1 agent
connection works. In that case continue with explicit `--agent-host localhost`
and `--agent-port <port>` until broker registration is restored.

### iOS simulator

No forwarding is normally needed because simulators share host networking:

```bash
maui apple simulator list --json
```

### Mac Catalyst and macOS

Mac Catalyst needs Debug entitlements that allow the agent and CDP servers to bind ports:

```xml
<key>com.apple.security.network.server</key>
<true/>
```

macOS AppKit and Mac Catalyst otherwise use direct localhost access. Check for explicit port conflicts only after confirming broker discovery:

```bash
maui port check 9223 --json
```

### Windows and Linux/GTK

These use direct localhost access. On Linux, verify the app process started:

```bash
pgrep -f "YourApp"
```

## Reading errors from the CLI

`maui` commands accept `--json` to emit structured output that an AI agent can
parse. Most non-DevFlow failures use error fields at the **top level** of
stdout (no `"error"` wrapper) with `snake_case` property names:

```json
{
  "code": "E2106",
  "category": "platform",
  "severity": "error",
  "message": "Android emulator not installed",
  "remediation": {
    "type": "autofixable",
    "command": "maui android sdk install emulator"
  }
}
```

Note: the same `E2106` code is also thrown for "no AVD with that name" — that
throw site emits the code **without** a `remediation` block. Always treat
`remediation` as optional and fall back to surfacing `message`.

Common code prefixes (see [troubleshooting.md](troubleshooting.md#reading-machine-readable-output-and-errors) for the full taxonomy):

| Prefix | Meaning |
|--------|---------|
| `E1xxx` | Tool error (likely a bug) |
| `E2xxx` | Platform / SDK (Android, Apple, .NET) |
| `E3xxx` | User action required |
| `E4xxx` | Network |
| `E5xxx` | Permission |

Branch on `code`. When `remediation.type` is `autofixable` (lowercase), inspect
`remediation.command`, obtain any required approval, then run it and retry.
For `useraction`, present
`remediation.manual_steps`. If `remediation` is absent, surface `message`
and stop retrying.

> **Output exceptions.** Some non-DevFlow commands return command-specific
> warning/result objects instead of the flat error envelope. `maui devflow`
> keeps data on stdout and errors on stderr, but its error format varies:
> action commands generally emit `{ "error", "type", "retryable",
> "suggestions" }`, `wait` writes plain-text broker/timeout errors, and
> `diagnose --json` reports broker/agent availability in its stdout report.

## Extension tools registered by the app

Apps can register custom DevFlow extension tools that the CLI surfaces dynamically.
When a tool the agent expects is missing or behaving unexpectedly, list and
inspect what the running app actually advertises:

```bash
maui devflow extensions list --json
maui devflow extensions describe <namespace> --json
maui devflow extensions call <namespace> <tool> '{"key":"value"}' --json
```

For `call`, replace the example JSON with arguments matching the discovered
schema, or omit the positional JSON argument for a tool with no parameters.

Use this before assuming a custom DevFlow Action is unimplemented — it may simply
not be registered with the connected agent.

## Common symptoms

| Symptom | Fix |
|---------|-----|
| `maui devflow list` shows no agents | Verify app is running in Debug, package references exist, and `AddMauiDevFlowAgent()` executes |
| Android agent never registers | Run `maui devflow wait --wait-platform android --device <serial> --json`; if needed, repair with `maui android port reverse 19223 --device <serial> --json` |
| Android connection refused after registration | Run `maui devflow list --device <serial> --json`; if needed, use `maui android port forward <port> --device <serial> --json` with the listed agent port |
| Android broker list is empty but app is running | Forward the direct `.mauidevflow` port and run `maui devflow agent status --agent-host localhost --agent-port <port>` |
| Broker unavailable | `maui devflow broker start`; retry the command |
| Port already in use | Identify the owner with `maui port check <port> --json` before killing a PID |
| Multiple agents connected | Ask which app/device/agent port to target; use `--agent-port` |

## Stop signals

- Stop and switch to `maui-devflow-onboard` if package references or `AddMauiDevFlowAgent()` are missing.
- Stop connectivity recovery once `maui devflow wait` succeeds and `maui devflow ui tree --depth 1` returns a tree.
- Stop and ask which target to use if multiple connected agents or devices match the app.
- Stop after confirming a generic build/deploy failure; the app must launch before broker connectivity can work.

## Anti-patterns

- Do not treat an empty `maui devflow list` as proof the project is not integrated. It only means no runtime agent is connected.
- Do not treat an empty broker/list result as final on Android until direct forwarded `agent status` has also failed.
- Do not reverse the agent HTTP port when the host CLI must connect into the emulator. Use `maui android port forward <port> --device <serial> --json` for that direction.
- Do not kill random processes by name. Identify the owning PID first.
