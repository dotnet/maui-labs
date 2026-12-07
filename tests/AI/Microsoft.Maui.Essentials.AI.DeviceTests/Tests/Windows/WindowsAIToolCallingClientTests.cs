using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Maui.Essentials.AI;
using Xunit;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

public sealed class WindowsAIToolCallingClientTests
{
	private static ChatMessage[] User(string text) => [new(ChatRole.User, text)];

	[Fact]
	public void WithToolCalling_AddsToolCallingOnlyWhenStructuredOutputSupported()
	{
		var structured = new ChatModelStatus(
			ChatModelAvailability.Available,
			(ChatModelCapability[])[ChatModelCapability.Text, ChatModelCapability.Streaming, ChatModelCapability.StructuredOutput]);
		var withTools = WindowsAIToolCallingClient.WithToolCalling(structured);
		Assert.Equal(ChatModelAvailability.Available, withTools.Availability);
		Assert.Contains(ChatModelCapability.ToolCalling, withTools.Capabilities!);

		var textOnly = new ChatModelStatus(ChatModelAvailability.NotReady, (ChatModelCapability[])[ChatModelCapability.Text]);
		Assert.Same(textOnly, WindowsAIToolCallingClient.WithToolCalling(textOnly));
	}

	[Fact]
	public async Task Greeting_AnswersWithoutCallingTools()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"answer_without_tool"}""",
			"Hello! How can I help?");
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();
		var date = AIFunctionFactory.Create(() => "2026-12-07", "get_date", "Read current date.");

		var response = await client.GetResponseAsync(User("Hi there!"), new ChatOptions { Tools = [date] });

		Assert.Equal("Hello! How can I help?", response.Text);
		Assert.Equal(2, inner.Calls.Count);
		Assert.Equal("windows_step_select", inner.Calls[0].SchemaName);
		Assert.Null(inner.Calls[1].SchemaName);
	}

	[Fact]
	public async Task ZeroArgumentTool_SkipsArgumentPhaseAndStopsAfterSingleCallByDefault()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"get_date"}""",
			"Today is 2026-12-07.");
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();
		var invoked = 0;
		var date = AIFunctionFactory.Create(() => { invoked++; return "2026-12-07"; }, "get_date", "Read current date.");

		var response = await client.GetResponseAsync(User("What is today's date?"), new ChatOptions { Tools = [date] });

		Assert.Equal(1, invoked);
		Assert.Equal(2, inner.Calls.Count);
		Assert.Equal("Today is 2026-12-07.", response.Text);
	}

	[Fact]
	public async Task ParameterizedTool_ExtractsValuesPreservesDefaultsStripsWatermarksAndRecordsFocus()
	{
		const string watermark = "\u200B\u034F\u2060\u200B";
		var inner = new ScriptedInnerClient(
			"{" + watermark + "\"tool\":\"get_weather\"" + watermark + "}",
			"""{"focus":"weather in Paris","arguments":{"city":"Paris","units":null}}""",
			"It is sunny in Paris.");

		using var adapter = new WindowsAIToolCallingClient(inner);
		string? seenCity = null;
		string? seenUnits = null;
		var weather = AIFunctionFactory.Create(
			([Description("Target city.")] string city, [Description("Temperature units.")] string units = "celsius") =>
			{
				seenCity = city;
				seenUnits = units;
				return new { city, units, condition = "sunny" };
			},
			"get_weather",
			"Read weather for a city.");

		var rawStep = await adapter.GetResponseAsync(User("Weather in Paris?"), new ChatOptions { Tools = [weather] });
		var callContent = Assert.Single(rawStep.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
		Assert.Equal("weather in Paris", callContent.AdditionalProperties?["windows_ai.focus"]);

		var innerFull = new ScriptedInnerClient(
			"{" + watermark + "\"tool\":\"get_weather\"" + watermark + "}",
			"""{"focus":"weather in Paris","arguments":{"city":"Paris","units":null}}""",
			"It is sunny in Paris.");
		using var client = new WindowsAIToolCallingClient(innerFull).AsBuilder().UseFunctionInvocation().Build();
		var response = await client.GetResponseAsync(User("Weather in Paris?"), new ChatOptions { Tools = [weather] });

		Assert.Equal("Paris", seenCity);
		Assert.Equal("celsius", seenUnits);
		Assert.Equal("It is sunny in Paris.", response.Text);
		Assert.Equal(3, innerFull.Calls.Count);
	}

	[Fact]
	public async Task MissingRequiredArgument_ClarifiesWithoutInvokingTool()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"lookup_order"}""",
			"""{"focus":"order status","arguments":{"orderId":null}}""");
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();
		var invoked = false;
		var lookup = AIFunctionFactory.Create(
			([Description("Order ID.")] string orderId) => { invoked = true; return orderId; },
			"lookup_order",
			"Look up an order.");

		var response = await client.GetResponseAsync(
			User("Check my order status; I forgot the ID."),
			new ChatOptions { Tools = [lookup] });

		Assert.False(invoked);
		Assert.Contains("lookup_order.orderId", response.Text, StringComparison.Ordinal);
		Assert.Contains("?", response.Text, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task MissingRequiredArgument_HonorsStructuredCallerResponseFormat(bool streaming)
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"lookup_order"}""",
			"""{"focus":"order","arguments":{"orderId":null}}""",
			"""{"question":"Please share your orderId."}""");
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();
		var lookup = AIFunctionFactory.Create((string orderId) => orderId, "lookup_order", "Look up an order.");
		var callerSchema = JsonDocument.Parse("""{"type":"object","properties":{"question":{"type":"string"}},"required":["question"],"additionalProperties":false}""").RootElement.Clone();
		var options = new ChatOptions
		{
			Tools = [lookup],
			ResponseFormat = ChatResponseFormat.ForJsonSchema(callerSchema, "caller_reply"),
		};

		var response = streaming
			? await client.GetStreamingResponseAsync(User("Check my order."), options).ToChatResponseAsync()
			: await client.GetResponseAsync(User("Check my order."), options);

		Assert.Equal("""{"question":"Please share your orderId."}""", response.Text);
		Assert.Equal("caller_reply", inner.Calls[2].SchemaName);
	}

	[Fact]
	public async Task NestedSchemas_HandleMissingRequiredAndOptionalNullShellsCorrectly()
	{
		var schema = JsonDocument.Parse("""
			{
				"type": "object",
				"properties": {
					"filter": {
						"type": "object",
						"properties": { "query": { "type": "string" } },
						"required": ["query"],
						"additionalProperties": false
					},
					"limit": { "type": "integer" }
				},
				"additionalProperties": false
			}
			""").RootElement.Clone();

		var tool = AIFunctionFactory.CreateDeclaration("search_docs", "Search docs.", schema);

		// All-null optional nested object shell is omitted cleanly without clarifying its child.
		var shellInner = new ScriptedInnerClient(
			"""{"tool":"search_docs"}""",
			"""{"focus":"search","arguments":{"filter":{"query":null},"limit":5}}""");
		using var shellClient = new WindowsAIToolCallingClient(shellInner);
		var shellResponse = await shellClient.GetResponseAsync(User("Top 5 docs"), new ChatOptions { Tools = [tool] });
		var call = Assert.Single(shellResponse.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
		Assert.False(call.Arguments!.ContainsKey("filter"));
		Assert.Equal(5, ((JsonElement)call.Arguments["limit"]!).GetInt32());

		// Explicit empty nested object still clarifies its required child.
		var emptyInner = new ScriptedInnerClient(
			"""{"tool":"search_docs"}""",
			"""{"focus":"search","arguments":{"filter":{},"limit":5}}""");
		using var emptyClient = new WindowsAIToolCallingClient(emptyInner);
		var clarify = await emptyClient.GetResponseAsync(User("Search"), new ChatOptions { Tools = [tool] });
		Assert.Empty(clarify.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
		Assert.Contains("search_docs.filter.query", clarify.Text, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ThreeHopChain_ExecutesSequentiallyAndStopsWhenAllToolsUsed()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"get_country"}""",
			"""{"tool":"get_city"}""",
			"""{"focus":"Norway","arguments":{"country":"Norway"}}""",
			"""{"tool":"get_landmark"}""",
			"""{"focus":"Bergen","arguments":{"city":"Bergen"}}""",
			"Norway -> Bergen -> Bryggen (R99999)");
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();

		var trace = new List<string>();
		var country = AIFunctionFactory.Create(() =>
		{
			trace.Add("country");
			return new { country = "Norway", state = "active" };
		}, "get_country", "Get current country.");
		var city = AIFunctionFactory.Create((string country) =>
		{
			trace.Add($"city:{country}");
			return new { city = "Bergen", country };
		}, "get_city", "Get city in country.");
		var landmark = AIFunctionFactory.Create((string city) =>
		{
			trace.Add($"landmark:{city}");
			return new { city, landmark = "Bryggen", reference = "R99999" };
		}, "get_landmark", "Get landmark in city.");

		var response = await client.GetResponseAsync(
			User("Find my country, city, and landmark."),
			new ChatOptions { Tools = [country, city, landmark], AllowMultipleToolCalls = true });

		Assert.Equal(new[] { "country", "city:Norway", "landmark:Bergen" }, trace.ToArray());
		Assert.Equal("Norway -> Bergen -> Bryggen (R99999)", response.Text);
		Assert.Equal(6, inner.Calls.Count);
		Assert.Contains("Norway", inner.Calls[2].Prompt, StringComparison.Ordinal);
		Assert.Contains("Bergen", inner.Calls[4].Prompt, StringComparison.Ordinal);
	}

	[Fact]
	public async Task FanInChain_BindsMultipleUpstreamResultsIntoFinalTool()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"get_location"}""",
			"""{"tool":"get_local_time"}""",
			"""{"focus":"Reykjavik","arguments":{"location":"Reykjavik"}}""",
			"""{"tool":"get_weather"}""",
			"""{"focus":"Reykjavik at 09:42","arguments":{"location":"Reykjavik","localTime":"09:42"}}""",
			"Reykjavik at 09:42 is drizzle (R12345).");
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();

		string? boundLocation = null;
		string? boundTime = null;
		var loc = AIFunctionFactory.Create(() => new { location = "Reykjavik", station = "N17" }, "get_location", "Read location.");
		var time = AIFunctionFactory.Create((string location) => new { local_time = "09:42", calendar_date = "2026-12-07" }, "get_local_time", "Read local time.");
		var weather = AIFunctionFactory.Create((string location, string localTime) =>
		{
			boundLocation = location;
			boundTime = localTime;
			return new { location, localTime, condition = "drizzle", reportId = "R12345" };
		}, "get_weather", "Read weather for location and local time.");

		var response = await client.GetResponseAsync(
			User("Get my location, local time, and weather."),
			new ChatOptions { Tools = [loc, time, weather], AllowMultipleToolCalls = true });

		Assert.Equal("Reykjavik", boundLocation);
		Assert.Equal("09:42", boundTime);
		Assert.Contains("R12345", response.Text, StringComparison.Ordinal);
		Assert.Equal(6, inner.Calls.Count);
	}

	[Fact]
	public async Task ThreeCallCap_StopsAfterThreeCallsEvenWhenFourthToolExists()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"t1"}""",
			"""{"tool":"t2"}""",
			"""{"tool":"t3"}""",
			"Stopped at three calls.");
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();
		var tools = Enumerable.Range(1, 4).Select(i => AIFunctionFactory.Create(() => $"v{i}", $"t{i}")).ToArray();

		var response = await client.GetResponseAsync(
			User("Run tools"),
			new ChatOptions { Tools = [.. tools], AllowMultipleToolCalls = true });

		Assert.Equal("Stopped at three calls.", response.Text);
		Assert.Equal(4, inner.Calls.Count);
	}

	[Fact]
	public async Task PriorUserTurnToolCalls_DoNotBlockSameToolInNewUserTurn()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"get_date"}""",
			"Updated date.");
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();
		var date = AIFunctionFactory.Create(() => "2026-12-07", "get_date");

		ChatMessage[] history =
		[
			new(ChatRole.User, "Yesterday?"),
			new(ChatRole.Assistant, [new FunctionCallContent("old", "get_date")]),
			new(ChatRole.Tool, [new FunctionResultContent("old", "2026-12-06")]),
			new(ChatRole.Assistant, "Yesterday was Dec 6."),
			new(ChatRole.User, "And today?"),
		];

		var response = await client.GetResponseAsync(history, new ChatOptions { Tools = [date] });
		Assert.Equal("Updated date.", response.Text);
		Assert.Equal(2, inner.Calls.Count);
		Assert.Contains("2026-12-06", inner.Calls[0].Prompt, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ToolModes_EnforceAutoNoneRequireAnyAndRejectNamedRequired()
	{
		var lookup = AIFunctionFactory.Create((string orderId) => orderId, "lookup_order");
		var date = AIFunctionFactory.Create(() => "2026-12-07", "get_date");

		// NoneChatToolMode bypasses selection and preserves caller NoneChatToolMode instance.
		var noneMode = JsonSerializer.Deserialize<ChatToolMode>(JsonSerializer.Serialize<ChatToolMode>(ChatToolMode.None))!;
		var noneInner = new ScriptedInnerClient("Direct reply.");
		using var noneClient = new WindowsAIToolCallingClient(noneInner);
		var noneReply = await noneClient.GetResponseAsync(
			User("Hi"),
			new ChatOptions { Tools = [date], ToolMode = noneMode });
		Assert.Equal("Direct reply.", noneReply.Text);
		Assert.Single(noneInner.Calls);
		Assert.IsType<NoneChatToolMode>(noneInner.Calls[0].Options!.ToolMode);

		// RequireAny omits no-tool sentinel on first call, then allows stopping on second round.
		var reqMode = JsonSerializer.Deserialize<ChatToolMode>(JsonSerializer.Serialize<ChatToolMode>(ChatToolMode.RequireAny))!;
		var reqInner = new ScriptedInnerClient(
			"""{"tool":"get_date"}""",
			"""{"tool":"answer_without_tool"}""",
			"Required satisfied.");
		using var reqClient = new WindowsAIToolCallingClient(reqInner).AsBuilder().UseFunctionInvocation().Build();
		var reqReply = await reqClient.GetResponseAsync(
			User("Date"),
			new ChatOptions { Tools = [date, lookup], ToolMode = reqMode, AllowMultipleToolCalls = true });
		Assert.Equal("Required satisfied.", reqReply.Text);
		var firstChoices = reqInner.Calls[0].Schema!.Value.GetProperty("properties").GetProperty("tool").GetProperty("enum")
			.EnumerateArray().Select(e => e.GetString()!).ToArray();
		Assert.Equal(new[] { "get_date", "lookup_order" }, firstChoices);

		// RequireAny throws when required argument is missing on first step.
		var missingReqInner = new ScriptedInnerClient(
			"""{"tool":"lookup_order"}""",
			"""{"focus":"order","arguments":{"orderId":null}}""");
		using var missingReqClient = new WindowsAIToolCallingClient(missingReqInner);
		await Assert.ThrowsAsync<InvalidOperationException>(() => missingReqClient.GetResponseAsync(
			User("Order"),
			new ChatOptions { Tools = [lookup], ToolMode = ChatToolMode.RequireAny }));

		// Named Required is rejected before any model call.
		var unusedInner = new ScriptedInnerClient();
		using var namedClient = new WindowsAIToolCallingClient(unusedInner);
		await Assert.ThrowsAsync<NotSupportedException>(() => namedClient.GetResponseAsync(
			User("Date"),
			new ChatOptions { Tools = [date], ToolMode = ChatToolMode.RequireSpecific("get_date") }));
		Assert.Empty(unusedInner.Calls);
	}

	[Fact]
	public async Task SentinelCollision_DisambiguatesWhenToolUsesDefaultSentinelName()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"answer_without_tool_"}""",
			"No tool invoked.");
		using var client = new WindowsAIToolCallingClient(inner);
		var colliding = AIFunctionFactory.Create(() => "ran", "answer_without_tool", "Colliding tool name.");

		var response = await client.GetResponseAsync(User("Hi"), new ChatOptions { Tools = [colliding] });

		Assert.Equal("No tool invoked.", response.Text);
	}

	[Theory]
	[InlineData("""[]""")]
	[InlineData("""{"tool":""}""")]
	[InlineData("""{"tool":"unknown_tool"}""")]
	[InlineData("""{"tool":"get_date","extra":1}""")]
	[InlineData("""not json""")]
	public async Task MalformedSelection_FailsBeforeDispatch(string badSelection)
	{
		var inner = new ScriptedInnerClient(badSelection);
		using var client = new WindowsAIToolCallingClient(inner);
		var date = AIFunctionFactory.Create(() => "2026-12-07", "get_date");

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			client.GetResponseAsync(User("Date"), new ChatOptions { Tools = [date] }));
	}

	[Theory]
	[InlineData("""{"tool":"calc"}""", """{"focus":"x","arguments":{"value":"not-a-number"}}""")]
	[InlineData("""{"tool":"calc"}""", """{"focus":"x","arguments":{"value":5,"value":6}}""")]
	[InlineData("""{"tool":"calc"}""", """{"focus":"x","arguments":{"value":5,"unknown":1}}""")]
	[InlineData("""{"tool":"calc"}""", """{"arguments":{"value":5}}""")]
	public async Task MalformedArguments_FailBeforeDispatch(string selection, string badArgs)
	{
		var inner = new ScriptedInnerClient(selection, badArgs);
		using var client = new WindowsAIToolCallingClient(inner);
		var calc = AIFunctionFactory.Create((int value) => value, "calc");

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			client.GetResponseAsync(User("5"), new ChatOptions { Tools = [calc] }));
	}

	[Fact]
	public void SchemaValidation_EnforcesExactNumericBoundsPatternsAndUnicodeScalarLengths()
	{
		var schema = JsonDocument.Parse("""
			{
				"type": "object",
				"properties": {
					"code": { "type": "string", "minLength": 2, "maxLength": 6, "pattern": "^ORD-[0-9]{2}$" },
					"ratio": { "type": "number", "minimum": 0.0000000000000000000000000001, "maximum": 1 }
				},
				"required": ["code", "ratio"],
				"additionalProperties": false
			}
			""").RootElement;

		WindowsAIToolSchema.ValidateToolSchema(schema);

		using var valid = JsonDocument.Parse("""{"code":"ORD-42","ratio":0.5}""");
		WindowsAIToolSchema.ValidateValue(valid.RootElement, schema, "test");

		// Tiny negative number is not rounded to zero.
		using var tinyNegative = JsonDocument.Parse("""{"code":"ORD-42","ratio":-1e-40}""");
		Assert.Throws<InvalidOperationException>(() => WindowsAIToolSchema.ValidateValue(tinyNegative.RootElement, schema, "test"));

		// Non-ASCII digits rejected by ASCII digit pattern.
		using var fullWidthDigits = JsonDocument.Parse("{\"code\":\"ORD-\uFF14\uFF12\",\"ratio\":0.5}");
		Assert.Throws<InvalidOperationException>(() => WindowsAIToolSchema.ValidateValue(fullWidthDigits.RootElement, schema, "test"));

		// Unsupported format keyword rejected eagerly.
		using var formatSchema = JsonDocument.Parse("""{"type":"object","properties":{"id":{"type":"string","format":"uuid"}}}""");
		Assert.Throws<NotSupportedException>(() => WindowsAIToolSchema.ValidateToolSchema(formatSchema.RootElement));
	}

	[Fact]
	public async Task RequestAndHistoryValidation_RejectsInvalidInputsBeforePlanning()
	{
		var inner = new ScriptedInnerClient();
		using var client = new WindowsAIToolCallingClient(inner);
		var date = AIFunctionFactory.Create(() => "2026-12-07", "get_date");

		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
			client.GetResponseAsync(User("Hi"), new ChatOptions { Temperature = -0.1f }));
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
			client.GetResponseAsync(User("Hi"), new ChatOptions { TopP = 1.5f }));
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
			client.GetResponseAsync(User("Hi"), new ChatOptions { TopK = 40000 }));
		await Assert.ThrowsAsync<NotSupportedException>(() =>
			client.GetResponseAsync(User("Hi"), new ChatOptions { ResponseFormat = ChatResponseFormat.Json }));
		await Assert.ThrowsAsync<NotSupportedException>(() =>
			client.GetResponseAsync(User("Hi"), new ChatOptions { ConversationId = "conv-1" }));
		await Assert.ThrowsAsync<NotSupportedException>(() =>
			client.GetResponseAsync((ChatMessage[])[new(ChatRole.User, [new DataContent(new byte[] { 1 }, "image/png")])], new ChatOptions { Tools = [date] }));
		await Assert.ThrowsAsync<ArgumentException>(() =>
			client.GetResponseAsync((ChatMessage[])[new(ChatRole.User, [new DataContent(ReadOnlyMemory<byte>.Empty, "image/png")])], new ChatOptions { Tools = [date] }));
		await Assert.ThrowsAsync<NotSupportedException>(() =>
			client.GetResponseAsync((ChatMessage[])[new(ChatRole.User, [new FunctionCallContent("c1", "get_date")])]));
		await Assert.ThrowsAsync<NotSupportedException>(() =>
			client.GetResponseAsync((ChatMessage[])[new(ChatRole.User, "Hi"), new(ChatRole.Tool, "raw text")]));
		await Assert.ThrowsAsync<ArgumentException>(() =>
			client.GetResponseAsync((ChatMessage[])[new(ChatRole.System, "System only")]));

		Assert.Empty(inner.Calls);
	}

	[Fact]
	public async Task AnswerHistory_PreservesBlankAssistantOnlyAndUnmatchedTurnsCorrectly()
	{
		// Assistant-only matched call/result keeps Assistant prompt turn without inventing a User turn.
		var assistantOnlyInner = new ScriptedInnerClient("Shipped.");
		using var assistantOnlyClient = new WindowsAIToolCallingClient(assistantOnlyInner);
		ChatMessage[] assistantOnly =
		[
			new(ChatRole.Assistant, [new FunctionCallContent("c1", "lookup", new Dictionary<string, object?> { ["id"] = "1" })]),
			new(ChatRole.Tool, [new FunctionResultContent("c1", "shipped")]),
		];
		Assert.Equal("Shipped.", (await assistantOnlyClient.GetResponseAsync(assistantOnly)).Text);
		Assert.DoesNotContain(assistantOnlyInner.Calls[0].Messages, m => m.Role == ChatRole.User);
		Assert.Contains(assistantOnlyInner.Calls[0].Messages, m => m.Role == ChatRole.Assistant);

		// Unmatched tool result preserves original history untouched.
		var unmatchedInner = new ScriptedInnerClient("Retained.");
		using var unmatchedClient = new WindowsAIToolCallingClient(unmatchedInner);
		ChatMessage[] unmatched =
		[
			new(ChatRole.User, "Status?"),
			new(ChatRole.Tool, [new FunctionResultContent("orphan", "value")]),
		];
		Assert.Equal("Retained.", (await unmatchedClient.GetResponseAsync(unmatched)).Text);
		Assert.Equal(2, unmatchedInner.Calls[0].Messages.Count);
		Assert.Equal(ChatRole.Tool, unmatchedInner.Calls[0].Messages[1].Role);
	}

	[Fact]
	public async Task Streaming_CompletedFaultRecoversWhileCleanupFailureAbandonmentAndTimeoutQuarantine()
	{
		// 1. Ordinary completed streaming fault propagates without quarantining the client.
		var expectedFault = new InvalidOperationException("Prompt exceeded context.");
		using var faultModel = new FaultingStreamInnerClient(expectedFault, cleanupFailure: null);
		using var survivable = new WindowsAIToolCallingClient(faultModel);
		var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			survivable.GetStreamingResponseAsync(User("First")).ToChatResponseAsync());
		Assert.Same(expectedFault, thrown);
		Assert.Equal("Recovered.", (await survivable.GetResponseAsync(User("Second"))).Text);

		// 2. Cleanup failure quarantines the client.
		var cleanupFault = new InvalidOperationException("Dispose failed.");
		using var cleanupModel = new FaultingStreamInnerClient(generationFailure: null, cleanupFault);
		using var cleanupClient = new WindowsAIToolCallingClient(cleanupModel);
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			cleanupClient.GetStreamingResponseAsync(User("First")).ToChatResponseAsync());
		var disabled = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			cleanupClient.GetResponseAsync(User("Second")));
		Assert.Same(cleanupFault, disabled.InnerException);

		// 3. Early stream abandonment quarantines the client and blocks pre-created streams.
		var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var abandonModel = new HangingStreamInnerClient(release.Task, yieldFirstChunk: true);
		using var abandonClient = new WindowsAIToolCallingClient(abandonModel);
		var deferred = abandonClient.GetStreamingResponseAsync(User("Deferred"));
		var enumerator = abandonClient.GetStreamingResponseAsync(User("Active")).GetAsyncEnumerator();
		Assert.True(await enumerator.MoveNextAsync());
		await enumerator.DisposeAsync();
		await Assert.ThrowsAsync<InvalidOperationException>(() => deferred.ToChatResponseAsync());
		release.TrySetResult(false);

		// 4. Uncooperative MoveNext times out without blocking on DisposeAsync.
		var neverMove = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var timeoutModel = new HangingStreamInnerClient(neverMove.Task, yieldFirstChunk: false);
		using var timeoutClient = new WindowsAIToolCallingClient(timeoutModel, TimeSpan.FromMilliseconds(60));
		await Assert.ThrowsAsync<TimeoutException>(() =>
			timeoutClient.GetStreamingResponseAsync(User("Stall")).ToChatResponseAsync());
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			timeoutClient.GetResponseAsync(User("After timeout")));
		neverMove.TrySetResult(false);
	}

	[Fact]
	public async Task Streaming_ExecutesToolsAndAggregatesUsageAndModelId()
	{
		var inner = new ScriptedInnerClient(
			"""{"tool":"get_date"}""",
			"Streamed 2026-12-07")
		{
			PerCallTokens = 12,
		};
		using var client = new WindowsAIToolCallingClient(inner).AsBuilder().UseFunctionInvocation().Build();
		var date = AIFunctionFactory.Create(() => "2026-12-07", "get_date");

		var response = await client.GetStreamingResponseAsync(
			User("Date"),
			new ChatOptions { Tools = [date] }).ToChatResponseAsync();

		Assert.Equal("Streamed 2026-12-07", response.Text);
		Assert.Equal("test-windows-model", response.ModelId);
		Assert.NotNull(response.Usage);
		Assert.True(response.Usage!.InputTokenCount >= 12);
	}

	private sealed record RecordedCall(IReadOnlyList<ChatMessage> Messages, string Prompt, ChatOptions? Options, string? SchemaName, JsonElement? Schema);

	private sealed class ScriptedInnerClient(params string[] replies) : IChatClient
	{
		private readonly Queue<string> queue = new(replies);
		public List<RecordedCall> Calls { get; } = [];
		public int PerCallTokens { get; init; }

		public Task<ChatResponse> GetResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			var list = messages.ToList();
			var format = options?.ResponseFormat as ChatResponseFormatJson;
			var prompt = string.Join("\n", list.Select(m => m.Text));
			Calls.Add(new RecordedCall(list, prompt, options?.Clone(), format?.SchemaName, format?.Schema));
			var reply = queue.Dequeue();
			return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply))
			{
				ModelId = "test-windows-model",
				Usage = PerCallTokens > 0 ? new UsageDetails { InputTokenCount = PerCallTokens, OutputTokenCount = PerCallTokens } : null,
			});
		}

		public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			[EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			var response = await GetResponseAsync(messages, options, cancellationToken);
			foreach (var chunk in response.Text.Chunk(6))
			{
				await Task.Yield();
				yield return new ChatResponseUpdate(ChatRole.Assistant, new string(chunk)) { ModelId = response.ModelId };
			}
		}

		public object? GetService(Type serviceType, object? serviceKey = null) =>
			serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata("test", defaultModelId: "test-windows-model") : null;

		public void Dispose() { }
	}

	private sealed class FaultingStreamInnerClient(Exception? generationFailure, Exception? cleanupFailure) : IChatClient
	{
		private bool first = true;

		public Task<ChatResponse> GetResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			CancellationToken cancellationToken = default) =>
			Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Recovered.")));

		public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			var isFirst = first;
			first = false;
			return new CustomStream(isFirst ? generationFailure : null, isFirst ? cleanupFailure : null);
		}

		public object? GetService(Type serviceType, object? serviceKey = null) => null;
		public void Dispose() { }

		private sealed class CustomStream(Exception? moveError, Exception? disposeError) : IAsyncEnumerable<ChatResponseUpdate>, IAsyncEnumerator<ChatResponseUpdate>
		{
			private bool yielded;
			public ChatResponseUpdate Current => new(ChatRole.Assistant, "Ok");
			public IAsyncEnumerator<ChatResponseUpdate> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;

			public ValueTask<bool> MoveNextAsync()
			{
				if (moveError is not null)
					return ValueTask.FromException<bool>(moveError);
				if (yielded)
					return ValueTask.FromResult(false);
				yielded = true;
				return ValueTask.FromResult(true);
			}

			public ValueTask DisposeAsync() =>
				disposeError is not null ? ValueTask.FromException(disposeError) : ValueTask.CompletedTask;
		}
	}

	private sealed class HangingStreamInnerClient(Task<bool> blockTask, bool yieldFirstChunk) : IChatClient
	{
		public Task<ChatResponse> GetResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			CancellationToken cancellationToken = default) =>
			Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Ok")));

		public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
			IEnumerable<ChatMessage> messages,
			ChatOptions? options = null,
			CancellationToken cancellationToken = default) =>
			new HangingStream(blockTask, yieldFirstChunk);

		public object? GetService(Type serviceType, object? serviceKey = null) => null;
		public void Dispose() { }

		private sealed class HangingStream(Task<bool> blockTask, bool yieldFirstChunk) : IAsyncEnumerable<ChatResponseUpdate>, IAsyncEnumerator<ChatResponseUpdate>
		{
			private bool yieldedFirst;
			public ChatResponseUpdate Current => new(ChatRole.Assistant, "First");
			public IAsyncEnumerator<ChatResponseUpdate> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;

			public ValueTask<bool> MoveNextAsync()
			{
				if (yieldFirstChunk && !yieldedFirst)
				{
					yieldedFirst = true;
					return ValueTask.FromResult(true);
				}
				return new ValueTask<bool>(blockTask);
			}

			public async ValueTask DisposeAsync() => await blockTask.ConfigureAwait(false);
		}
	}
}
