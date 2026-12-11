namespace Microsoft.Maui.Essentials.AI;

/// <summary>Configures how <see cref="LiteRtLmEmbeddingGenerator"/> loads and runs a LiteRT-LM embedding model.</summary>
public sealed class LiteRtLmEmbeddingGeneratorOptions
{
	/// <summary>
	/// Gets or sets the hardware backend. The default, <see cref="LiteRtLmBackend.Default"/>, uses the backend the
	/// model file declares as its default. An explicit backend is used as is, with no fallback.
	/// </summary>
	public LiteRtLmBackend Backend { get; set; } = LiteRtLmBackend.Default;

	/// <summary>
	/// Gets or sets a writable directory where LiteRT-LM caches compiled model artifacts between launches.
	/// <see langword="null"/> uses a <c>litertlm</c> folder in the app's cache directory.
	/// </summary>
	public string? CacheDirectory { get; set; }

	/// <summary>
	/// Gets or sets the maximum input length in tokens for models with a dynamic input size.
	/// <see langword="null"/> uses the model's default.
	/// </summary>
	public int? MaxInputTokens { get; set; }

	/// <summary>
	/// Gets or sets whether vectors are scaled to unit length, so a dot product equals cosine similarity.
	/// <see langword="null"/> uses the model's default.
	/// </summary>
	public bool? Normalize { get; set; }

	/// <summary>
	/// Gets or sets the model ID reported in metadata and embeddings.
	/// <see langword="null"/> uses the model file name without its extension.
	/// </summary>
	public string? ModelId { get; set; }
}
