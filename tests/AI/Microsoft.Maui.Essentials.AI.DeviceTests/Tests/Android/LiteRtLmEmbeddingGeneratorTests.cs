#if ANDROID
using System.Diagnostics;
using System.Numerics.Tensors;
using System.Text;
using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

/// <summary>
/// Locates the LiteRT-LM embedding models the device tests run, in the test app's private
/// <c>files/embedding-models</c> folder (kept apart from the chat models so each matrix runs only its kind).
/// Copy a model there from a debug build with
/// <c>adb exec-in run-as com.microsoft.maui.ai.devicetests sh -c 'mkdir -p files/embedding-models; cat &gt; files/embedding-models/model.litertlm' &lt; model.litertlm</c>.
/// When the folder holds several models, <c>files/embedding-models/test-model.txt</c> names the one the shared suites use.
/// </summary>
internal static class LiteRtLmTestEmbeddingModels
{
	internal const string DefaultModelFileName = "embeddinggemma-2-text-270m.litertlm";

	internal static string Directory =>
		Path.Combine(global::Android.App.Application.Context.FilesDir!.AbsolutePath, "embedding-models");

	internal static IReadOnlyList<string> All =>
		System.IO.Directory.Exists(Directory)
			? System.IO.Directory.GetFiles(Directory, "*.litertlm").OrderBy(path => new FileInfo(path).Length).ToArray()
			: [];

	internal static string DefaultModelPath
	{
		get
		{
			var selection = Path.Combine(Directory, "test-model.txt");
			if (File.Exists(selection) && File.ReadAllText(selection).Trim() is { Length: > 0 } name)
				return Path.Combine(Directory, name);
			return All.Count == 1 ? All[0] : Path.Combine(Directory, DefaultModelFileName);
		}
	}
}

/// <summary>
/// Binds the shared suites to one <see cref="LiteRtLmEmbeddingGenerator"/> for the whole run, because each
/// generator loads the model's weights on its first request. Dispose only marks this wrapper disposed;
/// <see cref="LiteRtLmEmbeddingProviderTests"/> covers the real generator's own lifetime.
/// </summary>
public sealed class LiteRtLmTestEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
	private static readonly Lazy<LiteRtLmEmbeddingGenerator> Shared =
		new(() => new LiteRtLmEmbeddingGenerator(LiteRtLmTestEmbeddingModels.DefaultModelPath));
	private int _disposed;

	internal static LiteRtLmEmbeddingGenerator Inner => Shared.Value;

	public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
		IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
		return Inner.GenerateAsync(values, options, cancellationToken);
	}

	public object? GetService(Type serviceType, object? serviceKey = null)
	{
		ArgumentNullException.ThrowIfNull(serviceType);
		if (serviceKey is null && serviceType.IsInstanceOfType(this))
			return this;
		return ((IEmbeddingGenerator)Inner).GetService(serviceType, serviceKey);
	}

	public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}

[CollectionDefinition(nameof(LiteRtLmEmbeddingCollection), DisableParallelization = true)]
public class LiteRtLmEmbeddingCollection;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class LiteRtLmEmbeddingGeneratorInstantiationTests : EmbeddingGeneratorInstantiationTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class LiteRtLmEmbeddingGeneratorDisposalTests : EmbeddingGeneratorDisposalTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class LiteRtLmEmbeddingGeneratorGetServiceTests : EmbeddingGeneratorGetServiceTestsBase<LiteRtLmTestEmbeddingGenerator>
{
	protected override string ExpectedProviderName => "litert-lm";
	protected override string ExpectedDefaultModelId => Path.GetFileNameWithoutExtension(LiteRtLmTestEmbeddingModels.DefaultModelPath);
}

[Collection(nameof(LiteRtLmEmbeddingCollection))]
[Trait(TestTraits.RequiresModel, TestTraits.True)]
public class LiteRtLmEmbeddingGeneratorCancellationTests : EmbeddingGeneratorCancellationTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
[Trait(TestTraits.RequiresModel, TestTraits.True)]
public class LiteRtLmEmbeddingGeneratorConcurrencyTests : EmbeddingGeneratorConcurrencyTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
[Trait(TestTraits.RequiresModel, TestTraits.True)]
public class LiteRtLmEmbeddingGeneratorGenerateTests : EmbeddingGeneratorGenerateTestsBase<LiteRtLmTestEmbeddingGenerator>;

[Collection(nameof(LiteRtLmEmbeddingCollection))]
[Trait(TestTraits.RequiresModel, TestTraits.True)]
public class LiteRtLmEmbeddingGeneratorSimilarityTests : EmbeddingGeneratorSimilarityTestsBase<LiteRtLmTestEmbeddingGenerator>;

/// <summary>LiteRT-LM policy: model files, backends, dimensions, normalization, and lifetime.</summary>
[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class LiteRtLmEmbeddingProviderTests
{
	private static string MissingModelPath =>
		Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath, "missing-embedding.litertlm");

	[Fact]
	public void Constructor_RejectsRelativePathsAndInvalidOptions()
	{
		Assert.Throws<ArgumentException>(() => new LiteRtLmEmbeddingGenerator("models/embedding.litertlm"));
		Assert.Throws<ArgumentOutOfRangeException>(() =>
			new LiteRtLmEmbeddingGenerator(MissingModelPath, new() { MaxInputTokens = 0 }));
		Assert.Throws<ArgumentOutOfRangeException>(() =>
			new LiteRtLmEmbeddingGenerator(MissingModelPath, new() { Backend = (LiteRtLmBackend)42 }));
	}

	[Fact]
	public async Task GenerateAsync_MissingModelFile_ReportsThePath()
	{
		using var generator = new LiteRtLmEmbeddingGenerator(MissingModelPath, new() { ModelId = "custom" });
		Assert.Null(generator.ActiveBackend);
		Assert.Null(generator.Dimensions);
		Assert.Equal("custom", ((IEmbeddingGenerator)generator).GetService<EmbeddingGeneratorMetadata>()!.DefaultModelId);

		var error = await Assert.ThrowsAsync<InvalidOperationException>(() => generator.GenerateAsync(["hello"]));
		Assert.Contains(MissingModelPath, error.Message);
	}

	[Fact]
	public async Task GenerateAsync_AfterDispose_ThrowsObjectDisposed()
	{
		var generator = new LiteRtLmEmbeddingGenerator(MissingModelPath);
		generator.Dispose();
		await Assert.ThrowsAsync<ObjectDisposedException>(() => generator.GenerateAsync(["hello"]));
		await Assert.ThrowsAsync<ObjectDisposedException>(() => generator.LoadModelAsync());
	}

	[Fact]
	public async Task GenerateAsync_RejectsNonPositiveDimensions()
	{
		using var generator = new LiteRtLmEmbeddingGenerator(MissingModelPath);
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
			generator.GenerateAsync(["hello"], new EmbeddingGenerationOptions { Dimensions = 0 }));
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GenerateAsync_ChatModel_ReportsItIsNotAnEmbeddingModel()
	{
		var chatModel = LiteRtLmTestModels.All.FirstOrDefault();
		Assert.NotNull(chatModel);
		using var generator = new LiteRtLmEmbeddingGenerator(chatModel);
		var error = await Assert.ThrowsAnyAsync<Exception>(() => generator.GenerateAsync(["hello"]));
		Assert.Contains("not a LiteRT-LM embedding model", error.Message);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task LoadedModel_ReportsBackendDimensionsAndMetadata()
	{
		var generator = LiteRtLmTestEmbeddingGenerator.Inner;
		await generator.LoadModelAsync();

		Assert.NotNull(generator.ActiveBackend);
		Assert.True(generator.Dimensions > 0);
		var metadata = ((IEmbeddingGenerator)generator).GetService<EmbeddingGeneratorMetadata>()!;
		Assert.Equal(generator.Dimensions, metadata.DefaultModelDimensions);

		var embedding = Assert.Single(await generator.GenerateAsync(["hello"]));
		Assert.Equal(generator.Dimensions, embedding.Vector.Length);
		Assert.Equal(generator.ModelId, embedding.ModelId);
		Assert.NotNull(embedding.CreatedAt);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GenerateAsync_IsDeterministicAndBatchMatchesSingleRequests()
	{
		var generator = LiteRtLmTestEmbeddingGenerator.Inner;
		var batch = await generator.GenerateAsync(["The cat sleeps.", "Stocks fell today."]);
		var first = Assert.Single(await generator.GenerateAsync(["The cat sleeps."]));
		var second = Assert.Single(await generator.GenerateAsync(["Stocks fell today."]));

		Assert.True(TensorPrimitives.CosineSimilarity(batch[0].Vector.Span, first.Vector.Span) > 0.999f);
		Assert.True(TensorPrimitives.CosineSimilarity(batch[1].Vector.Span, second.Vector.Span) > 0.999f);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GenerateAsync_DimensionsTruncateTheVector()
	{
		var generator = LiteRtLmTestEmbeddingGenerator.Inner;
		var embedding = Assert.Single(await generator.GenerateAsync(["hello"], new EmbeddingGenerationOptions { Dimensions = 128 }));
		Assert.Equal(128, embedding.Vector.Length);
	}

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task Normalize_ProducesUnitLengthVectors()
	{
		using var generator = new LiteRtLmEmbeddingGenerator(LiteRtLmTestEmbeddingModels.DefaultModelPath, new() { Normalize = true });
		var embedding = Assert.Single(await generator.GenerateAsync(["A quick brown fox."]));
		Assert.Equal(1f, TensorPrimitives.Norm(embedding.Vector.Span), 0.01f);
	}
}

/// <summary>
/// Runs the same scenarios against every <c>.litertlm</c> embedding model pushed to the test folder on the model's
/// default backend, the GPU, and the CPU, and reports load time, batch time, how closely GPU and CPU vectors agree,
/// and how many paraphrases rank among each query's two nearest texts (inputs carry no task prefixes, so models
/// that expect them may rank lower). Only the default backend must load and embed: an explicit GPU may fail on
/// some models, and ranking is model quality, not client behavior.
/// The report is written to the test output and to <c>embedding-models/litertlm-embedding-matrix.md</c>.
/// Filter with <c>--filter Category=LiteRtLmEmbeddingMatrix</c>.
/// </summary>
[Collection(nameof(LiteRtLmEmbeddingCollection))]
public class LiteRtLmEmbeddingMatrixTests(ITestOutputHelper output)
{
	private static readonly string[] Corpus =
	[
		"How do I reset my password?",
		"Steps to change the password on your account",
		"The recipe needs two cups of flour",
		"Tomorrow will be sunny with light winds",
		"Our team won the football match on Saturday",
		"Bake the cake for forty minutes",
		"Forgot login credentials, need to recover access",
		"Rain is expected over the weekend",
	];

	private static readonly (int Query, int Expected)[] Paraphrases = [(0, 1), (0, 6), (3, 7), (2, 5)];

	// 64 passages of about 100 tokens, to compare backends beyond a few short texts.
	private static readonly string[] LargeBatch = Enumerable.Range(0, 64)
		.Select(index => $"Passage {index}: " + string.Join(" ", Enumerable.Repeat("The quick brown fox jumps over the lazy dog near the river bank.", 8)))
		.ToArray();

	private sealed record Run(string Backend, TimeSpan Load, TimeSpan Batch, TimeSpan LargeBatch, int Dimensions, GeneratedEmbeddings<Embedding<float>> Embeddings);

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	[Trait("Category", "LiteRtLmEmbeddingMatrix")]
	public async Task EveryPushedModel_EmbedsOnItsDefaultBackend()
	{
		var models = LiteRtLmTestEmbeddingModels.All;
		Assert.NotEmpty(models);

		var report = new StringBuilder();
		var device = global::Android.OS.Build.Manufacturer + " " + global::Android.OS.Build.Model;
		var api = (int)global::Android.OS.Build.VERSION.SdkInt;
		report.AppendLine($"Device: {device} (API {api})");
		report.AppendLine();
		report.AppendLine("| Model | Size | Dimensions | Default | GPU: load, batch of 8, batch of 64 long | CPU: load, batch of 8, batch of 64 long | GPU/CPU agreement | Ranking (GPU / CPU) |");
		report.AppendLine("|---|---|---|---|---|---|---|---|");

		var failures = new List<string>();
		foreach (var path in models)
		{
			var name = Path.GetFileNameWithoutExtension(path);
			var size = $"{new FileInfo(path).Length / 1_000_000} MB";
			var (defaultError, defaultRun) = await TryRunAsync(path, LiteRtLmBackend.Default);
			if (defaultRun is null)
				failures.Add(name);
			var (gpuError, gpu) = await TryRunAsync(path, LiteRtLmBackend.Gpu);
			var (cpuError, cpu) = await TryRunAsync(path, LiteRtLmBackend.Cpu);
			var agreement = gpu is not null && cpu is not null
				? Enumerable.Range(0, Corpus.Length)
					.Min(index => TensorPrimitives.CosineSimilarity(gpu.Embeddings[index].Vector.Span, cpu.Embeddings[index].Vector.Span)).ToString("0.000")
				: "";
			var row = $"| {name} | {size} | {defaultRun?.Dimensions.ToString() ?? "?"} | {defaultRun?.Backend ?? "failed: " + defaultError} " +
				$"| {Describe(gpu, gpuError)} | {Describe(cpu, cpuError)} | {agreement} " +
				$"| {(gpu is null ? "" : $"{Rank(gpu.Embeddings)}/{Paraphrases.Length}")} / {(cpu is null ? "" : $"{Rank(cpu.Embeddings)}/{Paraphrases.Length}")} |";
			report.AppendLine(row);
			output.WriteLine(row);
			await File.WriteAllTextAsync(Path.Combine(LiteRtLmTestEmbeddingModels.Directory, "litertlm-embedding-matrix.md"), report.ToString());
		}
		output.WriteLine(report.ToString());
		Assert.Empty(failures);
	}

	private static string Describe(Run? run, string? error) =>
		run is null
			? $"failed: {error}"
			: $"{run.Load.TotalSeconds:0.0}s, {run.Batch.TotalMilliseconds:0}ms, {run.LargeBatch.TotalMilliseconds:0}ms";

	private static async Task<(string? Error, Run? Run)> TryRunAsync(string path, LiteRtLmBackend backend)
	{
		try
		{
			return (null, await RunAsync(path, backend));
		}
		catch (Exception error)
		{
			return (error.Message.Replace('|', '/'), null);
		}
	}

	private static async Task<Run> RunAsync(string path, LiteRtLmBackend backend)
	{
		using var generator = new LiteRtLmEmbeddingGenerator(path, new() { Backend = backend });
		var stopwatch = Stopwatch.StartNew();
		await generator.LoadModelAsync();
		var load = stopwatch.Elapsed;
		await generator.GenerateAsync(Corpus);
		stopwatch.Restart();
		var embeddings = await generator.GenerateAsync(Corpus);
		var batch = stopwatch.Elapsed;
		stopwatch.Restart();
		await generator.GenerateAsync(LargeBatch);
		return new(generator.ActiveBackend?.ToString() ?? "?", load, batch, stopwatch.Elapsed, embeddings[0].Vector.Length, embeddings);
	}

	// Counts paraphrases that rank among their query's two nearest other texts.
	private static int Rank(GeneratedEmbeddings<Embedding<float>> embeddings) =>
		Paraphrases.Count(pair => Enumerable.Range(0, Corpus.Length)
			.Where(index => index != pair.Query)
			.OrderByDescending(index => TensorPrimitives.CosineSimilarity(embeddings[pair.Query].Vector.Span, embeddings[index].Vector.Span))
			.Take(2)
			.Contains(pair.Expected));
}
#endif
