using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

/// <summary>
/// Provides an <see cref="IChatClient"/> backed by Gemini Nano through the
/// Google ML Kit GenAI Prompt API.
/// </summary>
/// <remarks>
/// Requests use independent native models. Supplied user/assistant/tool history is
/// included in the prompt by the Kotlin bridge, with in-memory images and native
/// system instructions. Native tool calling requires ML Kit model support;
/// use Microsoft.Extensions.AI function invocation middleware to execute returned calls.
/// Structured output requires a JSON schema with an object root, which AICore enforces with
/// constrained decoding; the generated text is returned as is. Structured output works with tools
/// and full thinking output; with tools, the model decides on calls without the schema and only its
/// final answer is generated under it. MaxOutputTokens has no default; when it is unset, Nano V3
/// (the default model) stops after about 40 tokens.
/// Model download is explicit and observable; generation never downloads or falls back to a cloud provider.
/// ChatOptions.ModelId accepts gemini-nano, gemini-nano-fast, gemini-nano-full,
/// gemini-nano-preview-fast, or gemini-nano-preview-full. The default is stable/full.
/// </remarks>
[SupportedOSPlatform("android26.0")]
public sealed partial class GeminiNanoChatClient : IChatClient
{
	private const string ProviderName = "google";
	private const string DefaultModelId = "gemini-nano";
	private static readonly AIJsonSchemaTransformCache SchemaTransformCache = new(new()
	{
		DisallowAdditionalProperties = true,
		RequireAllProperties = true,
		MoveDefaultKeywordToDescription = true,
	});
	// ML Kit tool schemas cannot express closed objects or $schema. Arguments bind by name,
	// so closed-object markers from strict MEAI and [AIToolSource] tools are safe to drop.
	// The native bridge still rejects every other keyword it cannot represent.
	private static readonly AIJsonSchemaTransformCache ToolSchemaTransformCache = new(new()
	{
		TransformSchemaNode = static (_, node) =>
		{
			if (node is JsonObject schema)
			{
				schema.Remove("$schema");
				if (schema["additionalProperties"] is JsonValue additional &&
					additional.TryGetValue<bool>(out var allowed) && !allowed)
					schema.Remove("additionalProperties");
			}
			return node;
		},
	});
	private readonly AndroidNative.GeminiNanoNativeClient _native;
	private ChatClientMetadata? _metadata;
	private int _disposed;

	/// <summary>Initializes a client using Gemini Nano.</summary>
	public GeminiNanoChatClient() => _native = new();

	/// <summary>Reads current ML Kit availability and effective capabilities without downloading model assets.</summary>
	/// <param name="cancellationToken">Cancels the native status request.</param>
	/// <returns>A fresh advisory snapshot; generation rechecks readiness.</returns>
	public static Task<ChatModelStatus> GetModelStatusAsync(CancellationToken cancellationToken = default) =>
		GetModelStatusAsync(DefaultModelId, cancellationToken);

	/// <summary>Checks a model profile without downloading its assets.</summary>
	/// <param name="modelId">A Gemini Nano model ID from the profiles supported by this client. Null uses gemini-nano.</param>
	/// <param name="cancellationToken">Cancels the native status request.</param>
	public static async Task<ChatModelStatus> GetModelStatusAsync(string? modelId, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		using var callback = new AndroidCheckStatusCallback(Provider, cancellationToken);
		using var cancellation = AndroidNative.GeminiNanoNative.CheckStatus(modelId, callback);
		using var registration = cancellationToken.Register(() => cancellation.Cancel());
		var status = await callback.Response.ConfigureAwait(false);
		return CreateModelStatus(status.Status, status.ThinkingAvailable, status.ToolCallingAvailable,
			status.StructuredOutputAvailable);
	}

	/// <summary>
	/// Downloads Gemini Nano model assets and waits for ML Kit's download Flow to complete.
	/// Check <see cref="GetModelStatusAsync(CancellationToken)"/> before starting and again after completion.
	/// </summary>
	/// <param name="cancellationToken">Cancels this download Flow collection.</param>
	public static Task PrepareModelAsync(CancellationToken cancellationToken = default) =>
		PrepareModelAsync(DefaultModelId, cancellationToken);

	/// <summary>Downloads the selected model profile and waits for ML Kit's download Flow to complete.</summary>
	/// <param name="modelId">A Gemini Nano model ID from the profiles supported by this client. Null uses gemini-nano.</param>
	/// <param name="cancellationToken">Cancels this download Flow collection.</param>
	public static async Task PrepareModelAsync(string? modelId, CancellationToken cancellationToken = default)
	{
		await foreach (var _ in DownloadModelAsync(modelId, cancellationToken).ConfigureAwait(false))
		{
		}
	}

	/// <summary>
	/// Downloads Gemini Nano model assets and streams ML Kit's native download progress.
	/// Check <see cref="GetModelStatusAsync(CancellationToken)"/> before starting and again after completion.
	/// </summary>
	/// <param name="cancellationToken">Cancels this download Flow collection.</param>
	public static IAsyncEnumerable<GeminiNanoDownloadUpdate> DownloadModelAsync(CancellationToken cancellationToken = default) =>
		DownloadModelAsync(DefaultModelId, cancellationToken);

	/// <summary>Downloads the selected model profile and streams ML Kit's native progress.</summary>
	/// <param name="modelId">A Gemini Nano model ID from the profiles supported by this client. Null uses gemini-nano.</param>
	/// <param name="cancellationToken">Cancels this download Flow collection.</param>
	public static async IAsyncEnumerable<GeminiNanoDownloadUpdate> DownloadModelAsync(
		string? modelId,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var channel = Channel.CreateUnbounded<GeminiNanoDownloadUpdate>(new()
		{
			SingleReader = true,
			SingleWriter = true,
		});
		using var callback = new DownloadCallback(channel.Writer, cancellationToken);
		using var cancellation = AndroidNative.GeminiNanoNative.DownloadModel(modelId, callback);
		try
		{
			using var registration = cancellationToken.Register(() => cancellation.Cancel());
			await foreach (var update in channel.Reader.ReadAllAsync().ConfigureAwait(false))
				yield return update;
		}
		finally
		{
			cancellation.Cancel();
			await callback.Terminated.ConfigureAwait(false);
		}
	}

	internal static ChatModelStatus CreateModelStatus(int nativeStatus, bool thinkingAvailable,
		bool toolCallingAvailable = false, bool structuredOutputAvailable = false)
	{
		// ML Kit beta4 FeatureStatus: UNAVAILABLE=0, DOWNLOADABLE=1, DOWNLOADING=2, AVAILABLE=3.
		var availability = nativeStatus switch
		{
			3 => ChatModelAvailability.Available,
			1 => ChatModelAvailability.NotReady,
			2 => ChatModelAvailability.Downloading,
			0 => ChatModelAvailability.Unavailable,
			_ => ChatModelAvailability.Unknown,
		};
		List<ChatModelCapability> capabilities =
		[
			ChatModelCapability.Text, ChatModelCapability.Streaming,
			ChatModelCapability.ImageInput, ChatModelCapability.TokenUsage,
		];
		if (thinkingAvailable)
			capabilities.Add(ChatModelCapability.Reasoning);
		if (toolCallingAvailable)
			capabilities.Add(ChatModelCapability.ToolCalling);
		if (structuredOutputAvailable)
			capabilities.Add(ChatModelCapability.StructuredOutput);
		return new(availability, capabilities);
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

		using var request = ToNative(messages, options);
		using var callback = new AndroidChatResponseCallback(Provider, cancellationToken);
		using var cancellation = _native.Generate(request, streaming: false, callback);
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
		AndroidStreamingChatCallback? callback = null;
		try
		{
			ThrowIfDisposed();
			using var request = ToNative(messages, options);
			var channel = Channel.CreateUnbounded<ChatResponseUpdate>(new()
			{
				SingleReader = true,
				SingleWriter = false,
			});

			callback = new AndroidStreamingChatCallback(Provider, channel.Writer, options, cancellationToken);

			nativeCancellation = _native.Generate(request, streaming: true, callback);
			using var registration = cancellationToken.Register(() =>
			{
				nativeCancellation.Cancel();
			});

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
			return _metadata ??= new ChatClientMetadata(
				providerName: ProviderName,
				defaultModelId: DefaultModelId);
		if (serviceType.IsInstanceOfType(this))
			return this;

		return null;
	}

	void IDisposable.Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
			return;

		_native.Close();
		// Keep the Java peer alive for requests racing with Dispose; the bridge
		// rejects them after Close and its peer is released by normal GC.
	}

	private static readonly GeminiNanoProvider Provider = new();

	internal static AndroidNative.NativeChatRequest ToNative(
		IEnumerable<ChatMessage> messages,
		ChatOptions? options)
	{
		var request = Provider.ToNative(messages, options);
		try
		{
			// The native setter rejects schemas ML Kit cannot represent, before any inference.
			request.Options.ResponseSchemaJson = Provider.GetConstraintSchema(options);
		}
		catch (Java.Lang.IllegalArgumentException exception)
		{
			request.Dispose();
			throw new NotSupportedException($"Gemini Nano cannot represent this JSON schema: {exception.Message}", exception);
		}
		catch
		{
			request.Dispose();
			throw;
		}
		return request;
	}

	internal static string? GetConstraintSchema(ChatOptions? options) => Provider.GetConstraintSchema(options);

	internal static ChatResponse FromNative(AndroidNative.NativeChatResponse nativeResponse, ChatOptions? options) =>
		Provider.FromNative(nativeResponse, options);

	internal static ChatResponseUpdate CreateFinalUpdate(AndroidNative.NativeChatResponse nativeResponse, ChatOptions? options = null) =>
		Provider.CreateFinalUpdate(nativeResponse, options);

	internal static Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken) =>
		Provider.CreateNativeException(error, cancellationToken);

	// Gemini Nano differences: images in Assistant history, tool history replayed as text unless tools are
	// registered, MEAI tool and response schemas normalized for ML Kit, a 0...1 temperature, and ML Kit error codes.
	private sealed class GeminiNanoProvider() : AndroidChatProvider("Gemini Nano", "mlkit")
	{
		protected override bool AllowsAssistantImages => true;

		protected override IEnumerable<AIFunctionDeclaration> SelectFunctions(IEnumerable<AITool> tools) =>
			tools.OfType<AIFunction>();

		protected override JsonElement GetFunctionSchema(AIFunctionDeclaration function) =>
			ToolSchemaTransformCache.GetOrCreateTransformedSchema((AIFunction)function);

		protected override string GetResponseSchema(ChatResponseFormatJson format, JsonElement schema) =>
			SchemaTransformCache.GetOrCreateTransformedSchema(format)?.GetRawText()
				?? throw new InvalidOperationException("Failed to transform JSON schema for Gemini Nano structured output.");

		protected override void ValidateSampling(ChatOptions options)
		{
			if (options.Temperature is { } temperature && (!float.IsFinite(temperature) || temperature is < 0 or > 1))
				throw new ArgumentOutOfRangeException(nameof(options.Temperature), "ML Kit temperature must be between 0 and 1.");
		}

		internal override Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken)
		{
			Exception exception = error?.Code == 7
				? new OperationCanceledException(error.Message, cancellationToken)
				: new InvalidOperationException(error is null ? "Gemini Nano operation failed."
					: $"{error.Message} (ML Kit error {error.Code})");
			if (error is not null)
			{
				exception.Data["MLKitErrorCode"] = error.Code;
				exception.Data["MLKitErrorMessage"] = error.Message;
				if (error.RetryDelayMilliseconds is { } delay)
					exception.Data["RetryDelayMilliseconds"] = delay.LongValue();
			}
			return exception;
		}
	}

	private void ThrowIfDisposed() =>
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
}
