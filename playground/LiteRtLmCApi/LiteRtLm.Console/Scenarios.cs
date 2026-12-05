using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using LiteRtLm.CApi;
using Microsoft.Extensions.AI;

// Scenarios shared by the console harness and the Android probe.
// Scenarios: hello, stream, tools, required, schema, think, long, embed, cancel.
public static class Scenarios
{
	public static readonly string[] All = ["hello", "stream", "tools", "required", "schema", "think", "long", "embed", "cancel"];

	public static async Task RunAsync(string chatModel, string? embedModel, LiteRtLmBackend backend, string[] scenarios, TextWriter output)
	{
		bool Run(string name) => scenarios.Contains(name);
		var info = LiteRtLmModelInfo.Read(chatModel);
		output.WriteLine($"C API {LiteRtLmModelInfo.ApiVersion}; model: {Path.GetFileName(chatModel)} {info}");

		using var client = new LiteRtLmChatClient(chatModel, new() { Backend = backend, MaxContextTokens = 4096 });
		var load = Stopwatch.StartNew();
		await client.LoadModelAsync();
		output.WriteLine($"load: {client.LoadTime?.TotalSeconds:F1}s (wall {load.Elapsed.TotalSeconds:F1}s) on {client.ActiveBackend}");

		void Stats(string label, ChatResponse? response = null)
		{
			var s = client.LastTurnStats;
			output.WriteLine($"  [{label}] ttft={s.TimeToFirstTokenSeconds:F2}s prefill={s.PrefillTokens} tok @ {s.PrefillTokensPerSecond:F0} tok/s decode={s.DecodeTokens} tok @ {s.DecodeTokensPerSecond:F1} tok/s" +
				(response is null ? "" : $" usage={response.Usage?.InputTokenCount}/{response.Usage?.OutputTokenCount} finish={response.FinishReason}"));
		}

		var zero = new ChatOptions { Temperature = 0 };

		if (Run("hello"))
		{
			var response = await client.GetResponseAsync("In one sentence, what is the capital of France?", zero);
			output.WriteLine($"hello: {response.Text}");
			Stats("hello", response);
		}

		if (Run("stream"))
		{
			output.Write("stream: ");
			var updates = 0;
			var sw = Stopwatch.StartNew();
			TimeSpan? first = null;
			await foreach (var update in client.GetStreamingResponseAsync("Count from 1 to 10, separated by commas.", zero))
			{
				first ??= sw.Elapsed;
				updates++;
				output.Write(update.Text);
			}
			output.WriteLine($"\n  {updates} updates, first after {first?.TotalSeconds:F2}s, total {sw.Elapsed.TotalSeconds:F2}s");
			Stats("stream");
		}

		[Description("Gets the current weather for a city.")]
		static string GetWeather([Description("The city name")] string city) => $"{{\"city\":\"{city}\",\"temperature_c\":21,\"sky\":\"sunny\"}}";
		[Description("Gets the current time in a time zone.")]
		static string GetTime([Description("IANA time zone")] string zone) => "12:00";
		var weather = AIFunctionFactory.Create(GetWeather, "get_weather");
		var time = AIFunctionFactory.Create(GetTime, "get_time");

		if (Run("tools"))
		{
			var invoking = client.AsBuilder().UseFunctionInvocation().Build();
			var response = await invoking.GetResponseAsync("What's the weather in Paris?", new ChatOptions { Temperature = 0, Tools = [weather] });
			var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
			output.WriteLine($"tools: {calls.Count} call(s) [{string.Join(", ", calls.Select(c => $"{c.Name}({JsonSerializer.Serialize(c.Arguments)})"))}] -> {response.Text}");
		}

		if (Run("required"))
		{
			// A question that does not need a tool: only a forced tool choice makes the model call one.
			foreach (var mode in new ChatToolMode[] { ChatToolMode.Auto, ChatToolMode.RequireAny, ChatToolMode.RequireSpecific("get_time") })
			{
				try
				{
					var response = await client.GetResponseAsync("Say hello.", new ChatOptions { Temperature = 0, Tools = [weather, time], ToolMode = mode });
					var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
					output.WriteLine($"required[{Describe(mode)}]: {calls.Count} call(s) [{string.Join(", ", calls.Select(c => $"{c.Name}({JsonSerializer.Serialize(c.Arguments)})"))}] text='{Trim(response.Text)}'");
				}
				catch (Exception e)
				{
					output.WriteLine($"required[{Describe(mode)}]: {e.GetType().Name}: {e.Message}");
				}
			}
		}

		if (Run("schema"))
		{
			var schema = JsonDocument.Parse("""{"type":"object","properties":{"name":{"type":"string"},"country":{"type":"string"},"population":{"type":"integer"}},"required":["name","country","population"],"additionalProperties":false}""").RootElement;
			var response = await client.GetResponseAsync("Describe Paris.", new ChatOptions
			{
				Temperature = 0,
				ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "city"),
			});
			var valid = true;
			try { JsonDocument.Parse(response.Text); } catch { valid = false; }
			output.WriteLine($"schema: valid={valid} {response.Text}");
			Stats("schema", response);
		}

		if (Run("think") && info.Thinking)
		{
			var response = await client.GetResponseAsync("What is 17 * 23?", new ChatOptions { Reasoning = new() { Output = ReasoningOutput.Full }, MaxOutputTokens = 4096 });
			output.WriteLine($"think raw: {string.Join(" | ", response.Messages.SelectMany(m => m.Contents).Select(c => c.GetType().Name + ":" + Trim(c.ToString() ?? "")))}");
			var thoughts = string.Concat(response.Messages.SelectMany(m => m.Contents).OfType<TextReasoningContent>().Select(t => t.Text));
			output.WriteLine($"think: thoughts={thoughts.Length} chars, answer='{Trim(response.Text)}'");
		}

		if (Run("long"))
		{
			// About 1,000 prompt tokens and a 128-token answer, to compare prefill/TTFT across backends.
			var passage = string.Join(" ", Enumerable.Repeat("The quick brown fox jumps over the lazy dog while the river flows past the old mill and the farmers bring in the harvest before the autumn rains.", 35));
			var response = await client.GetResponseAsync($"{passage}\n\nSummarize the passage above in about 100 words.", new ChatOptions { Temperature = 0, MaxOutputTokens = 128 });
			output.WriteLine($"long: {response.Text.Length} chars");
			Stats("long", response);
		}

		if (Run("cancel"))
		{
			using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
			var sw = Stopwatch.StartNew();
			try
			{
				await foreach (var _ in client.GetStreamingResponseAsync("Write a 500 word essay about rivers.", new ChatOptions { MaxOutputTokens = 1000 }, cts.Token)) { }
				output.WriteLine("cancel: completed without cancellation");
			}
			catch (OperationCanceledException)
			{
				output.WriteLine($"cancel: cancelled after {sw.Elapsed.TotalSeconds:F2}s");
			}
			var after = await client.GetResponseAsync("Say OK.", zero);
			output.WriteLine($"cancel: next request ok='{Trim(after.Text)}'");
		}

		if (Run("embed") && embedModel is not null)
		{
			using var generator = new LiteRtLmEmbeddingGenerator(embedModel, new() { Backend = backend });
			await generator.LoadModelAsync();
			output.WriteLine($"embed: load {generator.LoadTime?.TotalSeconds:F1}s on {generator.ActiveBackend}, {generator.Dimensions} dims");
			string[] texts = ["Mount Fuji is the tallest mountain in Japan.", "The tallest peak in Japan is Fuji.", "Pasta is cooked in boiling water.", "How do I boil spaghetti?"];
			var sw = Stopwatch.StartNew();
			var vectors = await generator.GenerateAsync(texts);
			output.WriteLine($"embed: {vectors.Count} x {vectors[0].Vector.Length} in {sw.ElapsedMilliseconds} ms; sim(0,1)={Cos(vectors[0], vectors[1]):F3} sim(0,2)={Cos(vectors[0], vectors[2]):F3} sim(2,3)={Cos(vectors[2], vectors[3]):F3}");
			var batch = Enumerable.Range(0, 64).Select(i => $"Passage {i}: " + string.Join(" ", Enumerable.Repeat("rivers carry water from the mountains to the sea", 10))).ToArray();
			sw.Restart();
			await generator.GenerateAsync(batch);
			output.WriteLine($"embed: batch of 64 x ~100 tokens in {sw.ElapsedMilliseconds} ms");
		}

	}

	static float Cos(Embedding<float> a, Embedding<float> b)
	{
		var x = a.Vector.Span; var y = b.Vector.Span;
		float dot = 0, nx = 0, ny = 0;
		for (var i = 0; i < x.Length; i++) { dot += x[i] * y[i]; nx += x[i] * x[i]; ny += y[i] * y[i]; }
		return dot / MathF.Sqrt(nx * ny);
	}
	static string Trim(string text) => text.Length > 80 ? text[..80] + "…" : text;
	static string Describe(ChatToolMode mode) => mode switch
	{
		RequiredChatToolMode { RequiredFunctionName: { } name } => $"require {name}",
		RequiredChatToolMode => "require any",
		_ => "auto",
	};


}
