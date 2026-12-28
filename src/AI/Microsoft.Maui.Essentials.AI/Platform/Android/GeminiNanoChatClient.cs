using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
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
	internal const string DefaultModelId = "gemini-nano";

	/// <summary>Initializes a client using Gemini Nano.</summary>
	public GeminiNanoChatClient() => Core = new();

	/// <summary>Gets the shared client that runs requests.</summary>
	internal GeminiNanoChatClientCore Core { get; }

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
		using var callback = new AndroidCheckStatusCallback(CreateNativeException, cancellationToken);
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
	public Task<ChatResponse> GetResponseAsync(
		IEnumerable<ChatMessage> messages,
		ChatOptions? options = null,
		CancellationToken cancellationToken = default) =>
		Core.GetResponseAsync(messages, options, cancellationToken);

	/// <inheritdoc />
	public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
		IEnumerable<ChatMessage> messages,
		ChatOptions? options = null,
		CancellationToken cancellationToken = default) =>
		Core.GetStreamingResponseAsync(messages, options, cancellationToken);

	object? IChatClient.GetService(Type serviceType, object? serviceKey)
	{
		ArgumentNullException.ThrowIfNull(serviceType);
		return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : Core.GetService(serviceType, serviceKey);
	}

	void IDisposable.Dispose() => Core.Dispose();

	internal static Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken)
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
