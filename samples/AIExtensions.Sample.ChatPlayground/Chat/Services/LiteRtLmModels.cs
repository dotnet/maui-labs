#if ANDROID || IOS || MACCATALYST
using System.Runtime.Versioning;
using System.Security.Cryptography;
using LiteRtLm.CApi;
using Microsoft.Extensions.AI;
using Microsoft.Maui.Essentials.AI;

namespace AIExtensions.Sample.ChatPlayground;

/// <summary>A LiteRT-LM model the playground can download, pinned to a Hugging Face revision.</summary>
internal sealed record LiteRtLmModel(string Id, string DisplayName, string FileName, string Url, long Size, string Sha256)
{
    public string Path => System.IO.Path.Combine(FileSystem.AppDataDirectory, "models", FileName);
}

/// <summary>
/// The models offered for LiteRT-LM chat. <see cref="LiteRtLmChatClient"/> runs a model file the app supplies;
/// this sample downloads them on request, checks their size and SHA-256, and keeps them in app data.
/// </summary>
internal static class LiteRtLmModels
{
    public static readonly IReadOnlyList<LiteRtLmModel> All =
    [
        new("qwen3.5-0.8b", "Qwen3.5 0.8B (487 MB)", "Qwen3.5-0.8B_mixed48_h1024.litertlm",
            "https://huggingface.co/litert-community/Qwen3.5-0.8B/resolve/7c656dc9e84b135df6b702e54fbe14a05c67abb8/Qwen3.5-0.8B_mixed48_h1024.litertlm",
            486_539_264, "61c65dbcaa86461184df1b60a82941c5d3e65fb535411d1b2192ccf222e98b35"),
        new("gemma-4-e2b", "Gemma 4 E2B (2.6 GB)", "gemma-4-E2B-it.litertlm",
            "https://huggingface.co/litert-community/gemma-4-E2B-it-litert-lm/resolve/2e12bfd869b2962984f97a1f2a26807316d534cc/gemma-4-E2B-it.litertlm",
            2_588_147_712, "181938105e0eefd105961417e8da75903eacda102c4fce9ce90f50b97139a63c"),
        new("qwen2.5-1.5b", "Qwen2.5 1.5B Instruct (1.6 GB)", "Qwen2.5-1.5B-Instruct_multi-prefill-seq_q8_ekv4096.litertlm",
            "https://huggingface.co/litert-community/Qwen2.5-1.5B-Instruct/resolve/60257f9f1d00ca1f24cc5ce3b829b4139be1ca2b/Qwen2.5-1.5B-Instruct_multi-prefill-seq_q8_ekv4096.litertlm",
            1_597_922_856, "c4a9b7289365ab80fe599b844b77ad253eb3c53fb0e5d963d699146a6f01255e"),
        new("qwen3-0.6b", "Qwen3 0.6B (614 MB, no constrained JSON)", "Qwen3-0.6B.litertlm",
            "https://huggingface.co/litert-community/Qwen3-0.6B/resolve/8d42ab5f1db14cad987fac57aeb17d070f9e180d/Qwen3-0.6B.litertlm",
            613_722_264, "c5f39b4191926786c3e6668b62af4d6eb15248dfc7a5348252a9b406f33f2108"),
        new("smollm2-360m", "SmolLM2 360M Instruct (374 MB)", "SmolLM2_360M_instruct.litertlm",
            "https://huggingface.co/litert-community/SmolLM2-360M-Instruct/resolve/327625a06971d1333da38549f7680e30ced80a6e/SmolLM2_360M_instruct.litertlm",
            373_719_040, "8e2834da211b439751af968ed650febdde5a8cb8d88bc6c1a3059f049caa5c2e"),
    ];

    public static LiteRtLmModel Get(string? id) =>
        All.FirstOrDefault(model => model.Id == id) ?? All[0];

    [SupportedOSPlatform("android26.0")]
    [SupportedOSPlatform("ios17.0")]
    [SupportedOSPlatform("maccatalyst17.0")]
    public static Task<ChatModelStatus> GetStatusAsync(string? id, CancellationToken cancellationToken) =>
        LiteRtLmChatClient.GetModelStatusAsync(Get(id).Path, cancellationToken);

    /// <summary>The embedding model offered for LiteRT-LM embeddings.</summary>
    public static readonly LiteRtLmModel Embedding =
        new("embeddinggemma-2-text-270m", "EmbeddingGemma 2 text 270M (165 MB)", "embeddinggemma-2-text-270m.litertlm",
            "https://huggingface.co/litert-community/embeddinggemma-2-text-270m-litert-lm/resolve/9be6e8b90982095dc05c2bd162e4b954ee4dbac7/embeddinggemma-2-text-270m.litertlm",
            164_626_432, "2d079ee2f6f066b1f368e8d7c819f55214eaef1d0513b312321901f30ab286fb");

    public static Task DownloadAsync(string? id, IProgress<ModelPreparationProgress> progress, CancellationToken cancellationToken) =>
        DownloadAsync(Get(id), progress, cancellationToken);

    /// <summary>Downloads a model to a temporary file, verifies it, and only then moves it into place.</summary>
    public static async Task DownloadAsync(LiteRtLmModel model, IProgress<ModelPreparationProgress>? progress, CancellationToken cancellationToken)
    {
        if (File.Exists(model.Path) && new FileInfo(model.Path).Length == model.Size)
            return;

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(model.Path)!);
        var partial = model.Path + ".partial";
        try
        {
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            using var response = await http.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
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
                    total += read;
                    progress?.Report(new(total, model.Size));
                }
            }

            if (new FileInfo(partial).Length != model.Size ||
                !Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(model.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException($"The downloaded {model.FileName} does not match its pinned size and SHA-256.");

            File.Move(partial, model.Path, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }
}

/// <summary>
/// Downloads the pinned embedding model on first use, then embeds with a <see cref="LiteRtLmEmbeddingGenerator"/>.
/// </summary>
[SupportedOSPlatform("android26.0")]
    [SupportedOSPlatform("ios17.0")]
    [SupportedOSPlatform("maccatalyst17.0")]
internal sealed class LiteRtLmDownloadingEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly LiteRtLmEmbeddingGenerator _inner = new(LiteRtLmModels.Embedding.Path);
    private readonly SemaphoreSlim _download = new(1, 1);
    private bool _downloaded;

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (!_downloaded)
        {
            await _download.WaitAsync(cancellationToken);
            try
            {
                await LiteRtLmModels.DownloadAsync(LiteRtLmModels.Embedding, null, cancellationToken);
                _downloaded = true;
            }
            finally
            {
                _download.Release();
            }
        }
        return await _inner.GenerateAsync(values, options, cancellationToken);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this
            : ((IEmbeddingGenerator)_inner).GetService(serviceType, serviceKey);

    public void Dispose() => _inner.Dispose();
}

/// <summary>
/// Routes each request to a <see cref="LiteRtLmChatClient"/> for the model selected in ChatOptions.ModelId.
/// Only one model stays loaded: switching models releases the previous one's memory.
/// </summary>
[SupportedOSPlatform("android26.0")]
    [SupportedOSPlatform("ios17.0")]
    [SupportedOSPlatform("maccatalyst17.0")]
internal sealed class LiteRtLmModelSwitchingChatClient : IChatClient
{
    private readonly Lock _gate = new();
    private LiteRtLmChatClient? _client;
    private string? _clientPath;

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        GetClient(options?.ModelId).GetResponseAsync(messages, options, cancellationToken);

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        GetClient(options?.ModelId).GetStreamingResponseAsync(messages, options, cancellationToken);

    // Service lookups (logging asks for metadata) must not load or switch models.
    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType.IsInstanceOfType(this))
            return this;
        if (serviceKey is null && serviceType == typeof(ChatClientMetadata))
            return new ChatClientMetadata("litert-lm", defaultModelId: LiteRtLmModels.All[0].Id);
        LiteRtLmChatClient? client;
        lock (_gate)
            client = _client;
        return ((IChatClient?)client)?.GetService(serviceType, serviceKey);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _client?.Dispose();
            _client = null;
        }
    }

    private LiteRtLmChatClient GetClient(string? modelId)
    {
        var model = LiteRtLmModels.Get(modelId);
        lock (_gate)
        {
            if (_client is null || _clientPath != model.Path)
            {
                _client?.Dispose();
                _client = new LiteRtLmChatClient(model.Path);
                _clientPath = model.Path;
            }
            return _client;
        }
    }
}
#endif
