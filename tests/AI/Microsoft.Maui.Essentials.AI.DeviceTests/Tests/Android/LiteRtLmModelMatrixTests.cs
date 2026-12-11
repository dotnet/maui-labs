#if ANDROID
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

/// <summary>
/// Runs the same scenarios against every <c>.litertlm</c> model pushed to the test models folder and
/// reports backend, load time, chat, tool calling, structured output, and rough decode speed per model.
/// The report is written to the test output and to <c>models/litertlm-matrix.md</c>.
/// Filter with <c>--filter Category=LiteRtLmModelMatrix</c>.
/// </summary>
[Collection(nameof(LiteRtLmCollection))]
public class LiteRtLmModelMatrixTests(ITestOutputHelper output)
{
	private const string WeatherSecret = "drizzle and 17 degrees";

	public sealed record CityInfo(string City, string Country);

	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	[Trait("Category", "LiteRtLmModelMatrix")]
	public async Task EveryPushedModel_RunsTheProviderScenarios()
	{
		var models = LiteRtLmTestModels.All;
		Assert.NotEmpty(models);

		var report = new StringBuilder();
		var device = global::Android.OS.Build.Manufacturer + " " + global::Android.OS.Build.Model;
		var api = (int)global::Android.OS.Build.VERSION.SdkInt;
		var abis = string.Join("/", global::Android.OS.Build.SupportedAbis ?? []);
		report.AppendLine($"Device: {device} (API {api}, {abis})");
		report.AppendLine();
		report.AppendLine("| Model | Size | Capabilities | Backend | Load | Chat | Decode | Tool call | Schema (constrained) | Schema (prompted) | CPU load / decode |");
		report.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");

		foreach (var path in models)
		{
			var row = await RunModelAsync(path);
			report.AppendLine(row);
			output.WriteLine(row);
			await File.WriteAllTextAsync(Path.Combine(LiteRtLmTestModels.Directory, "litertlm-matrix.md"), report.ToString());
		}
		output.WriteLine(report.ToString());
	}

	private async Task<string> RunModelAsync(string path)
	{
		var name = Path.GetFileNameWithoutExtension(path);
		var size = $"{new FileInfo(path).Length / 1_000_000} MB";
		var status = await LiteRtLmChatClient.GetModelStatusAsync(path);
		var capabilities = string.Join(", ", (status.Capabilities ?? []).Except(
			[ChatModelCapability.Text, ChatModelCapability.Streaming, ChatModelCapability.TokenUsage, ChatModelCapability.StructuredOutput]));
		if (capabilities.Length == 0)
			capabilities = "text";

		string backend, load, chat, decode, tool, constrained, prompted, cpu;
		using (var client = new LiteRtLmChatClient(path))
		{
			var stopwatch = Stopwatch.StartNew();
			try
			{
				await client.LoadModelAsync();
			}
			catch (Exception error)
			{
				return $"| {name} | {size} | {capabilities} | failed | {Describe(error)} | | | | | | |";
			}
			backend = client.ActiveBackend?.ToString() ?? "?";
			load = $"{stopwatch.Elapsed.TotalSeconds:0.0}s";
			(chat, decode) = await ChatAsync(client);
			tool = await ToolAsync(client);
			constrained = await ConstrainedAsync(client);
			prompted = await PromptedAsync(client);
		}

		if (backend == nameof(LiteRtLmBackend.Gpu))
		{
			using var cpuClient = new LiteRtLmChatClient(path, new() { Backend = LiteRtLmBackend.Cpu });
			var stopwatch = Stopwatch.StartNew();
			try
			{
				await cpuClient.LoadModelAsync();
				var cpuLoad = stopwatch.Elapsed;
				var (_, cpuDecode) = await ChatAsync(cpuClient);
				cpu = $"{cpuLoad.TotalSeconds:0.0}s / {cpuDecode}";
			}
			catch (Exception error)
			{
				cpu = Describe(error);
			}
		}
		else
		{
			cpu = "(same)";
		}

		return $"| {name} | {size} | {capabilities} | {backend} | {load} | {chat} | {decode} | {tool} | {constrained} | {prompted} | {cpu} |";
	}

	private static async Task<(string Chat, string Decode)> ChatAsync(IChatClient client)
	{
		try
		{
			var stopwatch = Stopwatch.StartNew();
			var response = await client.GetResponseAsync(
				"What is the capital of France? Answer in one short sentence.",
				new ChatOptions { Temperature = 0, MaxOutputTokens = 128 });
			var elapsed = stopwatch.Elapsed;
			var ok = response.Text.Contains("Paris", StringComparison.OrdinalIgnoreCase);
			var speed = response.Usage?.OutputTokenCount is { } tokens && tokens > 0
				? $"{tokens / elapsed.TotalSeconds:0.0} tok/s ({tokens} tok, {elapsed.TotalSeconds:0.0}s)"
				: $"{elapsed.TotalSeconds:0.0}s";
			return ($"{(ok ? "ok" : "wrong")}: {Clip(response.Text)}", speed);
		}
		catch (Exception error)
		{
			return (Describe(error), "");
		}
	}

	private static async Task<string> ToolAsync(IChatClient client)
	{
		var calls = 0;
		var weather = AIFunctionFactory.Create((string city) =>
		{
			calls++;
			return $"The weather in {city} is {WeatherSecret}.";
		}, "get_weather", "Gets the current weather for a city.");
		// Not disposed: disposing the pipeline would dispose the shared inner client.
		var tools = client.AsBuilder().UseFunctionInvocation().Build();
		try
		{
			var response = await tools.GetResponseAsync(
				"What is the weather in Paris right now? Use the get_weather tool.",
				new ChatOptions { Tools = [weather], Temperature = 0, MaxOutputTokens = 256 });
			var used = response.Text.Contains("17", StringComparison.Ordinal);
			return calls == 0 ? $"no call: {Clip(response.Text)}"
				: $"{calls} call{(calls == 1 ? "" : "s")}, {(used ? "answer uses result" : "result ignored")}";
		}
		catch (Exception error)
		{
			return Describe(error);
		}
	}

	private static async Task<string> ConstrainedAsync(IChatClient client)
	{
		try
		{
			var response = await client.GetResponseAsync(
				"Which country is Paris in? Answer as JSON with the city and its country.",
				new ChatOptions
				{
					Temperature = 0,
					MaxOutputTokens = 128,
					ResponseFormat = ChatResponseFormat.ForJsonSchema<CityInfo>(),
				});
			return Check(response.Text);
		}
		catch (Exception error)
		{
			return Describe(error);
		}
	}

	// Not a provider feature (the contract forbids prompt fallback): measures how well the model follows a schema in instructions.
	private static async Task<string> PromptedAsync(IChatClient client)
	{
		try
		{
			var schema = AIJsonUtilities.CreateJsonSchema(typeof(CityInfo));
			var response = await client.GetResponseAsync(
				[
					new ChatMessage(ChatRole.System,
						$"Reply with only one JSON object, without code fences or other text, that matches this JSON schema: {schema.GetRawText()}"),
					new ChatMessage(ChatRole.User, "Which country is Paris in? Answer as JSON with the city and its country."),
				],
				new ChatOptions { Temperature = 0, MaxOutputTokens = 128 });
			var text = response.Text;
			var start = text.IndexOf('{');
			var end = text.LastIndexOf('}');
			return start >= 0 && end > start ? Check(text[start..(end + 1)]) + (start > 0 || end < text.TrimEnd().Length - 1 ? " (extracted)" : "")
				: $"no JSON: {Clip(text)}";
		}
		catch (Exception error)
		{
			return Describe(error);
		}
	}

	private static string Check(string json)
	{
		try
		{
			var value = JsonSerializer.Deserialize<CityInfo>(json, JsonSerializerOptions.Web);
			return value?.Country?.Contains("France", StringComparison.OrdinalIgnoreCase) == true
				? "ok" : $"valid JSON, wrong: {Clip(json)}";
		}
		catch (JsonException)
		{
			return $"invalid: {Clip(json)}";
		}
	}

	private static string Describe(Exception error) => $"{error.GetType().Name}: {Clip(error.Message)}";

	private static string Clip(string text)
	{
		text = text.ReplaceLineEndings(" ").Replace("|", "/", StringComparison.Ordinal).Trim();
		return text.Length > 60 ? text[..60] + "…" : text;
	}
}
#endif
