# LiteRT-LM Android implementation

`LiteRtLmChatClient` adapts `Microsoft.Extensions.AI.IChatClient` to Google's
[LiteRT-LM](https://github.com/google-ai-edge/LiteRT-LM) on-device LLM runtime.
It runs an open `.litertlm` model file (Qwen, Gemma, SmolLM, and others) that the
app supplies, on the backend the model declares as its default (the CPU for every
model tested) or on the GPU or CPU the app selects. `LiteRtLmEmbeddingGenerator` adapts `IEmbeddingGenerator<string, Embedding<float>>`
to LiteRT-LM's embedding engine the same way; see [Embeddings](#embeddings).

It ships in the opt-in `Microsoft.Maui.Essentials.AI.LiteRtLm` package, because
LiteRT adds about 20 MB of native libraries per ABI that Gemini Nano apps don't
need. The managed adapter is in `src/AI/Microsoft.Maui.Essentials.AI.LiteRtLm/`;
the Kotlin bridge is in `src/AI/AndroidNative/LiteRtLm/`. For installation and a
quick start, see the
[package README](../../src/AI/Microsoft.Maui.Essentials.AI.LiteRtLm/README.md).
Shared provider behavior is defined by the
[chat provider contract](local-chat-provider.md).

Unlike Gemini Nano, LiteRT-LM needs no AICore, Play services, or particular
hardware: it runs on any arm64-v8a or x86_64 device, including emulators.

## Model files

The library never downloads. The app chooses a model, downloads or bundles the
file, and passes its absolute path:

```csharp
var modelPath = Path.Combine(FileSystem.AppDataDirectory, "models", "Qwen3.5-0.8B_mixed48_h1024.litertlm");
builder.Services.AddSingleton<IChatClient>(new LiteRtLmChatClient(modelPath));
```

`GetModelStatusAsync(modelPath)` reads the file's metadata without loading its
weights:

| File state | Availability | Capabilities |
|---|---|---|
| Missing | `NotReady` (download or copy it) | `null` |
| Not a LiteRT-LM language model | `Unavailable` | `null` |
| Device ABI other than arm64-v8a/x86_64 | `NotSupported` | empty |
| Readable model | `Available` | Text, Streaming, TokenUsage, StructuredOutput, plus metadata-declared ToolCalling, Reasoning, ImageInput |

The ToolCalling and Reasoning flags come from the model file's metadata, which
is not always set: Qwen3 0.6B and Gemma 4 E2B call tools correctly without
declaring it (see [tested models](#tested-models)). Generation is authoritative.

Model files are hundreds of megabytes to gigabytes, too large to ship in most
apps. Download them after an explicit decision, pin the revision so the file
can't change under you, verify its size and SHA-256, and keep it in app data:

```csharp
static async Task DownloadModelAsync(string url, string path, long size, string sha256,
    IProgress<double>? progress, CancellationToken cancellationToken)
{
    if (File.Exists(path) && new FileInfo(path).Length == size)
        return;

    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var partial = path + ".partial";
    try
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
        await using (var target = File.Create(partial))
        {
            var buffer = new byte[1 << 20];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                hash.AppendData(buffer, 0, read);
                progress?.Report((total += read) / (double)size);
            }
        }

        if (new FileInfo(partial).Length != size ||
            Convert.ToHexStringLower(hash.GetHashAndReset()) != sha256)
            throw new InvalidDataException("The downloaded model does not match its pinned size and SHA-256.");

        File.Move(partial, path, overwrite: true);
    }
    finally
    {
        File.Delete(partial);
    }
}
```

Use a Hugging Face `resolve/<commit>/<file>` URL; the repository API
(`https://huggingface.co/api/models/<repo>?blobs=true`) lists each file's size
and SHA-256. The Chat Playground's `LiteRtLmModels.cs` uses this pattern with a
pinned catalog. Use the CPU/GPU builds, not files suffixed for an NPU or SoC
(`_mt6993`, `_sm8750`, `_Google_Tensor_G5`, …).

## Loading and backends

The client owns one LiteRT-LM engine for its model file. The engine loads on the
first request, or earlier with `LoadModelAsync`, and stays loaded until the
client is disposed; register the client as a singleton. `ActiveBackend` reports
where it runs.

`LiteRtLmChatClientOptions.Backend` selects the hardware:

- `Default` uses the model's default backend. A `.litertlm` file's metadata lists
  the backends it supports for each modality "ordered by priority (first is
  default)" (`ModelInfo.supportedBackends`), so the model author chooses. Every
  model tested here declares `[CPU, GPU]`, so they run on the CPU by default.
- `Gpu` or `Cpu` uses that backend as is, with no fallback: if it can't load,
  the request fails with the native error. LiteRT-LM has no automatic backend
  selection, and Google's samples choose the backend explicitly.

Choose the GPU after measuring on your target devices. On a Pixel 10 the GPU
generated chat replies at most about 10% faster than the CPU, but loaded models
several times slower (Gemma 4 E2B: 54 s against 2.4 s), and some models that
declare GPU support didn't work on it (see [Embeddings](#embeddings)). On the
emulator, which has no OpenCL driver, LiteRT-LM uses OpenGL ES and the GPU
engine fails on its first reply.

`CacheDirectory` (default: a `litertlm` folder in the app cache) holds the
compiled GPU programs and XNNPACK weight caches; the first GPU load of a model is
much slower than later loads. The CPU caches are roughly the size of the model
(about 850 MB for Gemma 4 E2B). LiteRT-LM aborts the process when it cannot
write them, so check free space before loading a large model. `MaxContextTokens` sets the context size for models
with a dynamic context.

The bridge AAR's manifest declares `libOpenCL.so`, `libOpenCL-car.so`,
`libOpenCL-pixel.so`, and `libvndksupport.so` as optional
`uses-native-library` entries, which Android 12+ requires before an app can load
the vendor OpenCL driver. They merge into the app manifest automatically. Without
OpenCL, LiteRT-LM tries OpenGL ES.

NPU backends are not used: LiteRT-LM supports NPUs only on some Qualcomm,
MediaTek, and Google Tensor chips, with SoC-specific model files.

## Request mapping

Each request builds a fresh native `Conversation` from the supplied history, so
the client holds no conversation state, and requests run one at a time:

- Nonblank `ChatOptions.Instructions` and System messages are joined with blank
  lines into the conversation's system instruction.
- User, Assistant, and Tool messages become the conversation's initial messages;
  the last one is sent. The conversation must end with a User or Tool message.
  Blank User and Assistant turns are preserved.
- Text parts keep their order. In-memory images (`DataContent`) are accepted in
  User messages when the model declares vision input; otherwise generation
  rejects them with `NotSupportedException`.
- Temperature, TopK, TopP, seed, and MaxOutputTokens map to LiteRT-LM.
  LiteRT-LM takes the sampling values together, so unset values keep the model
  file's defaults (or 40/0.95/0.8 when the file declares none).
- `Reasoning.Output = ReasoningOutput.Full` turns thinking on for models that
  declare it; otherwise thinking is off. Thinking channels stream as
  `TextReasoningContent`. Effort levels and summaries are rejected.
- The model's own reasoning in Assistant history is dropped; LiteRT-LM has no
  input part for it.
- `ChatOptions.ModelId` is ignored: each client runs the file it was created
  with. The Chat Playground shows one way to switch models per request.

Responses report the configured model ID (by default, the file name without its
extension). Usage comes from LiteRT-LM's per-turn benchmark: prefill tokens as
input, decode tokens as output, and their sum as total. LiteRT-LM 0.20.0 reports
no finish reason, so it stays `null` except `ToolCalls`.

## Tool calling

Registered `AIFunction` declarations are passed to LiteRT-LM as OpenAPI tool
descriptions (name, description, and the function's JSON schema) with automatic
tool calling off. The model's chat template formats them, LiteRT-LM parses the
calls it makes, and the bridge returns them as `FunctionCallContent` with
generated call IDs for MEAI function invocation middleware to run:

```csharp
using IChatClient chat = new LiteRtLmChatClient(modelPath)
    .AsBuilder()
    .UseFunctionInvocation()
    .Build();
```

History replays calls as native tool calls and results as tool responses, with
names resolved from matching call IDs. `ChatToolMode.None` omits tools;
`RequireAny` and `RequireSpecific` are rejected, because LiteRT-LM 0.20.0 forces
tool calls only through a process-wide experimental flag.

Whether a model calls tools depends on its chat template and LiteRT-LM's parser
for that model family. The `functiongemma-270m` base file tested below writes
calls in its own syntax that LiteRT-LM 0.20.0 does not parse, so the raw
`<start_function_call>` text comes back as reply text; SmolLM2 answers without
calling.

## Structured output

An explicit JSON schema is passed unchanged to LiteRT-LM's constrained decoding
(`ResponseFormat.json`, backed by llguidance), so the model can only produce
JSON that matches it; the JSON is returned as generated. Schema-free JSON and
MEAI's prompt fallback are rejected. With tools, each turn first runs without
the schema so the model can call tools, and only a final answer is regenerated
under it.

Constrained decoding depends on the tokenizer. With Qwen3 0.6B, LiteRT-LM logs
"The tokenizer changes the text it encodes … constrained decoding won't force
canonical tokens" and the output breaks after `{"city":"`. Every other tested
model produced valid JSON. The provider contract forbids silently falling back
to schema-in-prompt instructions, so choose a model that handles it (the
[tested models](#tested-models) table measures both).

## Tested models

Each model ran the same scenarios through `LiteRtLmModelMatrixTests` on the GPU
where it worked, and again on the CPU, at temperature 0: a one-sentence answer, a `get_weather` tool call
through function invocation, a JSON schema with constrained decoding, and the
same schema given only as instructions (not a provider feature; for comparison).
"Reply" is output tokens over the whole request time, including prefill, for an
8-token answer, so it understates decode speed. GPU load includes, on first use,
GPU program compilation.

LiteRT-LM 0.20.0 with these files from
[litert-community](https://huggingface.co/litert-community):

| Model (file) | Size | Metadata capabilities |
|---|---|---|
| FunctionGemma 270M (`functiongemma-270m-verified-litertlm/model.litertlm`) | 286 MB | — |
| SmolLM2 360M Instruct (`SmolLM2_360M_instruct.litertlm`) | 374 MB | — |
| Qwen3.5 0.8B (`Qwen3.5-0.8B_mixed48_h1024.litertlm`) | 487 MB | tools, thinking |
| Qwen3 0.6B (`Qwen3-0.6B.litertlm`) | 614 MB | — |
| Qwen2.5 1.5B Instruct (`Qwen2.5-1.5B-Instruct_multi-prefill-seq_q8_ekv4096.litertlm`) | 1.6 GB | tools |
| Gemma 4 E2B (`gemma-4-E2B-it.litertlm`) | 2.6 GB | vision |

Gemma3-1B-IT is gated on Hugging Face (license acceptance) and was not tested.

### Pixel 10 (Tensor G5, Android 17)

| Model | Backend | Load | Reply | Tool call | Schema (constrained) | Schema (prompted) | CPU load / reply |
|---|---|---|---|---|---|---|---|
| FunctionGemma 270M | GPU | 5.6 s | 9.2 tok/s | raw call text, not parsed | ok | ok (extracted) | 1.7 s / 15.7 tok/s |
| SmolLM2 360M | GPU | 8.4 s | 2.9 tok/s | no call | ok | ok | 0.8 s / 2.6 tok/s |
| Qwen3.5 0.8B | GPU | 7.0 s | 9.5 tok/s | 1 call, result used | ok | ok | 1.8 s / 8.7 tok/s |
| Qwen3 0.6B | GPU | 14.2 s | 2.6 tok/s | 1 call, result used | broken JSON | ok | 1.3 s / 3.7 tok/s |
| Qwen2.5 1.5B | GPU | 36.9 s | 5.0 tok/s | 1 call, result used | ok | ok | 4.4 s / 6.4 tok/s |
| Gemma 4 E2B | GPU | 53.9 s | 6.9 tok/s | 1 call, result used | ok | ok | 2.4 s / 6.5 tok/s |

### Android emulator (Pixel API 37, arm64 16 KB pages, 4 GB RAM)

The emulator has no OpenCL driver; on the GPU, LiteRT-LM uses OpenGL ES, which
failed on the first reply, so these runs are on the CPU. Expect slow replies: the
emulator's CPU inference runs largely on one thread.

| Model | Backend | Load | Reply | Tool call | Schema (constrained) | Schema (prompted) |
|---|---|---|---|---|---|---|
| FunctionGemma 270M | CPU | 44.4 s | 25 s | raw call text, not parsed | ok | ok (extracted) |
| SmolLM2 360M | CPU | 5.2 s | 89 s | no call | ok | invalid JSON |
| Qwen3.5 0.8B | CPU | 29.2 s | 32 s | 1 call, result used | ok | ok |
| Qwen3 0.6B | CPU | 10.5 s | 33 s | 1 call, result used | broken JSON | ok |
| Qwen2.5 1.5B | CPU | 26.9 s | 14 s | 1 call, result used | ok | ok |
| Gemma 4 E2B | CPU | 53.7 s | 30 s | 1 call, result used | ok | ok |

The emulator's 6 GB data partition held one large model at a time.

### Recommendations

- **Default: Qwen3.5 0.8B** (`Qwen3.5-0.8B_mixed48_h1024.litertlm`, 487 MB).
  It was among the fastest models tested and passed every scenario, including constrained
  JSON and tools, and supports thinking. It requires LiteRT-LM 0.20.0 or later.
- **Fallback: Gemma 4 E2B** (`gemma-4-E2B-it.litertlm`, 2.6 GB) when quality
  matters more than size, or for image input; Qwen2.5 1.5B is a middle option.
- Avoid Qwen3 0.6B for structured output, and FunctionGemma 270M and SmolLM2
  for tools.

## Embeddings

`LiteRtLmEmbeddingGenerator` runs a LiteRT-LM embedding model file, such as
EmbeddingGemma, through `EmbeddingEngine`. Like the chat client, it takes an
absolute model path, never downloads, loads on first use or with
`LoadModelAsync`, and reports `ActiveBackend`. `Dimensions` and the metadata's
`DefaultModelDimensions` are known once the model is loaded.

```csharp
using var generator = new LiteRtLmEmbeddingGenerator(modelPath);
var embeddings = await generator.GenerateAsync(["query: tallest mountain", "document: Mount Fuji is 3,776 m"]);
```

- **Inputs:** texts are embedded as given, as one native batch. Models trained
  with task prefixes expect the app to add them (EmbeddingGemma:
  `task: search result | query: `; LFM2.5: `query: ` and `document: `). Empty
  inputs are rejected.
- **Options:** `EmbeddingGenerationOptions.Dimensions` truncates each vector
  (`outputSize`), which suits models trained with nested (Matryoshka)
  dimensions. `LiteRtLmEmbeddingGeneratorOptions.Normalize` scales vectors to
  unit length; `null` keeps the model's default. `ModelId` in options is ignored.
- **Backends:** as for chat, `Default` uses the model's declared default (the CPU
  for every embedding model tested) and an explicit backend has no fallback.
- **Invalid vectors are errors:** a model can run on a backend without failing
  and still compute every value wrongly. On the Pixel 10's GPU, LFM2.5 returns
  NaN for every value: the GPU computes in float16 by default, and LFM2.5's
  activations overflow it (forced float32 activations give correct vectors, about
  4× slower than the CPU). The generator therefore rejects empty, all-zero, or
  non-finite vectors with an error that names the backend, rather than returning
  them.
- **Why the GPU is slower here:** LiteRT-LM embeds a batch one text at a time,
  so each text pays the GPU's fixed per-run overhead. For EmbeddingGemma that was
  about 110 ms per short text on the GPU against 60–70 ms on the CPU; the GPU
  only won on a single long text (about 400 tokens: 300 ms against 400 ms).
- **Interop:** the bridge returns all vectors in one row-major `float[]`
  (`NativeEmbeddings`), read through a getter. Each `Embedding<float>` is a slice
  of that one managed array, so vectors are copied once from Java and not again.
  A `float[][]` callback parameter costs JNI calls per vector, and the binding
  generator copies array parameters back to Java after the callback returns.
  Measured on a Pixel 10 for 20 vectors of 768 floats: 30 µs plus a 33 µs copy
  back as `float[][]`, against 5 µs as one flat array. For 256 vectors: 260 µs
  plus 230 µs, against 190 µs. Either is small next to inference, which takes
  hundreds of milliseconds per batch.

### Tested embedding models

LiteRT-LM 0.20.0 through `LiteRtLmEmbeddingMatrixTests`. Batches are 8 short
texts and 64 passages of about 100 tokens. Ranking counts how many of 4
paraphrases are among their query's two nearest texts, without task prefixes.

Pixel 10 (Tensor G5, Android 17):

| Model (litert-community) | Size | Dimensions | `Default` | GPU: load, batch of 8 / 64 | CPU: load, batch of 8 / 64 | GPU and CPU agree | Ranking |
|---|---|---|---|---|---|---|---|
| `embeddinggemma-2-text-270m.litertlm` | 165 MB | 768 | CPU | 1.7 s, 923 ms / 7.4 s | 0.8 s, 864 ms / 5.4 s | 0.997 | 4/4 |
| `granite-embedding-311m-r2_wi8fc.litertlm` | 332 MB | 768 | CPU | fails to load ("EmbeddingEngine is not initialized") | 3.7 s, 246 ms / 4.2 s | — | 4/4 |
| `LFM2.5-Embedding-350M_wi8fc.litertlm` | 370 MB | 1024 | CPU | invalid (NaN) vectors, reported as an error | 1.0 s, 650 ms / 9.3 s | — | 4/4 |

CPU times varied by up to 2× between runs as the phone warmed (a cooler run
embedded the EmbeddingGemma batches in 433 ms / 3.6 s), but the CPU was never
slower than the GPU. On the emulator, EmbeddingGemma's GPU engine fails to load
and the CPU embedded the batches in 1.2 s / 9.5 s.

EmbeddingGemma 2 text 270M is the smallest and is the test default; the
SoC-suffixed files are NPU builds and are not supported by this package.

## Build and package

### Shared bridge types

The LiteRT-LM bridge reuses the Essentials.AI bridge's JNI types instead of
declaring its own: `NativeChatRequest`, `NativeChatMessage`, `NativeContentPart`,
`NativeChatOptions`, `NativeChatResponse`, `NativeFunctionCall`, `NativeChatError`,
`NativeChatCallback`, `NativeCancellation`, `NativeModelStatus`, and
`NativeCheckStatusCallback`, plus the content-kind constants. Both bridges map
MEAI requests to the same native shapes, and the classes exist once at runtime.

- **Kotlin:** the LiteRT-LM Gradle library compiles against the
  `EssentialsAI-release.aar` classes (`compileOnly`) and doesn't package them;
  apps get them from `Microsoft.Maui.Essentials.AI`. The .NET build stages that
  AAR in `AndroidNative/LiteRtLm/build/essentials-ai/` before Gradle runs. A
  standalone Gradle build uses `../EssentialsAI/build/outputs/aar/`, or
  `-PessentialsAiAar=<path>`.
- **.NET:** the Android binding generator resolves Java types from referenced
  assemblies only when their bindings are public. The Essentials.AI binding keeps
  its bridge internal except these types, which are public but marked
  `[EditorBrowsable(Never)]` (`Platform/Android/SharedBridgeTypes.cs`). The
  LiteRT-LM binding and managed code are internal; `InternalsVisibleTo` lets the
  package use the Essentials.AI internals (status types, diagnostic IDs).
- **Managed client:** the C# side is shared too. `LiteRtLmChatClient`
  delegates to an internal `IChatClient`, `LiteRtLmChatClientCore`, which
  derives from `AndroidChatClient` (`Platform/Android/AndroidChatClient.cs` in
  Essentials.AI). The base runs the request flow, streaming, cancellation, and
  disposal, and maps MEAI messages, options, tools, responses, usage, and finish
  reasons to and from the shared DTOs. The LiteRT-LM subclass starts native
  generation and sets its differences: images only in User messages, tagged with
  their media type; native tool history with matched call IDs; no trailing
  Assistant turn; any nonnegative temperature plus a separate TopP; `ModelId`
  ignored; and its own error codes. The public types stay sealed, so the base can
  become public later without changing them.
- **Versioning:** the shared types are a private contract between the two
  packages, so `Microsoft.Maui.Essentials.AI.LiteRtLm` depends on the exact same
  `Microsoft.Maui.Essentials.AI` version (`[x.y.z]`).

### Why a separate package

Trimming and R8 can't remove LiteRT: .NET trimming removes unused managed code
and R8 unused Java, but .NET for Android packages every native library of every
referenced Android library, and Android has no equivalent for native code.
Release arm64 APKs of a minimal app that creates a Gemini Nano client, and in the
"used" rows also a LiteRT-LM client:

| App | APK | Native libraries (compressed) | Java (dex) |
|---|---|---|---|
| Essentials.AI only | 13.5 MB | 4.3 MB | 4.5 MB |
| Plus LiteRtLm, never used | 24.1 MB | 13.7 MB | 5.7 MB |
| Plus LiteRtLm, used | 24.1 MB | 13.7 MB | 5.7 MB |
| Essentials.AI only, R8 | 10.0 MB | 4.3 MB | 1.1 MB |
| Plus LiteRtLm, used, R8 | 20.2 MB | 13.7 MB | 1.8 MB |

The native libraries add about 20 MB per ABI installed (10 MB compressed), even
when the app never calls LiteRT-LM, so LiteRT-LM is opt-in by package. The Java
dependencies (Kotlin reflection and Gson, about 3.5 MB) shrink away with R8.

### Dependencies

| Artifact | Version | Contents | Used |
|---|---|---|---|
| `com.google.ai.edge.litertlm:litertlm-android` | 0.20.0 | LiteRT-LM API (Engine, Conversation, tools, constrained decoding) and `liblitertlm_jni.so` | Yes |
| `com.google.ai.edge.litert:litert` | 2.4.0 | The LiteRT runtime, `libLiteRt.so` (formerly TensorFlow Lite), with a small legacy `Interpreter` API | Yes: LiteRT-LM loads it |
| `com.google.ai.edge.litert:litert-gpu` | 2.4.0 | The GPU accelerator, `libLiteRtClGlAccelerator.so` (OpenCL, falling back to OpenGL ES) | Yes: without it inference is CPU-only |
| `com.google.ai.edge.litert:litert-api` | 2.4.0 | LiteRT's general Java API for running any `.tflite` model (`CompiledModel`, `Environment`), NPU accelerator selection, and model delivery through Play (AI packs) | No |
| `GoogleGson` (NuGet) | 2.14.0.1 | Gson, which LiteRT-LM uses for messages and tool JSON | Yes |
| `Xamarin.Kotlin.Reflect` (NuGet) | 2.4.0.1 | Kotlin reflection, required by LiteRT-LM | Yes |
| `Xamarin.KotlinX.Coroutines.Android` (NuGet) | 1.11.0.1 | The Android coroutine dispatcher, required by LiteRT-LM | Yes |

`litert-api` is left out: LiteRT-LM calls the native runtime directly, and the
package would add Guava, lifecycle, the Play AI delivery library, and
foreground-service permissions to every app. The Kotlin standard library and
coroutines core come from `Microsoft.Maui.Essentials.AI` at the same versions.

The Gradle build's `exportLiteRtLmRuntime` copies the three LiteRT AARs to
`build/outputs/litertlm-runtime`, which the package includes unbound, as
Essentials.AI does with ML Kit. It removes their armeabi-v7a libraries:
LiteRT-LM ships no 32-bit ARM `liblitertlm_jni.so`, so LiteRT's 32-bit runtime
and GPU accelerator (6 MB) could never load. The package targets arm64-v8a and
x86_64 only. All LiteRT
native libraries are 16 KB page aligned, and the package was validated on a 16 KB
page-size emulator image. The bridge's manifest declares the OpenCL
`uses-native-library` entries, which merge into the app manifest.

Official builds compile both Kotlin bridges on macOS and pass the outputs to the
.NET build through `EssentialsAIAndroidNativeArtifactsPath` (LiteRT-LM outputs in
its `litertlm` subfolder, or `EssentialsAILiteRtLmAndroidNativeArtifactsPath`).

LiteRT-LM 0.20.0's classes are Java 25 bytecode. D8 in the .NET Android
toolchain handles them, but JVM unit tests on JDK 17/21 can't load them, so the
bridge keeps request mapping (`LiteRtLmRequest.kt`, tested by `LiteRtLmTurnTest`)
free of LiteRT-LM types; `LiteRtLmNativeClient.kt` converts it to LiteRT-LM
objects.

To build and test the bridges directly (set `ANDROID_HOME` first):

```sh
(cd src/AI/AndroidNative/EssentialsAI && ./gradlew --no-daemon assembleRelease)
(cd src/AI/AndroidNative/LiteRtLm && ./gradlew --no-daemon testReleaseUnitTest assembleRelease)
```

## Validation

- Native JVM tests: `LiteRtLmTurnTest` covers instruction hoisting, history,
  tool call/result replay, sampling defaults, and capability rejections.
- Device tests (`Tests/Android/LiteRtLmChatClientTests.cs`) bind the shared
  suites through a wrapper that shares one loaded client across the run (each
  client loads the model's weights), plus provider tests for status, lifetime,
  backend selection, and JNI mapping. `LiteRtLmModelMatrixTests` produces the
  tables above.

The device test project references both packages. Copy a model into the debug
test app before running live tests:

```sh
adb exec-in run-as com.microsoft.maui.ai.devicetests \
  sh -c 'mkdir -p files/models; cat > files/models/Qwen3.5-0.8B_mixed48_h1024.litertlm' \
  < Qwen3.5-0.8B_mixed48_h1024.litertlm
```

With several models present, `files/models/test-model.txt` names the one the
shared suites use; the matrix runs every model. `RequiresModel=true` tests need a
model file.

Results with LiteRT-LM 0.20.0:

| Device | Model | Tests | Result |
|---|---|---|---|
| Pixel 10 | Gemma 4 E2B | All LiteRT-LM device tests (shared suites, provider, mapping, image input) | 249/249 passed; the later load-cancellation test passed in a 29-test provider/cancellation rerun |
| Pixel 10 | Qwen3.5 0.8B | Same | 237/249: the failures are model quality (no tool call where one was needed, a trailing instruction ignored, weak JSON content) and one LiteRT-LM constrained-decoding defect (a raw newline inside a JSON string) |
| Pixel 10 | — | Gemini Nano device tests (regression check for the shared bridge types) | 309/309 passed |
| Emulator | Qwen2.5 1.5B | Response, streaming, usage, cancellation, and provider tests | 38/38 passed |
| Emulator | — | Model-free LiteRT-LM tests | 104/104 passed |
| JVM | — | Kotlin bridge tests | 52/52 passed |

After moving LiteRT-LM into its own package (same client code, new bridge
package and shared bridge types):

| Device | Model | Tests | Result |
|---|---|---|---|
| Emulator | Qwen2.5 1.5B | All LiteRT-LM device tests except the long tool-calling and schema suites | 145/146 passed; the failure is the model ignoring a trailing system instruction, which Gemma 4 E2B passed |
| Emulator | Qwen2.5 1.5B | Model matrix (chat, tool call, constrained and prompted JSON) | All scenarios passed |
| Emulator | — | Model-free Gemini Nano tests (base package with public shared types) | 156/157; the failure is AICore missing on the emulator |
| JVM | — | Kotlin bridge tests | 47 Essentials.AI + 5 LiteRT-LM passed |

After sharing the managed request flow and mapping between both clients:

| Device | Model | Tests | Result |
|---|---|---|---|
| Pixel 10 | Gemma 4 E2B | All LiteRT-LM device tests | 251/251 passed |
| Pixel 10 | — | All Gemini Nano device tests | 306/309. The same 3 fail on the commit before the refactor: the device's AICore now reports tool calling for the default model, and Nano drops a mid-conversation system instruction |
| Pixel 10 | EmbeddingGemma 2 text 270M, Granite, LFM2.5 | All LiteRT-LM embedding tests, including the embedding matrix | 37/37 passed |

With `Default` backends (the model's declared default, no fallback):

| Device | Model | Tests | Result |
|---|---|---|---|
| Pixel 10 | Gemma 4 E2B, EmbeddingGemma 2 text 270M | All LiteRT-LM chat and embedding device tests | 252/252 and 37/37 passed |
| Pixel 10 | — | All Gemini Nano device tests | 308/309 in the full run; the remaining profile test passed after the 606 status fix (profile tests 6/6) |
| Emulator | Qwen2.5 1.5B, EmbeddingGemma 2 text 270M | LiteRT-LM chat (except the long tool-calling and schema suites) and all embedding tests | 124/125 (the model ignored a trailing system instruction) and 37/37 passed |
| JVM | — | Kotlin bridge tests | 47 Essentials.AI + 10 LiteRT-LM passed |
| Emulator | Qwen2.5 1.5B | All LiteRT-LM device tests | 242/251: the failures are model quality (wrong content in 8 schema-constrained answers, including 2 after tool calls, and a trailing instruction ignored) |
| Emulator | — | All Gemini Nano device tests | Only the model-free tests can pass; every failure is AICore missing or Nano not ready |
