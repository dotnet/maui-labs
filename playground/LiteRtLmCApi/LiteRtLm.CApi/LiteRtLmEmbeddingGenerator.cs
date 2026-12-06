using LiteRtLm.CApi.Interop;
using Microsoft.Extensions.AI;

namespace LiteRtLm.CApi;

/// <summary>An <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> over a LiteRT-LM embedding model through the C API.</summary>
public sealed class LiteRtLmEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
	private readonly LiteRtLmBackend _backend;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private nint _engine;
	private bool _disposed;

	/// <summary>Creates a generator for a <c>.litertlm</c> embedding model. Nothing loads until the first request or <see cref="LoadModelAsync"/>.</summary>
	/// <param name="modelPath">The absolute path of the model file; it may be created after the generator.</param>
	/// <param name="backend">The hardware to run on; <see cref="LiteRtLmBackend.Default"/> uses the model's declared default.</param>
	public LiteRtLmEmbeddingGenerator(string modelPath, LiteRtLmBackend backend = LiteRtLmBackend.Default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
		if (!Path.IsPathFullyQualified(modelPath))
			throw new ArgumentException("The LiteRT-LM model path must be absolute.", nameof(modelPath));
		if (!Enum.IsDefined(backend))
			throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unknown LiteRT-LM backend.");
		ModelPath = modelPath;
		_backend = backend;
		ModelId = Path.GetFileNameWithoutExtension(modelPath);
	}

	internal string ModelPath { get; }
	internal string ModelId { get; }

	/// <summary>The backend the loaded model runs on, or <see langword="null"/> before it loads.</summary>
	public LiteRtLmBackend? ActiveBackend { get; private set; }

	internal int? Dimensions { get; private set; }
	internal TimeSpan? LoadTime { get; private set; }

	/// <summary>Loads the model now rather than on the first request.</summary>
	public async Task LoadModelAsync(CancellationToken cancellationToken = default)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			await Task.Run(EnsureLoaded, CancellationToken.None).ConfigureAwait(false);
		}
		finally
		{
			_gate.Release();
		}
	}

	private void EnsureLoaded()
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		if (_engine != 0)
			return;
		LiteRtLmLibrary.EnsureLoaded();
		if (!File.Exists(ModelPath))
			throw new InvalidOperationException($"The LiteRT-LM model file '{ModelPath}' does not exist. Download or copy it before using it.");
		var info = LiteRtLmModelInfo.Read(ModelPath);
		if (!info.IsEmbeddingModel)
			throw new InvalidOperationException($"'{Path.GetFileName(ModelPath)}' is not a LiteRT-LM embedding model.");
		var backend = info.Resolve(_backend);
		var cache = Path.Combine(Path.GetTempPath(), "litertlm");
		Directory.CreateDirectory(cache);

		var started = System.Diagnostics.Stopwatch.GetTimestamp();
		LiteRtLmNative.Check(LiteRtLmNative.EmbeddingEngineSettingsCreate(ModelPath, LiteRtLmModelInfo.ToNative(backend), null, null, out var settings),
			"litert_lm_embedding_engine_settings_create");
		try
		{
			LiteRtLmNative.Check(LiteRtLmNative.EmbeddingEngineSettingsSetCacheDir(settings, cache), "litert_lm_embedding_engine_settings_set_cache_dir");
			LiteRtLmNative.Check(LiteRtLmNative.EmbeddingEngineCreate(settings, out _engine), "litert_lm_embedding_engine_create");
		}
		finally
		{
			LiteRtLmNative.EmbeddingEngineSettingsDelete(settings);
		}
		LoadTime = System.Diagnostics.Stopwatch.GetElapsedTime(started);
		ActiveBackend = backend;
		Dimensions = info.EmbeddingDimensions;
	}

	public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
		IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(values);
		var texts = values.ToArray();
		if (texts.Any(string.IsNullOrEmpty))
			throw new ArgumentException("LiteRT-LM cannot embed empty input.", nameof(values));
		if (options?.Dimensions is <= 0)
			throw new ArgumentOutOfRangeException(nameof(options), "Dimensions must be positive.");
		if (texts.Length == 0)
			throw new ArgumentException("At least one input is required.", nameof(values));
		cancellationToken.ThrowIfCancellationRequested();

		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			// "normalize" (bool) in AdditionalProperties scales vectors to unit length; unset keeps the model's default.
			bool? normalize = options?.AdditionalProperties?.TryGetValue("normalize", out bool value) == true ? value : null;
			var vectors = await Task.Run(() => { EnsureLoaded(); return Compute(texts, options?.Dimensions, normalize); }, CancellationToken.None)
				.ConfigureAwait(false);
			cancellationToken.ThrowIfCancellationRequested();
			var result = new GeneratedEmbeddings<Embedding<float>>(texts.Length);
			var created = DateTimeOffset.UtcNow;
			foreach (var vector in vectors)
				result.Add(new Embedding<float>(vector) { ModelId = ModelId, CreatedAt = created });
			return result;
		}
		finally
		{
			_gate.Release();
		}
	}

	// Returns one managed array per input, each copied once from native memory.
	private unsafe float[][] Compute(string[] texts, int? dimensions, bool? normalize)
	{
		var inputs = new nint[texts.Length];
		nint options = 0, responses = 0;
		try
		{
			for (var i = 0; i < texts.Length; i++)
			{
				var bytes = System.Text.Encoding.UTF8.GetBytes(texts[i]);
				fixed (byte* data = bytes)
					LiteRtLmNative.Check(LiteRtLmNative.InputDataCreate(InputDataType.Text, data, (nuint)bytes.Length, out inputs[i]), "litert_lm_input_data_create");
			}
			LiteRtLmNative.Check(LiteRtLmNative.EmbeddingOptionsCreate(out options), "litert_lm_embedding_options_create");
			if (normalize is { } unit)
				LiteRtLmNative.Check(LiteRtLmNative.EmbeddingOptionsSetNormalize(options, unit), "litert_lm_embedding_options_set_normalize");
			if (dimensions is { } size)
				LiteRtLmNative.Check(LiteRtLmNative.EmbeddingOptionsSetOutputSize(options, size), "litert_lm_embedding_options_set_output_size");

			// Each batch item is a one-element input list. Heap arrays: batches can be large.
			var rowArray = new nint[texts.Length];
			var countArray = new nuint[texts.Length];
			fixed (nint* rowPointers = rowArray)
			fixed (nuint* counts = countArray)
			fixed (nint* items = inputs)
			{
				var rows = (nint**)rowPointers;
				for (var i = 0; i < texts.Length; i++)
				{
					rows[i] = items + i;
					counts[i] = 1;
				}
				LiteRtLmNative.Check(
					LiteRtLmNative.EmbeddingEngineComputeEmbeddingBatch(_engine, rows, counts, (nuint)texts.Length, options, out responses),
					"litert_lm_embedding_engine_compute_embedding_batch");
			}

			LiteRtLmNative.Check(LiteRtLmNative.EmbeddingResponsesGetSize(responses, out var count), "litert_lm_embedding_responses_get_size");
			var vectors = new float[(int)count][];
			for (nuint i = 0; i < count; i++)
			{
				LiteRtLmNative.Check(LiteRtLmNative.EmbeddingResponsesGetAt(responses, i, out var response), "litert_lm_embedding_responses_get_at");
				LiteRtLmNative.Check(LiteRtLmNative.EmbeddingResponseGetSize(response, out var length), "litert_lm_embedding_response_get_size");
				LiteRtLmNative.Check(LiteRtLmNative.EmbeddingResponseGetValues(response, out var values), "litert_lm_embedding_response_get_values");
				var vector = new ReadOnlySpan<float>(values, (int)length).ToArray();
				if (vector.Length == 0 || !vector.AsSpan().ContainsAnyExcept(0f) || vector.Any(v => !float.IsFinite(v)))
					throw new InvalidOperationException($"LiteRT-LM computed an invalid (empty, all-zero, or non-finite) embedding on the {ActiveBackend}.");
				vectors[i] = vector;
			}
			return vectors;
		}
		finally
		{
			if (responses != 0) LiteRtLmNative.EmbeddingResponsesDelete(responses);
			if (options != 0) LiteRtLmNative.EmbeddingOptionsDelete(options);
			foreach (var input in inputs)
				if (input != 0) LiteRtLmNative.InputDataDelete(input);
		}
	}

	public object? GetService(Type serviceType, object? serviceKey = null)
	{
		ArgumentNullException.ThrowIfNull(serviceType);
		if (serviceKey is not null)
			return null;
		if (serviceType.IsInstanceOfType(this))
			return this;
		// Dimensions are known once the model has loaded.
		return serviceType == typeof(EmbeddingGeneratorMetadata)
			? new EmbeddingGeneratorMetadata("litert-lm", defaultModelId: ModelId, defaultModelDimensions: Dimensions)
			: null;
	}

	public void Dispose()
	{
		_gate.Wait();
		try
		{
			if (_disposed)
				return;
			_disposed = true;
			if (_engine != 0)
				LiteRtLmNative.EmbeddingEngineDelete(_engine);
			_engine = 0;
		}
		finally
		{
			_gate.Release();
		}
	}
}
