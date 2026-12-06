using LiteRtLm.CApi;
using Microsoft.Extensions.AI;
using Xunit;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

// Binds the shared provider suites (linked from the device test project) to the C API client on any OS.
// Models: $LITERTLM_MODELS (default ~/litert-spike) /models for chat and /embedding-models for embeddings,
// chosen like the Android device tests (test-model.txt), or LITERTLM_CHAT_MODEL / LITERTLM_EMBEDDING_MODEL.
internal static class LiteRtLmTestModels
{
	internal const string DefaultModelFileName = "Qwen3.5-0.8B.litertlm";

#if ANDROID
	// The device test app's private files folder, as for the Kotlin LiteRT-LM device tests.
	internal static string Root => global::Android.App.Application.Context.FilesDir!.AbsolutePath;
#else
	internal static string Root => Environment.GetEnvironmentVariable("LITERTLM_MODELS")
		?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "litert-spike");
#endif

	internal static string Directory => Path.Combine(Root, "models");

	internal static IReadOnlyList<string> All =>
		System.IO.Directory.Exists(Directory)
			? System.IO.Directory.GetFiles(Directory, "*.litertlm").OrderBy(path => new FileInfo(path).Length).ToArray()
			: [];

	// LITERTLM_CHAT_MODEL, else models/test-model.txt, else the only model, else the default file name.
	internal static string DefaultModelPath
	{
		get
		{
			if (Environment.GetEnvironmentVariable("LITERTLM_CHAT_MODEL") is { Length: > 0 } path)
				return path;
			var selection = Path.Combine(Directory, "test-model.txt");
			if (File.Exists(selection) && File.ReadAllText(selection).Trim() is { Length: > 0 } name)
				return Path.Combine(Directory, name);
			return All.Count == 1 ? All[0] : Path.Combine(Directory, DefaultModelFileName);
		}
	}

	internal static LiteRtLmBackend Backend =>
		Enum.TryParse<LiteRtLmBackend>(Environment.GetEnvironmentVariable("LITERTLM_BACKEND"), true, out var backend) ? backend : LiteRtLmBackend.Default;

	private static readonly Lazy<bool> DefaultModelSupportsImages = new(() => LiteRtLmModelInfo.Read(DefaultModelPath).Vision);

	internal static bool SupportsImages => DefaultModelSupportsImages.Value;
}

internal static class LiteRtLmTestEmbeddingModels
{
	internal const string DefaultModelFileName = "embeddinggemma-2-text-270m.litertlm";

	internal static string Directory => Path.Combine(LiteRtLmTestModels.Root, "embedding-models");

	internal static IReadOnlyList<string> All =>
		System.IO.Directory.Exists(Directory)
			? System.IO.Directory.GetFiles(Directory, "*.litertlm").OrderBy(path => new FileInfo(path).Length).ToArray()
			: [];

	internal static string DefaultModelPath
	{
		get
		{
			if (Environment.GetEnvironmentVariable("LITERTLM_EMBEDDING_MODEL") is { Length: > 0 } path)
				return path;
			var selection = Path.Combine(Directory, "test-model.txt");
			if (File.Exists(selection) && File.ReadAllText(selection).Trim() is { Length: > 0 } name)
				return Path.Combine(Directory, name);
			return All.Count == 1 ? All[0] : Path.Combine(Directory, DefaultModelFileName);
		}
	}
}

/// <summary>Shares one loaded client across the run; Dispose only marks the wrapper disposed.</summary>
public sealed class LiteRtLmTestChatClient : IChatClient
{
	private static readonly Lazy<LiteRtLmChatClient> Shared = new(() => new LiteRtLmChatClient(LiteRtLmTestModels.DefaultModelPath, LiteRtLmTestModels.Backend));
	private int _disposed;

	internal static LiteRtLmChatClient Inner => Shared.Value;

	// The system instruction text in the native conversation config the client would send.
	internal static string? NativeSystemInstruction(IReadOnlyList<ChatMessage> messages, ChatOptions? options)
	{
		var json = LiteRtLmChatClient.Validate([.. messages], options).SystemJson;
		if (json is null)
			return "";
		using var document = System.Text.Json.JsonDocument.Parse(json);
		return string.Concat(document.RootElement.EnumerateArray().Select(part => part.GetProperty("text").GetString()));
	}

	public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
		return Inner.GetResponseAsync(messages, options, cancellationToken);
	}

	public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
		return Inner.GetStreamingResponseAsync(messages, options, cancellationToken);
	}

	public object? GetService(Type serviceType, object? serviceKey = null)
	{
		ArgumentNullException.ThrowIfNull(serviceType);
		if (serviceKey is null && serviceType.IsInstanceOfType(this))
			return this;
		return ((IChatClient)Inner).GetService(serviceType, serviceKey);
	}

	public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}

public sealed class LiteRtLmTestEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
	private static readonly Lazy<LiteRtLmEmbeddingGenerator> Shared = new(() => new LiteRtLmEmbeddingGenerator(LiteRtLmTestEmbeddingModels.DefaultModelPath, LiteRtLmTestModels.Backend));
	private int _disposed;

	internal static LiteRtLmEmbeddingGenerator Inner => Shared.Value;

	public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
		return Shared.Value.GenerateAsync(values, options, cancellationToken);
	}

	public object? GetService(Type serviceType, object? serviceKey = null)
	{
		ArgumentNullException.ThrowIfNull(serviceType);
		if (serviceKey is null && serviceType.IsInstanceOfType(this))
			return this;
		return ((IEmbeddingGenerator)Shared.Value).GetService(serviceType, serviceKey);
	}

	public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}

[CollectionDefinition(nameof(LiteRtLmCollection), DisableParallelization = true)]
public class LiteRtLmCollection;

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientGetServiceTests : ChatClientGetServiceTestsBase<LiteRtLmTestChatClient>
{
	protected override string ExpectedProviderName => "litert-lm";
	protected override string ExpectedDefaultModelId => Path.GetFileNameWithoutExtension(LiteRtLmTestModels.DefaultModelPath);
}

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientInstantiationTests : ChatClientInstantiationTestsBase<LiteRtLmTestChatClient>;

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientCancellationTests : ChatClientCancellationTestsBase<LiteRtLmTestChatClient>;

[Collection(nameof(LiteRtLmCollection))]
public class CApiFunctionCallingTests : ChatClientFunctionCallingTestsBase<LiteRtLmTestChatClient>
{
	// The official prebuilts can't constrain tool calls (see the spike write-up), so Required modes are rejected.
	protected override bool? SupportsRequiredToolMode => Environment.GetEnvironmentVariable("LITERTLM_REQUIRED_TOOLS") == "1" ? true : false;
	protected override bool PreservesToolActivityContext => true;
	protected override bool SupportsStructuredOutputWithTools => true;

	protected override IChatClient EnableFunctionCalling(LiteRtLmTestChatClient client, Action<ChatOptions>? configureOptions = null) =>
		client.AsBuilder().UseFunctionInvocation().ConfigureOptions(options =>
		{
			options.Temperature ??= 0;
			configureOptions?.Invoke(options);
		}).Build();

	protected override void AssertStreamingUpdate(ChatResponseUpdate update)
	{
		Assert.DoesNotContain("<tool_call>", update.Text, StringComparison.Ordinal);
		Assert.DoesNotContain("<start_function_call>", update.Text, StringComparison.Ordinal);
	}
}

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientMessagesTests(Xunit.Abstractions.ITestOutputHelper output) : ChatClientMessagesTestsBase<LiteRtLmTestChatClient>(output)
{
	protected override bool RequiresPrompt => true;
	protected override bool RejectsUnsupportedMedia => true;
	protected override bool SupportsBinaryMedia(string mediaType) =>
		LiteRtLmTestModels.SupportsImages && string.Equals(mediaType, "image/png", StringComparison.OrdinalIgnoreCase);
	protected override bool RejectsUnsupportedStandardContent(string kind, ChatRole role) =>
		kind != "reasoning" || role != ChatRole.Assistant;
	protected override bool RejectsMisplacedFunctionContent(ChatRole role, bool isCall) => true;
	protected override bool SupportsTrailingSystemInstruction => true;

	protected override string? GetNativeSystemInstruction(IReadOnlyList<ChatMessage> messages) =>
		LiteRtLmTestChatClient.NativeSystemInstruction(messages, null);
}

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientOptionsTests(Xunit.Abstractions.ITestOutputHelper output) : ChatClientOptionsTestsBase<LiteRtLmTestChatClient>(output)
{
	protected override bool RejectsStatefulConversationOptions => true;
	protected override bool SupportsReasoningEffortNone => true;

	protected override string? GetNativeSystemInstruction(IReadOnlyList<ChatMessage> messages, ChatOptions options) =>
		LiteRtLmTestChatClient.NativeSystemInstruction(messages, options);

	[Fact]
	public override Task GetResponseAsync_WithResponseFormat_AcceptsJsonFormat() => RejectJsonAsync(false);

	[Fact]
	public override Task GetStreamingResponseAsync_WithResponseFormat_AcceptsJsonFormat() => RejectJsonAsync(true);

	internal static async Task RejectJsonAsync(bool streaming)
	{
		using var client = new LiteRtLmTestChatClient();
		var options = new ChatOptions { ResponseFormat = ChatResponseFormat.Json };
		var error = await Assert.ThrowsAsync<NotSupportedException>(() => streaming
			? client.GetStreamingResponseAsync([new(ChatRole.User, "Return JSON.")], options).ToChatResponseAsync()
			: client.GetResponseAsync([new(ChatRole.User, "Return JSON.")], options));
		Assert.Contains("JSON", error.Message, StringComparison.Ordinal);
	}
}

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientResponseTests : ChatClientResponseTestsBase<LiteRtLmTestChatClient>;

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientStreamingTests : ChatClientStreamingTestsBase<LiteRtLmTestChatClient>;

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientUsageTests(Xunit.Abstractions.ITestOutputHelper output) : ChatClientUsageTestsBase<LiteRtLmTestChatClient>(output);

[Collection(nameof(LiteRtLmCollection))]
public class CApiChatClientJsonSchemaTests : ChatClientJsonSchemaTestsBase<LiteRtLmTestChatClient>
{
	protected override bool? RequiresExplicitJsonSchema => true;
	protected override bool SupportsBaselineSamplingOptions => true;
	protected override int? BaselineMaxOutputTokens => 512;
	protected override bool StreamsStructuredOutputIncrementally => true;

	[Fact]
	public override Task GetResponseAsync_WithJsonFormatWithoutSchema_DoesNotThrow() => CApiChatClientOptionsTests.RejectJsonAsync(false);

	[Fact]
	public override Task GetStreamingResponseAsync_WithJsonFormatWithoutSchema_DoesNotThrow() => CApiChatClientOptionsTests.RejectJsonAsync(true);

	[Fact]
	public override async Task GetResponseAsync_WithTypedPromptFallback_UsesSchemaFreeJson()
	{
		using var client = new LiteRtLmTestChatClient();
		await Assert.ThrowsAsync<NotSupportedException>(() => client.GetResponseAsync<SimpleResponse>(
			[new ChatMessage(ChatRole.User, "Return hello in the message field.")],
			useJsonSchemaResponseFormat: false));
	}
}

[CollectionDefinition(nameof(LiteRtLmEmbeddingCollection), DisableParallelization = true)]
public class LiteRtLmEmbeddingCollection;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class CApiEmbeddingGeneratorInstantiationTests : EmbeddingGeneratorInstantiationTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class CApiEmbeddingGeneratorDisposalTests : EmbeddingGeneratorDisposalTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class CApiEmbeddingGeneratorGetServiceTests : EmbeddingGeneratorGetServiceTestsBase<LiteRtLmTestEmbeddingGenerator>
{
	protected override string ExpectedProviderName => "litert-lm";
	protected override string ExpectedDefaultModelId => Path.GetFileNameWithoutExtension(LiteRtLmTestEmbeddingModels.DefaultModelPath);
}

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class CApiEmbeddingGeneratorCancellationTests : EmbeddingGeneratorCancellationTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class CApiEmbeddingGeneratorConcurrencyTests : EmbeddingGeneratorConcurrencyTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class CApiEmbeddingGeneratorGenerateTests : EmbeddingGeneratorGenerateTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class CApiEmbeddingGeneratorSimilarityTests : EmbeddingGeneratorSimilarityTestsBase<LiteRtLmTestEmbeddingGenerator>;
