using System.Numerics.Tensors;
using System.Text.Json;
using LiteRtLm.CApi;
using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

// Ported from Tests/Android/LiteRtLmChatClientTests.cs (LiteRtLmProviderTests) and LiteRtLmEmbeddingGeneratorTests.cs
// (LiteRtLmEmbeddingProviderTests). JNI-only checks are replaced by the same assertions on the C API JSON mapping:
// - CreateModelStatus_MapsAvailability (JNI NativeModelStatus) -> covered by the GetModelStatusAsync tests.
// - ToNative_* (JNI DTOs) -> the same rules asserted on the JSON the client sends.
// - NativeResponses_* / NativeErrors_* (JNI DTOs and error codes) -> the C API stream is covered end to end by the
//   shared suites; usage, call mapping and cancellation are asserted below on live responses.
// - ModelId and MaxInputTokens options no longer exist (minimal public API).
[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmProviderTests(ITestOutputHelper output)
{
	private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNgYPgPAAEDAQAIicLsAAAAAElFTkSuQmCC";

	private static string MissingModelPath => Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.litertlm");

	[Fact]
	public async Task GetModelStatusAsync_MissingFile_IsNotReady()
	{
		var status = await LiteRtLmChatClient.GetModelStatusAsync(MissingModelPath);
		Assert.Equal(ChatModelAvailability.NotReady, status.Availability);
		Assert.Null(status.Capabilities);
	}

	[Fact]
	public async Task GetModelStatusAsync_FileThatIsNotAModel_IsUnavailable()
	{
		var path = Path.Combine(Path.GetTempPath(), $"not-a-model-{Guid.NewGuid():N}.litertlm");
		await File.WriteAllTextAsync(path, "not a model");
		try
		{
			var status = await LiteRtLmChatClient.GetModelStatusAsync(path);
			Assert.Equal(ChatModelAvailability.Unavailable, status.Availability);
		}
		finally
		{
			File.Delete(path);
		}
	}

	[Fact]
	public async Task GetModelStatusAsync_PreCancelled_Throws()
	{
		using var cts = new CancellationTokenSource();
		cts.Cancel();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LiteRtLmChatClient.GetModelStatusAsync(MissingModelPath, cts.Token));
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetModelStatusAsync_ReadsCapabilitiesFromModelMetadata()
	{
		var status = await LiteRtLmChatClient.GetModelStatusAsync(LiteRtLmTestModels.DefaultModelPath);
		output.WriteLine($"{Path.GetFileName(LiteRtLmTestModels.DefaultModelPath)}: {status.Availability} [{string.Join(", ", status.Capabilities ?? [])}]");
		Assert.Equal(ChatModelAvailability.Available, status.Availability);
		Assert.Contains(ChatModelCapability.Text, status.Capabilities!);
		Assert.Contains(ChatModelCapability.Streaming, status.Capabilities!);
		Assert.Contains(ChatModelCapability.StructuredOutput, status.Capabilities!);
		Assert.Contains(ChatModelCapability.TokenUsage, status.Capabilities!);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetModelStatusAsync_EmbeddingModel_IsUnavailableForChat()
	{
		var status = await LiteRtLmChatClient.GetModelStatusAsync(LiteRtLmTestEmbeddingModels.DefaultModelPath);
		Assert.Equal(ChatModelAvailability.Unavailable, status.Availability);
	}

	[Fact]
	public void Constructor_RejectsRelativePathsAndInvalidOptions()
	{
		Assert.Throws<ArgumentException>(() => new LiteRtLmChatClient("model.litertlm"));
		Assert.Throws<ArgumentException>(() => new LiteRtLmChatClient(" "));
		Assert.Throws<ArgumentOutOfRangeException>(() => new LiteRtLmChatClient(MissingModelPath, maxContextTokens: 0));
		Assert.Throws<ArgumentOutOfRangeException>(() => new LiteRtLmChatClient(MissingModelPath, (LiteRtLmBackend)42));
	}

	[Fact]
	public void Metadata_ReportsTheModelFileName()
	{
		using var client = new LiteRtLmChatClient("/data/models/Qwen3-0.6B.litertlm");
		var metadata = client.GetService<ChatClientMetadata>()!;
		Assert.Equal("litert-lm", metadata.ProviderName);
		Assert.Equal("Qwen3-0.6B", metadata.DefaultModelId);
		Assert.Null(client.ActiveBackend);
	}

	[Fact]
	public async Task Generation_WithMissingModelFile_FailsWithoutDownloading()
	{
		using var client = new LiteRtLmChatClient(MissingModelPath);
		var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync("Hello"));
		Assert.Contains("does not exist", error.Message, StringComparison.Ordinal);
		await Assert.ThrowsAsync<InvalidOperationException>(() => client.LoadModelAsync());
		Assert.Null(client.ActiveBackend);
	}

	[Fact]
	public async Task DisposedClient_RejectsRequests()
	{
		var client = new LiteRtLmChatClient(MissingModelPath);
		client.Dispose();
		client.Dispose();
		await Assert.ThrowsAsync<ObjectDisposedException>(() => client.GetResponseAsync("Hello"));
		await Assert.ThrowsAsync<ObjectDisposedException>(() => client.LoadModelAsync());
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task LoadModelAsync_RunsOnTheDefaultBackendAndAnswers()
	{
		var stopwatch = System.Diagnostics.Stopwatch.StartNew();
		using var client = new LiteRtLmChatClient(LiteRtLmTestModels.DefaultModelPath);
		Assert.Null(client.ActiveBackend);
		await client.LoadModelAsync();
		var loaded = stopwatch.Elapsed;
		Assert.NotNull(client.ActiveBackend);
		Assert.NotEqual(LiteRtLmBackend.Default, client.ActiveBackend);

		stopwatch.Restart();
		var response = await client.GetResponseAsync("Reply with exactly one word: hello.", new ChatOptions { Temperature = 0 });
		output.WriteLine($"{client.ModelId}: {client.ActiveBackend} load {loaded.TotalSeconds:0.0}s, reply {stopwatch.Elapsed.TotalSeconds:0.0}s: {response.Text}");
		Assert.Contains("hello", response.Text, StringComparison.OrdinalIgnoreCase);
		Assert.Equal(client.ModelId, response.ModelId);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task LoadModelAsync_CancelledWhileLoading_ThrowsAndKeepsTheClientUsable()
	{
		using var client = new LiteRtLmChatClient(LiteRtLmTestModels.DefaultModelPath, LiteRtLmBackend.Cpu);
		using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
		var stopwatch = System.Diagnostics.Stopwatch.StartNew();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.LoadModelAsync(cts.Token));
		Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Cancellation took {stopwatch.Elapsed}.");

		await client.LoadModelAsync();
		Assert.Equal(LiteRtLmBackend.Cpu, client.ActiveBackend);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task CpuBackend_IsHonored()
	{
		using var client = new LiteRtLmChatClient(LiteRtLmTestModels.DefaultModelPath, LiteRtLmBackend.Cpu);
		await client.LoadModelAsync();
		Assert.Equal(LiteRtLmBackend.Cpu, client.ActiveBackend);
	}

	[Fact]
	public void Mapping_HoistsInstructionsAndMapsToolHistoryToNativeJson()
	{
		var bytes = Convert.FromBase64String(Png);
		var function = AIFunctionFactory.Create((string key) => key, "lookup", "Find a value.");
		ChatMessage[] messages =
		[
			new(ChatRole.System, "system"),
			new(ChatRole.User, [new CustomContent(), new TextContent("hello"), new DataContent(bytes, "image/png")]),
			new(ChatRole.Assistant, [new TextReasoningContent("thinking"), new TextContent("before"),
				new FunctionCallContent("call-1", "lookup", new Dictionary<string, object?> { ["key"] = "orchard" })]),
			new(ChatRole.Tool, [new FunctionResultContent("call-1", new Dictionary<string, object?> { ["value"] = 42 })]),
			new(new ChatRole("developer"), "ignored"),
		];
		var options = new ChatOptions { Instructions = "options", Tools = [function], TopP = 0.5f };
		var request = LiteRtLmChatClient.Validate([.. messages], options);

		using var system = JsonDocument.Parse(request.SystemJson!);
		Assert.Equal("options\n\nsystem", system.RootElement[0].GetProperty("text").GetString());

		using var history = JsonDocument.Parse(request.HistoryJson!);
		Assert.Equal(["user", "assistant"], history.RootElement.EnumerateArray().Select(m => m.GetProperty("role").GetString()));
		var user = history.RootElement[0].GetProperty("content");
		Assert.Equal(["text", "image"], user.EnumerateArray().Select(p => p.GetProperty("type").GetString()));
		Assert.Equal(bytes, Convert.FromBase64String(user[1].GetProperty("blob").GetString()!));
		var assistant = history.RootElement[1];
		Assert.Equal("before", Assert.Single(assistant.GetProperty("content").EnumerateArray()).GetProperty("text").GetString());
		var call = Assert.Single(assistant.GetProperty("tool_calls").EnumerateArray()).GetProperty("function");
		Assert.Equal("lookup", call.GetProperty("name").GetString());
		Assert.Equal("orchard", call.GetProperty("arguments").GetProperty("key").GetString());

		using var sent = JsonDocument.Parse(request.MessageJson);
		Assert.Equal("tool", sent.RootElement.GetProperty("role").GetString());
		var result = Assert.Single(sent.RootElement.GetProperty("content").EnumerateArray());
		Assert.Equal("tool_response", result.GetProperty("type").GetString());
		Assert.Equal("lookup", result.GetProperty("name").GetString());
		Assert.Equal(42, result.GetProperty("response").GetProperty("value").GetInt32());

		using var tools = JsonDocument.Parse(request.Tools!);
		var declared = tools.RootElement[0].GetProperty("function");
		Assert.Equal("lookup", declared.GetProperty("name").GetString());
		Assert.True(JsonElement.DeepEquals(function.JsonSchema, declared.GetProperty("parameters")));
		Assert.Null(request.Schema);
		Assert.Null(request.ToolChoice);
		Assert.Equal("image/png", request.ImageMediaType);
	}

	[Fact]
	public void Mapping_RejectsTrailingAssistantUnmatchedResultsAndRequiredTools()
	{
		Assert.Throws<NotSupportedException>(() => LiteRtLmChatClient.Validate([new(ChatRole.User, "hi"), new(ChatRole.Assistant, "Hello")], null));
		Assert.Throws<ArgumentException>(() => LiteRtLmChatClient.Validate(
			[new(ChatRole.User, "hi"), new(ChatRole.Tool, [new FunctionResultContent("missing", 1)])], null));
		Assert.Throws<ArgumentException>(() => LiteRtLmChatClient.Validate(
			[new(ChatRole.Assistant, [new FunctionCallContent("same", "a"), new FunctionCallContent("same", "b")]), new(ChatRole.User, "hi")], null));
		foreach (var mode in new[] { ChatToolMode.RequireAny, ChatToolMode.RequireSpecific("lookup") })
			Assert.Throws<NotSupportedException>(() => LiteRtLmChatClient.Validate([new(ChatRole.User, "hi")], new() { ToolMode = mode }));
		Assert.Throws<ArgumentException>(() => LiteRtLmChatClient.Validate([new(ChatRole.System, "only")], null));
	}

	[Fact]
	public void Mapping_ValidatesNativeRangesAndPassesTheSchemaUnchanged()
	{
		foreach (var options in new ChatOptions[]
		{
			new() { Temperature = -1 }, new() { Temperature = float.NaN }, new() { TopP = 1.5f }, new() { TopK = 0 },
			new() { MaxOutputTokens = 0 }, new() { Seed = long.MaxValue },
		})
			Assert.Throws<ArgumentOutOfRangeException>(() => LiteRtLmChatClient.Validate([new(ChatRole.User, "hi")], options));

		var schema = AIJsonUtilities.CreateJsonSchema(typeof(SimpleResponse));
		var request = LiteRtLmChatClient.Validate([new(ChatRole.User, "hi")],
			new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema), Temperature = 2 });
		Assert.Equal(schema.GetRawText(), request.Schema);
	}

	[Theory]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Responses_MapCallsUsageAndNoInventedMetadata(bool streaming)
	{
		var inner = LiteRtLmTestChatClient.Inner;
		var function = AIFunctionFactory.Create((string city) => "sunny", "get_weather", "Gets the weather for a city.");
		var toolOptions = new ChatOptions { Tools = [function], Temperature = 0 };
		var toolResponse = streaming
			? await inner.GetStreamingResponseAsync("What's the weather in Paris? Use the tool.", toolOptions).ToChatResponseAsync()
			: await inner.GetResponseAsync("What's the weather in Paris? Use the tool.", toolOptions);
		var call = Assert.Single(toolResponse.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
		Assert.Equal("get_weather", call.Name);
		Assert.False(string.IsNullOrEmpty(call.CallId));
		Assert.IsType<JsonElement>(call.Arguments!["city"]);
		Assert.Equal(ChatFinishReason.ToolCalls, toolResponse.FinishReason);

		var answer = streaming
			? await inner.GetStreamingResponseAsync("Say hi.", new ChatOptions { Temperature = 0, MaxOutputTokens = 16 }).ToChatResponseAsync()
			: await inner.GetResponseAsync("Say hi.", new ChatOptions { Temperature = 0, MaxOutputTokens = 16 });
		// LiteRT-LM C API 1.1.0 reports no finish reason (1.2.0 adds it).
		Assert.Null(answer.FinishReason);
		Assert.Null(answer.CreatedAt);
		Assert.True(answer.Usage!.InputTokenCount > 0);
		Assert.True(answer.Usage.OutputTokenCount > 0);
		Assert.Equal(answer.Usage.InputTokenCount + answer.Usage.OutputTokenCount, answer.Usage.TotalTokenCount);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task Cancellation_MapsToOperationCanceledAndKeepsTheClientUsable()
	{
		var inner = LiteRtLmTestChatClient.Inner;
		using var cts = new CancellationTokenSource();
		var stream = inner.GetStreamingResponseAsync("Write a long essay about rivers.", new ChatOptions { MaxOutputTokens = 1000 }, cts.Token);
		var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (var _ in stream)
				cts.Cancel();
		});
		Assert.Equal(cts.Token, error.CancellationToken);
		Assert.NotEmpty((await inner.GetResponseAsync("Say OK.", new ChatOptions { Temperature = 0, MaxOutputTokens = 8 })).Text);
	}

	private sealed class CustomContent : AIContent;

	public sealed record SimpleResponse(string Message);
}

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class LiteRtLmEmbeddingProviderTests
{
	private static string MissingModelPath => Path.Combine(Path.GetTempPath(), "missing-embedding.litertlm");

	[Fact]
	public void Constructor_RejectsRelativePathsAndInvalidOptions()
	{
		Assert.Throws<ArgumentException>(() => new LiteRtLmEmbeddingGenerator("models/embedding.litertlm"));
		Assert.Throws<ArgumentOutOfRangeException>(() => new LiteRtLmEmbeddingGenerator(MissingModelPath, (LiteRtLmBackend)42));
	}

	[Fact]
	public async Task GenerateAsync_MissingModelFile_ReportsThePath()
	{
		using var generator = new LiteRtLmEmbeddingGenerator(MissingModelPath);
		Assert.Null(generator.ActiveBackend);
		Assert.Null(generator.Dimensions);
		Assert.Equal("missing-embedding", ((IEmbeddingGenerator)generator).GetService<EmbeddingGeneratorMetadata>()!.DefaultModelId);

		var error = await Assert.ThrowsAsync<InvalidOperationException>(() => generator.GenerateAsync(["hello"]));
		Assert.Contains(MissingModelPath, error.Message);
	}

	[Fact]
	public async Task GenerateAsync_AfterDispose_ThrowsObjectDisposed()
	{
		var generator = new LiteRtLmEmbeddingGenerator(MissingModelPath);
		generator.Dispose();
		await Assert.ThrowsAsync<ObjectDisposedException>(() => generator.GenerateAsync(["hello"]));
		await Assert.ThrowsAsync<ObjectDisposedException>(() => generator.LoadModelAsync());
	}

	[Fact]
	public async Task GenerateAsync_RejectsNonPositiveDimensions()
	{
		using var generator = new LiteRtLmEmbeddingGenerator(MissingModelPath);
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
			generator.GenerateAsync(["hello"], new EmbeddingGenerationOptions { Dimensions = 0 }));
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GenerateAsync_ChatModel_ReportsItIsNotAnEmbeddingModel()
	{
		var chatModel = LiteRtLmTestModels.All.FirstOrDefault();
		Assert.NotNull(chatModel);
		using var generator = new LiteRtLmEmbeddingGenerator(chatModel);
		var error = await Assert.ThrowsAnyAsync<Exception>(() => generator.GenerateAsync(["hello"]));
		Assert.Contains("not a LiteRT-LM embedding model", error.Message);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task LoadedModel_ReportsBackendDimensionsAndMetadata()
	{
		var generator = LiteRtLmTestEmbeddingGenerator.Inner;
		await generator.LoadModelAsync();

		Assert.NotNull(generator.ActiveBackend);
		Assert.True(generator.Dimensions > 0);
		var metadata = ((IEmbeddingGenerator)generator).GetService<EmbeddingGeneratorMetadata>()!;
		Assert.Equal(generator.Dimensions, metadata.DefaultModelDimensions);

		var embedding = Assert.Single(await generator.GenerateAsync(["hello"]));
		Assert.Equal(generator.Dimensions, embedding.Vector.Length);
		Assert.Equal(generator.ModelId, embedding.ModelId);
		Assert.NotNull(embedding.CreatedAt);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GenerateAsync_IsDeterministicAndBatchMatchesSingleRequests()
	{
		var generator = LiteRtLmTestEmbeddingGenerator.Inner;
		var batch = await generator.GenerateAsync(["The cat sleeps.", "Stocks fell today."]);
		var first = Assert.Single(await generator.GenerateAsync(["The cat sleeps."]));
		var second = Assert.Single(await generator.GenerateAsync(["Stocks fell today."]));

		Assert.True(TensorPrimitives.CosineSimilarity(batch[0].Vector.Span, first.Vector.Span) > 0.999f);
		Assert.True(TensorPrimitives.CosineSimilarity(batch[1].Vector.Span, second.Vector.Span) > 0.999f);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GenerateAsync_DimensionsTruncateTheVector()
	{
		var generator = LiteRtLmTestEmbeddingGenerator.Inner;
		var embedding = Assert.Single(await generator.GenerateAsync(["hello"], new EmbeddingGenerationOptions { Dimensions = 128 }));
		Assert.Equal(128, embedding.Vector.Length);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task Normalize_ProducesUnitLengthVectors()
	{
		var generator = LiteRtLmTestEmbeddingGenerator.Inner;
		var options = new EmbeddingGenerationOptions { AdditionalProperties = new() { ["normalize"] = true } };
		var embedding = Assert.Single(await generator.GenerateAsync(["A quick brown fox."], options));
		Assert.Equal(1f, TensorPrimitives.Norm(embedding.Vector.Span), 0.01f);
	}
}
