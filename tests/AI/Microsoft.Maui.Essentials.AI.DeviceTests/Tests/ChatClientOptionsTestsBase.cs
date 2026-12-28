using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

/// <summary>
/// Base class for ChatClient options tests.
/// Provides common tests for any IChatClient implementation.
/// </summary>
/// <typeparam name="T">The concrete ChatClient type to test.</typeparam>
public abstract class ChatClientOptionsTestsBase<T>
	where T : class, IChatClient, new()
{
	protected ChatClientOptionsTestsBase()
	{
	}

	protected ChatClientOptionsTestsBase(ITestOutputHelper output) => Output = output;

	protected ITestOutputHelper? Output { get; }

	protected virtual bool RejectsStatefulConversationOptions => false;
	protected virtual bool RequiresExplicitJsonSchema => false;
	protected virtual bool SupportsReasoningEffortNone => false;

	/// <summary>
	/// The system instruction text the provider sends to its native API for these inputs, or null when tests can't
	/// observe the native request. Supplying it adds a model-free check that every instruction reaches the native
	/// request in order, and reports (rather than asserts) whether the live model then follows them.
	/// </summary>
	protected virtual string? GetNativeSystemInstruction(IReadOnlyList<ChatMessage> messages, ChatOptions options) => null;

	private void ConfigureSamplingOptions(ChatOptions options)
	{
		if (SupportsReasoningEffortNone && options.Temperature is not null)
			options.Reasoning = new() { Effort = ReasoningEffort.None };
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SchemaFreeJson_WhenExplicitSchemaRequired_RejectsBeforeInference(bool streaming)
	{
		if (!RequiresExplicitJsonSchema)
			return;

		using var client = new T();
		var options = new ChatOptions { ResponseFormat = ChatResponseFormat.Json };
		ChatMessage[] messages = [new(ChatRole.User, "Generate a JSON object.")];
		var error = await Assert.ThrowsAsync<NotSupportedException>(async () =>
		{
			if (streaming)
				await client.GetStreamingResponseAsync(messages, options).ToChatResponseAsync();
			else
				await client.GetResponseAsync(messages, options);
		});
		Assert.Contains("explicit JSON schema", error.Message, StringComparison.Ordinal);
	}

#pragma warning disable MEAI001 // Exercise the pinned MEAI continuation/background options.
	[Theory]
	[InlineData(nameof(ChatOptions.ContinuationToken), false)]
	[InlineData(nameof(ChatOptions.ContinuationToken), true)]
	[InlineData(nameof(ChatOptions.ConversationId), false)]
	[InlineData(nameof(ChatOptions.ConversationId), true)]
	[InlineData(nameof(ChatOptions.AllowBackgroundResponses), false)]
	[InlineData(nameof(ChatOptions.AllowBackgroundResponses), true)]
	public async Task UnsupportedConversationOptions_RejectBeforeInference(string optionName, bool streaming)
	{
		// Stateful providers need real identifiers; fabricated tokens do not test their supported paths.
		if (!RejectsStatefulConversationOptions)
			return;

		var options = new ChatOptions();
		if (optionName == nameof(ChatOptions.ContinuationToken))
			options.ContinuationToken = new TestContinuationToken();
		else if (optionName == nameof(ChatOptions.ConversationId))
			options.ConversationId = "";
		else
			options.AllowBackgroundResponses = true;
		using var client = new T();

		var error = await Assert.ThrowsAsync<NotSupportedException>(async () =>
		{
			if (streaming)
				await client.GetStreamingResponseAsync((ChatMessage[])[new(ChatRole.User, "Hello")], options).ToChatResponseAsync();
			else
				await client.GetResponseAsync((ChatMessage[])[new(ChatRole.User, "Hello")], options);
		});
		Assert.Contains(optionName, error.Message, StringComparison.Ordinal);
	}

	private sealed class TestContinuationToken : ResponseContinuationToken;
#pragma warning restore MEAI001

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetResponseAsync_WithInstructions_Succeeds()
	{
		using var client = new T();
		var response = await client.GetResponseAsync(
			(ChatMessage[])[new(ChatRole.User, "Hello")],
			new ChatOptions { Instructions = "You are a helpful assistant." });

		Assert.NotNull(response);
		Assert.NotEmpty(response.Messages);
	}

	private const string FirstInstruction = "Store ALPHA as the value of slot-one.";
	private const string SecondInstruction = "Store BETA as the value of slot-two.";

	private static (List<ChatMessage> Messages, ChatOptions Options) CreateComplementaryInstructionRequest(
		bool useOptionsInstructions, bool systemInMiddle)
	{
		var options = new ChatOptions
		{
			Instructions = useOptionsInstructions ? FirstInstruction : null
		};
		var messages = new List<ChatMessage>();
		if (!useOptionsInstructions)
			messages.Add(new(ChatRole.System, FirstInstruction));
		if (systemInMiddle)
		{
			messages.Add(new(ChatRole.User, "Acknowledge receipt of the instructions."));
			messages.Add(new(ChatRole.Assistant, "Acknowledged."));
		}
		messages.Add(new(ChatRole.System, SecondInstruction));
		messages.Add(new(ChatRole.User,
			"Reply with the value of slot-one followed by the value of slot-two, in that order, and no other text."));
		return (messages, options);
	}

	// The contract half of GetResponseAsync_WithComplementarySystemInstructions_PreservesBoth: what the provider sends.
	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(true, true)]
	public void ComplementarySystemInstructions_ReachNativeRequestInOrder(bool useOptionsInstructions, bool systemInMiddle)
	{
		var (messages, options) = CreateComplementaryInstructionRequest(useOptionsInstructions, systemInMiddle);
		var native = GetNativeSystemInstruction(messages, options);
		// Without an observable native request, the live test keeps asserting the model's answer instead.
		if (native is null)
			return;

		var first = native.IndexOf(FirstInstruction, StringComparison.Ordinal);
		var second = native.IndexOf(SecondInstruction, StringComparison.Ordinal);
		Assert.True(first >= 0, $"The first instruction is missing from the native system instruction: {native}");
		Assert.True(second > first, $"The second instruction is missing or out of order in the native system instruction: {native}");
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(true, true)]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetResponseAsync_WithComplementarySystemInstructions_PreservesBoth(
		bool useOptionsInstructions, bool systemInMiddle)
	{
		using var client = new T();
		var (messages, options) = CreateComplementaryInstructionRequest(useOptionsInstructions, systemInMiddle);
		var contractCovered = GetNativeSystemInstruction(messages, options) is not null;

		var response = await client.GetResponseAsync(messages, options);

		Assert.NotNull(response);
		Assert.NotEmpty(response.Messages);
		var scenario = $"options={useOptionsInstructions}, systemInMiddle={systemInMiddle}, model={response.ModelId}, text={response.Text}";
		ModelQuality.Check(response.Text.Contains("ALPHA", StringComparison.OrdinalIgnoreCase), contractCovered, Output,
			$"Answer uses the first system instruction ({scenario}).");
		ModelQuality.Check(response.Text.Contains("BETA", StringComparison.OrdinalIgnoreCase), contractCovered, Output,
			$"Answer uses the second system instruction ({scenario}).");
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetResponseAsync_AcceptsNullOptions()
	{
		var client = new T();
		var messages = new List<ChatMessage>
		{
			new(ChatRole.User, "Hello")
		};

		await client.GetResponseAsync(messages, options: null);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetResponseAsync_WithChatOptions_AcceptsValidOptions()
	{
		var client = new T();
		var messages = new List<ChatMessage>
		{
			new(ChatRole.User, "Hello")
		};
		var options = new ChatOptions
		{
			MaxOutputTokens = 100,
			TopK = 10,
			Seed = 42
		};

		await client.GetResponseAsync(messages, options);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public virtual async Task GetResponseAsync_WithResponseFormat_AcceptsJsonFormat()
	{
		if (RequiresExplicitJsonSchema)
			return;

		var client = new T();
		var messages = new List<ChatMessage>
		{
			new(ChatRole.User, "Generate a JSON object")
		};
		var options = new ChatOptions
		{
			ResponseFormat = ChatResponseFormat.Json
		};

		await client.GetResponseAsync(messages, options);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public virtual async Task GetResponseAsync_WithExtremeTemperature_HandlesGracefully()
	{
		var client = new T();
		var messages = new List<ChatMessage>
		{
			new(ChatRole.User, "Hello")
		};

		var options = new ChatOptions
		{
			Temperature = 2.0f
		};
		ConfigureSamplingOptions(options);

		await client.GetResponseAsync(messages, options);
	}

	[Fact]
	public virtual async Task GetResponseAsync_WithZeroMaxTokens_ThrowsException()
	{
		var client = new T();
		var messages = new List<ChatMessage>
		{
			new(ChatRole.User, "Hello")
		};
		var options = new ChatOptions
		{
			MaxOutputTokens = 0
		};

		await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync(messages, options));
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetStreamingResponseAsync_AcceptsNullOptions()
	{
		var client = new T();
		var messages = new List<ChatMessage>
		{
			new(ChatRole.User, "Hello")
		};

		await foreach (var update in client.GetStreamingResponseAsync(messages, options: null))
		{
			// Process updates
		}
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetStreamingResponseAsync_WithChatOptions_AcceptsValidOptions()
	{
		var client = new T();
		var messages = new List<ChatMessage>
		{
			new(ChatRole.User, "Hello")
		};
		var options = new ChatOptions
		{
			MaxOutputTokens = 100,
			TopK = 10,
			Seed = 42
		};

		await foreach (var update in client.GetStreamingResponseAsync(messages, options))
		{
			// Process updates
		}
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public virtual async Task GetStreamingResponseAsync_WithResponseFormat_AcceptsJsonFormat()
	{
		if (RequiresExplicitJsonSchema)
			return;

		var client = new T();
		var messages = new List<ChatMessage>
		{
			new(ChatRole.User, "Generate a JSON object")
		};
		var options = new ChatOptions
		{
			ResponseFormat = ChatResponseFormat.Json
		};

		await foreach (var update in client.GetStreamingResponseAsync(messages, options))
		{
			// Process updates
		}
	}
}
