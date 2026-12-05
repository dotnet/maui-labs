using LiteRtLm.CApi;
using Microsoft.Extensions.AI;
using Xunit;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

// Binds the shared provider suites (linked from the device test project) to the C API client on any OS.
// Models come from LITERTLM_CHAT_MODEL / LITERTLM_EMBEDDING_MODEL, or ~/litert-spike/models.
internal static class CApiTestModels
{
	private static string Folder => Environment.GetEnvironmentVariable("LITERTLM_MODELS")
		?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "litert-spike", "models");

	internal static string ChatModelPath => Environment.GetEnvironmentVariable("LITERTLM_CHAT_MODEL") ?? Path.Combine(Folder, "Qwen3.5-0.8B.litertlm");

	internal static string EmbeddingModelPath => Environment.GetEnvironmentVariable("LITERTLM_EMBEDDING_MODEL") ?? Path.Combine(Folder, "embeddinggemma-2-text-270m.litertlm");

	internal static LiteRtLmBackend Backend =>
		Enum.TryParse<LiteRtLmBackend>(Environment.GetEnvironmentVariable("LITERTLM_BACKEND"), true, out var backend) ? backend : LiteRtLmBackend.Default;

	internal static bool SupportsImages => LiteRtLmModelInfo.Read(ChatModelPath).Vision;
}

/// <summary>Shares one loaded client across the run; Dispose only marks the wrapper disposed.</summary>
public sealed class CApiTestChatClient : IChatClient
{
	private static readonly Lazy<LiteRtLmChatClient> Shared = new(() => new LiteRtLmChatClient(CApiTestModels.ChatModelPath, new() { Backend = CApiTestModels.Backend }));
	private int _disposed;

	internal static LiteRtLmChatClient Inner => Shared.Value;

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

public sealed class CApiTestEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
	private static readonly Lazy<LiteRtLmEmbeddingGenerator> Shared = new(() => new LiteRtLmEmbeddingGenerator(CApiTestModels.EmbeddingModelPath, new() { Backend = CApiTestModels.Backend }));
	private int _disposed;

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

[CollectionDefinition(nameof(CApiCollection), DisableParallelization = true)]
public class CApiCollection;

[Collection(nameof(CApiCollection))]
public class CApiChatClientGetServiceTests : ChatClientGetServiceTestsBase<CApiTestChatClient>
{
	protected override string ExpectedProviderName => "litert-lm";
	protected override string ExpectedDefaultModelId => Path.GetFileNameWithoutExtension(CApiTestModels.ChatModelPath);
}

[Collection(nameof(CApiCollection))]
public class CApiChatClientInstantiationTests : ChatClientInstantiationTestsBase<CApiTestChatClient>;

[Collection(nameof(CApiCollection))]
public class CApiChatClientCancellationTests : ChatClientCancellationTestsBase<CApiTestChatClient>;

[Collection(nameof(CApiCollection))]
public class CApiFunctionCallingTests : ChatClientFunctionCallingTestsBase<CApiTestChatClient>
{
	// The official prebuilts can't constrain tool calls (see the spike write-up), so Required modes are rejected.
	protected override bool? SupportsRequiredToolMode => Environment.GetEnvironmentVariable("LITERTLM_REQUIRED_TOOLS") == "1" ? true : false;
	protected override bool PreservesToolActivityContext => true;
	protected override bool SupportsStructuredOutputWithTools => true;

	protected override IChatClient EnableFunctionCalling(CApiTestChatClient client, Action<ChatOptions>? configureOptions = null) =>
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

[Collection(nameof(CApiCollection))]
public class CApiChatClientMessagesTests : ChatClientMessagesTestsBase<CApiTestChatClient>
{
	protected override bool RequiresPrompt => true;
	protected override bool RejectsUnsupportedMedia => true;
	protected override bool SupportsBinaryMedia(string mediaType) =>
		CApiTestModels.SupportsImages && string.Equals(mediaType, "image/png", StringComparison.OrdinalIgnoreCase);
	protected override bool RejectsUnsupportedStandardContent(string kind, ChatRole role) =>
		kind != "reasoning" || role != ChatRole.Assistant;
	protected override bool RejectsMisplacedFunctionContent(ChatRole role, bool isCall) => true;
	protected override bool SupportsTrailingSystemInstruction => true;
}

[Collection(nameof(CApiCollection))]
public class CApiChatClientOptionsTests : ChatClientOptionsTestsBase<CApiTestChatClient>
{
	protected override bool RejectsStatefulConversationOptions => true;
	protected override bool SupportsReasoningEffortNone => true;

	[Fact]
	public override Task GetResponseAsync_WithResponseFormat_AcceptsJsonFormat() => RejectJsonAsync(false);

	[Fact]
	public override Task GetStreamingResponseAsync_WithResponseFormat_AcceptsJsonFormat() => RejectJsonAsync(true);

	internal static async Task RejectJsonAsync(bool streaming)
	{
		using var client = new CApiTestChatClient();
		var options = new ChatOptions { ResponseFormat = ChatResponseFormat.Json };
		var error = await Assert.ThrowsAsync<NotSupportedException>(() => streaming
			? client.GetStreamingResponseAsync([new(ChatRole.User, "Return JSON.")], options).ToChatResponseAsync()
			: client.GetResponseAsync([new(ChatRole.User, "Return JSON.")], options));
		Assert.Contains("JSON", error.Message, StringComparison.Ordinal);
	}
}

[Collection(nameof(CApiCollection))]
public class CApiChatClientResponseTests : ChatClientResponseTestsBase<CApiTestChatClient>;

[Collection(nameof(CApiCollection))]
public class CApiChatClientStreamingTests : ChatClientStreamingTestsBase<CApiTestChatClient>;

[Collection(nameof(CApiCollection))]
public class CApiChatClientUsageTests(Xunit.Abstractions.ITestOutputHelper output) : ChatClientUsageTestsBase<CApiTestChatClient>(output);

[Collection(nameof(CApiCollection))]
public class CApiChatClientJsonSchemaTests : ChatClientJsonSchemaTestsBase<CApiTestChatClient>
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
		using var client = new CApiTestChatClient();
		await Assert.ThrowsAsync<NotSupportedException>(() => client.GetResponseAsync<SimpleResponse>(
			[new ChatMessage(ChatRole.User, "Return hello in the message field.")],
			useJsonSchemaResponseFormat: false));
	}
}

[CollectionDefinition(nameof(CApiEmbeddingCollection), DisableParallelization = true)]
public class CApiEmbeddingCollection;

[Collection(nameof(CApiEmbeddingCollection))]
public class CApiEmbeddingGeneratorInstantiationTests : EmbeddingGeneratorInstantiationTestsBase<CApiTestEmbeddingGenerator>;

[Collection(nameof(CApiEmbeddingCollection))]
public class CApiEmbeddingGeneratorDisposalTests : EmbeddingGeneratorDisposalTestsBase<CApiTestEmbeddingGenerator>;

[Collection(nameof(CApiEmbeddingCollection))]
public class CApiEmbeddingGeneratorGetServiceTests : EmbeddingGeneratorGetServiceTestsBase<CApiTestEmbeddingGenerator>
{
	protected override string ExpectedProviderName => "litert-lm";
	protected override string ExpectedDefaultModelId => Path.GetFileNameWithoutExtension(CApiTestModels.EmbeddingModelPath);
}

[Collection(nameof(CApiEmbeddingCollection))]
public class CApiEmbeddingGeneratorCancellationTests : EmbeddingGeneratorCancellationTestsBase<CApiTestEmbeddingGenerator>;

[Collection(nameof(CApiEmbeddingCollection))]
public class CApiEmbeddingGeneratorConcurrencyTests : EmbeddingGeneratorConcurrencyTestsBase<CApiTestEmbeddingGenerator>;

[Collection(nameof(CApiEmbeddingCollection))]
public class CApiEmbeddingGeneratorGenerateTests : EmbeddingGeneratorGenerateTestsBase<CApiTestEmbeddingGenerator>;

[Collection(nameof(CApiEmbeddingCollection))]
public class CApiEmbeddingGeneratorSimilarityTests : EmbeddingGeneratorSimilarityTestsBase<CApiTestEmbeddingGenerator>;
