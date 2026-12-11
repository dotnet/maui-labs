# Essentials.AI contributor guide

Build, test, and contribute to `Microsoft.Maui.Essentials.AI`, which provides
on-device chat and embeddings through `Microsoft.Extensions.AI`.

> **Experimental:** packages ship as previews; APIs may change.

## Documentation

| Document | Purpose |
|----------|---------|
| [Package README](Microsoft.Maui.Essentials.AI/README.md) | Consumer installation, setup, examples, and capability tables |
| [Chat provider implementation guide](../../docs/ai/local-chat-provider.md) | Shared provider rules and reviewed platform implementation targets |
| [Apple Foundation Models](../../docs/ai/apple-foundation-models.md) | Apple toolchain, availability, images, native bridge, tool approval, and validation |
| [Windows AI language models](../../docs/ai/windows-ai-language-models.md) | Windows packaging, dependencies, model setup, and validation |
| [Gemini Nano Android](../../docs/ai/gemini-nano-android.md) | Android binding, AICore readiness, download, and validation |
| [Gemini Nano structured output](../../docs/ai/gemini-nano-structured-output.md) | MEAI schemas, native constraints, streaming, tools, and thinking |
| [LiteRT-LM Android](../../docs/ai/litert-lm-android.md) | LiteRT-LM binding, model files, GPU/CPU backends, embeddings, tested models, and validation |
| [Chat Playground](../../samples/AIExtensions.Sample.ChatPlayground/README.md) | Interactive provider comparison and diagnostics |

Apple chat is supported on iOS, Mac Catalyst, and macOS 26+ with Apple Intelligence
enabled. NaturalLanguage embeddings require iOS 13+, Mac Catalyst 13.1+, or
macOS 10.15+. Windows AI chat is supported on eligible Windows 11 24H2+
Copilot+ systems. Gemini Nano chat requires API 26+ and supported AICore
hardware. LiteRT-LM chat, in the opt-in `Microsoft.Maui.Essentials.AI.LiteRtLm`
package, requires API 26+ on arm64 or x86_64 and an app-supplied `.litertlm`
model file; the same package runs `.litertlm` embedding models.

| Package | Purpose |
|---------|---------|
| `Microsoft.Maui.Essentials.AI` | Apple, Windows, and Android on-device chat, plus Apple text embeddings |
| `Microsoft.Maui.Essentials.AI.LiteRtLm` | Opt-in Android chat and embeddings with open models through LiteRT-LM ([NuGet README](Microsoft.Maui.Essentials.AI.LiteRtLm/README.md)) |

For installation and a quick start, see the [package README](Microsoft.Maui.Essentials.AI/README.md).

## Prerequisites

- The .NET SDK pinned in the repository `global.json`.
- Matching MAUI workloads.
- macOS with exactly Xcode 27.2 for the Apple native bridge and OS 27 APIs
  (the GA Apple pack rejects Xcode 27.3).
- Windows build and packaging tools for the Windows target and MSIX app heads.
- Java 17+ and the Android SDK for Android builds.

## Build

### Apple

```bash
dotnet build src/AI/Microsoft.Maui.Essentials.AI/Microsoft.Maui.Essentials.AI.csproj \
  -f net11.0-maccatalyst27.2 -p:UseNet11AppleTargets=true
```

Use `net11.0-ios27.2` or `net11.0-macos27.2` for those platforms.
The pinned GA workload set provides OS 27.2 reference packs for .NET 11.
`UseNet11AppleTargets` selects those Apple targets instead of the default Apple
targets; it does not install or select Xcode. Install the matching workloads with
`dotnet workload install maui macos --from-rollback-file eng/workloads/dotnet11-ga.json`.

### Android

```bash
dotnet build src/AI/Microsoft.Maui.Essentials.AI/Microsoft.Maui.Essentials.AI.csproj \
  -f net11.0-android
```

See the [Gemini Nano Android guide](../../docs/ai/gemini-nano-android.md) for
the native bridge, model readiness, and validation details.

Source builds serialize this library's target frameworks: AGP 8.12.0 creates
`GRADLE_USER_HOME/android/FakeDependency.jar` without cross-process locking, so
concurrent .NET 10/.NET 11 Android builds can read an unfinished jar on a cold
Gradle home. Native outputs are already isolated per target framework; changing
those output paths does not isolate this shared jar. Builds using
`EssentialsAIAndroidNativeArtifactsPath` retain parallel target-framework builds.
Separate, concurrent build invocations should use separate `GRADLE_USER_HOME`
directories.

The official pipeline's Android dependency step queries the SDK path resolved by
`InstallAndroidDependencies` and exports it as `ANDROID_HOME` and
`ANDROID_SDK_ROOT` for subsequent steps. This lets the standalone Kotlin bridge
build use the same SDK as .NET, even when the agent does not predefine those
environment variables. The step checks for the bridge's Android 36 platform
before running Gradle.
On Windows, it also queries `JavaSdkDirectory`, verifies the resolved
`bin/java.exe` can run, and exports `JAVA_HOME`. Standalone Gradle therefore
does not depend on Java being present on the agent's `PATH`.

### Windows

```powershell
dotnet build src\AI\Microsoft.Maui.Essentials.AI\Microsoft.Maui.Essentials.AI.csproj `
  -f net11.0-windows10.0.19041.0
```

Build and package Windows app heads on Windows. See the Windows platform guide
for MSIX, capability, runtime, and physical-device validation requirements.

### Full product

The library always targets `net10.0`/`net11.0` and Android. Apple targets are added on
non-Linux hosts, using either the default reference packs or the OS 27.2 packs
(net11 only) when `UseNet11AppleTargets=true`. Windows is appended only on Windows hosts.
The Chat Playground and device tests use the same platform conditions, without
the portable `net11.0` target or native macOS app target.

```bash
dotnet build src/AI/EssentialsAI.slnf
```

For normal Apple 26.x reference packs with Xcode 27.2, the native CI job passes
`ValidateXcodeVersion=false` to bypass the older packs' Xcode version check.
The job selects Xcode 27.2 explicitly for the .NET 11 targets.

Official Windows packing consumes Apple native artifacts built by the macOS
job. `CI=true` or `TF_BUILD=true` selects the prebuilt path but does not create
or download those artifacts by itself. See
[ci-essentialsai.yml](../../.github/workflows/ci-essentialsai.yml) and the
[official pipeline](../../eng/pipelines/devflow-official.yml) for the artifact flow.

## Test

### Portable

```bash
dotnet test tests/AI/Microsoft.Maui.Essentials.AI.UnitTests/Microsoft.Maui.Essentials.AI.UnitTests.csproj \
  -p:TargetFrameworks=net11.0 -p:IsTestProject=true
```

The overrides keep the build portable and enable Arcade's test infrastructure
for this existing test project without building the Apple targets. Device tests
use DeviceRunners with `dotnet test` and live in
`tests/AI/Microsoft.Maui.Essentials.AI.DeviceTests`. They require an appropriate
platform device/runtime and model availability; portable tests do not run a model.

### Apple native

```bash
swift test --package-path src/AI/AppleNative
```

### Android native

Android source builds require Java 17+ and the Android SDK. The Gradle bridge
tests run as part of the Android library build. See the
[Gemini Nano Android guide](../../docs/ai/gemini-nano-android.md) for commands
and binding details. The LiteRT-LM bridge compiles against the Essentials.AI
bridge AAR, so build that first when running Gradle directly; see the
[LiteRT-LM guide](../../docs/ai/litert-lm-android.md#build-and-package).

Run live Foundation Models tests on supported hardware:

```bash
ESSENTIALSAI_LIVE_TESTS=1 swift test --package-path src/AI/AppleNative
```

### Device tests

DeviceRunners-based tests live in
`tests/AI/Microsoft.Maui.Essentials.AI.DeviceTests`.
Use the appropriate Apple, Android, or Windows target. Model-dependent cases
are tagged `RequiresModel=true`; exclude them with:

```bash
dotnet test tests/AI/Microsoft.Maui.Essentials.AI.DeviceTests/Microsoft.Maui.Essentials.AI.DeviceTests.csproj \
  -f net11.0-maccatalyst27.2 -c Release -p:UseNet11AppleTargets=true \
  --filter "RequiresModel!=true" --logger trx
```

For live OpenAI baseline tests, configure the device-test user secrets:

- `AI:ApiKey`
- `AI:Endpoint`
- `AI:DeploymentName`
- `AI:EmbeddingDeploymentName`

`EnableOpenAIClient=true` and `EnableOpenAITests=true` both compile the OpenAI
fixtures. Use a Debug test run so the user-secrets file is embedded. The
unfiltered command runs the complete Apple and live OpenAI device assembly and
makes real requests against the configured deployments:

```bash
dotnet test tests/AI/Microsoft.Maui.Essentials.AI.DeviceTests/Microsoft.Maui.Essentials.AI.DeviceTests.csproj \
  -f net11.0-maccatalyst27.2 -c Debug -p:UseNet11AppleTargets=true \
  -p:EnableOpenAITests=true --logger trx
```

Use filters only for diagnosis, never as the final validation result.

For example, isolate the OpenAI chat baseline while diagnosing a failure:

```bash
dotnet test tests/AI/Microsoft.Maui.Essentials.AI.DeviceTests/Microsoft.Maui.Essentials.AI.DeviceTests.csproj \
  -f net11.0-maccatalyst27.2 -c Debug -p:UseNet11AppleTargets=true \
  -p:EnableOpenAIClient=true --filter "FullyQualifiedName~OpenAIChatClient" --logger trx
```

## Architecture

- `Microsoft.Maui.Essentials.AI/Platform/MaciOS/` — managed Apple chat and
  embedding clients.
- `AppleNative/EssentialsAI/` — Swift Foundation Models bridge.
- `AppleNative/ApiDefinitions.cs` and `AppleBindings.targets` — bindings and
  native artifact packaging.
- `AndroidNative/EssentialsAI/` — Kotlin Gemini Nano bridge, the shared JNI types, and native tests.
- `AndroidNative/LiteRtLm/` — Kotlin LiteRT-LM bridge, compiled against the shared JNI types, and native tests.
- `Microsoft.Maui.Essentials.AI.LiteRtLm/` — the opt-in LiteRT-LM package.
- `Microsoft.Maui.Essentials.AI/Platform/Android/` — managed Android chat client
  and ML Kit callback adapters.
- `AppleNative/EssentialsAI/PlainTextDeltas.swift` and
  `StructuredJsonDeltas.swift` — native append-only streaming conversion.
- `Microsoft.Maui.Essentials.AI/Platform/Windows/` — Windows chat, explicit
  readiness, WinRT streaming, and request ownership.
- `Microsoft.Maui.Essentials.AI/Platform/StreamingResponseHandler.cs` —
  managed streaming update transport.
- `tests/AI/Microsoft.Maui.Essentials.AI.DeviceTests/Tests/` — shared
  OpenAI-baseline suites and provider-specific overrides.

Keep provider-neutral behavior in the shared test bases. Put native SDK,
marshalling, OS-version, availability, and provider-policy checks in the
provider-specific suites.
