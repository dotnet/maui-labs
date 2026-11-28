# LiteRT-LM Android implementation

`LiteRtLmChatClient` adapts `Microsoft.Extensions.AI.IChatClient` to Google's
[LiteRT-LM](https://github.com/google-ai-edge/LiteRT-LM) on-device LLM runtime.
It runs an open `.litertlm` model file (Qwen, Gemma, SmolLM, and others) that the
app supplies, on the GPU when the device can run the model and otherwise on the
CPU. The managed adapter is in
`src/AI/Microsoft.Maui.Essentials.AI/Platform/Android/`; the Kotlin bridge is in
`src/AI/AndroidNative/EssentialsAI/`, next to the Gemini Nano bridge.

For installation and supported features, see the
[package README](../../src/AI/Microsoft.Maui.Essentials.AI/README.md). Shared
provider behavior is defined by the [chat provider contract](local-chat-provider.md).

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

- `Auto` (default) tries the GPU and falls back to the CPU. A GPU engine can
  initialize and still fail on its first reply, so the bridge runs a one-token
  probe before accepting it. Models whose metadata lists no GPU backend go
  straight to the CPU.
- `Gpu` or `Cpu` uses only that backend and fails if it can't load.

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

Each model ran the same scenarios through `LiteRtLmModelMatrixTests` with the
`Auto` backend, temperature 0: a one-sentence answer, a `get_weather` tool call
through function invocation, a JSON schema with constrained decoding, and the
same schema given only as instructions (not a provider feature; for comparison).
"Reply" is output tokens over the whole request time, including prefill, for an
8-token answer, so it understates decode speed. Load includes the GPU probe and,
on first use, GPU program compilation.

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

The emulator has no OpenCL driver; LiteRT-LM fell back to OpenGL ES, which failed
on the first reply, so the probe chose the CPU for every model. Expect slow
replies: the emulator's CPU inference runs largely on one thread.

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

## Build and package

The Gradle bridge compiles against `com.google.ai.edge.litertlm:litertlm-android:0.20.0`
and Gson. `exportLiteRtLmRuntime` copies the LiteRT-LM, LiteRT, and LiteRT GPU
AARs (with their arm64-v8a and x86_64 native libraries) to
`build/outputs/litertlm-runtime`, which the .NET project packages unbound, as it
does the ML Kit archives. Gson, Kotlin reflection, and
`kotlinx-coroutines-android` come from NuGet (`GoogleGson`,
`Xamarin.Kotlin.Reflect`, `Xamarin.KotlinX.Coroutines.Android`). The
`litert-api` archive is left out: it only serves LiteRT's model-download APIs
and would add foreground-service permissions to every app.

All LiteRT native libraries are 16 KB page aligned, and the full pipeline was
validated on a 16 KB page-size emulator image.

LiteRT-LM 0.20.0's classes are Java 25 bytecode. D8 in the .NET Android
toolchain handles them, but JVM unit tests on JDK 17/21 can't load them, so the
bridge keeps request mapping (`LiteRtLmRequest.kt`, tested by
`LiteRtLmTurnTest`) free of LiteRT-LM types; `LiteRtLmNativeClient.kt` converts
it to LiteRT-LM objects.

## Validation

- Native JVM tests: `LiteRtLmTurnTest` covers instruction hoisting, history,
  tool call/result replay, sampling defaults, and capability rejections.
- Device tests (`Tests/Android/LiteRtLmChatClientTests.cs`) bind the shared
  suites through a wrapper that shares one loaded client across the run (each
  client loads the model's weights), plus provider tests for status, lifetime,
  backend selection, and JNI mapping. `LiteRtLmModelMatrixTests` produces the
  tables above.

Copy a model into the debug test app before running live tests:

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
