#if ANDROID
#pragma warning disable MEAI001 // Exercise the pinned MEAI background/continuation options.
using System.Text.Json;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

/// <summary>
/// Locates the LiteRT-LM models the device tests run, in the test app's private <c>files/models</c> folder.
/// Copy a model there from a debug build with
/// <c>adb exec-in run-as com.microsoft.maui.ai.devicetests sh -c 'mkdir -p files/models; cat &gt; files/models/model.litertlm' &lt; model.litertlm</c>.
/// When the folder holds several models, <c>files/models/test-model.txt</c> names the one the shared suites use.
/// </summary>
internal static class LiteRtLmTestModels
{
	internal const string DefaultModelFileName = "Qwen3.5-0.8B_mixed48_h1024.litertlm";

	internal static string Directory =>
		Path.Combine(global::Android.App.Application.Context.FilesDir!.AbsolutePath, "models");

	internal static IReadOnlyList<string> All =>
		System.IO.Directory.Exists(Directory)
			? System.IO.Directory.GetFiles(Directory, "*.litertlm").OrderBy(path => new FileInfo(path).Length).ToArray()
			: [];

	internal static string DefaultModelPath
	{
		get
		{
			var selection = Path.Combine(Directory, "test-model.txt");
			if (File.Exists(selection) && File.ReadAllText(selection).Trim() is { Length: > 0 } name)
				return Path.Combine(Directory, name);
			return All.Count == 1 ? All[0] : Path.Combine(Directory, DefaultModelFileName);
		}
	}

	private static readonly Lazy<bool> DefaultModelSupportsImages = new(() =>
		LiteRtLmChatClient.GetModelStatusAsync(DefaultModelPath).GetAwaiter().GetResult()
			.Capabilities?.Contains(ChatModelCapability.ImageInput) == true);

	/// <summary>Whether the model the shared suites run declares vision input in its metadata.</summary>
	internal static bool SupportsImages => DefaultModelSupportsImages.Value;
}

/// <summary>
/// Binds the shared suites to one <see cref="LiteRtLmChatClient"/> for the whole run, because each client
/// loads the model's weights (seconds, and hundreds of megabytes) on its first request. Dispose only marks
/// this wrapper disposed; <see cref="LiteRtLmProviderTests"/> covers the real client's own lifetime.
/// </summary>
public sealed class LiteRtLmTestChatClient : IChatClient
{
	private static readonly Lazy<LiteRtLmChatClient> Shared = new(() => new LiteRtLmChatClient(LiteRtLmTestModels.DefaultModelPath));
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

[CollectionDefinition(nameof(LiteRtLmCollection), DisableParallelization = true)]
public class LiteRtLmCollection;

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmChatClientGetServiceTests : ChatClientGetServiceTestsBase<LiteRtLmTestChatClient>
{
	protected override string ExpectedProviderName => "litert-lm";
	protected override string ExpectedDefaultModelId => Path.GetFileNameWithoutExtension(LiteRtLmTestModels.DefaultModelPath);
}

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmChatClientInstantiationTests : ChatClientInstantiationTestsBase<LiteRtLmTestChatClient>;

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmChatClientCancellationTests : ChatClientCancellationTestsBase<LiteRtLmTestChatClient>;

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmFunctionCallingTests : ChatClientFunctionCallingTestsBase<LiteRtLmTestChatClient>
{
	// LiteRT-LM 0.20.0 forces tools only with process-wide experimental constrained decoding.
	protected override bool? SupportsRequiredToolMode => false;
	// Calls are returned to MEAI middleware, which runs them on the caller's execution context.
	protected override bool PreservesToolActivityContext => true;
	// The bridge decides on tools without the schema and constrains only the final answer.
	protected override bool SupportsStructuredOutputWithTools => true;

	protected override IChatClient EnableFunctionCalling(LiteRtLmTestChatClient client, Action<ChatOptions>? configureOptions = null) =>
		client.AsBuilder().UseFunctionInvocation().ConfigureOptions(options =>
		{
			options.Temperature ??= 0;
			configureOptions?.Invoke(options);
		}).Build();

	// Chat-template tool syntax must never leak into streamed text.
	protected override void AssertStreamingUpdate(ChatResponseUpdate update)
	{
		Assert.DoesNotContain("<tool_call>", update.Text, StringComparison.Ordinal);
		Assert.DoesNotContain("<start_function_call>", update.Text, StringComparison.Ordinal);
	}
}

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmChatClientMessagesTests : ChatClientMessagesTestsBase<LiteRtLmTestChatClient>
{
	protected override bool RequiresPrompt => true;
	protected override bool RejectsUnsupportedMedia => true;
	// LiteRT-LM accepts images only for models whose metadata declares vision input (such as Gemma 4 E2B).
	protected override bool SupportsBinaryMedia(string mediaType) =>
		LiteRtLmTestModels.SupportsImages && string.Equals(mediaType, "image/png", StringComparison.OrdinalIgnoreCase);
	// The model's own reasoning is dropped from Assistant history so function invocation can replay it.
	protected override bool RejectsUnsupportedStandardContent(string kind, ChatRole role) =>
		kind != "reasoning" || role != ChatRole.Assistant;
	protected override bool RejectsMisplacedFunctionContent(ChatRole role, bool isCall) => true;
	protected override bool SupportsTrailingSystemInstruction => true;
}

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmChatClientOptionsTests : ChatClientOptionsTestsBase<LiteRtLmTestChatClient>
{
	protected override bool RejectsStatefulConversationOptions => true;
	protected override bool SupportsReasoningEffortNone => true;

	// Constrained decoding needs an explicit schema; schema-free JSON is unsupported.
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
public class LiteRtLmChatClientResponseTests : ChatClientResponseTestsBase<LiteRtLmTestChatClient>;

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmChatClientStreamingTests : ChatClientStreamingTestsBase<LiteRtLmTestChatClient>;

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmChatClientUsageTests(ITestOutputHelper output) : ChatClientUsageTestsBase<LiteRtLmTestChatClient>(output);

[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmChatClientJsonSchemaTests : ChatClientJsonSchemaTestsBase<LiteRtLmTestChatClient>
{
	protected override bool? RequiresExplicitJsonSchema => true;
	protected override bool SupportsBaselineSamplingOptions => true;
	protected override int? BaselineMaxOutputTokens => 512;
	protected override bool StreamsStructuredOutputIncrementally => true;

	[Fact]
	public override Task GetResponseAsync_WithJsonFormatWithoutSchema_DoesNotThrow() =>
		LiteRtLmChatClientOptionsTests.RejectJsonAsync(false);

	[Fact]
	public override Task GetStreamingResponseAsync_WithJsonFormatWithoutSchema_DoesNotThrow() =>
		LiteRtLmChatClientOptionsTests.RejectJsonAsync(true);

	// MEAI's opt-in prompt fallback requests schema-free JSON, not plain text.
	[Fact]
	public override async Task GetResponseAsync_WithTypedPromptFallback_UsesSchemaFreeJson()
	{
		using var client = new LiteRtLmTestChatClient();
		await Assert.ThrowsAsync<NotSupportedException>(() => client.GetResponseAsync<SimpleResponse>(
			[new ChatMessage(ChatRole.User, "Return hello in the message field.")],
			useJsonSchemaResponseFormat: false));
	}
}

/// <summary>
/// LiteRT-LM-specific behavior: model-file status, the client's own lifetime and backend selection,
/// and the request mapping across the JNI boundary.
/// </summary>
[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmProviderTests(ITestOutputHelper output)
{
	private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNgYPgPAAEDAQAIicLsAAAAAElFTkSuQmCC";

	private static string MissingModelPath =>
		Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath, $"missing-{Guid.NewGuid():N}.litertlm");

	// The app supplies the model file; a missing file means it still has to download or copy it.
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
		var path = Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath, $"not-a-model-{Guid.NewGuid():N}.litertlm");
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
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			LiteRtLmChatClient.GetModelStatusAsync(MissingModelPath, cts.Token));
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

	[Theory]
	[InlineData(3, ChatModelAvailability.Available)]
	[InlineData(1, ChatModelAvailability.NotReady)]
	[InlineData(0, ChatModelAvailability.Unavailable)]
	[InlineData(99, ChatModelAvailability.Unknown)]
	public void CreateModelStatus_MapsAvailabilityAndModelCapabilities(int native, ChatModelAvailability expected)
	{
		using var status = new AndroidNative.NativeModelStatus(native, true, null)
		{
			ToolCallingAvailable = true,
			ImageInputAvailable = false,
		};
		var result = LiteRtLmChatClient.CreateModelStatus(status);
		Assert.Equal(expected, result.Availability);
		if (expected != ChatModelAvailability.Available)
		{
			Assert.Null(result.Capabilities);
			return;
		}
		Assert.Contains(ChatModelCapability.ToolCalling, result.Capabilities!);
		Assert.Contains(ChatModelCapability.Reasoning, result.Capabilities!);
		Assert.DoesNotContain(ChatModelCapability.ImageInput, result.Capabilities!);
	}

	[Fact]
	public void Constructor_RejectsRelativePathsAndInvalidOptions()
	{
		Assert.Throws<ArgumentException>(() => new LiteRtLmChatClient("model.litertlm"));
		Assert.Throws<ArgumentException>(() => new LiteRtLmChatClient(" "));
		Assert.Throws<ArgumentOutOfRangeException>(() => new LiteRtLmChatClient(MissingModelPath, new() { MaxContextTokens = 0 }));
		Assert.Throws<ArgumentOutOfRangeException>(() => new LiteRtLmChatClient(MissingModelPath, new() { Backend = (LiteRtLmBackend)42 }));
	}

	[Fact]
	public void Metadata_ReportsTheModelFileNameOrConfiguredModelId()
	{
		using var byFile = new LiteRtLmChatClient("/data/models/Qwen3-0.6B.litertlm");
		var metadata = byFile.GetService<ChatClientMetadata>()!;
		Assert.Equal("litert-lm", metadata.ProviderName);
		Assert.Equal("Qwen3-0.6B", metadata.DefaultModelId);
		Assert.Null(byFile.ActiveBackend);

		using var named = new LiteRtLmChatClient("/data/models/model.litertlm", new() { ModelId = "qwen3-0.6b" });
		Assert.Equal("qwen3-0.6b", named.GetService<ChatClientMetadata>()!.DefaultModelId);
	}

	// Generation never downloads: a missing file fails clearly instead of starting setup.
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

	// A client owns its engine. Default runs on the model's declared default backend; an explicit backend is used as is.
	[Theory]
	[InlineData(LiteRtLmBackend.Default)]
	[InlineData(LiteRtLmBackend.Cpu)]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task LoadModelAsync_RunsOnTheSelectedBackendAndAnswers(LiteRtLmBackend backend)
	{
		var stopwatch = System.Diagnostics.Stopwatch.StartNew();
		using var client = new LiteRtLmChatClient(LiteRtLmTestModels.DefaultModelPath, new() { Backend = backend });
		Assert.Null(client.ActiveBackend);
		await client.LoadModelAsync();
		var loaded = stopwatch.Elapsed;
		Assert.NotNull(client.ActiveBackend);
		Assert.NotEqual(LiteRtLmBackend.Default, client.ActiveBackend);
		if (backend != LiteRtLmBackend.Default)
			Assert.Equal(backend, client.ActiveBackend);

		stopwatch.Restart();
		var response = await client.GetResponseAsync("Reply with exactly one word: hello.", new ChatOptions { Temperature = 0 });
		output.WriteLine($"{client.ModelId}: {client.ActiveBackend} load {loaded.TotalSeconds:0.0}s, reply {stopwatch.Elapsed.TotalSeconds:0.0}s: {response.Text}");
		Assert.Contains("hello", response.Text, StringComparison.OrdinalIgnoreCase);
		Assert.Equal(client.ModelId, response.ModelId);
	}

	// Native loading can't be interrupted: the caller stops waiting, and the load still completes for later requests.
	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task LoadModelAsync_CancelledWhileLoading_ThrowsAndKeepsTheClientUsable()
	{
		using var client = new LiteRtLmChatClient(LiteRtLmTestModels.DefaultModelPath, new() { Backend = LiteRtLmBackend.Cpu });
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
		using var client = new LiteRtLmChatClient(LiteRtLmTestModels.DefaultModelPath, new() { Backend = LiteRtLmBackend.Cpu });
		await client.LoadModelAsync();
		Assert.Equal(LiteRtLmBackend.Cpu, client.ActiveBackend);
	}

	[Fact]
	public void ToNative_HoistsInstructionsAndMapsToolHistoryWithNativeKinds()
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
		var request = AndroidChatMapping.LiteRtLm.ToNativeRequest(messages, new ChatOptions { Instructions = "options", Tools = [function], TopP = 0.5f });
		using var native = request.Request;
		var nativeMessages = native.GetMessages();
		Assert.Equal(["system", "system", "user", "assistant", "tool"], nativeMessages.Select(message => message.Role));
		Assert.Equal("options", nativeMessages[0].GetParts()[0].Text);
		Assert.Equal([0, 1], nativeMessages[2].GetParts().Select(part => part.Kind));
		Assert.Equal(bytes, nativeMessages[2].GetParts()[1].GetImage());
		Assert.Equal([0, 2], nativeMessages[3].GetParts().Select(part => part.Kind));
		using var call = JsonDocument.Parse(nativeMessages[3].GetParts()[1].Text!);
		Assert.Equal("call-1", call.RootElement.GetProperty("callId").GetString());
		Assert.Equal("lookup", call.RootElement.GetProperty("name").GetString());
		Assert.Equal(3, Assert.Single(nativeMessages[4].GetParts()).Kind);
		using var tools = JsonDocument.Parse(native.Options.ToolsJson!);
		Assert.True(JsonElement.DeepEquals(function.JsonSchema, tools.RootElement[0].GetProperty("parameters")));
		Assert.Equal(0.5f, request.TopP!.FloatValue());
		Assert.Null(request.Schema);
	}

	[Fact]
	public void ToNative_RejectsTrailingAssistantUnmatchedResultsAndRequiredTools()
	{
		Assert.Throws<NotSupportedException>(() => AndroidChatMapping.LiteRtLm.ToNativeRequest(
			[new(ChatRole.User, "hi"), new(ChatRole.Assistant, "Hello")], null));
		Assert.Throws<ArgumentException>(() => AndroidChatMapping.LiteRtLm.ToNativeRequest(
			[new(ChatRole.User, "hi"), new(ChatRole.Tool, [new FunctionResultContent("missing", 1)])], null));
		Assert.Throws<ArgumentException>(() => AndroidChatMapping.LiteRtLm.ToNativeRequest(
			[new(ChatRole.Assistant, [new FunctionCallContent("same", "a"), new FunctionCallContent("same", "b")]),
				new(ChatRole.User, "hi")], null));
		foreach (var mode in new[] { ChatToolMode.RequireAny, ChatToolMode.RequireSpecific("lookup") })
			Assert.Throws<NotSupportedException>(() => AndroidChatMapping.LiteRtLm.ToNativeRequest([new(ChatRole.User, "hi")], new() { ToolMode = mode }));
		Assert.Throws<ArgumentException>(() => AndroidChatMapping.LiteRtLm.ToNativeRequest([new(ChatRole.System, "only")], null));
	}

	[Fact]
	public void ToNative_ValidatesNativeRangesAndPassesTheSchemaUnchanged()
	{
		foreach (var options in new ChatOptions[]
		{
			new() { Temperature = -1 }, new() { Temperature = float.NaN }, new() { TopP = 1.5f }, new() { TopK = 0 },
			new() { MaxOutputTokens = 0 }, new() { Seed = long.MaxValue },
		})
			Assert.Throws<ArgumentOutOfRangeException>(() => AndroidChatMapping.LiteRtLm.ToNativeRequest([new(ChatRole.User, "hi")], options));

		var schema = AIJsonUtilities.CreateJsonSchema(typeof(SimpleResponse));
		var request = AndroidChatMapping.LiteRtLm.ToNativeRequest([new(ChatRole.User, "hi")],
			new() { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema), Temperature = 2 });
		using var native = request.Request;
		Assert.Equal(schema.GetRawText(), request.Schema);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void NativeResponses_MapCallsUsageAndNoInventedMetadata(bool streaming)
	{
		var function = AIFunctionFactory.Create((string key) => key, "lookup");
		var options = new ChatOptions { Tools = [function] };
		using var native = new AndroidNative.NativeChatResponse("", [], int.MinValue, "Qwen3-0.6B", 12) { OutputTokens = 3 };
		native.SetFunctionCalls([new AndroidNative.NativeFunctionCall("id", "lookup", """{"key":"orchard"}""")]);
		IList<AIContent> contents = streaming
			? AndroidChatMapping.LiteRtLm.CreateFinalUpdate(native, options).Contents
			: AndroidChatMapping.LiteRtLm.FromNative(native, options).Messages.Single().Contents;
		var call = Assert.Single(contents.OfType<FunctionCallContent>());
		Assert.Equal("orchard", Assert.IsType<JsonElement>(call.Arguments!["key"]).GetString());
		Assert.Throws<InvalidOperationException>(() => AndroidChatMapping.LiteRtLm.FromNative(native, null));

		using var answer = new AndroidNative.NativeChatResponse("answer", [], int.MinValue, "Qwen3-0.6B", 12) { OutputTokens = 3 };
		var response = AndroidChatMapping.LiteRtLm.FromNative(answer, null);
		Assert.Null(response.FinishReason);
		Assert.Null(response.ResponseId);
		Assert.Null(response.CreatedAt);
		Assert.Equal(12, response.Usage!.InputTokenCount);
		Assert.Equal(3, response.Usage.OutputTokenCount);
		Assert.Equal(15, response.Usage.TotalTokenCount);

		using var unknown = new AndroidNative.NativeChatResponse("answer", [], int.MinValue, "Qwen3-0.6B", -1);
		Assert.Null(AndroidChatMapping.LiteRtLm.FromNative(unknown, null).Usage);
		Assert.Empty(AndroidChatMapping.LiteRtLm.CreateFinalUpdate(unknown).Contents);
	}

	[Fact]
	public void NativeErrors_MapCancellationAndUnsupportedRequests()
	{
		using var cancelled = new AndroidNative.NativeChatError("cancelled", 7, null);
		Assert.IsType<OperationCanceledException>(LiteRtLmChatClient.CreateNativeException(cancelled, default));
		using var unsupported = new AndroidNative.NativeChatError("no thinking", 3, null);
		Assert.IsType<NotSupportedException>(LiteRtLmChatClient.CreateNativeException(unsupported, default));
		using var failed = new AndroidNative.NativeChatError("native details", 0, null);
		var error = Assert.IsType<InvalidOperationException>(LiteRtLmChatClient.CreateNativeException(failed, default));
		Assert.Contains("native details", error.Message, StringComparison.Ordinal);
	}

	private sealed class CustomContent : AIContent;

	public sealed record SimpleResponse(string Message);
}
#endif
