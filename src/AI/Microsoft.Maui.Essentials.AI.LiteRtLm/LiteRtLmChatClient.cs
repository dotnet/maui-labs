using System.Runtime.Versioning;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using LiteRtLmNative = Com.Microsoft.Maui.Essentials.AI.Litertlm;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

/// <summary>
/// Provides an <see cref="IChatClient"/> backed by a local model file through Google's LiteRT-LM runtime.
/// </summary>
/// <remarks>
/// The client loads one <c>.litertlm</c> model file supplied by the app; it never downloads models.
/// The model loads on first use, or earlier with <see cref="LoadModelAsync(CancellationToken)"/>, on the backend
/// the model declares as its default unless <see cref="LiteRtLmChatClientOptions.Backend"/> names one. Requests run one at a time, each in a fresh native
/// conversation built from the supplied history, so the client holds no conversation state.
/// Tool calls are returned for Microsoft.Extensions.AI function invocation middleware to execute.
/// JSON schemas are enforced with LiteRT-LM constrained decoding. ChatOptions.ModelId is ignored:
/// each client runs the model file it was created with.
/// </remarks>
[SupportedOSPlatform("android26.0")]
public sealed class LiteRtLmChatClient : IChatClient
{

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

		Core = new(new LiteRtLmNative.LiteRtLmNativeClient(
			modelPath,
			(int)(options?.Backend ?? LiteRtLmBackend.Default),
			cacheDirectory,
			options?.MaxContextTokens is { } tokens ? Java.Lang.Integer.ValueOf(tokens) : null,
			ModelId), ModelId);
	}

	/// <summary>Gets the shared client that runs requests.</summary>
	internal LiteRtLmChatClientCore Core { get; }

	/// <summary>Gets the model file this client runs.</summary>
	public string ModelPath { get; }

	/// <summary>Gets the model ID reported in metadata and responses.</summary>
	public string ModelId { get; }

	/// <summary>
	/// Gets the backend the loaded model runs on (<see cref="LiteRtLmBackend.Gpu"/> or <see cref="LiteRtLmBackend.Cpu"/>),
	/// or <see langword="null"/> before the model is loaded.
	/// </summary>
	public LiteRtLmBackend? ActiveBackend => Core.Native.ActiveBackend switch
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

		using var callback = new AndroidCheckStatusCallback(CreateNativeException, cancellationToken);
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

	// The package ships LiteRT-LM native libraries for arm64-v8a and x86_64 only; a 32-bit process can't load them.
	private static bool IsSupportedAbi() =>
		System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture is
			System.Runtime.InteropServices.Architecture.Arm64 or System.Runtime.InteropServices.Architecture.X64;

	/// <summary>
	/// Loads the model now rather than on the first request, and waits until it is ready.
	/// Loading a model takes seconds and its weights stay in memory until the client is disposed.
	/// </summary>
	/// <param name="cancellationToken">Cancels waiting; a load in progress completes so later requests can use it.</param>
	public async Task LoadModelAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		Core.ThrowIfDisposed();
		await LiteRtLmLoadCallback.LoadAsync(Core.Native.Load, cancellationToken).ConfigureAwait(false);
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

	/// <summary>Cancels outstanding requests and releases the loaded model.</summary>
	public void Dispose() => Core.Dispose();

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
