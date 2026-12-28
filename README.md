# .NET MAUI Labs

Experimental packages and tooling for .NET MAUI. This repository hosts pre-release projects that are in active development and may ship independently.

> ⚠️ **These packages are experimental.** APIs may change between releases. These packages are not covered by the [.NET MAUI Support Policy](https://dotnet.microsoft.com/platform/support/policy/maui) and are provided as-is.

## Products

At a glance:

| Product | What it is |
|---------|------------|
| [Cli](#cli) | `maui` global tool for environment diagnostics, device management, Apple/Android setup, app automation, and rapid prototyping. |
| [Comet](#comet) | Experimental MVU UI framework for .NET MAUI with C# fluent UI, signals, and reactive state. |
| [Go](#go) | Single-file Comet app server and companion app for rapid prototyping. |
| [DevFlow](#devflow) | Runtime app automation, inspection, debugging, and MCP tooling for .NET MAUI apps — and for plain .NET Android, iOS, Mac Catalyst and macOS apps. |
| [AI Extensions](#ai-extensions) | Source-generated `Microsoft.Extensions.AI` tool bindings for MAUI and .NET apps. |
| [Linux GTK4 Backend](#linux-gtk4-backend) | Native GTK4 backend for running MAUI apps on Linux desktops. |
| [macOS AppKit Backend](#macos-appkit-backend) | Native AppKit backend for running MAUI apps as macOS apps without Mac Catalyst. |
| [WPF Backend](#wpf-backend) | WPF-based Windows desktop backend for .NET MAUI apps. |
| [Browser Essentials](#browser-essentials) | MAUI Essentials for Blazor WebAssembly and wasm browser apps via web APIs. |
| [Essentials.AI](#essentialsai) | On-device AI APIs for chat completion, embeddings, and tool calling in MAUI apps. |
| [AppProjectReference](#appprojectreference) | MSBuild package for referencing MAUI app projects and consuming their platform artifacts. |
| [MAUI Testing](#maui-testing) | MTP-based Android, iOS, and Mac Catalyst test lifecycle and single-project template. |

### Cli

A command-line tool for .NET MAUI development environment setup, device management, and app automation.

- **Environment diagnostics** (`maui doctor`) with auto-fix capabilities
- **Android SDK and JDK management** (`maui android`) — install, update, and configure
- **Emulator management** (`maui android emulator`) — create, start, stop, and delete Android emulators
- **Apple platform management** (`maui apple`) — Xcode, simulator, and runtime management (macOS)
- **Device listing** (`maui device list`) across all connected platforms
- **DevFlow app automation** (`maui devflow`) — visual tree inspection, element interaction, screenshots, WebView/CDP automation, network monitoring, profiling, storage access, real-time log/sensor streaming, and MCP server for AI agents
- **AI-powered development bootstrap** (`maui ai init`) — install MAUI Copilot skills, DevFlow skills, Copilot agents, and MCP configuration for the current project
- **MAUI Go** (`maui go`) — create, serve, and upgrade single-file Comet Go projects for rapid prototyping
- **Version info** (`maui version`)
- **Self-update** (`maui update --self`) with daily interactive update notices
- **Global options** — `--json` for CI pipelines, `--verbose`, `--dry-run`, `--ci`

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.Cli](https://img.shields.io/nuget/v/Microsoft.Maui.Cli.svg?label=Microsoft.Maui.Cli)](https://www.nuget.org/packages/Microsoft.Maui.Cli/) | CLI global tool (`maui`) |

```bash
# Microsoft.Maui.Cli is currently released as a pre-release, so make sure to use the --prerelease flag
dotnet tool install -g Microsoft.Maui.Cli --prerelease
maui doctor
```

### Comet

Experimental MVU UI framework for .NET MAUI — C# fluent UI, signals/reactive state, single-file apps via Comet Go.

| Package | Description |
|---------|-------------|
| `Comet` | Core MVU framework |
| `Comet.SourceGenerator` | Roslyn source generators for Comet |
| `Comet.Layout.Yoga` | Yoga layout integration |

### Go

Single-file Comet apps server + companion app for rapid prototyping (alpha; sister to Comet).

| Package | Description |
|---------|-------------|
| `Microsoft.Maui.Go.Server` | Comet Go server for hosting single-file apps |

### DevFlow

A comprehensive testing, automation, and debugging toolkit for .NET MAUI apps — and for plain .NET Android, iOS, Mac Catalyst and macOS apps with no MAUI reference at all. The DevFlow CLI is integrated into the `maui` CLI as `maui devflow` — see [Cli](#cli) above.

- **In-app HTTP agent** for visual tree inspection, element interaction, and screenshots
- **[MAUI DevFlow Inspector](docs/DevFlow/inspector.md)** in a browser, VS Code, the GitHub Copilot
  desktop app, or Copilot CLI
- **Works without MAUI** — the same agent, CLI, and MCP tools drive plain .NET apps via Android views, UIKit, and AppKit backends
- **Blazor CDP bridge** for Chrome DevTools Protocol on Blazor WebViews
- **MCP server** for AI agent integration (via `maui devflow mcp`)
- **Platform drivers** for iOS, Android, Mac Catalyst, Windows, and Linux/GTK
- **Network monitoring** and **performance profiling**
- **Real-time streaming** — WebSocket channels for logs, network requests, sensor data, profiler samples, and UI events
- **Storage access** — read/write app preferences and secure storage
- **Device introspection** — battery, connectivity, geolocation, display info, and permissions

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.DevFlow.Agent](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Agent.svg?label=Microsoft.Maui.DevFlow.Agent)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Agent/) | In-app agent for MAUI automation |
| [![NuGet: Microsoft.Maui.DevFlow.Agent.Abstractions](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Agent.Abstractions.svg?label=Microsoft.Maui.DevFlow.Agent.Abstractions)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Agent.Abstractions/) | Framework-neutral agent protocol and HTTP server |
| [![NuGet: Microsoft.Maui.DevFlow.Agent.Core](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Agent.Core.svg?label=Microsoft.Maui.DevFlow.Agent.Core)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Agent.Core/) | MAUI UI backend for the agent |
| [![NuGet: Microsoft.Maui.DevFlow.Agent.Native](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Agent.Native.svg?label=Microsoft.Maui.DevFlow.Agent.Native)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Agent.Native/) | In-app agent for plain .NET Android, iOS, Mac Catalyst, and macOS apps |
| [![NuGet: Microsoft.Maui.DevFlow.Agent.Native.Essentials](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Agent.Native.Essentials.svg?label=Microsoft.Maui.DevFlow.Agent.Native.Essentials)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Agent.Native.Essentials/) | Optional device, storage, and sensor endpoints for native apps |
| [![NuGet: Microsoft.Maui.DevFlow.Agent.Gtk](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Agent.Gtk.svg?label=Microsoft.Maui.DevFlow.Agent.Gtk)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Agent.Gtk/) | GTK/Linux agent |
| [![NuGet: Microsoft.Maui.DevFlow.Blazor](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Blazor.svg?label=Microsoft.Maui.DevFlow.Blazor)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Blazor/) | Blazor WebView CDP bridge |
| [![NuGet: Microsoft.Maui.DevFlow.Blazor.Gtk](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Blazor.Gtk.svg?label=Microsoft.Maui.DevFlow.Blazor.Gtk)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Blazor.Gtk/) | WebKitGTK CDP bridge |
| [![NuGet: Microsoft.Maui.DevFlow.Client](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Client.svg?label=Microsoft.Maui.DevFlow.Client)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Client/) | Portable (`netstandard2.0`) agent protocol client |
| [![NuGet: Microsoft.Maui.DevFlow.Driver](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Driver.svg?label=Microsoft.Maui.DevFlow.Driver)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Driver/) | Platform driver library |
| [![NuGet: Microsoft.Maui.DevFlow.Logging](https://img.shields.io/nuget/v/Microsoft.Maui.DevFlow.Logging.svg?label=Microsoft.Maui.DevFlow.Logging)](https://www.nuget.org/packages/Microsoft.Maui.DevFlow.Logging/) | Buffered JSONL file logger |

### AI Extensions

AI integration packages for `Microsoft.Extensions.AI` and .NET MAUI apps.

#### AI Attributes

Source-generated AI tool discovery — annotate methods or property accessors with `[ExportAIFunction]` to create AI-callable tools. Composed or auto-generated tool contexts, DI-aware parameter binding, approval gates, AOT-friendly.

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.AI.Attributes](https://img.shields.io/nuget/v/Microsoft.Maui.AI.Attributes.svg?label=Microsoft.Maui.AI.Attributes)](https://www.nuget.org/packages/Microsoft.Maui.AI.Attributes/) | Source-generated AI tool contexts for `Microsoft.Extensions.AI` |

### Linux GTK4 Backend

A native GTK4 backend for .NET MAUI on Linux desktops, including GTK controls,
Shell/navigation, WebKitGTK Blazor Hybrid hosting, Linux Essentials services, and
AppImage/Deb/Flatpak packaging targets. The backend ships .NET 10 compatibility
and .NET 11 assets; see the [GTK contributor guide](platforms/Linux.Gtk4/README.md)
for requirements and resource-processing details.

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.Platforms.Linux.Gtk4](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.Linux.Gtk4.svg?label=Microsoft.Maui.Platforms.Linux.Gtk4)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.Linux.Gtk4/) | Core GTK4 backend |
| [![NuGet: Microsoft.Maui.Platforms.Linux.Gtk4.Essentials](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.svg?label=Microsoft.Maui.Platforms.Linux.Gtk4.Essentials)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.Linux.Gtk4.Essentials/) | Linux Essentials implementations |
| [![NuGet: Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView.svg?label=Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView/) | Blazor Hybrid via WebKitGTK |

### macOS AppKit Backend

A native macOS AppKit backend for .NET MAUI — run MAUI apps as true AppKit apps with NSWindow, NSButton, NSScrollView, native menu bar, sidebar flyout, and more. An alternative to Mac Catalyst.

- **Native AppKit controls** — NSTextField, NSButton, NSSwitch, NSSlider, NSImageView, and more
- **Navigation** — Shell, NavigationPage, TabbedPage, FlyoutPage with sidebar
- **Blazor WebView** — via WKWebView
- **MapKit** — native MapView integration
- **Essentials** — AppInfo, Battery, Clipboard, Geolocation, Preferences, SecureStorage, Sensors

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.Platforms.MacOS](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.MacOS.svg?label=Microsoft.Maui.Platforms.MacOS)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.MacOS/) | Core AppKit backend — handlers, hosting, MapKit |
| [![NuGet: Microsoft.Maui.Platforms.MacOS.Essentials](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.MacOS.Essentials.svg?label=Microsoft.Maui.Platforms.MacOS.Essentials)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.MacOS.Essentials/) | Essentials APIs for macOS, included by the core package |
| [![NuGet: Microsoft.Maui.Platforms.MacOS.BlazorWebView](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.MacOS.BlazorWebView.svg?label=Microsoft.Maui.Platforms.MacOS.BlazorWebView)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.MacOS.BlazorWebView/) | Blazor Hybrid via WKWebView |

### WPF Backend

A WPF-based alternative to the official WinUI backend for .NET MAUI. Run MAUI apps on Windows desktops using native WPF controls with 22+ fully implemented controls, Shell navigation, Blazor WebView, and 14 Essentials APIs.

- **.NET 11 and .NET 10** — public MAUI 11 backend contracts and processed resources, with an isolated .NET 10 compatibility lane
- **22+ controls** — Label, Button, Entry, Editor, Image, CheckBox, Switch, Slider, Picker, DatePicker, and more
- **Navigation** — Shell (flyout + tabs + URI routing), NavigationPage, TabbedPage, FlyoutPage, modal pages
- **Blazor WebView** — via WebView2 and AspNetCore.Components.WebView.Wpf
- **Essentials** — AppInfo, DeviceInfo, Connectivity, Preferences, SecureStorage, Clipboard, Screenshot, and more

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.Platforms.Windows.WPF](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.Windows.WPF.svg?label=Microsoft.Maui.Platforms.Windows.WPF)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.Windows.WPF/) | Core WPF backend — handlers, hosting, Blazor WebView |
| [![NuGet: Microsoft.Maui.Platforms.Windows.WPF.Essentials](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.Windows.WPF.Essentials.svg?label=Microsoft.Maui.Platforms.Windows.WPF.Essentials)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.Windows.WPF.Essentials/) | Essentials APIs for WPF |

### Browser Essentials

MAUI Essentials implementations for the browser (WebAssembly) — use supported Essentials interfaces (`IPreferences`, `IClipboard`, `IGeolocation`, and more) in Blazor WebAssembly and plain wasm browser apps, backed by web APIs via `[JSImport]` interop. No Blazor dependency in the library itself.

- **Storage** — Preferences on `localStorage`. The built-in `ISecureStorage` implementation is not supported in browsers; apps can register their own.
- **Device** — device/display/app info, connectivity, battery, vibration, haptics, wake lock
- **Sensors** — geolocation, accelerometer, gyroscope, orientation, compass
- **Sharing & launching** — Web Share API (incl. files), clipboard, `mailto:`/`tel:`/`sms:` handlers
- **Files** — file picker, app package files over `fetch`
- **Tested in the browser** — Playwright-driven test suite runs inside headless Chromium

| Package | Description |
|---------|-------------|
| `Microsoft.Maui.Platforms.Browser.Essentials` | Essentials APIs for the browser (WebAssembly) |

### Essentials.AI

On-device chat and embeddings through `Microsoft.Extensions.AI`, backed by Apple
Intelligence, Apple NaturalLanguage, Windows AI, Gemini Nano, and open models run
with LiteRT-LM on supported systems.

- **Chat:** iOS, Mac Catalyst, and macOS 26+ support text, streaming, structured
  responses, and tool calling. OS 27+ adds image input and token usage metadata.
- **Windows AI:** Windows 11 24H2+ on supported Copilot+ hardware supports text,
  streaming, and structured JSON.
- **Embeddings:** Apple NaturalLanguage generates text vectors on supported systems;
  on Android, the LiteRT-LM package runs `.litertlm` embedding models such as EmbeddingGemma.
- **Android:** Gemini Nano text/image chat, streaming, structured responses, and
  input-token usage on supported AICore devices, plus native tools on capable
  Nano V4 profiles.
  Model download is explicit and observable.
- **Android LiteRT-LM (opt-in package):** open `.litertlm` models (Qwen, Gemma,
  and others) on any arm64/x86_64 device or emulator, on the CPU or GPU, with
  streaming, structured responses, token usage, and tools/thinking on capable models.

See [Essentials.AI](src/AI/README.md) for documentation and samples.

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.Essentials.AI](https://img.shields.io/nuget/v/Microsoft.Maui.Essentials.AI.svg?label=Microsoft.Maui.Essentials.AI)](https://www.nuget.org/packages/Microsoft.Maui.Essentials.AI/) | On-device AI APIs for MAUI |
| [![NuGet: Microsoft.Maui.Essentials.AI.LiteRtLm](https://img.shields.io/nuget/v/Microsoft.Maui.Essentials.AI.LiteRtLm.svg?label=Microsoft.Maui.Essentials.AI.LiteRtLm)](https://www.nuget.org/packages/Microsoft.Maui.Essentials.AI.LiteRtLm/) | Opt-in on-device chat and embeddings with open models on Android through LiteRT-LM |

### AppProjectReference

An MSBuild package that lets test projects, packaging projects, or CI tools declare a MAUI app as a build-time dependency and consume its platform artifacts (`.apk`, `.ipa`, `.app`, `.msix`) as MSBuild items with rich metadata.

```xml
<MauiAppProjectReference Include="..\MyApp\MyApp.csproj" />
```

Built artifacts are exposed as `@(MauiAppArtifact)` items with `ArtifactType`, `ApplicationId`, `Installable`, `Launchable`, and other metadata — no manual path hunting required.

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.Build.AppProjectReference](https://img.shields.io/nuget/v/Microsoft.Maui.Build.AppProjectReference.svg?label=Microsoft.Maui.Build.AppProjectReference)](https://www.nuget.org/packages/Microsoft.Maui.Build.AppProjectReference/) | Build-time app project reference with artifact discovery |

### MAUI Testing

Framework-neutral Microsoft.Testing.Platform lifecycle support for device tests, with a `mauitest` single-project template modeled after `dotnet new maui`.

- Shared `MauiProgram.CreateMauiTestApp()` and dependency-injection builder
- Android instrumentation and native Apple status UI
- MSTest by default, with an NUnit configuration path and framework-neutral builder
- Requires .NET 11

| Package | Description |
|---------|-------------|
| [![NuGet: Microsoft.Maui.Testing](https://img.shields.io/nuget/v/Microsoft.Maui.Testing.svg?label=Microsoft.Maui.Testing)](https://www.nuget.org/packages/Microsoft.Maui.Testing/) | Runtime builder and platform lifecycle |
| [![NuGet: Microsoft.Maui.Testing.Templates](https://img.shields.io/nuget/v/Microsoft.Maui.Testing.Templates.svg?label=Microsoft.Maui.Testing.Templates)](https://www.nuget.org/packages/Microsoft.Maui.Testing.Templates/) | `dotnet new mauitest` template pack |

See [src/Testing/README.md](src/Testing/README.md) for installation, execution, and framework conversion instructions.

## Agent Skills

This repository is also a marketplace for distributable agent skills for .NET MAUI development. The recommended one-stop setup is `maui ai init`, which installs the relevant MAUI skills, bundled DevFlow skills, Copilot agent definitions, and MCP configuration for detected agent environments.

| Plugin | Description |
|--------|-------------|
| [`dotnet-maui`](plugins/dotnet-maui/) | .NET MAUI app development, including architecture, UI, accessibility, testing, and migration |
| [`dotnet-maui-tooling`](plugins/dotnet-maui-tooling/) | DevFlow automation, session review, platform bindings, and workload diagnostics |

```bash
# Preview recommended setup and exact scopes for VS Code
maui ai init --env VsCode --dry-run

# Bootstrap this project for AI-powered MAUI development
maui ai init --env VsCode --yes

# Discover skills, agents, and MCP registrations, then inspect local inventory
maui ai list
maui ai status

# Refresh existing managed assets only; never add missing recommendations
maui ai update

# Or add exactly one typed asset, without implicit companion installations
maui ai add skill maui-devflow-debug --env Claude --yes
maui ai add mcp maui-devflow --env Claude --yes
```

`--yes`/`-y` accepts prompts; `--force` separately authorizes replacement. Copilot CLI MCP registration is user-wide; other supported MCP destinations are project-scoped. See the [CLI guide](src/Cli/README.md#ai-command-scope-and-options) for targeting, provenance, and safety semantics.

See the [plugin catalog and installation guide](plugins/README.md#installation) for client-specific commands and [Contributing Skills](plugins/CONTRIBUTING.md) for how to add skills.

## Nightly Builds

Preview packages from `main` are published automatically to the dotnet10 feed:

```
https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet10/nuget/v3/index.json
```

Add this feed to your `NuGet.config`:

```xml
<packageSources>
  <add key="dotnet10" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet10/nuget/v3/index.json" />
</packageSources>
```

These are CI builds from `main` only — PR builds are not published. Use wildcard versions (e.g., `0.1.0-preview.*`) to get the latest.

## Getting Started

See [CONTRIBUTING.md](CONTRIBUTING.md) for build instructions and development setup.

For the formal DevFlow HTTP and WebSocket contract, see [`docs/DevFlow/spec`](docs/DevFlow/spec/README.md).

For live app inspection and host setup, see the
[MAUI DevFlow Inspector guide](docs/DevFlow/inspector.md).

For AI Extensions usage and samples, see [`src/AIExtensions/README.md`](src/AIExtensions/README.md),
the [`IChatClient` playground](samples/AIExtensions.Sample.ChatPlayground/README.md) for live
requests, portable recording/replay, and archived-chat search, and the
[`Garden` sample](samples/AIExtensions.Sample.Garden/README.md).

## Support

See [SUPPORT.md](.github/SUPPORT.md) for how to file issues, get help, and the support policy for this repository.
