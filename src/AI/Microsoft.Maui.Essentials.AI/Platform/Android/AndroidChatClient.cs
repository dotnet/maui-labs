using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

/// <summary>
/// The shared <see cref="IChatClient"/> for on-device Android providers. It runs requests through a provider's
/// Kotlin bridge and maps Microsoft.Extensions.AI requests and responses to the shared bridge DTOs
/// (<c>NativeModels.kt</c>).
/// </summary>
/// <remarks>
/// The public provider clients delegate to a subclass. The request flow, mapping, validation, and response
/// rules are shared; a subclass starts native generation and overrides only the hooks where its runtime
/// genuinely differs. Messages name the provider so errors stay actionable.
/// </remarks>
internal abstract class AndroidChatClient : IChatClient
{
	internal const int TextPart = 0;
	internal const int ImagePart = 1;
	internal const int FunctionCallPart = 2;
	internal const int FunctionResultPart = 3;

	private readonly string _finishReasonPrefix;
	private readonly string _objectName;
	private readonly ChatClientMetadata _metadata;
	private int _disposed;

	/// <param name="displayName">The provider name used in error messages.</param>
	/// <param name="finishReasonPrefix">The prefix for native finish reasons without an MEAI equivalent.</param>
	/// <param name="publicType">The public client type, named in <see cref="ObjectDisposedException"/>.</param>
	/// <param name="metadata">The metadata the public client reports.</param>
	protected AndroidChatClient(string displayName, string finishReasonPrefix, Type publicType, ChatClientMetadata metadata)
	{
		DisplayName = displayName;
		_finishReasonPrefix = finishReasonPrefix;
		_objectName = publicType.FullName!;
		_metadata = metadata;
	}

	/// <summary>Gets the provider name used in error messages.</summary>
	internal string DisplayName { get; }

	/// <summary>Starts native generation for a mapped request and reports through the callback.</summary>
	protected abstract AndroidNative.NativeCancellation StartGeneration(
		AndroidNative.NativeChatRequest request, ChatOptions? options, bool streaming, AndroidNative.INativeChatCallback callback);

	/// <summary>Cancels native work and releases native resources.</summary>
	protected abstract void CloseNative();

	/// <summary>Creates the managed exception for a native error.</summary>
	internal abstract Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken);

	/// <summary>Applies provider settings to a mapped request, such as a validated response schema.</summary>
	protected virtual void ConfigureRequest(AndroidNative.NativeChatRequest request, string? responseSchema)
	{
	}

	public async Task<ChatResponse> GetResponseAsync(
		IEnumerable<ChatMessage> messages,
		ChatOptions? options = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messages);
		cancellationToken.ThrowIfCancellationRequested();
		ThrowIfDisposed();

		using var request = ToNative(messages, options);
		using var callback = new AndroidChatResponseCallback(this, cancellationToken);
		using var cancellation = StartGeneration(request, options, streaming: false, callback);
		using var registration = cancellationToken.Register(() => cancellation.Cancel());

		var nativeResponse = await callback.Response.ConfigureAwait(false);
		return FromNative(nativeResponse, options);
	}

	public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
		IEnumerable<ChatMessage> messages,
		ChatOptions? options = null,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messages);
		cancellationToken.ThrowIfCancellationRequested();
		ThrowIfDisposed();

		AndroidNative.NativeCancellation? nativeCancellation = null;
		AndroidStreamingChatCallback? callback = null;
		try
		{
			using var request = ToNative(messages, options);
			var channel = Channel.CreateUnbounded<ChatResponseUpdate>(new()
			{
				SingleReader = true,
				SingleWriter = false,
			});

			callback = new AndroidStreamingChatCallback(this, channel.Writer, options, cancellationToken);
			nativeCancellation = StartGeneration(request, options, streaming: true, callback);
			using var registration = cancellationToken.Register(() => nativeCancellation.Cancel());

			await foreach (var update in channel.Reader.ReadAllAsync().ConfigureAwait(false))
				yield return update;
		}
		finally
		{
			if (nativeCancellation is not null && callback is not null)
			{
				nativeCancellation.Cancel();
				await callback.Terminated.ConfigureAwait(false);
			}

			nativeCancellation?.Dispose();
			callback?.Dispose();
		}
	}

	// The public client answers for its own type; this reports only shared services.
	public object? GetService(Type serviceType, object? serviceKey = null)
	{
		ArgumentNullException.ThrowIfNull(serviceType);
		return serviceKey is null && serviceType == typeof(ChatClientMetadata) ? _metadata : null;
	}

	/// <summary>Cancels outstanding requests and releases native resources.</summary>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
			return;

		CloseNative();
		// Keep the Java peer alive for requests racing with Dispose; the bridge
		// rejects them after Close and its peer is released by normal GC.
	}

	internal void ThrowIfDisposed()
	{
		if (Volatile.Read(ref _disposed) != 0)
			throw new ObjectDisposedException(_objectName);
	}

	/// <summary>Gets a value indicating whether images may appear in Assistant history as well as User messages.</summary>
	protected virtual bool AllowsAssistantImages => false;

	/// <summary>Gets a value indicating whether the image part carries its media type in its text slot.</summary>
	protected virtual bool SendsImageMediaType => false;

	/// <summary>
	/// Gets a value indicating whether tool history always uses native call and result parts, with every result
	/// answering an earlier call. Otherwise native parts are used only while tools are registered and history
	/// is replayed as JSON text.
	/// </summary>
	protected virtual bool AlwaysUsesNativeToolHistory => false;

	/// <summary>Gets a value indicating whether a conversation may end with an Assistant message.</summary>
	protected virtual bool AllowsTrailingAssistant => true;

	/// <summary>Selects the registered tools that the provider can describe to the model.</summary>
	protected virtual IEnumerable<AIFunctionDeclaration> SelectFunctions(IEnumerable<AITool> tools) =>
		tools.OfType<AIFunctionDeclaration>();

	/// <summary>Gets the parameter schema sent for a function.</summary>
	protected virtual JsonElement GetFunctionSchema(AIFunctionDeclaration function) => function.JsonSchema;

	/// <summary>Gets the JSON schema sent for structured output, after the explicit-schema check.</summary>
	protected virtual string GetResponseSchema(ChatResponseFormatJson format, JsonElement schema) => schema.GetRawText();

	/// <summary>Gets the model ID passed to the native runtime.</summary>
	protected virtual string? GetNativeModelId(ChatOptions? options) => options?.ModelId;

	/// <summary>Validates sampling ranges, which differ between runtimes.</summary>
	protected abstract void ValidateSampling(ChatOptions options);

	internal AndroidNative.NativeChatRequest ToNative(IEnumerable<ChatMessage> messages, ChatOptions? options)
	{
		ArgumentNullException.ThrowIfNull(messages);
		ValidateOptions(options);
		var responseSchema = GetConstraintSchema(options);

		var toolsJson = SerializeTools(options);
		var nativeTools = AlwaysUsesNativeToolHistory || toolsJson is not null;
		var callIds = AlwaysUsesNativeToolHistory ? new HashSet<string>(StringComparer.Ordinal) : null;
		var nativeMessages = new List<AndroidNative.NativeChatMessage>();
		ChatRole? lastTurn = null;
		var hasPrompt = false;

		if (!string.IsNullOrWhiteSpace(options?.Instructions))
			nativeMessages.Add(new("system", [new(TextPart, options.Instructions, null)]));

		foreach (var message in messages)
		{
			ArgumentNullException.ThrowIfNull(message);

			if (message.Role != ChatRole.System && message.Role != ChatRole.User &&
				message.Role != ChatRole.Assistant && message.Role != ChatRole.Tool)
				continue;

			nativeMessages.Add(ToNative(message, nativeTools, callIds));
			hasPrompt |= message.Role == ChatRole.User || message.Role == ChatRole.Assistant;
			if (message.Role != ChatRole.System)
				lastTurn = message.Role;
		}

		if (!hasPrompt)
			throw new ArgumentException("At least one user or assistant message is required.", nameof(messages));
		if (!AllowsTrailingAssistant && lastTurn == ChatRole.Assistant)
			throw new NotSupportedException($"{DisplayName} replies to a trailing User or Tool message; the conversation ends with an Assistant message.");

		var nativeOptions = new AndroidNative.NativeChatOptions(
			options?.Temperature is { } temperature ? Java.Lang.Float.ValueOf(temperature) : null,
			options?.TopK is { } topK ? Java.Lang.Integer.ValueOf(topK) : null,
			options?.Seed is { } seed ? Java.Lang.Integer.ValueOf(checked((int)seed)) : null,
			options?.MaxOutputTokens is { } maxOutputTokens ? Java.Lang.Integer.ValueOf(maxOutputTokens) : null,
			enableThinking: options?.Reasoning?.Output == ReasoningOutput.Full,
			modelId: GetNativeModelId(options))
		{
			ToolsJson = toolsJson,
		};
		var request = new AndroidNative.NativeChatRequest(nativeMessages.ToArray(), nativeOptions);
		try
		{
			ConfigureRequest(request, responseSchema);
		}
		catch
		{
			request.Dispose();
			throw;
		}
		return request;
	}

	internal string? GetConstraintSchema(ChatOptions? options)
	{
		if (options?.ResponseFormat is not ChatResponseFormatJson format)
			return null;
		if (format.Schema is not { } schema)
			throw new NotSupportedException($"{DisplayName} structured output requires an explicit JSON schema; schema-free JSON and typed prompt fallback are not supported.");

		return GetResponseSchema(format, schema);
	}

	private string? SerializeTools(ChatOptions? options)
	{
		if (options?.ToolMode is NoneChatToolMode || options?.Tools is not { Count: > 0 } tools)
			return null;

		var functions = SelectFunctions(tools).ToArray();
		if (functions.Length == 0)
			return null;
		if (functions.Any(function => string.IsNullOrWhiteSpace(function.Name)))
			throw new ArgumentException($"{DisplayName} tool names must be nonempty.", nameof(options));
		if (functions.Select(function => function.Name).Distinct(StringComparer.Ordinal).Count() != functions.Length)
			throw new ArgumentException($"{DisplayName} tool names must be unique.", nameof(options));

		using var buffer = new MemoryStream();
		using (var writer = new Utf8JsonWriter(buffer))
		{
			writer.WriteStartArray();
			foreach (var function in functions)
			{
				writer.WriteStartObject();
				writer.WriteString("name", function.Name);
				writer.WriteString("description", function.Description ?? "");
				writer.WritePropertyName("parameters");
				GetFunctionSchema(function).WriteTo(writer);
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
		}
		return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
	}

	private AndroidNative.NativeChatMessage ToNative(ChatMessage message, bool nativeTools, HashSet<string>? callIds)
	{
		var parts = new List<AndroidNative.NativeContentPart>();
		foreach (var content in message.Contents)
		{
			if (ToNative(content, message.Role, nativeTools, callIds) is { } part)
				parts.Add(part);
		}

		var role = message.Role == ChatRole.System ? "system"
			: message.Role == ChatRole.User ? "user"
			: message.Role == ChatRole.Assistant ? "assistant"
			: "tool";
		return new(role, parts.ToArray());
	}

	private AndroidNative.NativeContentPart? ToNative(AIContent content, ChatRole role, bool nativeTools, HashSet<string>? callIds)
	{
		ArgumentNullException.ThrowIfNull(content);

		switch (content)
		{
			case TextContent text:
				if (role == ChatRole.Tool)
					throw new NotSupportedException($"{DisplayName} Tool history requires FunctionResultContent, not TextContent.");

				return new(TextPart, text.Text ?? "", null);

			case DataContent data:
				return ToNativeImage(data, role);

			case UriContent uri:
				throw new NotSupportedException($"{DisplayName} does not support UriContent media type '{uri.MediaType}'; supply in-memory images.");

			case HostedFileContent:
				throw new NotSupportedException($"{DisplayName} does not support HostedFileContent; images must be supplied as in-memory DataContent.");

			case FunctionCallContent call:
				return ToNativeFunctionCall(call, role, nativeTools, callIds);

			case FunctionResultContent result:
				return ToNativeFunctionResult(result, role, nativeTools, callIds);

			// The model's own thoughts come back in replayed history (for example from function invocation);
			// the native runtimes have no input part for them, so they are dropped. Reasoning in other roles is rejected.
			case TextReasoningContent when role == ChatRole.Assistant:
				return null;

			default:
				if (content.GetType().Assembly == typeof(AIContent).Assembly)
					throw new NotSupportedException($"Content type '{content.GetType().Name}' is not supported by {DisplayName}.");

				return null;
		}
	}

	private AndroidNative.NativeContentPart ToNativeImage(DataContent data, ChatRole role)
	{
		if (role != ChatRole.User && !(AllowsAssistantImages && role == ChatRole.Assistant))
			throw new NotSupportedException(
				$"{DisplayName} does not support DataContent media type '{data.MediaType}' in '{role}' history; " +
				(AllowsAssistantImages
					? "in-memory images are supported only in User or Assistant history."
					: "in-memory images are supported only in User messages."));

		if (!data.HasTopLevelMediaType("image"))
			throw new NotSupportedException($"{DisplayName} does not support DataContent media type '{data.MediaType}'.");

		if (data.Data.IsEmpty || !MediaTypeHeaderValue.TryParse(data.MediaType, out var parsed) ||
			parsed.MediaType is not { } mediaType || mediaType.Contains('*'))
			throw new ArgumentException("Image DataContent requires a nonempty payload and a valid media type.", nameof(data));

		var bytes = data.Data.ToArray();
		using var bitmap = global::Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
		if (bitmap is null)
			throw new ArgumentException($"{DisplayName} image payload is not a decodable image.", nameof(data));

		// When the runtime checks image support itself, the media type travels with the image so errors can name it.
		return new(ImagePart, SendsImageMediaType ? mediaType : null, bytes);
	}

	private AndroidNative.NativeContentPart ToNativeFunctionCall(FunctionCallContent call, ChatRole role, bool nativeTools, HashSet<string>? callIds)
	{
		if (role != ChatRole.Assistant)
			throw new NotSupportedException($"{DisplayName} FunctionCallContent is supported only in Assistant history.");

		if (string.IsNullOrWhiteSpace(call.CallId) || string.IsNullOrWhiteSpace(call.Name))
			throw new ArgumentException("FunctionCallContent requires a nonempty CallId and Name.", nameof(call));
		if (callIds is not null && !callIds.Add(call.CallId))
			throw new ArgumentException($"Duplicate function call ID '{call.CallId}' in history.", nameof(call));

#pragma warning disable IL3050, IL2026
		var json = JsonSerializer.Serialize(new Dictionary<string, object?>
		{
			["type"] = "function_call",
			["callId"] = call.CallId,
			["name"] = call.Name,
			["arguments"] = call.Arguments,
		}, AIJsonUtilities.DefaultOptions);
#pragma warning restore IL3050, IL2026

		return new(nativeTools ? FunctionCallPart : TextPart, json, null);
	}

	private AndroidNative.NativeContentPart ToNativeFunctionResult(FunctionResultContent result, ChatRole role, bool nativeTools, HashSet<string>? callIds)
	{
		if (role != ChatRole.Tool)
			throw new NotSupportedException($"{DisplayName} FunctionResultContent is supported only in Tool history.");

		if (string.IsNullOrWhiteSpace(result.CallId))
			throw new ArgumentException("FunctionResultContent requires a nonempty CallId.", nameof(result));
		// Native tool responses carry the function name, which comes from the matching call.
		if (callIds is not null && !callIds.Contains(result.CallId))
			throw new ArgumentException($"Tool result '{result.CallId}' has no matching function call in history.", nameof(result));

#pragma warning disable IL3050, IL2026
		var json = JsonSerializer.Serialize(new Dictionary<string, object?>
		{
			["type"] = "function_result",
			["callId"] = result.CallId,
			["result"] = result.Result,
		}, AIJsonUtilities.DefaultOptions);
#pragma warning restore IL3050, IL2026

		return new(nativeTools ? FunctionResultPart : TextPart, json, null);
	}

	internal ChatResponse FromNative(AndroidNative.NativeChatResponse nativeResponse, ChatOptions? options)
	{
		var calls = FromNativeCalls(nativeResponse, options);
		var contents = new List<AIContent>();
		if (options?.Reasoning?.Output == ReasoningOutput.Full)
		{
			foreach (var thought in nativeResponse.GetThoughts())
			{
				if (!string.IsNullOrEmpty(thought))
					contents.Add(new TextReasoningContent(thought));
			}
		}

		if (!string.IsNullOrEmpty(nativeResponse.Text))
			contents.Add(new TextContent(nativeResponse.Text));
		contents.AddRange(calls);
		return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents)
		{
			RawRepresentation = nativeResponse,
		})
		{
			FinishReason = calls.Count > 0 ? ChatFinishReason.ToolCalls : ToFinishReason(nativeResponse.FinishReason),
			ModelId = nativeResponse.ModelName,
			RawRepresentation = nativeResponse,
			Usage = ToUsage(nativeResponse),
		};
	}

	internal ChatResponseUpdate CreateFinalUpdate(AndroidNative.NativeChatResponse nativeResponse, ChatOptions? options = null)
	{
		var calls = FromNativeCalls(nativeResponse, options);
		List<AIContent> contents = [.. calls];
		if (ToUsage(nativeResponse) is { } usage)
			contents.Add(new UsageContent(usage));
		return new()
		{
			Role = ChatRole.Assistant,
			ModelId = nativeResponse.ModelName,
			FinishReason = calls.Count > 0 ? ChatFinishReason.ToolCalls : ToFinishReason(nativeResponse.FinishReason),
			Contents = contents,
			RawRepresentation = nativeResponse,
		};
	}

	// Native counts are -1 when the runtime did not report them; unknown counts are omitted rather than guessed.
	private static UsageDetails? ToUsage(AndroidNative.NativeChatResponse response)
	{
		long? input = response.InputTokens >= 0 ? response.InputTokens : null;
		long? output = response.OutputTokens >= 0 ? response.OutputTokens : null;
		if (input is null && output is null)
			return null;

		return new UsageDetails
		{
			InputTokenCount = input,
			OutputTokenCount = output,
			TotalTokenCount = input + output,
		};
	}

	private ChatFinishReason? ToFinishReason(int finishReason) =>
		finishReason switch
		{
			0 => ChatFinishReason.Stop,
			1 => ChatFinishReason.Length,
			-100 => new ChatFinishReason("other"),
			int.MinValue => null,
			_ => new ChatFinishReason($"{_finishReasonPrefix}:{finishReason}"),
		};

	private List<FunctionCallContent> FromNativeCalls(AndroidNative.NativeChatResponse response, ChatOptions? options)
	{
		var calls = response.GetFunctionCalls();
		var result = new List<FunctionCallContent>(calls.Length);
		if (calls.Length == 0)
			return result;
		if (options?.AllowMultipleToolCalls == false && calls.Length > 1)
			throw new InvalidOperationException($"{DisplayName} returned multiple function calls when AllowMultipleToolCalls was false.");

		var names = options?.ToolMode is not NoneChatToolMode && options?.Tools is { } tools
			? SelectFunctions(tools).Select(function => function.Name).ToHashSet(StringComparer.Ordinal)
			: [];
		var ids = new HashSet<string>(StringComparer.Ordinal);
		foreach (var call in calls)
		{
			if (string.IsNullOrWhiteSpace(call.Id) || !ids.Add(call.Id))
				throw new InvalidOperationException($"{DisplayName} returned a function call with an empty or duplicate ID.");
			if (string.IsNullOrWhiteSpace(call.Name) || !names.Contains(call.Name))
				throw new InvalidOperationException($"{DisplayName} returned a call to unregistered function '{call.Name}'.");
		}

		foreach (var call in calls)
		{
			using var json = JsonDocument.Parse(call.ArgumentsJson);
			result.Add(new FunctionCallContent(call.Id, call.Name,
				json.RootElement.EnumerateObject().ToDictionary(
					property => property.Name, property => (object?)property.Value.Clone(), StringComparer.Ordinal)));
		}
		return result;
	}

	private void ValidateOptions(ChatOptions? options)
	{
		if (options is null)
			return;

		if (options.ResponseFormat is not null and not ChatResponseFormatText and not ChatResponseFormatJson)
			throw new NotSupportedException($"{DisplayName} supports text or explicit JSON schema response formats.");

		if (options.ToolMode is not null and not NoneChatToolMode and not AutoChatToolMode)
			throw new NotSupportedException($"{DisplayName} cannot honor required ToolMode invocation.");

		if (options.ConversationId is not null)
			throw new NotSupportedException($"{DisplayName} does not support ConversationId.");

#pragma warning disable MEAI001
		if (options.ContinuationToken is not null)
			throw new NotSupportedException($"{DisplayName} does not support ContinuationToken.");

		if (options.AllowBackgroundResponses == true)
			throw new NotSupportedException($"{DisplayName} does not support AllowBackgroundResponses.");
#pragma warning restore MEAI001

		ValidateSampling(options);

		if (options.TopK is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options.TopK), $"{DisplayName} TopK must be positive.");

		if (options.MaxOutputTokens is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options.MaxOutputTokens), $"{DisplayName} MaxOutputTokens must be positive.");

		if (options.Reasoning is { } reasoning &&
			(reasoning.Effort is not null and not ReasoningEffort.None ||
			 reasoning.Output is not null and not ReasoningOutput.None and not ReasoningOutput.Full ||
			 reasoning.Effort == ReasoningEffort.None && reasoning.Output == ReasoningOutput.Full))
			throw new NotSupportedException($"{DisplayName} supports full thinking output, not effort levels or summaries. Set Reasoning.Output to Full without an effort level.");
	}
}
