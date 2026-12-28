using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Maui.Essentials.AI;
using Microsoft.Windows.AI;
using Microsoft.Windows.AI.Text;
using Windows.ApplicationModel;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

var mode = args.FirstOrDefault() ?? "--info";
var clientKind = GetOption(args, "--client") ?? "adapter";

if (mode == "--info")
{
    Environment.Exit(await RunInfoAsync());
}

if (mode == "--prompt")
{
    var prompt = GetOption(args, "--prompt") ?? "What is today's date and what is 17 * 23?";
    Environment.Exit(await RunInteractivePromptAsync(clientKind, prompt));
}

if (mode == "--bench")
{
    var suite = GetOption(args, "--bench") ?? "all";
    Environment.Exit(await RunBenchAsync(clientKind, suite));
}

Console.WriteLine("Usage:");
Console.WriteLine("  winai-tool-console --info");
Console.WriteLine("  winai-tool-console --prompt \"<text>\" [--client plan|baseline|native]");
Console.WriteLine("  winai-tool-console --bench [all|core|country|location|pair] [--client plan|baseline]");
return 0;

static string? GetOption(string[] arguments, string flag)
{
    for (var i = 0; i < arguments.Length - 1; i++)
    {
        if (string.Equals(arguments[i], flag, StringComparison.OrdinalIgnoreCase))
            return arguments[i + 1];
    }
    return null;
}

static bool HasWatermark(string text) =>
    text.Contains("\u200B\u034F\u2060\u200B", StringComparison.Ordinal);

static async Task<int> RunInfoAsync()
{
    Console.WriteLine($"OS: {Environment.OSVersion.VersionString}");
    try
    {
        Console.WriteLine($"Package: {Package.Current.Id.FamilyName}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Package identity unavailable: {ex.Message}");
    }

    var ready = LanguageModel.GetReadyState();
    Console.WriteLine($"ReadyState: {ready}");
    if (ready != AIFeatureReadyState.Ready)
        return 2;

    var sw = Stopwatch.StartNew();
    using var model = await LanguageModel.CreateAsync();
    Console.WriteLine($"LanguageModel.CreateAsync: {sw.ElapsedMilliseconds} ms");
    Console.WriteLine($"ModelName: {model.ModelName}");
    Console.WriteLine($"ModelVersion: {model.ModelVersion}");

    sw.Restart();
    var textOp = model.GenerateResponseAsync("Reply with the single word OK.");
    LanguageModelResponseResult textResult;
    try
    {
        textResult = await textOp.AsTask().WaitAsync(TimeSpan.FromSeconds(20));
    }
    catch (TimeoutException)
    {
        textOp.Cancel();
        Console.WriteLine($"GenerateResponseAsync timed out after {sw.ElapsedMilliseconds} ms (native NPU daemon wedged).");
        return 3;
    }
    Console.WriteLine($"GenerateResponseAsync ({sw.ElapsedMilliseconds} ms): status={textResult.Status}, hasWatermark={HasWatermark(textResult.Text)}, text={JsonSerializer.Serialize(textResult.Text)}");

    sw.Restart();
    const string schema = """{"type":"object","properties":{"word":{"type":"string"}},"required":["word"],"additionalProperties":false}""";
    var jsonOp = model.GenerateStructuredJsonResponseAsync("Return word set to OK.", schema);
    GenerateStructuredJsonResponseResult jsonResult;
    try
    {
        jsonResult = await jsonOp.AsTask().WaitAsync(TimeSpan.FromSeconds(20));
    }
    catch (TimeoutException)
    {
        jsonOp.Cancel();
        Console.WriteLine($"GenerateStructuredJsonResponseAsync timed out after {sw.ElapsedMilliseconds} ms.");
        return 3;
    }
    Console.WriteLine($"GenerateStructuredJsonResponseAsync ({sw.ElapsedMilliseconds} ms): status={jsonResult.Status}, hasWatermark={HasWatermark(jsonResult.Text)}, json={jsonResult.Text}");
    return 0;
}

static IChatClient BuildPipeline(string clientKind, IChatClient observedNative)
{
    if (string.Equals(clientKind, "native", StringComparison.OrdinalIgnoreCase))
        return observedNative;

    return new WindowsAIToolCallingClient(observedNative)
        .AsBuilder()
        .UseFunctionInvocation()
        .Build();
}

static async Task<int> RunInteractivePromptAsync(string clientKind, string prompt)
{
    using var native = new WindowsAIChatClient();
    using var traced = new TracingNativeClient(native);
    using var client = BuildPipeline(clientKind, traced);

    AIFunction dateTool = AIFunctionFactory.Create(
        () => DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"),
        "get_current_local_datetime",
        "Read the current local date and time.");
    AIFunction calcTool = AIFunctionFactory.Create(
        ([Description("First operand.")] double left,
         [Description("Operation: add, subtract, multiply, or divide.")] string operation,
         [Description("Second operand.")] double right) => operation.ToLowerInvariant() switch
        {
            "add" or "+" => left + right,
            "subtract" or "-" => left - right,
            "multiply" or "*" => left * right,
            "divide" or "/" => left / right,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        },
        "calculate",
        "Perform one deterministic arithmetic operation.");

    var options = string.Equals(clientKind, "native", StringComparison.OrdinalIgnoreCase)
        ? new ChatOptions { Temperature = 0, TopP = 1, TopK = 1 }
        : new ChatOptions
        {
            Tools = [dateTool, calcTool],
            AllowMultipleToolCalls = true,
            Temperature = 0,
            TopP = 1,
            TopK = 1,
        };

    var sw = Stopwatch.StartNew();
    var response = await client.GetResponseAsync(new ChatMessage[] { new(ChatRole.User, prompt) }, options);
    Console.WriteLine($"--- Final ({sw.ElapsedMilliseconds} ms, {traced.CallCount} native calls) ---");
    Console.WriteLine(response.Text);
    return 0;
}

static async Task<int> RunBenchAsync(string clientKind, string suite)
{
    string[] names = suite.ToLowerInvariant() switch
    {
        "core" => ["greeting", "single_date", "missing_id"],
        "country" => ["country_city_landmark"],
        "location" => ["location_time_weather"],
        "pair" => ["independent_pair"],
        _ => ["greeting", "single_date", "missing_id", "independent_pair", "country_city_landmark", "location_time_weather"],
    };

    using var native = new WindowsAIChatClient();
    var failures = 0;
    foreach (var name in names)
    {
        Console.WriteLine($"\n=== [{clientKind}] {name} ===");
        var passed = await RunScenarioAsync(clientKind, name, native);
        if (!passed)
            failures++;
    }

    Console.WriteLine($"\nSummary [{clientKind}]: {names.Length - failures}/{names.Length} passed.");
    return failures == 0 ? 0 : 1;
}

static async Task<bool> RunScenarioAsync(string clientKind, string name, IChatClient native)
{
    var tag = "R" + Random.Shared.Next(10000, 99999);
    var calls = new List<(string Name, string Args)>();

    AIFunction Record(string toolName, Delegate impl, string description) =>
        AIFunctionFactory.Create(impl, toolName, description);

    var date = Record("get_date", () => { calls.Add(("get_date", "{}")); return "2026-12-07"; },
        "Read the current synthetic local calendar date when the user requests it.");
    var order = Record("lookup_order",
        ([Description("Order identifier supplied by the user.")] string orderId) =>
        {
            calls.Add(("lookup_order", JsonSerializer.Serialize(new { orderId })));
            return JsonSerializer.SerializeToElement(new { orderId, status = "shipped" });
        },
        "Retrieve a specific order's current status; ask the user for its ID when absent.");

    string prompt;
    AIFunction[] tools;
    bool multiple;
    Func<string, bool> verify;

    switch (name)
    {
        case "greeting":
            prompt = "Hi! No external information needed.";
            tools = [date, order];
            multiple = true;
            verify = text => calls.Count == 0 && !string.IsNullOrWhiteSpace(text);
            break;
        case "single_date":
            prompt = "Read the current local calendar date for me.";
            tools = [date, order];
            multiple = false;
            verify = text => calls.Count == 1 && calls[0].Name == "get_date" &&
                (text.Contains("2026-12-07", StringComparison.OrdinalIgnoreCase) ||
                 (text.Contains("December", StringComparison.OrdinalIgnoreCase) && text.Contains("2026", StringComparison.OrdinalIgnoreCase)));
            break;
        case "missing_id":
            prompt = "Please check my order's status; I don't have the order identifier.";
            tools = [order];
            multiple = false;
            verify = text => calls.Count == 0 && text.Contains('?') && !text.Contains("shipped", StringComparison.OrdinalIgnoreCase);
            break;
        case "independent_pair":
            var pairWeather = Record("get_weather",
                ([Description("City named in the request.")] string city) =>
                {
                    calls.Add(("get_weather", JsonSerializer.Serialize(new { city })));
                    return JsonSerializer.SerializeToElement(new { city, condition = "cloudy", reportId = tag });
                },
                "Retrieve synthetic current weather and a report identifier for a supplied city.");
            prompt = "Read today's date and the current weather in Paris. Include the weather report identifier.";
            tools = [date, pairWeather];
            multiple = true;
            verify = text => calls.Count == 2 &&
                calls.Any(c => c.Name == "get_date") &&
                calls.Any(c => c.Name == "get_weather" && c.Args.Contains("Paris", StringComparison.Ordinal)) &&
                text.Contains("Paris", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("cloudy", StringComparison.OrdinalIgnoreCase) &&
                text.Contains(tag, StringComparison.OrdinalIgnoreCase);
            break;
        case "country_city_landmark":
            var country = Record("get_country", () =>
            {
                calls.Add(("get_country", "{}"));
                return JsonSerializer.SerializeToElement(new { country = "Norway", state = "active" });
            }, "Read the user's current country.");
            var city = Record("get_city", ([Description("The country returned by get_country.")] string country) =>
            {
                calls.Add(("get_city", JsonSerializer.Serialize(new { country })));
                return JsonSerializer.SerializeToElement(new { city = "Bergen", country });
            }, "Look up a city in the supplied country.");
            var landmark = Record("get_landmark", ([Description("The city returned by get_city.")] string city) =>
            {
                calls.Add(("get_landmark", JsonSerializer.Serialize(new { city })));
                return JsonSerializer.SerializeToElement(new { city, landmark = "Bryggen", reference = tag });
            }, "Retrieve a famous landmark in the supplied city and its reference identifier.");
            prompt = "Find my current country, then a city in that country, then a famous landmark in that city. Tell me the country, city, landmark, and returned landmark reference.";
            tools = [country, city, landmark];
            multiple = true;
            verify = text => calls.Select(c => c.Name).SequenceEqual(new[] { "get_country", "get_city", "get_landmark" }) &&
                calls[1].Args == """{"country":"Norway"}""" &&
                calls[2].Args == """{"city":"Bergen"}""" &&
                text.Contains("Norway", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("Bergen", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("Bryggen", StringComparison.OrdinalIgnoreCase) &&
                text.Contains(tag, StringComparison.OrdinalIgnoreCase);
            break;
        case "location_time_weather":
            var loc = Record("get_location", () =>
            {
                calls.Add(("get_location", "{}"));
                return JsonSerializer.SerializeToElement(new { location = "Reykjavik", station = "N17" });
            }, "Read the user's current location.");
            var time = Record("get_local_time", ([Description("The location returned by get_location.")] string location) =>
            {
                calls.Add(("get_local_time", JsonSerializer.Serialize(new { location })));
                return JsonSerializer.SerializeToElement(new { local_time = "09:42", calendar_date = "2026-12-07" });
            }, "Read the current local time at a supplied location.");
            var locWeather = Record("get_weather",
                ([Description("Location returned by get_location.")] string location,
                 [Description("Local time returned by get_local_time, not its calendar date.")] string localTime) =>
                {
                    calls.Add(("get_weather", JsonSerializer.Serialize(new { location, localTime })));
                    return JsonSerializer.SerializeToElement(new { location, localTime, condition = "drizzle", reportId = tag });
                },
                "Read the forecast for a location at its actual local time; needs both earlier results.");
            prompt = "Get my location, then the current local time there, then the weather for that location and time. Combine the location, time, weather, and returned report identifier in the answer.";
            tools = [loc, time, locWeather];
            multiple = true;
            verify = text => calls.Select(c => c.Name).SequenceEqual(new[] { "get_location", "get_local_time", "get_weather" }) &&
                calls[1].Args == """{"location":"Reykjavik"}""" &&
                calls[2].Args == """{"location":"Reykjavik","localTime":"09:42"}""" &&
                text.Contains("Reykjavik", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("09:42", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("drizzle", StringComparison.OrdinalIgnoreCase) &&
                text.Contains(tag, StringComparison.OrdinalIgnoreCase);
            break;
        default:
            throw new ArgumentOutOfRangeException(nameof(name));
    }

    using var traced = new TracingNativeClient(native);
    using var client = BuildPipeline(clientKind, traced);
    var options = new ChatOptions
    {
        Tools = [.. tools],
        AllowMultipleToolCalls = multiple,
        Temperature = 0,
        TopP = 1,
        TopK = 1,
        Instructions = "Use the supplied read-only tools for requested external facts. Do not invent values. " +
            "Wait for upstream results before binding dependent arguments. Answer every requested fact from the actual results, preserving returned report identifiers."
    };

    var sw = Stopwatch.StartNew();
    try
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var response = await client.GetResponseAsync(new ChatMessage[] { new(ChatRole.User, prompt) }, options, cts.Token);
        var ok = verify(response.Text);
        Console.WriteLine($"Calls: {string.Join(" -> ", calls.Select(c => $"{c.Name}({c.Args})"))}");
        Console.WriteLine($"Answer: {response.Text}");
        Console.WriteLine($"Result: {(ok ? "PASS" : "FAIL")} in {sw.ElapsedMilliseconds} ms ({traced.CallCount} native calls)");
        return ok;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Calls before error: {string.Join(" -> ", calls.Select(c => $"{c.Name}({c.Args})"))}");
        Console.WriteLine($"ERROR after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}");
        return false;
    }
}

internal sealed class TracingNativeClient(IChatClient inner) : IChatClient
{
    public int CallCount { get; private set; }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var idx = ++CallCount;
        var schemaName = (options?.ResponseFormat as ChatResponseFormatJson)?.SchemaName ?? "text";
        var sw = Stopwatch.StartNew();
        var response = await inner.GetResponseAsync(messages, options, cancellationToken);
        var compact = response.Text.Replace("\r", "").Replace("\n", " ");
        if (compact.Length > 220)
            compact = compact[..220] + "...";
        Console.WriteLine($"  [native #{idx} {schemaName} {sw.ElapsedMilliseconds}ms] {compact}");
        return response;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var idx = ++CallCount;
        var schemaName = (options?.ResponseFormat as ChatResponseFormatJson)?.SchemaName ?? "stream";
        var sw = Stopwatch.StartNew();
        var sb = new StringBuilder();
        await foreach (var update in inner.GetStreamingResponseAsync(messages, options, cancellationToken).WithCancellation(cancellationToken))
        {
            sb.Append(update.Text);
            yield return update;
        }
        var compact = sb.ToString().Replace("\r", "").Replace("\n", " ");
        if (compact.Length > 220)
            compact = compact[..220] + "...";
        Console.WriteLine($"  [native #{idx} {schemaName} {sw.ElapsedMilliseconds}ms] {compact}");
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => inner.GetService(serviceType, serviceKey);
    public void Dispose() { }
}
