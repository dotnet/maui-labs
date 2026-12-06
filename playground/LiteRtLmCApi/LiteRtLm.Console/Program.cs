using LiteRtLm.CApi;

// Usage: LiteRtLm.Console <chat-model> [embedding-model|-] [cpu|gpu|default] [scenario,...]
var chatModel = Path.GetFullPath(args[0]);
var embedModel = args.Length > 1 && args[1] != "-" ? Path.GetFullPath(args[1]) : null;
var backend = args.Length > 2 ? Enum.Parse<LiteRtLmBackend>(args[2], ignoreCase: true) : LiteRtLmBackend.Default;
var scenarios = args.Length > 3 ? args[3].Split(',') : Scenarios.All;
await Scenarios.RunAsync(chatModel, embedModel, backend, scenarios, Console.Out);
