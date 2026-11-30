using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading.Channels;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using LiteRtLmNative = Com.Microsoft.Maui.Essentials.AI.Litertlm;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

/// <summary>
/// Provides an <see cref="IChatClient"/> backed by a local model file through Google's LiteRT-LM runtime.
/// </summary>
/// <remarks>
/// The client loads one <c>.litertlm</c> model file supplied by the app; it never downloads models.
/// The model loads on first use, or earlier with <see cref="LoadModelAsync(CancellationToken)"/>, on the GPU
/// when it can run the model and otherwise on the CPU. Requests run one at a time, each in a fresh native
/// conversation built from the supplied history, so the client holds no conversation state.
/// Tool calls are returned for Microsoft.Extensions.AI function invocation middleware to execute.
/// JSON schemas are enforced with LiteRT-LM constrained decoding. ChatOptions.ModelId is ignored:
/// each client runs the model file it was created with.
/// </remarks>
[SupportedOSPlatform("android26.0")]
public sealed partial class LiteRtLmChatClient : IChatClient
{
	private const string ProviderName = "litert-lm";
	private readonly LiteRtLmNative.LiteRtLmNativeClient _native;
	private ChatClientMetadata? _metadata;
	private int _disposed;

	/// <summary>Initializes a client for a LiteRT-LM model file.</summary>
	/// <param name="modelPath">The absolute path of a readable <c>.litertlm</c> model file. The file may be created after the client.</param>
	/// <param name="options">Optional backend, cache, and context settings.</param>
	public LiteRtLmChatClient(string modelPath, LiteRtLmChatClientOptions? options = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
		if (!Path.IsPathFullyQualified(modelPath))
			throw new ArgumentException("The LiteRT-LM model path must be absolute.", nameof(modelPath));
		if (options?.MaxContextTokens is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options), "MaxContextTokens must be positive.");
		if (options is not null && !Enum.IsDefined(options.Backend))
			throw new ArgumentOutOfRangeException(nameof(options), options.Backend, "Unknown LiteRT-LM backend.");

		ModelPath = modelPath;
		ModelId = string.IsNullOrWhiteSpace(options?.ModelId) ? Path.GetFileNameWithoutExtension(modelPath) : options.ModelId;
		var cacheDirectory = options?.CacheDirectory
			?? Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath, "litertlm");
		Directory.CreateDirectory(cacheDirectory);

		_native = new LiteRtLmNative.LiteRtLmNativeClient(
			modelPath,
			(int)(options?.Backend ?? LiteRtLmBackend.Auto),
			cacheDirectory,
			options?.MaxContextTokens is { } tokens ? Java.Lang.Integer.ValueOf(tokens) : null,
			ModelId);
	}

	/// <summary>Gets the model file this client runs.</summary>
	public string ModelPath { get; }

	/// <summary>Gets the model ID reported in metadata and responses.</summary>
	public string ModelId { get; }

	/// <summary>
	/// Gets the backend the loaded model runs on (<see cref="LiteRtLmBackend.Gpu"/> or <see cref="LiteRtLmBackend.Cpu"/>),
	/// or <see langword="null"/> before the model is loaded.
	/// </summary>
	public LiteRtLmBackend? ActiveBackend => _native.ActiveBackend switch
	{
		1 => LiteRtLmBackend.Gpu,
		2 => LiteRtLmBackend.Cpu,
		_ => null,
	};

	/// <summary>
	/// Reads a model file's metadata, without loading its weights, to report whether it can run and what it supports.
	/// </summary>
	/// <param name="modelPath">The absolute path of a <c>.litertlm</c> model file.</param>
	/// <param name="cancellationToken">Cancels waiting for the status.</param>
	/// <returns>
	/// <see cref="ChatModelAvailability.NotReady"/> when the file does not exist yet (the app downloads or copies it),
	/// <see cref="ChatModelAvailability.Unavailable"/> when it is not a LiteRT-LM language model, and
	/// <see cref="ChatModelAvailability.Available"/> with the model's capabilities otherwise.
	/// </returns>
	public static async Task<ChatModelStatus> GetModelStatusAsync(string modelPath, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
		cancellationToken.ThrowIfCancellationRequested();
		if (!IsSupportedAbi())
			return new(ChatModelAvailability.NotSupported, []);

		using var callback = new CheckStatusCallback(cancellationToken);
		using var cancellation = LiteRtLmNative.LiteRtLmNative.CheckLiteRtLmStatus(modelPath, callback);
		using var registration = cancellationToken.Register(() => cancellation.Cancel());
		var status = await callback.Response.ConfigureAwait(false);
		return CreateModelStatus(status);
	}

	internal static ChatModelStatus CreateModelStatus(AndroidNative.NativeModelStatus status)
	{
		var availability = status.Status switch
		{
			3 => ChatModelAvailability.Available,
			1 => ChatModelAvailability.NotReady,
			0 => ChatModelAvailability.Unavailable,
			_ => ChatModelAvailability.Unknown,
		};
		if (availability != ChatModelAvailability.Available)
			return new(availability, null);

		List<ChatModelCapability> capabilities =
		[
			ChatModelCapability.Text, ChatModelCapability.Streaming, ChatModelCapability.TokenUsage,
			ChatModelCapability.StructuredOutput,
		];
		if (status.ToolCallingAvailable)
			capabilities.Add(ChatModelCapability.ToolCalling);
		if (status.ThinkingAvailable)
			capabilities.Add(ChatModelCapability.Reasoning);
		if (status.ImageInputAvailable)
			capabilities.Add(ChatModelCapability.ImageInput);
		return new(availability, capabilities);
	}

	// LiteRT-LM ships native libraries for arm64-v8a and x86_64 only.
	private static bool IsSupportedAbi() =>
		global::Android.OS.Build.SupportedAbis?.Any(abi => abi is "arm64-v8a" or "x86_64") == true;

	/// <summary>
	/// Loads the model now rather than on the first request, choosing the backend, and waits until it is ready.
	/// Loading a model takes seconds and its weights stay in memory until the client is disposed.
	/// </summary>
	/// <param name="cancellationToken">Cancels waiting; a load in progress completes so later requests can use it.</param>
	public async Task LoadModelAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		ThrowIfDisposed();
		var callback = new LoadCallback(cancellationToken);
		var cancellation = _native.Load(callback);
		// Native loading can't be interrupted; keep the callback alive until it reports, but stop waiting on cancellation.
		_ = callback.Completed.ContinueWith(completed =>
		{
			_ = completed.Exception;
			cancellation.Dispose();
			callback.Dispose();
		}, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		using var registration = cancellationToken.Register(() =>
		{
			if (!callback.Completed.IsCompleted)
				cancellation.Cancel();
		});
		await callback.Completed.WaitAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<ChatResponse> GetResponseAsync(
		IEnumerable<ChatMessage> messages,
		ChatOptions? options = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messages);
		cancellationToken.ThrowIfCancellationRequested();
		ThrowIfDisposed();

		var request = ToNative(messages, options);
		using var nativeRequest = request.Request;
		using var callback = new ResponseCallback(cancellationToken);
		using var cancellation = _native.Generate(nativeRequest, request.TopP, request.Schema, streaming: false, callback);
		using var registration = cancellationToken.Register(() => cancellation.Cancel());

		var nativeResponse = await callback.Response.ConfigureAwait(false);
		return FromNative(nativeResponse, options);
	}

	/// <inheritdoc />
	public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
		IEnumerable<ChatMessage> messages,
		ChatOptions? options = null,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(messages);
		cancellationToken.ThrowIfCancellationRequested();
		ThrowIfDisposed();

		AndroidNative.NativeCancellation? nativeCancellation = null;
		StreamingResponseCallback? callback = null;
		try
		{
			var request = ToNative(messages, options);
			using var nativeRequest = request.Request;
			var channel = Channel.CreateUnbounded<ChatResponseUpdate>(new()
			{
				SingleReader = true,
				SingleWriter = false,
			});

			callback = new StreamingResponseCallback(
				channel.Writer,
				includeThoughts: options?.Reasoning?.Output == ReasoningOutput.Full,
				options,
				cancellationToken);

			nativeCancellation = _native.Generate(nativeRequest, request.TopP, request.Schema, streaming: true, callback);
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

	object? IChatClient.GetService(Type serviceType, object? serviceKey)
	{
		ArgumentNullException.ThrowIfNull(serviceType);

		if (serviceKey is not null)
			return null;

		if (serviceType == typeof(ChatClientMetadata))
			return _metadata ??= new ChatClientMetadata(providerName: ProviderName, defaultModelId: ModelId);
		if (serviceType.IsInstanceOfType(this))
			return this;

		return null;
	}

	/// <summary>Cancels outstanding requests and releases the loaded model.</summary>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
			return;

		_native.Close();
		// Keep the Java peer alive for requests racing with Dispose; the bridge
		// rejects them after Close and its peer is released by normal GC.
	}

	internal readonly record struct NativeRequest(AndroidNative.NativeChatRequest Request, Java.Lang.Float? TopP, string? Schema);

	internal static NativeRequest ToNative(IEnumerable<ChatMessage> messages, ChatOptions? options)
	{
		ArgumentNullException.ThrowIfNull(messages);
		ValidateOptions(options);

		var nativeMessages = new List<AndroidNative.NativeChatMessage>();
		var callIds = new HashSet<string>(StringComparer.Ordinal);
		ChatRole? lastTurn = null;

		if (!string.IsNullOrWhiteSpace(options?.Instructions))
			nativeMessages.Add(new("system", [new(0, options.Instructions, null)]));

		foreach (var message in messages)
		{
			ArgumentNullException.ThrowIfNull(message);

			if (message.Role != ChatRole.System && message.Role != ChatRole.User &&
				message.Role != ChatRole.Assistant && message.Role != ChatRole.Tool)
				continue;

			nativeMessages.Add(ToNative(message, callIds));
			if (message.Role != ChatRole.System)
				lastTurn = message.Role;
		}

		if (lastTurn is null)
			throw new ArgumentException("At least one user or assistant message is required.", nameof(messages));
		if (lastTurn == ChatRole.Assistant)
			throw new NotSupportedException("LiteRT-LM replies to a trailing User or Tool message; the conversation ends with an Assistant message.");

		var nativeOptions = new AndroidNative.NativeChatOptions(
			options?.Temperature is { } temperature ? Java.Lang.Float.ValueOf(temperature) : null,
			options?.TopK is { } topK ? Java.Lang.Integer.ValueOf(topK) : null,
			options?.Seed is { } seed ? Java.Lang.Integer.ValueOf((int)seed) : null,
			options?.MaxOutputTokens is { } maxOutputTokens ? Java.Lang.Integer.ValueOf(maxOutputTokens) : null,
			enableThinking: options?.Reasoning?.Output == ReasoningOutput.Full,
			modelId: null)
		{
			ToolsJson = SerializeTools(options),
		};

		return new(
			new(nativeMessages.ToArray(), nativeOptions),
			options?.TopP is { } topP ? Java.Lang.Float.ValueOf(topP) : null,
			GetConstraintSchema(options));
	}

	internal static string? GetConstraintSchema(ChatOptions? options)
	{
		if (options?.ResponseFormat is not ChatResponseFormatJson format)
			return null;
		if (format.Schema is not { } schema)
			throw new NotSupportedException("LiteRT-LM structured output requires an explicit JSON schema; schema-free JSON and typed prompt fallback are not supported.");

		return schema.GetRawText();
	}

	private static string? SerializeTools(ChatOptions? options)
	{
		if (options?.ToolMode is NoneChatToolMode || options?.Tools is not { Count: > 0 } tools)
			return null;

		var functions = tools.OfType<AIFunctionDeclaration>().ToArray();
		if (functions.Length == 0)
			return null;
		if (functions.Any(function => string.IsNullOrWhiteSpace(function.Name)))
			throw new ArgumentException("LiteRT-LM tool names must be nonempty.", nameof(options));
		if (functions.Select(function => function.Name).Distinct(StringComparer.Ordinal).Count() != functions.Length)
			throw new ArgumentException("LiteRT-LM tool names must be unique.", nameof(options));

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
				function.JsonSchema.WriteTo(writer);
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
		}
		return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
	}

	private static AndroidNative.NativeChatMessage ToNative(ChatMessage message, HashSet<string> callIds)
	{
		var parts = new List<AndroidNative.NativeContentPart>();
		foreach (var content in message.Contents)
		{
			if (ToNative(content, message.Role, callIds) is { } part)
				parts.Add(part);
		}

		var role = message.Role == ChatRole.System ? "system"
			: message.Role == ChatRole.User ? "user"
			: message.Role == ChatRole.Assistant ? "assistant"
			: "tool";
		return new(role, parts.ToArray());
	}

	private static AndroidNative.NativeContentPart? ToNative(AIContent content, ChatRole role, HashSet<string> callIds)
	{
		ArgumentNullException.ThrowIfNull(content);

		switch (content)
		{
			case TextContent text:
				if (role == ChatRole.Tool)
					throw new NotSupportedException("LiteRT-LM Tool history requires FunctionResultContent, not TextContent.");

				return new(0, text.Text ?? "", null);

			case DataContent data:
				return ToNativeImage(data, role);

			case UriContent uri:
				throw new NotSupportedException($"LiteRT-LM does not support UriContent media type '{uri.MediaType}'; supply in-memory images.");

			case HostedFileContent:
				throw new NotSupportedException("LiteRT-LM does not support HostedFileContent; images must be supplied as in-memory DataContent.");

			case FunctionCallContent call:
				return ToNativeFunctionCall(call, role, callIds);

			case FunctionResultContent result:
				return ToNativeFunctionResult(result, role, callIds);

			// The model's own thoughts come back in replayed history (for example from function invocation);
			// LiteRT-LM has no input part for them, so they are dropped. Reasoning in other roles is rejected.
			case TextReasoningContent when role == ChatRole.Assistant:
				return null;

			default:
				if (content.GetType().Assembly == typeof(AIContent).Assembly)
					throw new NotSupportedException($"Content type '{content.GetType().Name}' is not supported by LiteRT-LM.");

				return null;
		}
	}

	private static AndroidNative.NativeContentPart ToNativeImage(DataContent data, ChatRole role)
	{
		if (role != ChatRole.User)
			throw new NotSupportedException(
				$"LiteRT-LM does not support DataContent media type '{data.MediaType}' in '{role}' history; " +
				"in-memory images are supported only in User messages.");

		if (!data.HasTopLevelMediaType("image"))
			throw new NotSupportedException($"LiteRT-LM does not support DataContent media type '{data.MediaType}'.");

		if (data.Data.IsEmpty || !MediaTypeHeaderValue.TryParse(data.MediaType, out var parsed) ||
			parsed.MediaType is not { } mediaType || mediaType.Contains('*'))
			throw new ArgumentException("Image DataContent requires a nonempty payload and a valid media type.", nameof(data));

		var bytes = data.Data.ToArray();
		using var bitmap = global::Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
		if (bitmap is null)
			throw new ArgumentException("LiteRT-LM image payload is not a decodable image.", nameof(data));

		// The media type travels with the image so capability errors can name it.
		return new(1, mediaType, bytes);
	}

	private static AndroidNative.NativeContentPart ToNativeFunctionCall(FunctionCallContent call, ChatRole role, HashSet<string> callIds)
	{
		if (role != ChatRole.Assistant)
			throw new NotSupportedException("LiteRT-LM FunctionCallContent is supported only in Assistant history.");

		if (string.IsNullOrWhiteSpace(call.CallId) || string.IsNullOrWhiteSpace(call.Name))
			throw new ArgumentException("FunctionCallContent requires a nonempty CallId and Name.", nameof(call));
		if (!callIds.Add(call.CallId))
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

		return new(2, json, null);
	}

	private static AndroidNative.NativeContentPart ToNativeFunctionResult(FunctionResultContent result, ChatRole role, HashSet<string> callIds)
	{
		if (role != ChatRole.Tool)
			throw new NotSupportedException("LiteRT-LM FunctionResultContent is supported only in Tool history.");

		if (string.IsNullOrWhiteSpace(result.CallId))
			throw new ArgumentException("FunctionResultContent requires a nonempty CallId.", nameof(result));
		// LiteRT-LM tool responses carry the function name, which comes from the matching call.
		if (!callIds.Contains(result.CallId))
			throw new ArgumentException($"Tool result '{result.CallId}' has no matching function call in history.", nameof(result));

#pragma warning disable IL3050, IL2026
		var json = JsonSerializer.Serialize(new Dictionary<string, object?>
		{
			["type"] = "function_result",
			["callId"] = result.CallId,
			["result"] = result.Result,
		}, AIJsonUtilities.DefaultOptions);
#pragma warning restore IL3050, IL2026

		return new(3, json, null);
	}

	internal static ChatResponse FromNative(AndroidNative.NativeChatResponse nativeResponse, ChatOptions? options)
	{
		ValidateNativeCalls(nativeResponse, options);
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
		contents.AddRange(FromNativeCalls(nativeResponse));
		return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents)
		{
			RawRepresentation = nativeResponse,
		})
		{
			FinishReason = nativeResponse.GetFunctionCalls().Length > 0 ? ChatFinishReason.ToolCalls : null,
			ModelId = nativeResponse.ModelName,
			RawRepresentation = nativeResponse,
			Usage = ToUsage(nativeResponse),
		};
	}

	internal static ChatResponseUpdate CreateFinalUpdate(AndroidNative.NativeChatResponse nativeResponse, ChatOptions? options = null)
	{
		ValidateNativeCalls(nativeResponse, options);
		List<AIContent> contents = [.. FromNativeCalls(nativeResponse)];
		if (ToUsage(nativeResponse) is { } usage)
			contents.Add(new UsageContent(usage));
		return new()
		{
			Role = ChatRole.Assistant,
			ModelId = nativeResponse.ModelName,
			FinishReason = nativeResponse.GetFunctionCalls().Length > 0 ? ChatFinishReason.ToolCalls : null,
			Contents = contents,
			RawRepresentation = nativeResponse,
		};
	}

	// LiteRT-LM's per-turn benchmark reports prefill (input) and decode (output) token counts.
	private static UsageDetails? ToUsage(AndroidNative.NativeChatResponse response) =>
		response.InputTokens < 0 || response.OutputTokens < 0
			? null
			: new UsageDetails
			{
				InputTokenCount = response.InputTokens,
				OutputTokenCount = response.OutputTokens,
				TotalTokenCount = response.InputTokens + response.OutputTokens,
			};

	private static void ValidateNativeCalls(AndroidNative.NativeChatResponse response, ChatOptions? options)
	{
		var calls = response.GetFunctionCalls();
		if (calls.Length == 0)
			return;
		if (options?.AllowMultipleToolCalls == false && calls.Length > 1)
			throw new InvalidOperationException("LiteRT-LM returned multiple function calls when AllowMultipleToolCalls was false.");
		var names = options?.ToolMode is not NoneChatToolMode && options?.Tools is { } tools
			? tools.OfType<AIFunctionDeclaration>().Select(function => function.Name).ToHashSet(StringComparer.Ordinal)
			: [];
		foreach (var call in calls)
		{
			if (!names.Contains(call.Name))
				throw new InvalidOperationException($"LiteRT-LM returned a call to unregistered function '{call.Name}'.");
		}
	}

	private static IEnumerable<FunctionCallContent> FromNativeCalls(AndroidNative.NativeChatResponse response)
	{
		foreach (var call in response.GetFunctionCalls())
		{
			using var json = JsonDocument.Parse(call.ArgumentsJson);
			yield return new FunctionCallContent(call.Id, call.Name,
				json.RootElement.EnumerateObject().ToDictionary(
					property => property.Name, property => (object?)property.Value.Clone(), StringComparer.Ordinal));
		}
	}

	private static void ValidateOptions(ChatOptions? options)
	{
		if (options is null)
			return;

		if (options.ResponseFormat is not null and not ChatResponseFormatText and not ChatResponseFormatJson)
			throw new NotSupportedException("LiteRT-LM supports text or explicit JSON schema response formats.");

		if (options.ToolMode is not null and not NoneChatToolMode and not AutoChatToolMode)
			throw new NotSupportedException("LiteRT-LM cannot honor required ToolMode invocation.");

		if (options.ConversationId is not null)
			throw new NotSupportedException("LiteRT-LM does not support ConversationId.");

#pragma warning disable MEAI001
		if (options.ContinuationToken is not null)
			throw new NotSupportedException("LiteRT-LM does not support ContinuationToken.");

		if (options.AllowBackgroundResponses == true)
			throw new NotSupportedException("LiteRT-LM does not support AllowBackgroundResponses.");
#pragma warning restore MEAI001

		if (options.Temperature is { } temperature && (!float.IsFinite(temperature) || temperature < 0))
			throw new ArgumentOutOfRangeException(nameof(options.Temperature), "LiteRT-LM temperature must be finite and nonnegative.");

		if (options.TopP is { } topP && (!float.IsFinite(topP) || topP is < 0 or > 1))
			throw new ArgumentOutOfRangeException(nameof(options.TopP), "LiteRT-LM TopP must be between 0 and 1.");

		if (options.TopK is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options.TopK), "LiteRT-LM TopK must be positive.");

		if (options.MaxOutputTokens is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options.MaxOutputTokens), "LiteRT-LM MaxOutputTokens must be positive.");

		if (options.Seed is < int.MinValue or > int.MaxValue)
			throw new ArgumentOutOfRangeException(nameof(options.Seed), "LiteRT-LM seeds are 32-bit integers.");

		if (options.Reasoning is { } reasoning &&
			(reasoning.Effort is not null and not ReasoningEffort.None ||
			 reasoning.Output is not null and not ReasoningOutput.None and not ReasoningOutput.Full ||
			 reasoning.Effort == ReasoningEffort.None && reasoning.Output == ReasoningOutput.Full))
			throw new NotSupportedException("LiteRT-LM supports full thinking output, not effort levels or summaries. Set Reasoning.Output to Full without an effort level.");
	}

	private void ThrowIfDisposed() =>
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

	internal static Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken)
	{
		Exception exception = error?.Code switch
		{
			7 => new OperationCanceledException(error.Message, cancellationToken),
			3 => new NotSupportedException(error.Message),
			_ => new InvalidOperationException(error is null ? "LiteRT-LM operation failed." : $"LiteRT-LM failed: {error.Message}"),
		};
		if (error is not null)
			exception.Data["LiteRtLmErrorMessage"] = error.Message;
		return exception;
	}
}
