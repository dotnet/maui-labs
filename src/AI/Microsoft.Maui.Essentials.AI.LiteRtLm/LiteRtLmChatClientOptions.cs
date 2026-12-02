namespace Microsoft.Maui.Essentials.AI;

/// <summary>Configures how <see cref="LiteRtLmChatClient"/> loads a LiteRT-LM model.</summary>
public sealed class LiteRtLmChatClientOptions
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
	/// Gets or sets the context size in tokens (prompt plus reply) for models with a dynamic context.
	/// <see langword="null"/> uses the model's default.
	/// </summary>
	public int? MaxContextTokens { get; set; }

	/// <summary>
	/// Gets or sets the model ID reported in metadata and responses.
	/// <see langword="null"/> uses the model file name without its extension.
	/// </summary>
	public string? ModelId { get; set; }
}

/// <summary>Identifies the hardware a LiteRT-LM model runs on.</summary>
public enum LiteRtLmBackend
{
	/// <summary>
	/// Use the model's default backend: the first CPU or GPU backend its metadata declares (the CPU when it
	/// declares neither). Models published by litert-community declare the CPU first.
	/// </summary>
	Default,

	/// <summary>Use the GPU. Not every model that declares GPU support runs correctly on every GPU.</summary>
	Gpu,

	/// <summary>Use the CPU.</summary>
	Cpu,
}
