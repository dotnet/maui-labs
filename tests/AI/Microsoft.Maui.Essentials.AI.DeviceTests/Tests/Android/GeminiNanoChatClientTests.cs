#if ANDROID
#pragma warning disable MEAI001 // Exercise the pinned MEAI background/continuation options.
using System.Text.Json;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

[CollectionDefinition(nameof(GeminiNanoCollection), DisableParallelization = true)]
public class GeminiNanoCollection;

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientGetServiceTests : ChatClientGetServiceTestsBase<GeminiNanoChatClient>
{
	protected override string ExpectedProviderName => "google";
	protected override string ExpectedDefaultModelId => "gemini-nano";
}

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientInstantiationTests : ChatClientInstantiationTestsBase<GeminiNanoChatClient>;

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientCancellationTests : ChatClientCancellationTestsBase<GeminiNanoChatClient>;

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoNativeFunctionCallingTests : ChatClientFunctionCallingTestsBase<GeminiNanoChatClient>
{
	// Native tool support is profile-dependent (V3 cannot register tools), so the profile is picked by capability.
	protected override bool? SupportsRequiredToolMode => false;
	protected override bool PreservesToolActivityContext => true;
	// AICore emits no function calls under a schema; the bridge lets the model call tools first.
	protected override bool SupportsStructuredOutputWithTools => true;
	protected override bool SupportsReasoningOutput => true;
	// Thinking spends the output budget before the tool call and again before the final answer.
	protected override int? ReasoningMaxOutputTokens => 2048;

	protected override IChatClient EnableFunctionCalling(GeminiNanoChatClient client, Action<ChatOptions>? configureOptions = null) =>
		client.AsBuilder().UseFunctionInvocation().ConfigureOptions(options =>
		{
			options.ModelId = GeminiNanoTestProfiles.ToolModelId;
			options.Temperature = 0;
			configureOptions?.Invoke(options);
		}).Build();

	// Gemma function-call control tokens must never leak into streamed text.
	protected override void AssertStreamingUpdate(ChatResponseUpdate update)
	{
		Assert.DoesNotContain("<ctrl42>", update.Text, StringComparison.Ordinal);
		Assert.DoesNotContain("<ctrl43>", update.Text, StringComparison.Ordinal);
	}
}

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientMessagesTests(ITestOutputHelper output) : ChatClientMessagesTestsBase<GeminiNanoChatClient>(output)
{
	// ML Kit needs conversation content and cannot consume the other standard MEAI content kinds.
	protected override bool RequiresPrompt => true;
	protected override bool RejectsUnsupportedMedia => true;
	protected override bool SupportsBinaryMedia(string mediaType) =>
		string.Equals(mediaType, "image/png", StringComparison.OrdinalIgnoreCase);
	// The model's own reasoning is dropped from Assistant history so function invocation can replay it.
	protected override bool RejectsUnsupportedStandardContent(string kind, ChatRole role) =>
		kind != "reasoning" || role != ChatRole.Assistant;
	protected override bool RejectsMisplacedFunctionContent(ChatRole role, bool isCall) => true;
	protected override bool SupportsTrailingSystemInstruction => true;
	protected override string? GetNativeSystemInstruction(IReadOnlyList<ChatMessage> messages) =>
		GeminiNanoChatClientInteropTests.NativeSystemInstruction(messages, null);
}

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientOptionsTests(ITestOutputHelper output) : ChatClientOptionsTestsBase<GeminiNanoChatClient>(output)
{
	protected override bool RejectsStatefulConversationOptions => true;
	protected override bool SupportsReasoningEffortNone => true;
	protected override string? GetNativeSystemInstruction(IReadOnlyList<ChatMessage> messages, ChatOptions options) =>
		GeminiNanoChatClientInteropTests.NativeSystemInstruction(messages, options);

	// Native structured output needs an explicit schema; schema-free JSON remains unsupported.
	[Fact]
	public override Task GetResponseAsync_WithResponseFormat_AcceptsJsonFormat() => RejectJsonAsync(false);

	// The same provider policy applies to streaming requests.
	[Fact]
	public override Task GetStreamingResponseAsync_WithResponseFormat_AcceptsJsonFormat() => RejectJsonAsync(true);

	internal static async Task RejectJsonAsync(bool streaming)
	{
		using var client = new GeminiNanoChatClient();
		var options = new ChatOptions { ResponseFormat = ChatResponseFormat.Json };
		var error = await Assert.ThrowsAsync<NotSupportedException>(() => streaming
			? client.GetStreamingResponseAsync([new(ChatRole.User, "Return JSON.")], options).ToChatResponseAsync()
			: client.GetResponseAsync([new(ChatRole.User, "Return JSON.")], options));
		Assert.Contains("JSON", error.Message, StringComparison.Ordinal);
	}

	// ML Kit's temperature range is 0...1 rather than OpenAI's 0...2.
	[Fact]
	public override async Task GetResponseAsync_WithExtremeTemperature_HandlesGracefully()
	{
		using var client = new GeminiNanoChatClient();
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.GetResponseAsync(
			[new(ChatRole.User, "Hello")], new ChatOptions { Temperature = 2 }));
	}
}

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientResponseTests : ChatClientResponseTestsBase<GeminiNanoChatClient>;

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientStreamingTests : ChatClientStreamingTestsBase<GeminiNanoChatClient>;

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientUsageTests(ITestOutputHelper output) : ChatClientUsageTestsBase<GeminiNanoChatClient>(output)
{
	// ML Kit countTokens supplies input usage only; it has no output usage report.
	protected override bool IsOutputUsageAvailable => false;
}

[Collection(nameof(GeminiNanoCollection))]
public class GeminiNanoChatClientJsonSchemaTests : ChatClientJsonSchemaTestsBase<GeminiNanoChatClient>
{
	protected override bool? RequiresExplicitJsonSchema => true;
	protected override bool SupportsBaselineSamplingOptions => true;
	// The default model (Nano V3) stops after about 40 tokens when MaxOutputTokens is unset.
	protected override int? BaselineMaxOutputTokens => 512;
	// Schema-shape scenarios cover each distinct native model that advertises structured output.
	protected override IReadOnlyList<string?> StructuredOutputModelIds => GeminiNanoTestProfiles.StructuredOutputModelIds;
	protected override bool SupportsReasoningOutput => true;
	protected override string? ReasoningModelId =>
		GeminiNanoTestProfiles.Select(ChatModelCapability.Reasoning, ChatModelCapability.StructuredOutput);
	// Thinking spends output tokens before the answer, so it needs more than the baseline.
	protected override int? ReasoningMaxOutputTokens => 2048;
	// AICore constrained decoding accepts 20 nested object levels.
	protected override int StructuredSchemaNestingDepth => 20;
	protected override bool StreamsStructuredOutputIncrementally => true;

	// ML Kit's untyped Prompt API adapter also rejects schema-free JSON.
	[Fact]
	public override Task GetResponseAsync_WithJsonFormatWithoutSchema_DoesNotThrow() =>
		GeminiNanoChatClientOptionsTests.RejectJsonAsync(false);

	// Streaming cannot supply a stronger JSON guarantee.
	[Fact]
	public override Task GetStreamingResponseAsync_WithJsonFormatWithoutSchema_DoesNotThrow() =>
		GeminiNanoChatClientOptionsTests.RejectJsonAsync(true);

	// MEAI's opt-in prompt fallback requests schema-free JSON, not plain text.
	[Fact]
	public override async Task GetResponseAsync_WithTypedPromptFallback_UsesSchemaFreeJson()
	{
		using var client = new GeminiNanoChatClient();
		await Assert.ThrowsAsync<NotSupportedException>(() => client.GetResponseAsync<SimpleResponse>(
			[new ChatMessage(ChatRole.User, "Return hello in the message field.")],
			useJsonSchemaResponseFormat: false));
	}
}

public class GeminiNanoChatClientInteropTests
{
	// ML Kit has a single SystemInstruction slot: the bridge joins the System messages it receives (options
	// instructions first) with blank lines, which NativeChatRequestTest covers on the JVM side.
	internal static string NativeSystemInstruction(IEnumerable<ChatMessage> messages, ChatOptions? options)
	{
		using var request = GeminiNanoChatClient.ToNative(messages, options);
		return string.Join("\n\n", request.GetMessages()
			.Where(message => message.Role == "system")
			.Select(message => string.Concat(message.GetParts().Select(part => part.Text))));
	}

	private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNgYPgPAAEDAQAIicLsAAAAAElFTkSuQmCC";

	[Fact]
	public void ToNative_RegisteredFunctionsCarrySchemasAndTypedHistoryWhileNoneOmitsRegistration()
	{
		var function = AIFunctionFactory.Create((string key) => key, "lookup", "Find a value.");
		ChatMessage[] messages =
		[
			new(ChatRole.User, "Find orchard."),
			new(ChatRole.Assistant, [new FunctionCallContent("call-1", "lookup", new Dictionary<string, object?> { ["key"] = "orchard" })]),
			new(ChatRole.Tool, [new FunctionResultContent("call-1", "secret")]),
		];
		var options = new ChatOptions { Tools = [function], ModelId = "gemini-nano-preview-fast" };
		using var request = GeminiNanoChatClient.ToNative(messages, options);
		using var tools = JsonDocument.Parse(request.Options.ToolsJson!);
		Assert.Equal("lookup", tools.RootElement[0].GetProperty("name").GetString());
		Assert.True(JsonElement.DeepEquals(function.JsonSchema, tools.RootElement[0].GetProperty("parameters")));
		Assert.Equal(2, request.GetMessages()[1].GetParts()[0].Kind);
		Assert.Equal(3, request.GetMessages()[2].GetParts()[0].Kind);
		options.ToolMode = new NoneChatToolMode();
		using var none = GeminiNanoChatClient.ToNative(messages, options);
		Assert.Null(none.Options.ToolsJson);
		Assert.Equal(0, none.GetMessages()[1].GetParts()[0].Kind);
		Assert.Same(function, Assert.Single(options.Tools));
	}

	// Function invocation replays the model's own reasoning; only Assistant reasoning is dropped.
	[Fact]
	public void ToNative_DropsAssistantReasoningButRejectsItElsewhere()
	{
		using var request = GeminiNanoChatClient.ToNative(
		[
			new(ChatRole.User, "hello"),
			new(ChatRole.Assistant, [new TextReasoningContent("thinking"), new TextContent("hi")]),
			new(ChatRole.Assistant, [new TextReasoningContent("only thinking")]),
			new(ChatRole.User, "again"),
		], null);
		var messages = request.GetMessages();
		Assert.Equal(4, messages.Length);
		Assert.Equal("hi", Assert.Single(messages[1].GetParts()).Text);
		Assert.Empty(messages[2].GetParts());

		Assert.Throws<NotSupportedException>(() => GeminiNanoChatClient.ToNative(
			[new(ChatRole.User, [new TextContent("hello"), new TextReasoningContent("thinking")])], null));
	}

	[Fact]
	public void ToNative_StrictToolSchemasDropOnlyClosedObjectMarkers()
	{
		var strict = new AIFunctionFactoryOptions
		{
			Name = "search",
			JsonSchemaCreateOptions = new() { TransformOptions = new() { DisallowAdditionalProperties = true } },
		};
		var function = AIFunctionFactory.Create((string query, Filter? filter) => query, strict);
		var clock = AIFunctionFactory.Create(() => "12:00",
			new AIFunctionFactoryOptions { Name = "clock", JsonSchemaCreateOptions = strict.JsonSchemaCreateOptions });
		Assert.False(function.JsonSchema.GetProperty("additionalProperties").GetBoolean());
		using var request = GeminiNanoChatClient.ToNative([new(ChatRole.User, "hello")], new ChatOptions { Tools = [function, clock] });
		var json = request.Options.ToolsJson!;
		Assert.DoesNotContain("additionalProperties", json, StringComparison.Ordinal);
		Assert.DoesNotContain("$schema", json, StringComparison.Ordinal);
		using var tools = JsonDocument.Parse(json);
		var parameters = tools.RootElement[0].GetProperty("parameters");
		Assert.True(parameters.GetProperty("properties").GetProperty("filter").GetProperty("properties").TryGetProperty("track", out _));
		Assert.Contains(parameters.GetProperty("required").EnumerateArray(), name => name.GetString() == "query");
		Assert.False(function.JsonSchema.GetProperty("additionalProperties").GetBoolean());

		// Schema-valued additionalProperties (dictionaries) stay intact so the native bridge rejects them.
		var dictionary = AIFunctionFactory.Create((Dictionary<string, int> values) => values.Count, "count");
		using var dictionaryRequest = GeminiNanoChatClient.ToNative([new(ChatRole.User, "hello")], new ChatOptions { Tools = [dictionary] });
		using var dictionaryTools = JsonDocument.Parse(dictionaryRequest.Options.ToolsJson!);
		Assert.Equal("integer", dictionaryTools.RootElement[0].GetProperty("parameters").GetProperty("properties")
			.GetProperty("values").GetProperty("additionalProperties").GetProperty("type").GetString());
	}

	public sealed record Filter(string Track);

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void NativeResponses_MapTypedFunctionCallsAndFinishReasonWithoutLeakingProtocolText(bool streaming)
	{
		var function = AIFunctionFactory.Create((string key) => key, "lookup");
		var options = new ChatOptions { Tools = [function] };
		using var native = new AndroidNative.NativeChatResponse("", [], 0, "nano-v4-fast", 12);
		native.SetFunctionCalls([new AndroidNative.NativeFunctionCall("id", "lookup", """{"key":"orchard"}""")]);
		var contents = streaming
			? GeminiNanoChatClient.CreateFinalUpdate(native, options).Contents
			: GeminiNanoChatClient.FromNative(native, options).Messages.Single().Contents;
		var call = Assert.Single(contents.OfType<FunctionCallContent>());
		Assert.Equal("id", call.CallId);
		Assert.Equal("lookup", call.Name);
		Assert.Equal("orchard", Assert.IsType<JsonElement>(call.Arguments!["key"]).GetString());
		Assert.Empty(contents.OfType<TextContent>());
		Assert.Equal(ChatFinishReason.ToolCalls, GeminiNanoChatClient.FromNative(native, options).FinishReason);
		Assert.Equal(ChatFinishReason.ToolCalls, GeminiNanoChatClient.CreateFinalUpdate(native, options).FinishReason);

		Assert.Throws<InvalidOperationException>(() => GeminiNanoChatClient.FromNative(native, null));
		native.SetFunctionCalls([
			new AndroidNative.NativeFunctionCall("id", "lookup", "{}"),
			new AndroidNative.NativeFunctionCall("id", "lookup", "{}"),
		]);
		Assert.Throws<InvalidOperationException>(() => GeminiNanoChatClient.CreateFinalUpdate(native, options));
		options.AllowMultipleToolCalls = false;
		Assert.Throws<InvalidOperationException>(() => GeminiNanoChatClient.FromNative(native, options));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CreateModelStatus_ReportsNativeToolCapabilityWithoutInferringItFromThinking(bool toolCalling)
	{
		var status = GeminiNanoChatClient.CreateModelStatus(3, thinkingAvailable: false, toolCalling);
		Assert.Equal(toolCalling, status.Capabilities!.Contains(ChatModelCapability.ToolCalling));
		Assert.DoesNotContain(ChatModelCapability.Reasoning, status.Capabilities!);
	}

	// Verify JNI DTO ordering/copying and ML Kit's separate system slot without requiring AICore.
	[Fact]
	public void ToNative_PrependsInstructionsAndPreservesMarshalledPartsWithoutMutatingOrReenumerating()
	{
		var bytes = Convert.FromBase64String(Png);
		ChatMessage[] messages =
		[
			new(ChatRole.System, "system"),
			new(ChatRole.User, [new CustomContent(), new TextContent(null), new TextContent("hello"),
				new DataContent(bytes, "image/png"), new TextContent("after image"), new CustomContent()]),
			new(ChatRole.Assistant, []),
			new(ChatRole.User, [new CustomContent()]),
			new(new ChatRole("developer"), [new HostedFileContent("ignored")]),
		];
		var enumerations = 0;
		IEnumerable<ChatMessage> Enumerate()
		{
			Assert.Equal(1, ++enumerations);
			foreach (var message in messages) yield return message;
		}
		var options = new ChatOptions { Instructions = "options" };
		using var request = GeminiNanoChatClient.ToNative(Enumerate(), options);
		var native = request.GetMessages();
		Assert.Equal(["system", "system", "user", "assistant", "user"], native.Select(message => message.Role));
		Assert.Equal("options", native[0].GetParts()[0].Text);
		Assert.Equal("system", native[1].GetParts()[0].Text);
		var parts = native[2].GetParts();
		Assert.Equal(["", "hello", null, "after image"], parts.Select(part => part.Text));
		Assert.Equal([0, 0, 1, 0], parts.Select(part => part.Kind));
		Assert.Equal(bytes, parts[2].GetImage());
		Assert.Empty(native[3].GetParts());
		Assert.Empty(native[4].GetParts());
		Assert.Equal(6, messages[1].Contents.Count);
		Assert.Equal(5, messages.Length);
		Assert.Equal("options", options.Instructions);
	}

	// The bridge consumes JSON replay text rather than registering native tools. Never invent result names.
	[Fact]
	public void ToNative_ToolReplayRetainsIdsNamesArgumentsResultsAndEncounterOrder()
	{
		using var request = GeminiNanoChatClient.ToNative(
		[
			new(ChatRole.Assistant, [new TextContent("before"),
				new FunctionCallContent("call-1", "actual-name", new Dictionary<string, object?> { ["x"] = 23 }),
				new FunctionCallContent("call-2", "second-name")]),
			new(ChatRole.Tool, [new FunctionResultContent("call-2", "second"),
				new FunctionResultContent("call-1", new Dictionary<string, object?> { ["value"] = 42 }),
				new FunctionResultContent("unmatched-call", null)]),
			new(ChatRole.User, "after"),
		], null);
		var messages = request.GetMessages();
		Assert.Equal(["assistant", "tool", "user"], messages.Select(message => message.Role));
		var calls = messages[0].GetParts();
		Assert.Equal("before", calls[0].Text);
		using var firstCall = JsonDocument.Parse(calls[1].Text!);
		Assert.Equal("function_call", firstCall.RootElement.GetProperty("type").GetString());
		Assert.Equal("call-1", firstCall.RootElement.GetProperty("callId").GetString());
		Assert.Equal("actual-name", firstCall.RootElement.GetProperty("name").GetString());
		Assert.Equal(23, firstCall.RootElement.GetProperty("arguments").GetProperty("x").GetInt32());
		using var secondCall = JsonDocument.Parse(calls[2].Text!);
		Assert.Equal("call-2", secondCall.RootElement.GetProperty("callId").GetString());
		Assert.Equal("second-name", secondCall.RootElement.GetProperty("name").GetString());
		Assert.Equal(JsonValueKind.Null, secondCall.RootElement.GetProperty("arguments").ValueKind);
		using var firstResult = JsonDocument.Parse(messages[1].GetParts()[0].Text!);
		Assert.Equal("function_result", firstResult.RootElement.GetProperty("type").GetString());
		Assert.Equal("call-2", firstResult.RootElement.GetProperty("callId").GetString());
		Assert.Equal("second", firstResult.RootElement.GetProperty("result").GetString());
		Assert.False(firstResult.RootElement.TryGetProperty("name", out _));
		using var secondResult = JsonDocument.Parse(messages[1].GetParts()[1].Text!);
		Assert.Equal("call-1", secondResult.RootElement.GetProperty("callId").GetString());
		Assert.Equal(42, secondResult.RootElement.GetProperty("result").GetProperty("value").GetInt32());
		using var unmatchedResult = JsonDocument.Parse(messages[1].GetParts()[2].Text!);
		Assert.Equal(["type", "callId", "result"],
			unmatchedResult.RootElement.EnumerateObject().Select(property => property.Name));
		Assert.Equal("unmatched-call", unmatchedResult.RootElement.GetProperty("callId").GetString());
		Assert.Equal(JsonValueKind.Null, unmatchedResult.RootElement.GetProperty("result").ValueKind);
	}

	// JNI role strings must be canonical even when the MEAI standard role used different casing.
	[Fact]
	public void ToNative_CanonicalizesCaseInsensitiveStandardRoles()
	{
		using var request = GeminiNanoChatClient.ToNative(
		[
			new(new ChatRole("SYSTEM"), "instructions"),
			new(new ChatRole("ASSISTANT"), "history"),
			new(new ChatRole("TOOL"), [new FunctionResultContent("call-1", "result")]),
			new(new ChatRole("USER"), "question"),
		], null);

		Assert.Equal(["system", "assistant", "tool", "user"],
			request.GetMessages().Select(message => message.Role));
	}

	// User and Assistant image input reaches Android's byte-array decoder boundary.
	[Theory]
	[InlineData("user", false)]
	[InlineData("user", true)]
	[InlineData("assistant", false)]
	[InlineData("assistant", true)]
	public void ToNative_EmptyOrMalformedImages_ThrowManagedArgumentException(string role, bool malformed)
	{
		var content = new DataContent(malformed ? new byte[] { 1, 2, 3 } : [], "image/png");

		Assert.Throws<ArgumentException>(() => GeminiNanoChatClient.ToNative(
			[new(new ChatRole(role), [content]), new(ChatRole.User, "Hello")], null));
	}

	// Validate identifiers only after the content is in its supported history role.
	[Theory]
	[InlineData("assistant", "call-id")]
	[InlineData("assistant", "call-name")]
	[InlineData("tool", "result-id")]
	public void ToNative_MalformedIdentifiers_RejectInSupportedRole(string role, string kind)
	{
		AIContent content = kind switch
		{
			"call-id" => new FunctionCallContent(" ", "sample"),
			"call-name" => new FunctionCallContent("call-1", " "),
			_ => new FunctionResultContent(" ", "result"),
		};

		Assert.Throws<ArgumentException>(() => GeminiNanoChatClient.ToNative(
			[new(new ChatRole(role), [content]), new(ChatRole.User, "Hello")], null));
	}

	// Unsupported representations take precedence over validating payloads the provider cannot consume.
	[Theory]
	[InlineData("uri")]
	[InlineData("hosted")]
	[InlineData("audio")]
	public void ToNative_UnsupportedRepresentation_ThrowsNotSupported(string kind)
	{
		AIContent content = kind switch
		{
			"uri" => new UriContent(new Uri("relative.png", UriKind.Relative), "image/png"),
			"hosted" => new HostedFileContent("file-1"),
			_ => new DataContent(Array.Empty<byte>(), "audio/wav"),
		};

		Assert.Throws<NotSupportedException>(() => GeminiNanoChatClient.ToNative(
			[new(ChatRole.User, [content])], null));
	}

	// Native system instructions accept text only, and tool replay has defined MEAI roles.
	[Theory]
	[InlineData("system", "image")]
	[InlineData("tool", "image")]
	[InlineData("tool", "text")]
	[InlineData("user", "call")]
	[InlineData("assistant", "result")]
	public void ToNative_UnsupportedNativeContentRole_Rejects(string role, string kind)
	{
		AIContent content = kind switch
		{
			"call" => new FunctionCallContent("call-1", "sample"),
			"result" => new FunctionResultContent("call-1", "result"),
			"text" => new TextContent("not a tool result"),
			_ => new DataContent(Convert.FromBase64String(Png), "image/png"),
		};
		Assert.Throws<NotSupportedException>(() => GeminiNanoChatClient.ToNative(
			[new(new ChatRole(role), [content]), new(ChatRole.User, "Hello")], null));
	}

	// ML Kit accepts image parts for Assistant history as well as User prompts.
	[Fact]
	public void ToNative_AssistantImages_PreserveOrderedTextAndImageParts()
	{
		var bytes = Convert.FromBase64String(Png);
		using var request = GeminiNanoChatClient.ToNative(
			[new(ChatRole.Assistant, [new TextContent("before"), new DataContent(bytes, "image/png"),
				new TextContent("after")])], null);

		var message = Assert.Single(request.GetMessages());
		Assert.Equal("assistant", message.Role);
		var parts = message.GetParts();
		Assert.Equal([0, 1, 0], parts.Select(part => part.Kind));
		Assert.Equal(["before", null, "after"], parts.Select(part => part.Text));
		Assert.Equal(bytes, parts[1].GetImage());
	}

	// Sampling, thinking, and model selection are marshalled; unsupported optional controls remain ignored.
	[Fact]
	public void ToNative_MapsNativeOptionsAndIgnoresUnsupportedOptionalControls()
	{
		using var request = GeminiNanoChatClient.ToNative([new(ChatRole.User, "hello")], new()
		{
			Temperature = 0.5f, TopK = 12, Seed = int.MinValue, MaxOutputTokens = 128,
			TopP = 0.7f, FrequencyPenalty = 0.1f, PresencePenalty = 0.1f, ModelId = "gemini-nano-preview-fast",
			StopSequences = ["stop"], AdditionalProperties = new() { ["custom"] = true },
			RawRepresentationFactory = _ => throw new InvalidOperationException("Must not invoke unsupported factory."),
			AllowBackgroundResponses = false, Reasoning = new() { Output = ReasoningOutput.Full },
		});
		Assert.Equal(0.5f, request.Options.Temperature!.FloatValue());
		Assert.Equal(12, request.Options.TopK!.IntValue());
		Assert.Equal(int.MinValue, request.Options.Seed!.IntValue());
		Assert.Equal(128, request.Options.MaxOutputTokens!.IntValue());
		Assert.True(request.Options.EnableThinking);
		Assert.Equal("gemini-nano-preview-fast", request.Options.ModelId);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("gemini-nano")]
	[InlineData("gemini-nano-full")]
	[InlineData("gemini-nano-fast")]
	[InlineData("gemini-nano-preview-full")]
	[InlineData("gemini-nano-preview-fast")]
	public void ToNative_PreservesModelIdForNativeSelection(string? modelId)
	{
		using var request = GeminiNanoChatClient.ToNative([new(ChatRole.User, "Hello")],
			new ChatOptions { ModelId = modelId });
		Assert.Equal(modelId, request.Options.ModelId);
	}

	[Theory]
	[InlineData("")]
	[InlineData("nano-v3")]
	[InlineData("nano-v4-fast")]
	[InlineData("unknown")]
	public async Task UnknownModelProfiles_RejectBeforeCallingAICore(string modelId)
	{
		using var client = new GeminiNanoChatClient();
		var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync(
			[new(ChatRole.User, "Hello")], new ChatOptions { ModelId = modelId }));
		Assert.Contains("Unsupported Gemini Nano model ID", error.Message);
		await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetStreamingResponseAsync(
			[new(ChatRole.User, "Hello")], new ChatOptions { ModelId = modelId }).ToChatResponseAsync());
		await Assert.ThrowsAsync<InvalidOperationException>(() => GeminiNanoChatClient.GetModelStatusAsync(modelId));
		await Assert.ThrowsAsync<InvalidOperationException>(() => GeminiNanoChatClient.PrepareModelAsync(modelId));
		await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (var _ in GeminiNanoChatClient.DownloadModelAsync(modelId)) { }
		});
	}

	// Java seed is Int32. Verify the checked conversion cannot wrap the MEAI Int64 input.
	[Theory]
	[InlineData(long.MinValue)]
	[InlineData(long.MaxValue)]
	public void ToNative_SeedOutsideNativeIntegerRange_Throws(long seed) =>
		Assert.Throws<OverflowException>(() => GeminiNanoChatClient.ToNative(
			[new(ChatRole.User, "hello")], new() { Seed = seed }));

	// ML Kit has no native tool registration; Auto/None, including non-singletons, must omit definitions.
	[Fact]
	public void ToNative_OptionalToolsAreIgnoredButRequiredInvocationRejects()
	{
		foreach (var mode in new ChatToolMode?[] { null, new NoneChatToolMode(), new AutoChatToolMode() })
		{
			using var request = GeminiNanoChatClient.ToNative([new(ChatRole.User, "hello")],
				new() { Tools = [new UnsupportedTool()], ToolMode = mode, AllowMultipleToolCalls = true });
			Assert.Single(request.GetMessages());
		}
		foreach (var mode in new[] { ChatToolMode.RequireAny, ChatToolMode.RequireSpecific("actual-name") })
			Assert.Throws<NotSupportedException>(() => GeminiNanoChatClient.ToNative(
				[new(ChatRole.User, "hello")], new() { ToolMode = mode }));
	}

	// ML Kit cannot honor reasoning effort or summaries; Full is gated again by native runtime capabilities.
	[Fact]
	public void ToNative_UnsupportedThinkingOptionsReject()
	{
		foreach (var reasoning in new ReasoningOptions[]
		{
			new() { Effort = ReasoningEffort.Medium }, new() { Output = ReasoningOutput.Summary },
			new() { Effort = ReasoningEffort.None, Output = ReasoningOutput.Full },
		})
			Assert.Throws<NotSupportedException>(() => GeminiNanoChatClient.ToNative(
				[new(ChatRole.User, "hello")], new() { Reasoning = reasoning }));
	}

	// These numbers are the verified ML Kit beta4 FeatureStatus constants, including ambiguous UNAVAILABLE.
	[Theory]
	[InlineData(3, ChatModelAvailability.Available)]
	[InlineData(1, ChatModelAvailability.NotReady)]
	[InlineData(2, ChatModelAvailability.Downloading)]
	[InlineData(0, ChatModelAvailability.Unavailable)]
	[InlineData(99, ChatModelAvailability.Unknown)]
	public void CreateModelStatus_MapsAvailabilityAndOnlyAdvertisesEffectiveCapabilities(int native, ChatModelAvailability expected)
	{
		foreach (var thinking in new[] { false, true })
		{
			var status = GeminiNanoChatClient.CreateModelStatus(native, thinking);
			Assert.Equal(expected, status.Availability);
			Assert.Equal(thinking ? 5 : 4, status.Capabilities!.Count);
			Assert.Contains(ChatModelCapability.Text, status.Capabilities);
			Assert.Contains(ChatModelCapability.Streaming, status.Capabilities);
			Assert.Contains(ChatModelCapability.ImageInput, status.Capabilities);
			Assert.Contains(ChatModelCapability.TokenUsage, status.Capabilities);
			Assert.Equal(thinking, status.Capabilities.Contains(ChatModelCapability.Reasoning));
			Assert.DoesNotContain(ChatModelCapability.ToolCalling, status.Capabilities);
			Assert.DoesNotContain(ChatModelCapability.StructuredOutput, status.Capabilities);
		}
	}

	// Static native operations must observe cancellation before allocating their JNI client.
	[Fact]
	public async Task ModelOperations_PreCancelled_Throw()
	{
		using var cts = new CancellationTokenSource();
		cts.Cancel();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GeminiNanoChatClient.GetModelStatusAsync(cts.Token));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (var _ in GeminiNanoChatClient.DownloadModelAsync(cts.Token))
			{
			}
		});
		await Assert.ThrowsAnyAsync<OperationCanceledException>(
			() => GeminiNanoChatClient.PrepareModelAsync(cts.Token));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(
			() => GeminiNanoChatClient.GetModelStatusAsync("gemini-nano-preview-full", cts.Token));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(
			() => GeminiNanoChatClient.PrepareModelAsync("gemini-nano-preview-full", cts.Token));
	}

	// Exercise the new Java-friendly status callback/cleanup on devices without requiring or downloading AICore models.
	[Fact]
	public async Task GetModelStatusAsync_ReadsFreshNativeSnapshots()
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		var first = await GeminiNanoChatClient.GetModelStatusAsync(timeout.Token);
		var second = await GeminiNanoChatClient.GetModelStatusAsync(timeout.Token);
		Assert.NotSame(first, second);
		foreach (var status in new[] { first, second })
		{
			Assert.True(Enum.IsDefined(status.Availability));
			Assert.Contains(ChatModelCapability.Text, status.Capabilities!);
			Assert.Contains(ChatModelCapability.Streaming, status.Capabilities!);
			Assert.Contains(ChatModelCapability.ImageInput, status.Capabilities!);
			Assert.Contains(ChatModelCapability.TokenUsage, status.Capabilities!);
		}
		// Optional capabilities depend on the model AICore serves (Nano V4 adds tools); both reads must agree.
		Assert.Equal(first.Availability, second.Availability);
		Assert.Equal(first.Capabilities, second.Capabilities);
	}

	// Preserve ML Kit's code, unmodified message, and retry delay across the Java/managed boundary.
	[Fact]
	public void NativeErrors_PreserveCodeReasonAndRetryDelay()
	{
		using var delay = Java.Lang.Long.ValueOf(321);
		using var native = new AndroidNative.NativeChatError("native details", 5, delay);
		var error = GeminiNanoChatClient.CreateNativeException(native, default);
		Assert.IsType<InvalidOperationException>(error);
		Assert.Equal(5, error.Data["MLKitErrorCode"]);
		Assert.Equal("native details", error.Data["MLKitErrorMessage"]);
		Assert.Equal(321L, error.Data["RetryDelayMilliseconds"]);
		using var cancelled = new AndroidNative.NativeChatError("cancelled", 7, null);
		Assert.IsType<OperationCanceledException>(GeminiNanoChatClient.CreateNativeException(cancelled, default));
	}

	// ML Kit supplies a model name/finish reason and countTokens input usage, but no timestamps or response/message IDs.
	[Fact]
	public void NativeResponses_DoNotInventMetadataOrUnavailableTokenCounts()
	{
		using var native = new AndroidNative.NativeChatResponse("answer", ["thought"], 0, "actual-native-model", 12);
		var response = GeminiNanoChatClient.FromNative(native, null);
		Assert.Equal("answer", response.Text);
		Assert.Equal("actual-native-model", response.ModelId);
		Assert.Null(response.CreatedAt);
		Assert.Null(response.ResponseId);
		Assert.Null(Assert.Single(response.Messages).MessageId);
		Assert.Equal(12, response.Usage!.InputTokenCount);
		Assert.Null(response.Usage.OutputTokenCount);
		Assert.Null(response.Usage.TotalTokenCount);
		var update = GeminiNanoChatClient.CreateFinalUpdate(native);
		Assert.Equal("actual-native-model", update.ModelId);
		Assert.Null(update.CreatedAt);
		Assert.Null(update.ResponseId);
		Assert.Null(update.MessageId);
		Assert.Equal(ChatFinishReason.Stop, update.FinishReason);
		var usage = Assert.IsType<UsageContent>(Assert.Single(update.Contents)).Details;
		Assert.Equal(12, usage.InputTokenCount);
		Assert.Null(usage.OutputTokenCount);
	}

	// Candidate.finishReason is nullable in ML Kit; the bridge's absence sentinel must not invent "other".
	[Theory]
	[InlineData(int.MinValue, null)]
	[InlineData(-100, "other")]
	[InlineData(1, "length")]
	[InlineData(99, "mlkit:99")]
	public void NativeResponses_PreserveAbsentAndNativeFinishReasons(int nativeReason, string? expected)
	{
		using var native = new AndroidNative.NativeChatResponse("answer", [], nativeReason, "model", 1);
		Assert.Equal(expected, GeminiNanoChatClient.FromNative(native, null).FinishReason?.Value);
		Assert.Equal(expected, GeminiNanoChatClient.CreateFinalUpdate(native).FinishReason?.Value);
	}

	private sealed class CustomContent : AIContent;
	private sealed class UnsupportedTool : AITool;
}
#endif
