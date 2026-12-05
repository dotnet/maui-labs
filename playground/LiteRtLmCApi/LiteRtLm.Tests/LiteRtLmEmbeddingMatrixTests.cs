using System.Diagnostics;
using System.Numerics.Tensors;
using System.Text;
using LiteRtLm.CApi;
using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

// Ported from Tests/Android/LiteRtLmEmbeddingGeneratorTests.cs (LiteRtLmEmbeddingMatrixTests); only the device line and constructor options differ.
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
		report.AppendLine($"Device: {System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})");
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
		using var generator = new LiteRtLmEmbeddingGenerator(path, backend);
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
