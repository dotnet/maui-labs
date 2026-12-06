using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.AI;
using Microsoft.Maui.Essentials.AI;

namespace LiteRtLm.CApi;

/// <summary>
/// An <see cref="IChatClient"/> over a <c>.litertlm</c> model through the LiteRT-LM C API. Same request rules as
/// the Kotlin-bridge client in Microsoft.Maui.Essentials.AI.LiteRtLm: stateless (each request builds a fresh
/// native conversation from the history), tool calls returned for MEAI middleware, explicit JSON schemas
/// enforced with constrained decoding, and Required tool modes forced with the native <c>tool_choice</c>.
/// </summary>
public sealed class LiteRtLmChatClient : IChatClient
{
	private const string Name = "LiteRT-LM";
	private const int DefaultTopK = 40;
	private const float DefaultTopP = 0.95f;
	private const float DefaultTemperature = 0.8f;

	private readonly LiteRtLmBackend _backend;
	private readonly ChatClientMetadata _metadata;
	private Task<LiteRtLmEngine>? _loading;
	private readonly CancellationTokenSource _disposed = new();
	private LiteRtLmEngine? _engine;

	/// <summary>Creates a client for a <c>.litertlm</c> model file. Nothing loads until the first request or <see cref="LoadModelAsync"/>.</summary>
	/// <param name="modelPath">The absolute path of the model file; it may be created after the client.</param>
	/// <param name="backend">The hardware to run on; <see cref="LiteRtLmBackend.Default"/> uses the model's declared default.</param>
	/// <param name="maxContextTokens">
	/// The context window: prompt, history, and reply together, which sizes the KV-cache memory. It is not a reply limit
	/// (use <see cref="ChatOptions.MaxOutputTokens"/>). <see langword="null"/> uses the model's default.
	/// </param>
	public LiteRtLmChatClient(string modelPath, LiteRtLmBackend backend = LiteRtLmBackend.Default, int? maxContextTokens = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
		if (!Path.IsPathFullyQualified(modelPath))
			throw new ArgumentException("The LiteRT-LM model path must be absolute.", nameof(modelPath));
		if (!Enum.IsDefined(backend))
			throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unknown LiteRT-LM backend.");
		if (maxContextTokens is <= 0)
			throw new ArgumentOutOfRangeException(nameof(maxContextTokens), "The context window must be positive.");

		ModelPath = modelPath;
		_backend = backend;
		MaxContextTokens = maxContextTokens;
		ModelId = Path.GetFileNameWithoutExtension(modelPath);
		_metadata = new ChatClientMetadata("litert-lm", defaultModelId: ModelId);
	}

	internal string ModelPath { get; }
	internal string ModelId { get; }

	internal int? MaxContextTokens { get; }

	/// <summary>The backend the loaded model runs on, or <see langword="null"/> before it loads.</summary>
	public LiteRtLmBackend? ActiveBackend => Volatile.Read(ref _engine)?.Backend;

	internal TimeSpan? LoadTime => Volatile.Read(ref _engine)?.LoadTime;

	/// <summary>Native measurements of the last turn: time to first token and prefill/decode rates.</summary>
	internal (double? TimeToFirstTokenSeconds, double? PrefillTokensPerSecond, double? DecodeTokensPerSecond, long? PrefillTokens, long? DecodeTokens) LastTurnStats { get; private set; }

	/// <summary>Reads a model file's metadata, without loading its weights, to report whether it can run and what it supports.</summary>
	public static Task<ChatModelStatus> GetModelStatusAsync(string modelPath, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
		cancellationToken.ThrowIfCancellationRequested();
		// The package ships 64-bit natives only.
		if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture is not
			(System.Runtime.InteropServices.Architecture.Arm64 or System.Runtime.InteropServices.Architecture.X64))
			return Task.FromResult(new ChatModelStatus(ChatModelAvailability.NotSupported, []));
		if (!File.Exists(modelPath))
			return Task.FromResult(new ChatModelStatus(ChatModelAvailability.NotReady, null));
		return Task.Run(() =>
		{
			LiteRtLmModelInfo info;
			try
			{
				info = LiteRtLmModelInfo.Read(modelPath);
			}
			catch (InvalidOperationException)
			{
				return new ChatModelStatus(ChatModelAvailability.Unavailable, null);
			}
			if (!info.IsLanguageModel)
				return new ChatModelStatus(ChatModelAvailability.Unavailable, null);
			List<ChatModelCapability> capabilities =
				[ChatModelCapability.Text, ChatModelCapability.Streaming, ChatModelCapability.TokenUsage, ChatModelCapability.StructuredOutput];
			if (info.ToolCalling) capabilities.Add(ChatModelCapability.ToolCalling);
			if (info.Thinking) capabilities.Add(ChatModelCapability.Reasoning);
			if (info.Vision) capabilities.Add(ChatModelCapability.ImageInput);
			return new ChatModelStatus(ChatModelAvailability.Available, capabilities);
		}, cancellationToken);
	}

	/// <summary>Loads the model now rather than on the first request.</summary>
	public async Task LoadModelAsync(CancellationToken cancellationToken = default) =>
		await GetEngineAsync(cancellationToken).ConfigureAwait(false);

	private Task<LiteRtLmEngine> GetEngineAsync(CancellationToken cancellationToken)
	{
		ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
		// Native loading can't be interrupted: cancelling stops waiting, and the load finishes for later requests.
		lock (_disposed)
		{
			// Rechecked under the lock Dispose takes, so a load never starts after Dispose has looked for one.
			ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
			if (_loading is null || _loading.IsFaulted)
			{
				var cache = Path.Combine(Path.GetTempPath(), "litertlm");
				_loading = Task.Run(() =>
				{
					var engine = LiteRtLmEngine.Create(ModelPath, _backend, cache, MaxContextTokens);
					Volatile.Write(ref _engine, engine);
					return engine;
				}, CancellationToken.None);
			}
			return _loading.WaitAsync(cancellationToken);
		}
	}

	public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messages);
		ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
		cancellationToken.ThrowIfCancellationRequested();
		var request = Validate(messages.ToList(), options);
		var result = await GenerateAsync(request, options, null, cancellationToken).ConfigureAwait(false);
		return ToResponse(result, options);
	}

	public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
		IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messages);
		ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
		cancellationToken.ThrowIfCancellationRequested();
		var request = Validate(messages.ToList(), options);
		var includeThoughts = options?.Reasoning?.Output == ReasoningOutput.Full;
		var channel = Channel.CreateUnbounded<ChatResponseUpdate>(new() { SingleReader = true });
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		var generation = Task.Run(async () =>
		{
			try
			{
				var result = await GenerateAsync(request, options, (delta, thought) =>
				{
					if (thought && !includeThoughts)
						return;
					channel.Writer.TryWrite(thought
						? new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent(delta)]) { ModelId = ModelId }
						: new ChatResponseUpdate(ChatRole.Assistant, delta) { ModelId = ModelId });
				}, linked.Token).ConfigureAwait(false);
				var final = ToResponse(result, options, streamed: true);
				List<AIContent> contents = [.. final.Messages[0].Contents.OfType<FunctionCallContent>()];
				if (final.Usage is { } usage)
					contents.Add(new UsageContent(usage));
				channel.Writer.TryWrite(new ChatResponseUpdate
				{
					Role = ChatRole.Assistant,
					ModelId = ModelId,
					FinishReason = final.FinishReason,
					Contents = contents,
				});
				channel.Writer.TryComplete();
			}
			catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
			{
				// Report the caller's token, not the internal linked one.
				channel.Writer.TryComplete(new OperationCanceledException(exception.Message, exception, cancellationToken));
			}
			catch (Exception exception)
			{
				channel.Writer.TryComplete(exception);
			}
		}, CancellationToken.None);

		try
		{
			await foreach (var update in channel.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
				yield return update;
		}
		finally
		{
			linked.Cancel();
			await generation.ConfigureAwait(false);
		}
	}

	private async Task<LiteRtLmTurnResult> GenerateAsync(Request request, ChatOptions? options, Action<string, bool>? onDelta, CancellationToken cancellationToken)
	{
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposed.Token);
		try
		{
			var engine = await GetEngineAsync(linked.Token).ConfigureAwait(false);
			if (request.Thinking && !engine.Info.Thinking)
				throw new NotSupportedException("The LiteRT-LM model does not support thinking output.");
			if (request.ImageMediaType is { } mediaType && !engine.Info.Vision)
				throw new NotSupportedException($"The LiteRT-LM model does not accept image input ({mediaType} DataContent).");

			LiteRtLmTurnResult result;
			if (request.Schema is not null && request.Tools is not null)
			{
				// A JSON-constrained turn can't call tools: decide on tools without the schema, then constrain the answer.
				var toolTurn = await engine.RunAsync(CreateTurn(engine, request, options, schema: false), null, linked.Token).ConfigureAwait(false);
				if (toolTurn.ToolCalls.Count > 0)
				{
					if (toolTurn.Thoughts.Length > 0) onDelta?.Invoke(toolTurn.Thoughts, true);
					if (toolTurn.Text.Length > 0) onDelta?.Invoke(toolTurn.Text, false);
					result = toolTurn;
				}
				else
				{
					result = await engine.RunAsync(CreateTurn(engine, request, options, schema: true), onDelta, linked.Token).ConfigureAwait(false);
					result.PrefillTokens += toolTurn.PrefillTokens;
					result.DecodeTokens += toolTurn.DecodeTokens;
				}
			}
			else
			{
				result = await engine.RunAsync(CreateTurn(engine, request, options, schema: true), onDelta, linked.Token).ConfigureAwait(false);
			}
			LastTurnStats = (result.TimeToFirstTokenSeconds, result.PrefillTokensPerSecond, result.DecodeTokensPerSecond, result.PrefillTokens, result.DecodeTokens);
			return result;
		}
		catch (OperationCanceledException) when (_disposed.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
		{
			throw new ObjectDisposedException(GetType().FullName);
		}
		catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested && exception.CancellationToken != cancellationToken)
		{
			throw new OperationCanceledException(exception.Message, exception, cancellationToken);
		}
	}

	private static LiteRtLmTurn CreateTurn(LiteRtLmEngine engine, Request request, ChatOptions? options, bool schema)
	{
		(int, float, float, int)? sampler = null;
		if (options is not null && (options.Temperature is not null || options.TopK is not null || options.TopP is not null || options.Seed is not null))
		{
			var info = engine.Info;
			sampler = (
				options.TopK ?? (info.DefaultTopK is int k and > 0 ? k : DefaultTopK),
				options.TopP ?? (info.DefaultTopP is float p and > 0 and <= 1 ? p : DefaultTopP),
				options.Temperature ?? (info.DefaultTemperature is float t and >= 0 ? t : DefaultTemperature),
				(int)(options.Seed ?? 0));
		}
		return new LiteRtLmTurn
		{
			SystemMessageJson = request.SystemJson,
			HistoryJson = request.HistoryJson,
			MessageJson = request.MessageJson,
			ToolsJson = request.Tools,
			Sampler = sampler,
			MaxOutputTokens = options?.MaxOutputTokens,
			Thinking = request.Thinking,
			ResponseSchema = schema ? request.Schema : null,
			ToolChoiceJson = request.ToolChoice,
		};
	}

	private ChatResponse ToResponse(LiteRtLmTurnResult result, ChatOptions? options, bool streamed = false)
	{
		var calls = ToCalls(result, options);
		var contents = new List<AIContent>();
		if (!streamed)
		{
			if (options?.Reasoning?.Output == ReasoningOutput.Full && result.Thoughts.Length > 0)
				contents.Add(new TextReasoningContent(result.Thoughts));
			if (result.Text.Length > 0)
				contents.Add(new TextContent(result.Text));
		}
		contents.AddRange(calls);
		UsageDetails? usage = result.PrefillTokens is null && result.DecodeTokens is null ? null : new()
		{
			InputTokenCount = result.PrefillTokens,
			OutputTokenCount = result.DecodeTokens,
			TotalTokenCount = result.PrefillTokens + result.DecodeTokens,
		};
		return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
		{
			ModelId = ModelId,
			FinishReason = calls.Count > 0 ? ChatFinishReason.ToolCalls : null,
			Usage = usage,
		};
	}

	private static List<FunctionCallContent> ToCalls(LiteRtLmTurnResult result, ChatOptions? options)
	{
		var calls = new List<FunctionCallContent>();
		if (result.ToolCalls.Count == 0)
			return calls;
		if (options?.AllowMultipleToolCalls == false && result.ToolCalls.Count > 1)
			throw new InvalidOperationException($"{Name} returned multiple function calls when AllowMultipleToolCalls was false.");
		var names = options?.ToolMode is not NoneChatToolMode && options?.Tools is { } tools
			? tools.OfType<AIFunctionDeclaration>().Select(f => f.Name).ToHashSet(StringComparer.Ordinal)
			: [];
		foreach (var call in result.ToolCalls)
		{
			var function = call.GetProperty("function");
			var name = function.GetProperty("name").GetString();
			if (string.IsNullOrWhiteSpace(name) || !names.Contains(name))
				throw new InvalidOperationException($"{Name} returned a call to unregistered function '{name}'.");
			var arguments = function.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Object
				? args.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone(), StringComparer.Ordinal)
				: new Dictionary<string, object?>();
			calls.Add(new FunctionCallContent(Guid.NewGuid().ToString(), name, arguments));
		}
		return calls;
	}

	internal sealed record Request(string? SystemJson, string? HistoryJson, string MessageJson, string? Tools, string? ToolChoice, string? Schema, bool Thinking, string? ImageMediaType);

	internal static Request Validate(List<ChatMessage> messages, ChatOptions? options)
	{
		ValidateOptions(options);
		string? schema = null;
		if (options?.ResponseFormat is ChatResponseFormatJson format)
		{
			if (format.Schema is not { } s)
				throw new NotSupportedException($"{Name} structured output requires an explicit JSON schema; schema-free JSON and typed prompt fallback are not supported.");
			schema = s.GetRawText();
		}

		var (tools, toolChoice) = SerializeTools(options);
		var instructions = new List<string>();
		if (!string.IsNullOrWhiteSpace(options?.Instructions))
			instructions.Add(options.Instructions);
		var turns = new List<JsonObject>();
		var callNames = new Dictionary<string, string>(StringComparer.Ordinal);
		string? imageMediaType = null;

		foreach (var message in messages)
		{
			ArgumentNullException.ThrowIfNull(message);
			var role = message.Role;
			if (role != ChatRole.System && role != ChatRole.User && role != ChatRole.Assistant && role != ChatRole.Tool)
				continue;

			var content = new JsonArray();
			var calls = new JsonArray();
			var system = new System.Text.StringBuilder();
			foreach (var part in message.Contents)
			{
				ArgumentNullException.ThrowIfNull(part);
				switch (part)
				{
					case TextContent text when role == ChatRole.Tool:
						throw new NotSupportedException($"{Name} Tool history requires FunctionResultContent, not TextContent.");
					case TextContent text when role == ChatRole.System:
						system.Append(text.Text);
						break;
					case TextContent text:
						content.Add((JsonNode)new JsonObject { ["type"] = "text", ["text"] = text.Text ?? "" });
						break;
					case DataContent data:
						if (role != ChatRole.User)
							throw new NotSupportedException($"{Name} does not support DataContent media type '{data.MediaType}' in '{role}' history; in-memory images are supported only in User messages.");
						if (!data.HasTopLevelMediaType("image"))
							throw new NotSupportedException($"{Name} does not support DataContent media type '{data.MediaType}'.");
						if (data.Data.IsEmpty)
							throw new ArgumentException("Image DataContent requires a nonempty payload and a valid media type.", nameof(messages));
						content.Add((JsonNode)new JsonObject { ["type"] = "image", ["blob"] = Convert.ToBase64String(data.Data.Span) });
						imageMediaType ??= data.MediaType;
						break;
					case UriContent uri:
						throw new NotSupportedException($"{Name} does not support UriContent media type '{uri.MediaType}'; supply in-memory images.");
					case HostedFileContent:
						throw new NotSupportedException($"{Name} does not support HostedFileContent; images must be supplied as in-memory DataContent.");
					case FunctionCallContent call:
						if (role != ChatRole.Assistant)
							throw new NotSupportedException($"{Name} FunctionCallContent is supported only in Assistant history.");
						if (string.IsNullOrWhiteSpace(call.CallId) || string.IsNullOrWhiteSpace(call.Name))
							throw new ArgumentException("FunctionCallContent requires a nonempty CallId and Name.", nameof(messages));
						if (!callNames.TryAdd(call.CallId, call.Name))
							throw new ArgumentException($"Duplicate function call ID '{call.CallId}' in history.", nameof(messages));
						calls.Add((JsonNode)new JsonObject
						{
							["type"] = "function",
							["function"] = new JsonObject
							{
								["name"] = call.Name,
								["arguments"] = ToNode(call.Arguments ?? new Dictionary<string, object?>()),
							},
						});
						break;
					case FunctionResultContent result:
						if (role != ChatRole.Tool)
							throw new NotSupportedException($"{Name} FunctionResultContent is supported only in Tool history.");
						if (string.IsNullOrWhiteSpace(result.CallId))
							throw new ArgumentException("FunctionResultContent requires a nonempty CallId.", nameof(messages));
						if (!callNames.TryGetValue(result.CallId, out var name))
							throw new ArgumentException($"Tool result '{result.CallId}' has no matching function call in history.", nameof(messages));
						content.Add((JsonNode)new JsonObject { ["type"] = "tool_response", ["name"] = name, ["response"] = ToNode(result.Result) });
						break;
					// The model's own reasoning has no native input part; replayed Assistant history drops it.
					case TextReasoningContent when role == ChatRole.Assistant:
						break;
					default:
						// Standard MEAI content the runtime can't represent is an error; custom content is omitted.
						if (part.GetType().Assembly == typeof(AIContent).Assembly)
							throw new NotSupportedException($"Content type '{part.GetType().Name}' is not supported by {Name}.");
						break;
				}
			}

			if (role == ChatRole.System)
			{
				if (!string.IsNullOrWhiteSpace(system.ToString()))
					instructions.Add(system.ToString());
				continue;
			}
			if (role != ChatRole.Tool && content.Count == 0 && calls.Count == 0)
				content.Add((JsonNode)new JsonObject { ["type"] = "text", ["text"] = "" });
			var turn = new JsonObject { ["role"] = role == ChatRole.User ? "user" : role == ChatRole.Assistant ? "assistant" : "tool", ["content"] = content };
			if (calls.Count > 0)
				turn["tool_calls"] = calls;
			turns.Add(turn);
		}

		if (!turns.Any(t => (string?)t["role"] is "user" or "assistant"))
			throw new ArgumentException("At least one user or assistant message is required.", nameof(messages));
		if ((string?)turns[^1]["role"] == "assistant")
			throw new NotSupportedException($"{Name} replies to a trailing User or Tool message; the conversation ends with an Assistant message.");

		var last = turns[^1];
		turns.RemoveAt(turns.Count - 1);
		var history = new JsonArray();
		foreach (var turn in turns)
			history.Add((JsonNode)turn);

		return new Request(
			instructions.Count > 0 ? new JsonArray((JsonNode)new JsonObject { ["type"] = "text", ["text"] = string.Join("\n\n", instructions) }).ToJsonString() : null,
			history.Count > 0 ? history.ToJsonString() : null,
			last.ToJsonString(),
			tools,
			toolChoice,
			schema,
			options?.Reasoning?.Output == ReasoningOutput.Full,
			imageMediaType);
	}

	private static JsonNode? ToNode(object? value) =>
		JsonSerializer.SerializeToNode(value, AIJsonUtilities.DefaultOptions.GetTypeInfo(typeof(object)));


	private static (string? Tools, string? ToolChoice) SerializeTools(ChatOptions? options)
	{
		if (options?.ToolMode is NoneChatToolMode || options?.Tools is not { Count: > 0 } tools)
		{
			if (options?.ToolMode is RequiredChatToolMode)
				throw new ArgumentException($"{Name} required tool mode needs at least one function tool.", nameof(options));
			return (null, null);
		}

		var functions = tools.OfType<AIFunctionDeclaration>().ToArray();
		if (functions.Length == 0)
			return (null, null);
		if (functions.Any(f => string.IsNullOrWhiteSpace(f.Name)))
			throw new ArgumentException($"{Name} tool names must be nonempty.", nameof(options));
		if (functions.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != functions.Length)
			throw new ArgumentException($"{Name} tool names must be unique.", nameof(options));

		var array = new JsonArray();
		foreach (var function in functions)
		{
			array.Add((JsonNode)new JsonObject
			{
				["type"] = "function",
				["function"] = new JsonObject
				{
					["name"] = function.Name,
					["description"] = function.Description ?? "",
					["parameters"] = JsonNode.Parse(function.JsonSchema.GetRawText()),
				},
			});
		}

		string? choice = options.ToolMode switch
		{
			RequiredChatToolMode { RequiredFunctionName: { } name } when functions.Any(f => f.Name == name) =>
				new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = name } }.ToJsonString(),
			RequiredChatToolMode { RequiredFunctionName: { } name } =>
				throw new ArgumentException($"{Name} required function '{name}' is not a registered tool.", nameof(options)),
			RequiredChatToolMode => "\"required\"",
			_ => null,
		};
		return (array.ToJsonString(), choice);
	}

	private static void ValidateOptions(ChatOptions? options)
	{
		if (options is null)
			return;
		if (options.ResponseFormat is not null and not ChatResponseFormatText and not ChatResponseFormatJson)
			throw new NotSupportedException($"{Name} supports text or explicit JSON schema response formats.");
		// The official prebuilts build no tool-call constraint for tool_choice (Qwen and generic models: none;
		// Gemma: only "auto" without the separate constraint-provider library), so a Required mode can't be honored.
		if (options.ToolMode is RequiredChatToolMode && Environment.GetEnvironmentVariable("LITERTLM_REQUIRED_TOOLS") != "1")
			throw new NotSupportedException($"{Name} cannot honor required ToolMode invocation.");
		if (options.ConversationId is not null)
			throw new NotSupportedException($"{Name} does not support ConversationId.");
#pragma warning disable MEAI001
		if (options.ContinuationToken is not null)
			throw new NotSupportedException($"{Name} does not support ContinuationToken.");
		if (options.AllowBackgroundResponses == true)
			throw new NotSupportedException($"{Name} does not support AllowBackgroundResponses.");
#pragma warning restore MEAI001
		if (options.Temperature is { } temperature && (!float.IsFinite(temperature) || temperature < 0))
			throw new ArgumentOutOfRangeException(nameof(options.Temperature), $"{Name} temperature must be finite and nonnegative.");
		if (options.TopP is { } topP && (!float.IsFinite(topP) || topP is < 0 or > 1))
			throw new ArgumentOutOfRangeException(nameof(options.TopP), $"{Name} TopP must be between 0 and 1.");
		if (options.Seed is < int.MinValue or > int.MaxValue)
			throw new ArgumentOutOfRangeException(nameof(options.Seed), $"{Name} seeds are 32-bit integers.");
		if (options.TopK is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options.TopK), $"{Name} TopK must be positive.");
		if (options.MaxOutputTokens is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options.MaxOutputTokens), $"{Name} MaxOutputTokens must be positive.");
		if (options.Reasoning is { } reasoning &&
			(reasoning.Effort is not null and not ReasoningEffort.None ||
			 reasoning.Output is not null and not ReasoningOutput.None and not ReasoningOutput.Full ||
			 reasoning.Effort == ReasoningEffort.None && reasoning.Output == ReasoningOutput.Full))
			throw new NotSupportedException($"{Name} supports full thinking output, not effort levels or summaries. Set Reasoning.Output to Full without an effort level.");
	}

	object? IChatClient.GetService(Type serviceType, object? serviceKey)
	{
		ArgumentNullException.ThrowIfNull(serviceType);
		if (serviceKey is not null)
			return null;
		if (serviceType.IsInstanceOfType(this))
			return this;
		return serviceType == typeof(ChatClientMetadata) ? _metadata : null;
	}

	public void Dispose()
	{
		Task<LiteRtLmEngine>? loading;
		lock (_disposed)
		{
			if (_disposed.IsCancellationRequested)
				return;
			_disposed.Cancel();
			loading = _loading;
		}
		// Running turns observe the cancellation; the engine waits for its turn gate before it is deleted.
		try
		{
			loading?.GetAwaiter().GetResult().Dispose();
		}
		catch
		{
		}
		_engine = null;
	}
}
