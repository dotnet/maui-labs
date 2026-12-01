using System.Runtime.Versioning;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using LiteRtLmNative = Com.Microsoft.Maui.Essentials.AI.Litertlm;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

/// <summary>
/// Provides an <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> backed by a local embedding model file
/// through Google's LiteRT-LM runtime.
/// </summary>
/// <remarks>
/// The generator loads one <c>.litertlm</c> embedding model file supplied by the app, such as EmbeddingGemma;
/// it never downloads models. The model loads on first use, or earlier with
/// <see cref="LoadModelAsync(CancellationToken)"/>, on the backend the model declares as its default unless
/// <see cref="LiteRtLmEmbeddingGeneratorOptions.Backend"/> names one. Vectors that are empty, all zero, or not
/// finite are reported as errors: a model can run on a backend without failing and still compute them wrongly.
/// Requests run one at a time and each batch is embedded in one native call. Inputs are embedded as given:
/// models trained with task prefixes (for example EmbeddingGemma's <c>task: search result | query: </c>) expect
/// the app to add them. EmbeddingGenerationOptions.Dimensions truncates vectors, which suits models trained with
/// nested (Matryoshka) dimensions; EmbeddingGenerationOptions.ModelId is ignored.
/// </remarks>
[SupportedOSPlatform("android26.0")]
public sealed class LiteRtLmEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
	private const string ProviderName = "litert-lm";
	private readonly LiteRtLmNative.LiteRtLmNativeEmbedder _native;
	private readonly bool? _normalize;
	private int _disposed;

	/// <summary>Initializes a generator for a LiteRT-LM embedding model file.</summary>
	/// <param name="modelPath">The absolute path of a readable <c>.litertlm</c> embedding model file. The file may be created after the generator.</param>
	/// <param name="options">Optional backend, cache, input size, and normalization settings.</param>
	public LiteRtLmEmbeddingGenerator(string modelPath, LiteRtLmEmbeddingGeneratorOptions? options = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
		if (!Path.IsPathFullyQualified(modelPath))
			throw new ArgumentException("The LiteRT-LM model path must be absolute.", nameof(modelPath));
		if (options?.MaxInputTokens is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options), "MaxInputTokens must be positive.");
		if (options is not null && !Enum.IsDefined(options.Backend))
			throw new ArgumentOutOfRangeException(nameof(options), options.Backend, "Unknown LiteRT-LM backend.");

		ModelPath = modelPath;
		ModelId = string.IsNullOrWhiteSpace(options?.ModelId) ? Path.GetFileNameWithoutExtension(modelPath) : options.ModelId;
		_normalize = options?.Normalize;
		var cacheDirectory = options?.CacheDirectory
			?? Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath, "litertlm");
		Directory.CreateDirectory(cacheDirectory);

		_native = new LiteRtLmNative.LiteRtLmNativeEmbedder(
			modelPath,
			(int)(options?.Backend ?? LiteRtLmBackend.Default),
			cacheDirectory,
			options?.MaxInputTokens is { } tokens ? Java.Lang.Integer.ValueOf(tokens) : null);
	}

	/// <summary>Gets the model file this generator runs.</summary>
	public string ModelPath { get; }

	/// <summary>Gets the model ID reported in metadata and embeddings.</summary>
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
	/// Gets the length of the model's vectors, or <see langword="null"/> before the model is loaded or when the
	/// model doesn't declare it.
	/// </summary>
	public int? Dimensions => _native.ModelInfo?.Dimensions is > 0 and var dimensions ? dimensions : null;

	/// <summary>
	/// Loads the model now rather than on the first request, and waits until it is ready.
	/// Loading a model takes seconds and its weights stay in memory until the generator is disposed.
	/// </summary>
	/// <param name="cancellationToken">Cancels waiting; a load in progress completes so later requests can use it.</param>
	public async Task LoadModelAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		ThrowIfDisposed();
		await LiteRtLmLoadCallback.LoadAsync(_native.Load, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
		IEnumerable<string> values,
		EmbeddingGenerationOptions? options = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(values);
		cancellationToken.ThrowIfCancellationRequested();
		ThrowIfDisposed();

		var texts = values.ToArray();
		if (texts.Length == 0)
			throw new ArgumentException("The values collection must contain at least one value.", nameof(values));
		foreach (var text in texts)
			ArgumentException.ThrowIfNullOrEmpty(text, nameof(values));
		if (options?.Dimensions is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options), "Dimensions must be positive.");

		using var callback = new EmbeddingCallback(cancellationToken);
		using var cancellation = _native.Embed(
			texts,
			_normalize is { } normalize ? Java.Lang.Boolean.ValueOf(normalize) : null,
			options?.Dimensions is { } dimensions ? Java.Lang.Integer.ValueOf(dimensions) : null,
			callback);
		using var registration = cancellationToken.Register(() => cancellation.Cancel());

		var (count, length, vectors) = await callback.Response.ConfigureAwait(false);
		if (count != texts.Length || vectors.Length != count * length)
			throw new InvalidOperationException($"LiteRT-LM returned {count} embeddings for {texts.Length} inputs.");

		// Each embedding is a slice of the one array copied from Java, so vectors are not copied again.
		var createdAt = DateTimeOffset.UtcNow;
		var result = new GeneratedEmbeddings<Embedding<float>>(count);
		for (var index = 0; index < count; index++)
			result.Add(new Embedding<float>(vectors.AsMemory(index * length, length)) { ModelId = ModelId, CreatedAt = createdAt });
		return result;
	}

	object? IEmbeddingGenerator.GetService(Type serviceType, object? serviceKey)
	{
		ArgumentNullException.ThrowIfNull(serviceType);

		if (serviceKey is not null)
			return null;

		// Dimensions are known once the model is loaded, so the metadata is created on request.
		if (serviceType == typeof(EmbeddingGeneratorMetadata))
			return new EmbeddingGeneratorMetadata(providerName: ProviderName, defaultModelId: ModelId, defaultModelDimensions: Dimensions);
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

	private void ThrowIfDisposed() =>
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

	private sealed class EmbeddingCallback(CancellationToken cancellationToken)
		: Java.Lang.Object, LiteRtLmNative.INativeEmbeddingCallback
	{
		private readonly TaskCompletionSource<(int Count, int Dimensions, float[] Values)> _response =
			new(TaskCreationOptions.RunContinuationsAsynchronously);

		internal Task<(int Count, int Dimensions, float[] Values)> Response => _response.Task;

		// Reading the flat array through its getter copies it once; an array parameter would also be copied back.
		public void OnComplete(LiteRtLmNative.NativeEmbeddings embeddings)
		{
			using (embeddings)
				_response.TrySetResult((embeddings.Count, embeddings.Dimensions, embeddings.GetValues() ?? []));
		}

		public void OnError(AndroidNative.NativeChatError error) =>
			_response.TrySetException(LiteRtLmChatClient.CreateNativeException(error, cancellationToken));
	}
}
