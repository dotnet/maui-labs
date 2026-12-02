# Microsoft.Maui.Essentials.AI.LiteRtLm

On-device chat and embeddings for .NET MAUI on Android with open models, such as Qwen, Gemma, and EmbeddingGemma,
run by Google's [LiteRT-LM](https://github.com/google-ai-edge/LiteRT-LM) runtime,
through [`Microsoft.Extensions.AI`](https://learn.microsoft.com/dotnet/ai/ai-extensions).
No cloud service is used.

This is an opt-in companion to
[Microsoft.Maui.Essentials.AI](https://www.nuget.org/packages/Microsoft.Maui.Essentials.AI):
it adds about 20 MB of LiteRT native libraries per Android ABI, so only apps that
use LiteRT-LM carry them.

> **Experimental:** this package ships as a preview. APIs may change.

## Features

- `LiteRtLmChatClient`, an `IChatClient` for an app-supplied `.litertlm` model file
- CPU or GPU inference on devices and emulators, defaulting to the backend the model declares
- Streaming, token usage, and JSON-schema structured output (constrained decoding)
- Tool calling and thinking on models that support them; image input on vision models
- Model status from the file's metadata, without loading it
- `LiteRtLmEmbeddingGenerator`, an `IEmbeddingGenerator<string, Embedding<float>>` for `.litertlm` embedding models

## Requirements and platform support

| Platform | Support |
|----------|---------|
| Android API 26+ (arm64-v8a, x86_64) | Chat and embeddings with app-supplied `.litertlm` models |
| Other platforms | The package installs but provides no APIs, so multi-platform apps can reference it unconditionally |

Supports .NET 10 and .NET 11 with matching MAUI workloads. Requires the
`Microsoft.Maui.Essentials.AI` package of the same version, which NuGet installs
automatically.

## Install

```bash
dotnet add package Microsoft.Maui.Essentials.AI.LiteRtLm --prerelease
```

## Quick start

The library never downloads models: download one after an explicit decision,
check its size and SHA-256, and keep it in app data. Then register the client:

```csharp
using Microsoft.Extensions.AI;
using Microsoft.Maui.Essentials.AI;

#if ANDROID
var modelPath = Path.Combine(FileSystem.AppDataDirectory, "models", "Qwen3.5-0.8B_mixed48_h1024.litertlm");
if (OperatingSystem.IsAndroidVersionAtLeast(26))
{
    builder.Services.AddSingleton<IChatClient>(new LiteRtLmChatClient(modelPath)
        .AsBuilder()
        .UseFunctionInvocation()
        .Build());
}
#endif
```

Check that the model is present before offering chat:

```csharp
var status = await LiteRtLmChatClient.GetModelStatusAsync(modelPath, cancellationToken);
if (status.Availability == ChatModelAvailability.NotReady)
{
    // The file is missing: download it.
}
```

The model loads on the first request, or earlier with `LoadModelAsync`, on the
backend the model declares as its default (set `Backend` in the options to choose):

```csharp
var response = await chat.GetResponseAsync("Suggest a walking route in Seattle.");
Console.WriteLine(response.Text);
```

### Embeddings

`LiteRtLmEmbeddingGenerator` runs an embedding model file the same way. Texts are
embedded as given, so add the task prefixes your model expects:

```csharp
using var generator = new LiteRtLmEmbeddingGenerator(embeddingModelPath);
var embeddings = await generator.GenerateAsync(["task: search result | query: tallest mountain"]);
```

## Recommended models

From [litert-community](https://huggingface.co/litert-community) on Hugging Face:

| Model | Size | Notes |
|---|---|---|
| [Qwen3.5 0.8B](https://huggingface.co/litert-community/Qwen3.5-0.8B) (`Qwen3.5-0.8B_mixed48_h1024.litertlm`) | 487 MB | Recommended default: fast, tools, thinking, structured output |
| [Gemma 4 E2B](https://huggingface.co/litert-community/gemma-4-E2B-it-litert-lm) (`gemma-4-E2B-it.litertlm`) | 2.6 GB | Higher quality, tools, image input |

For embeddings, [EmbeddingGemma 2 text 270M](https://huggingface.co/litert-community/embeddinggemma-2-text-270m-litert-lm)
(`embeddinggemma-2-text-270m.litertlm`, 165 MB, 768 dimensions) is small and ranks well.

Use the CPU/GPU files, not files built for a specific NPU or SoC.

## Learn more

- [LiteRT-LM Android guide](https://github.com/dotnet/maui-labs/blob/main/docs/ai/litert-lm-android.md): download helper, backends, tested models, tools, and embeddings
- [Microsoft.Maui.Essentials.AI](https://github.com/dotnet/maui-labs/blob/main/src/AI/Microsoft.Maui.Essentials.AI/README.md): the other on-device providers
- [Chat Playground sample](https://github.com/dotnet/maui-labs/tree/main/samples/AIExtensions.Sample.ChatPlayground)
