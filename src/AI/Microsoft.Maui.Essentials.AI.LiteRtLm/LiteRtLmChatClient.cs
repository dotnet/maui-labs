using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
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

		using var callback = new AndroidCheckStatusCallback(Provider, cancellationToken);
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
		using var callback = new AndroidChatResponseCallback(Provider, cancellationToken);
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
		AndroidStreamingChatCallback? callback = null;
		try
		{
			var request = ToNative(messages, options);
			using var nativeRequest = request.Request;
			var channel = Channel.CreateUnbounded<ChatResponseUpdate>(new()
			{
				SingleReader = true,
				SingleWriter = false,
			});

			callback = new AndroidStreamingChatCallback(Provider, channel.Writer, options, cancellationToken);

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

	private static readonly LiteRtLmProvider Provider = new();

	internal static NativeRequest ToNative(IEnumerable<ChatMessage> messages, ChatOptions? options)
	{
		var schema = Provider.GetConstraintSchema(options);
		return new(
			Provider.ToNative(messages, options),
			options?.TopP is { } topP ? Java.Lang.Float.ValueOf(topP) : null,
			schema);
	}

	internal static string? GetConstraintSchema(ChatOptions? options) => Provider.GetConstraintSchema(options);

	internal static ChatResponse FromNative(AndroidNative.NativeChatResponse nativeResponse, ChatOptions? options) =>
		Provider.FromNative(nativeResponse, options);

	internal static ChatResponseUpdate CreateFinalUpdate(AndroidNative.NativeChatResponse nativeResponse, ChatOptions? options = null) =>
		Provider.CreateFinalUpdate(nativeResponse, options);

	internal static Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken) =>
		Provider.CreateNativeException(error, cancellationToken);

	private void ThrowIfDisposed() =>
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

	// LiteRT-LM differences: images only in User messages and tagged with their media type (the bridge checks
	// the model's vision support), native tool history with matched call IDs, no trailing Assistant turn,
	// unbounded temperature with a separate TopP, raw schemas, and its own error codes.
	private sealed class LiteRtLmProvider() : AndroidChatProvider("LiteRT-LM", "litert-lm")
	{
		protected override bool SendsImageMediaType => true;

		protected override bool AlwaysUsesNativeToolHistory => true;

		protected override bool AllowsTrailingAssistant => false;

		// Each client runs the model file it was created with.
		protected override string? GetNativeModelId(ChatOptions? options) => null;

		protected override void ValidateSampling(ChatOptions options)
		{
			if (options.Temperature is { } temperature && (!float.IsFinite(temperature) || temperature < 0))
				throw new ArgumentOutOfRangeException(nameof(options.Temperature), "LiteRT-LM temperature must be finite and nonnegative.");

			if (options.TopP is { } topP && (!float.IsFinite(topP) || topP is < 0 or > 1))
				throw new ArgumentOutOfRangeException(nameof(options.TopP), "LiteRT-LM TopP must be between 0 and 1.");

			if (options.Seed is < int.MinValue or > int.MaxValue)
				throw new ArgumentOutOfRangeException(nameof(options.Seed), "LiteRT-LM seeds are 32-bit integers.");
		}

		internal override Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken)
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
}
