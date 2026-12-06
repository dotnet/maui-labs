using LiteRtLm.CApi.Interop;

namespace LiteRtLm.CApi;

/// <summary>The hardware a LiteRT-LM engine runs on.</summary>
/// <remarks>
/// There is no fallback: if the chosen backend can't load the model, loading fails with the native error.
/// For chat, the GPU is usually much faster on real hardware, mostly for long prompts. On a Pixel 10, a 1,000-token
/// prompt reached its first token in 2.8 s on the GPU against 13.8 s on the CPU. On an Apple M3 Pro it took 0.35 s
/// against 3.5 s, and replies decoded at 172 against 65 tokens per second. The GPU loads models more slowly, and
/// the first GPU load compiles programs. Embeddings were faster on the Pixel's CPU. Android emulators have no
/// working GPU backend.
/// </remarks>
public enum LiteRtLmBackend
{
	/// <summary>The backend the model file declares first (its default; the CPU for every model tested).</summary>
	Default = 0,
	/// <summary>The GPU: OpenCL on Android, WebGPU over Metal on macOS, D3D12 on Windows, Vulkan on Linux.</summary>
	Gpu = 1,
	/// <summary>The CPU.</summary>
	Cpu = 2,
}

/// <summary>What a <c>.litertlm</c> file's metadata declares, read without loading its weights.</summary>
internal sealed record LiteRtLmModelInfo(
	bool IsLanguageModel,
	bool IsEmbeddingModel,
	bool ToolCalling,
	bool Thinking,
	bool Vision,
	IReadOnlyList<LiteRtLmBackend> Backends,
	int? DefaultTopK,
	float? DefaultTopP,
	float? DefaultTemperature,
	int? EmbeddingDimensions)
{
	/// <summary>The C API version of the loaded native library.</summary>
	public static Version ApiVersion => LiteRtLmLibrary.ApiVersion;

	/// <summary>Reads a model file's metadata.</summary>
	public static unsafe LiteRtLmModelInfo Read(string path)
	{
		LiteRtLmLibrary.EnsureLoaded();
		LiteRtLmNative.Check(LiteRtLmNative.LoadedFileCreate(path, out var file), "litert_lm_loaded_file_create");
		try
		{
			LiteRtLmNative.Check(LiteRtLmNative.LoadedFileModelType(file, out var type), "litert_lm_loaded_file_model_type");
			var backendIds = stackalloc BackendType[8];
			var backends = new List<LiteRtLmBackend>();
			if (LiteRtLmNative.LoadedFileModalitySupportedBackends(file, Modality.Text, backendIds, 8, out var count) == Status.Ok)
			{
				for (var i = 0; i < (int)Math.Min(count, 8); i++)
				{
					if (backendIds[i] == BackendType.Gpu)
						backends.Add(LiteRtLmBackend.Gpu);
					else if (backendIds[i] == BackendType.Cpu)
						backends.Add(LiteRtLmBackend.Cpu);
				}
			}

			bool Flag(Func<nint, (Status, bool)> read) => read(file) is (Status.Ok, true);
			var vision = LiteRtLmNative.LoadedFileSupportsInputModality(file, Modality.Vision, out var v) == Status.Ok && v;
			int? topK = LiteRtLmNative.LoadedFileSamplerTopK(file, out var k) == Status.Ok ? k : null;
			float? topP = LiteRtLmNative.LoadedFileSamplerTopP(file, out var p) == Status.Ok ? p : null;
			float? temperature = LiteRtLmNative.LoadedFileSamplerTemperature(file, out var t) == Status.Ok ? t : null;
			int? dimensions = type == ModelType.Embedding && LiteRtLmNative.LoadedFileEmbeddingDimension(file, out var d) == Status.Ok ? d : null;

			return new(
				type == ModelType.Llm,
				type == ModelType.Embedding,
				Flag(f => (LiteRtLmNative.LoadedFileSupportsFunctionCalling(f, out var s), s)),
				Flag(f => (LiteRtLmNative.LoadedFileSupportsThinking(f, out var s), s)),
				vision,
				backends,
				topK,
				topP,
				temperature,
				dimensions);
		}
		finally
		{
			LiteRtLmNative.LoadedFileDelete(file);
		}
	}

	internal LiteRtLmBackend Resolve(LiteRtLmBackend requested) =>
		requested != LiteRtLmBackend.Default ? requested : Backends.Count > 0 ? Backends[0] : LiteRtLmBackend.Cpu;

	internal static string ToNative(LiteRtLmBackend backend) => backend == LiteRtLmBackend.Gpu ? "gpu" : "cpu";
}
