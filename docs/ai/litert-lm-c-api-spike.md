# LiteRT-LM through the C API: spike findings

Status: spike on branch `mattleibow-litert-lm-c-api-spike`, stacked on the Kotlin-route PR #938. The prototype is in
`playground/LiteRtLmCApi/`. Measured December 5–6, 2026 with LiteRT-LM v0.20.1 (`litert_lm_c_api-1.1.0.zip`,
`CLiteRTLM.xcframework.zip`).

## Recommendation

Replace the Kotlin bridge in `Microsoft.Maui.Essentials.AI.LiteRtLm` with a small P/Invoke layer over Google's
LiteRT-LM C API. The same managed code then runs on Android, iOS, Mac Catalyst and macOS, and should also run on
Windows x64 and Linux (not tested at runtime yet). It passes every shared provider suite the Kotlin client passes, on the same device, with less code
and fewer dependencies. Build it ourselves rather than depend on LiteRtLmSharp (see [Alternatives](#alternatives)).

| | Kotlin route (PR #938) | C API route (this spike) |
|---|---|---|
| Platforms | Android | Android, iOS, Mac Catalyst, macOS (Windows x64 and Linux binaries exist, not run) |
| Shared suites, Gemma 4 E2B | 252/252 on the Pixel 10 | 289/289 on the Pixel 10 and 289/289 on macOS (same files, more tests) |
| Interop code | Kotlin bridge (~1,100 lines incl. Gradle) + binding + 11 shared JNI types | ~1,600 lines of C# (82 C functions declared, ~60 used for chat + embeddings) |
| Extra dependencies | Gson, Kotlin Reflect, Coroutines.Android, litert, litert-gpu AARs | none (one native library per platform) |
| Required tool mode | rejected | rejected (prebuilts can't enforce it; see [Tools](#tools)) |
| arm64 natives in the APK | 19.9 MB (8.8 MB gzip) | 17.6 MB (7.8 MB gzip), GPU included |

## What was built

- `LiteRtLm.CApi` (assembly `Microsoft.Maui.Essentials.AI.LiteRtLm`): `[LibraryImport("litert-lm")]` declarations,
  an engine wrapper with a native stream callback, and the two MEAI clients. No `DllImportResolver` or `dlopen` code.
- `LiteRtLm.Tests`: a plain `net11.0` xunit project that compiles the library sources and the shared device-test
  bases, and runs on macOS against `liblitert-lm.dylib`. This is the fast inner loop (about 7 minutes with Gemma 4).
- The device test project runs the same files on Android with `-p:UseLiteRtLmCApi=true`.
- `LiteRtLm.Console`, `LiteRtLm.AndroidProbe` and `LiteRtLm.AppleProbe` (Mac Catalyst + iOS) run the same benchmark
  scenarios (`Scenarios.cs`).
- The Chat Playground uses the C API client for LiteRT-LM chat and embeddings on Android, iOS and Mac Catalyst.

### Public API

The two MEAI clients, plus the existing `ChatModelStatus` types and one enum. Everything else is internal.

```csharp
public sealed class LiteRtLmChatClient : IChatClient
{
    public LiteRtLmChatClient(string modelPath, LiteRtLmBackend backend = LiteRtLmBackend.Default, int? maxContextTokens = null);
    public static Task<ChatModelStatus> GetModelStatusAsync(string modelPath, CancellationToken cancellationToken = default);
    public LiteRtLmBackend? ActiveBackend { get; }
    public Task LoadModelAsync(CancellationToken cancellationToken = default);
    // IChatClient members
}

public sealed class LiteRtLmEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public LiteRtLmEmbeddingGenerator(string modelPath, LiteRtLmBackend backend = LiteRtLmBackend.Default);
    public LiteRtLmBackend? ActiveBackend { get; }
    public Task LoadModelAsync(CancellationToken cancellationToken = default);
    // IEmbeddingGenerator members; dimensions via EmbeddingGenerationOptions.Dimensions,
    // normalization via AdditionalProperties["normalize"], model dimensions via EmbeddingGeneratorMetadata.
}

public enum LiteRtLmBackend { Default, Gpu, Cpu }
```

- `modelPath` and the backend are the minimum to run a model. `LoadModelAsync` lets apps load before the first
  message (seconds). `ActiveBackend` reports what `Default` resolved to.
- `maxContextTokens` is the context window (prompt, history and reply; it sizes the KV cache). It is not a reply
  limit: that is `ChatOptions.MaxOutputTokens`.
- `GetModelStatusAsync` reuses `ChatModelStatus` from Essentials.AI, so apps check LiteRT-LM like Gemini Nano.
- Errors are standard exceptions (`InvalidOperationException`, `NotSupportedException`, `ArgumentException`,
  `OperationCanceledException`) with the native status code in `Exception.Data["LiteRtLmStatusCode"]`.
- Removed compared with PR #938: both options classes, `ModelId` (the model ID is the file name), `ModelPath`,
  `CacheDirectory` (the app's temp folder), and the embedding `MaxInputTokens`/`Normalize` options.

`Default` keeps the model's declared default backend (the CPU for every model tested), with no fallback.
The enum's documentation recommends `Gpu` for chat on real devices; see the measurements below.

## How it works

- The C API takes and returns JSON: conversation messages, tool declarations, tool calls, and streamed chunks. The
  client maps MEAI messages to that JSON with System.Text.Json (AOT-safe) and applies the same validation rules as
  the Kotlin client.
- Each request creates a native conversation from the history, streams it, and deletes it. One turn runs at a time
  per engine.
- The native stream callback is an `[UnmanagedCallersOnly]` function. It copies each chunk into a `Channel` and
  returns. It never calls back into the engine, as the C API's threading rules require.
- Cancellation calls `litert_lm_conversation_cancel_process`. The client then waits for the terminal chunk before it
  deletes the conversation. A cancelled request leaves the engine usable.
- Errors come from `litert_lm_get_last_error_message`, which is thread-local, so the client reads it on the failing thread.
- Callers resume on their own `SynchronizationContext` without marshalling code. A test runs the client from a
  single-thread context like a UI dispatcher and checks every `await` and `await foreach` iteration.
- Token usage comes from the native benchmark info (prefill and decode counts). C API 1.1.0 has no finish reason;
  1.2.0 (unreleased) adds one on stream chunks.

### C functions used

| Capability | Functions |
|---|---|
| Streaming chat | 16: settings, engine, conversation config, conversation, `send_message_stream`, `cancel_process`, chunk text/final/error, last error |
| Sampling options | +9 (sampler params, session config) |
| Token usage | +5 (benchmark info) |
| Tool calls | +1 (`conversation_config_set_tools`); calls arrive as JSON in chunks |
| Structured output | +5 (optional args, `set_constraint`, constraint provider, enable constrained decoding) |
| Embeddings | ~17 |
| Model status and capabilities | ~10 |

## Test results

The shared provider suites (chat response, streaming, options, messages, usage, cancellation, function calling, JSON
schema, get-service and instantiation, plus all embedding suites) bind to the C API client with the same overrides as
the Kotlin client. The LiteRT-LM provider tests and both model matrices are ported. Tests that only checked JNI DTOs
are replaced by the same assertions on the JSON the client sends.

| Where | Model | Result |
|---|---|---|
| macOS (M3 Pro), CPU | Gemma 4 E2B + EmbeddingGemma | 289/289 |
| Pixel 10, Android 17, CPU (`Default`) | Gemma 4 E2B + EmbeddingGemma | 289/289 |
| macOS, CPU | Qwen3.5 0.8B + EmbeddingGemma | 276/289; the 13 failures are model quality (no tool call where one was needed, wrong content in schema answers, a raw newline inside a constrained JSON string). The Kotlin client had the same categories with this model (237/249 on the Pixel). |

Larger Qwen models from litert-community, macOS GPU, full suite:

| Model (file) | Size | Result |
|---|---|---|
| Qwen3.5 0.8B (`Qwen3.5-0.8B_mixed48_h1024`) | 487 MB | 276/289 (CPU) |
| Qwen3.5 2B (`Qwen3.5-2B_int8`) | 2.1 GB | 244/289: never calls tools, even on the CPU, and its constrained JSON starts with a stray `}`. This looks like a problem with that file, not model quality. |
| Qwen3.5 4B (`Qwen3.5-4B_mixed_int4`) | 2.75 GB | 280/289: content mistakes only (a JSON object nested in a string field, a literal `{location}` placeholder, a tool called twice) |
| Gemma 4 E2B (`gemma-4-E2B-it`) | 2.6 GB | 289/289 |

At about 2.6 GB, Gemma 4 E2B remains the best tested model; the 4B Qwen is close but no better.

Android emulator (Pixel API 37, arm64), CPU, Qwen2.5 1.5B + EmbeddingGemma: all shared suites except the long
function-calling and JSON-schema suites (the same scope as the Kotlin route's emulator baseline) passed, 166/166.
After the last result, LiteRT-LM aborted the process in `litert_lm_engine_create` with "No space left on device": the
emulator's 6 GB data partition could not hold another XNNPACK weight cache for the 1.6 GB model. LiteRT-LM aborts
instead of failing when it can't write caches; the Kotlin route documents the same behavior.

The 289 tests include the system-instruction hook from PR #970 (copied into `playground/.../SharedFrom970` until it
merges). With it, the C API client passes the trailing-system-instruction contract test that Qwen previously failed.

Model matrix on macOS, same outcomes as the Kotlin route on the Pixel:

| Model | Chat | Tool call | Schema (constrained) |
|---|---|---|---|
| FunctionGemma 270M | ok | raw call text, not parsed | ok |
| Qwen3.5 0.8B | ok | 1 call, result used | ok |
| Gemma 4 E2B | ok | 1 call, result used | ok |
| EmbeddingGemma 2 270M | GPU/CPU agreement 0.997, ranking 4/4 on both | | |

The build machine has no Windows or Linux, and no physical iPhone; those were not run.

## Platforms

| Platform | Binary (v0.20.1) | How it loads | Verified |
|---|---|---|---|
| Android arm64, x86_64 | `liblitert-lm.so`, 17.6 / 21.3 MB | `runtimes/android-*/native/` in the package; lands in the APK's `lib/<abi>/` (checked from a packed nupkg) | Pixel 10: CPU and GPU, all suites |
| iOS arm64 device, arm64 simulator | `CLiteRTLM.framework` (dynamic, 45 MB) | `NativeReference Kind="Framework"`, imported as `@rpath/CLiteRTLM.framework/CLiteRTLM` (`#if IOS`) | Simulator (iPhone 18 Pro): CPU and GPU. Device not tested. No x86_64 simulator slice. |
| Mac Catalyst arm64 | none from Google | the macOS `liblitert-lm.dylib` copied into `Contents/MonoBundle` and loaded by `[LibraryImport]`, not linked | Catalyst probe and Chat Playground: CPU and GPU. Signing and App Store validation not tested. |
| macOS arm64 | `liblitert-lm.dylib` (37 MB); universal `libCLiteRTLM_mac.dylib` (135 MB) | `runtimes/osx-arm64/native/` | Console and unit tests: CPU and GPU |
| Windows x64 | `litert-lm.dll` (54 MB) | `runtimes/win-x64/native/` | Binary inspected only. No ARM64 build. |
| Linux x64, arm64 | `liblitert-lm.so` (~72 MB) | `runtimes/linux-*/native/` | Binary inspected only |

### Performance

Qwen3.5 0.8B, temperature 0. "Long prompt" is 1,042 prompt tokens with a summary answer.

| Device | Backend | Load | Decode | Long prompt: prefill, TTFT |
|---|---|---|---|---|
| Pixel 10 | CPU | 1.9 s | 26 tok/s (15.8 long) | 76 tok/s, 13.8 s |
| Pixel 10 | GPU | 9.1 s first, 1.4 s cached | 30 tok/s (29.7 long) | 384 tok/s, 2.8 s |
| Apple M3 Pro, macOS | CPU | 0.3–2.6 s | 65 tok/s | 301 tok/s, 3.5 s |
| Apple M3 Pro, macOS | GPU | 0.3–0.5 s | 172 tok/s | 3,000 tok/s, 0.35 s |
| M3 Pro, Mac Catalyst | GPU | 0.7 s | 131 tok/s | 2,821 tok/s, 0.38 s |
| iPhone 18 Pro simulator | CPU | 2.7 s | 57 tok/s | 264 tok/s, 4.0 s |
| iPhone 18 Pro simulator | GPU | 8.0 s | 102 tok/s | 2,073 tok/s, 0.5 s |

EmbeddingGemma, 64 passages of about 100 tokens:

| Device | CPU | GPU |
|---|---|---|
| Pixel 10 | 5.2 s | 7.9 s |
| macOS | 3.5 s | 1.1 s |

The GPU decodes 2–3× faster on Apple silicon and cuts time to first token about 5× on the Pixel and 10× on the Mac for
long prompts. The earlier Pixel matrix (short prompts, 8-token answers) hid this. Embeddings remain faster on the
Pixel's CPU.

## Native dependencies and conflicts

- **GPU accelerators are statically linked.**
  - Android: the library registers a statically linked OpenCL accelerator ("Statically linked GPU accelerator
    registered"; "Loaded OpenCL library with dlopen"), so the `litert-gpu` plugin (`libLiteRtClGlAccelerator.so`)
    is not needed. Verified on the Pixel without it.
  - macOS, Catalyst and iOS: WebGPU over Metal, from Dawn compiled into the library.
  - Windows: D3D12 (DXGI) inside `litert-lm.dll`.
  - Linux: Vulkan.
  - Nothing loads `webgpu_dawn`: the Windows DLL has no delay-load table and imports only system DLLs.
- **Symbols are hidden.** The Android, Linux and macOS libraries export only the 242 `litert_lm_*` functions plus six
  linker section markers; no `LiteRt*`, `TfLite*` or Dawn symbols. An app can load this library beside its own
  `libLiteRt.so` (for example from `Xamarin.Google.AI.Edge.LiteRT`) or another Dawn. Windows exports 447 symbols
  (including `LiteRtDispatch*`), but PE imports bind by DLL name, so there is no interposition.
- **The Kotlin route was the conflict risk.** It ships `libLiteRt.so` and `libLiteRtClGlAccelerator.so` under the same
  names other LiteRT packages use in the APK's `lib/<abi>/`. The C API route ships one `liblitert-lm.so`.
- A second copy of the C API library would conflict only if it used the same file name. LiteRtLmSharp renames its copy
  `libLiteRtLm.so`, so both could load, each with its own engines and memory. Not tested.
- The library `dlopen`s optional plugins by name when present: NPU dispatch libraries and the Metal/WebGPU sampler
  plugins. We ship none of them.

## Tools

- Automatic tool calling works: tools go in as `[{"type":"function","function":{...}}]`, calls come back in stream
  chunks, and MEAI function invocation runs them. Qwen3.5 and Gemma 4 pass the whole function-calling suite.
- **Required and named tool modes can't be enforced with Google's prebuilts.** `tool_choice` (C API 1.1.0) needs
  constrained decoding. In v0.20.1 only the Gemma 3, Gemma 4 and FunctionGemma data processors build a tool-call
  constraint, and their prebuilt (FST) path rejects every choice except `"auto"`. Other models (Qwen and the generic
  processor) return no constraint and no error. Measured: Qwen3.5 and FunctionGemma made no call under `"required"`
  or a named function. LiteRtLmSharp reports the same. The client keeps rejecting these modes with
  `NotSupportedException`, as before.
- JSON-schema constraints work: llguidance, with the provider set to LlGuidance. With tools, the client decides on
  tools without the schema and constrains only the final answer, as the Kotlin client does.

## Packaging

- Natives go under `runtimes/<rid>/native/` with the name `[LibraryImport("litert-lm")]` probes for. Verified: a
  packed spike nupkg referenced from the Android probe put `liblitert-lm.so` into `lib/arm64-v8a` and `lib/x86_64`, and
  GPU chat ran from it.
- iOS needs the xcframework packaged for the .NET for iOS framework convention (a `NativeReference` with
  `Kind=Framework` in the package's build files). Mac Catalyst needs the macOS dylib copied into the bundle. Both
  are wired in the probe and the playground; a package would add the same items in `buildTransitive`.
- Package size: a single package with Android arm64 and x64, macOS arm64 and Windows x64 natives is 53 MB. Apps only
  receive their RID. Splitting into per-RID runtime packages (as LiteRtLmSharp does) keeps restores smaller; decide
  with the release plan.
- Compliance work: Apache-2.0 redistribution needs third-party notices (`licenses/` in the zip lists 221 components),
  Component Governance registration, `3PartySHA2` signing entries for the native binaries, and OSS review. Not done.

## ABI stability and updates

- The headers promise semantic versioning: the major version changes only for ABI breaks. The client checks
  `litert_lm_get_api_version` on first use and refuses another major version or an older minor version.
- The promise isn't watertight: `main` removed three exported `model_sync` setters under a minor bump (1.2.0). We
  don't use them, but each update should diff the exports against our declarations, which is a small script.
- Release cadence is fast (v0.18 to v0.20.1 in about two months; v0.18 to v0.19 changed every function to return a
  status code). Upgrades are a version bump plus a test run on macOS and the Pixel.

## Alternatives

**LiteRtLmSharp** (Apache-2.0, one maintainer). It is a large, capable binding:
- About 35,000 lines; binds 166 of the C API's functions; includes sessions, model sync and Semantic Kernel.
- Includes an MEAI client and an embedding generator.

Not chosen, because:
- Its published version (1.3.0) binds LiteRT-LM v0.18.0, before C API 1.0, so it can't load current binaries. The
  v0.20.0 port is unpublished.
- It targets only `net10.0` and has no iOS package yet.
- Its API surface is far larger than ours, and adopting it would make its types part of our public API.

It is still a useful reference for C API quirks; its notes on `tool_choice` matched what we measured.

**Keep the Kotlin route.** Android only, and it brings the dependency and native-name conflicts described above.

## Migration plan

1. Move `playground/LiteRtLmCApi/LiteRtLm.CApi` into `src/AI/Microsoft.Maui.Essentials.AI.LiteRtLm/`.
   - Mark the public types experimental (MAUIAI0001).
   - Add PublicAPI files.
   - Package natives per platform: `runtimes/<rid>/native`, the iOS framework, and the Catalyst copy.
   - TFMs: `net10.0`/`net11.0` plus Android, iOS and Mac Catalyst.
2. Delete the Kotlin route:
   - `src/AI/AndroidNative/LiteRtLm/` (Gradle project, bridge, JVM tests).
   - The LiteRT-LM binding transforms and the bridge-AAR staging targets.
   - The exact-version dependency trick.
   - `GoogleGson`, `Xamarin.Kotlin.Reflect` and `Xamarin.KotlinX.Coroutines.Android`.
   - `exportLiteRtLmRuntime` and the `litertlm` native-artifacts path in the official pipeline.
3. Revert the shared bridge types in Essentials.AI to internal (`SharedBridgeTypes.cs`). `AndroidChatClient` stays for
   Gemini Nano only. The LiteRT-LM client shares its validation rules by convention and through the shared test suites,
   not a base class: its request mapping produces JSON, not JNI DTOs.
4. Replace `Tests/Android/LiteRtLm*.cs` with the platform-neutral files from `LiteRtLm.Tests`.
   - Run them from the device test project on Android, iOS and Catalyst.
   - Add the macOS unit-test project to CI on the macOS runner (the dylib is arm64; Intel runners would need the universal dylib).
5. Update `docs/ai/litert-lm-android.md` into a cross-platform guide, with the backend measurements above.
6. Before shipping:
   - Run on a physical iPhone and on Windows x64.
   - Check App Store validation of the Catalyst bundle.
   - Complete compliance (notices, Component Governance, signing).

## Open questions

- Mac Catalyst: will App Store or notarization validation accept a macOS-platform dylib inside a Catalyst bundle? It
  loads and runs, but Google ships no Catalyst slice, so building one from source is the fallback.
- Windows ARM64 has no prebuilt.
- NPU backends need SoC-specific model files and dispatch libraries. Out of scope.
- Should `Default` stay the model's declared backend? The data favors the GPU for chat on every device tested, but the
  decision so far is to keep the model's choice and document the GPU recommendation.
