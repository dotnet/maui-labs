using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using LiteRtLm.CApi.Interop;

namespace LiteRtLm.CApi;

/// <summary>One request in LiteRT-LM conversation form: JSON for the preface and the message to send.</summary>
internal sealed class LiteRtLmTurn
{
	public string? SystemMessageJson { get; init; }
	public string? HistoryJson { get; init; }
	public required string MessageJson { get; init; }
	public string? ToolsJson { get; init; }
	public (int TopK, float TopP, float Temperature, int Seed)? Sampler { get; init; }
	public int? MaxOutputTokens { get; init; }
	public bool Thinking { get; init; }
	public string? ResponseSchema { get; init; }
	public string? ToolChoiceJson { get; init; }
}

/// <summary>What one native turn produced.</summary>
internal sealed class LiteRtLmTurnResult
{
	public string Text { get; set; } = "";
	public string Thoughts { get; set; } = "";
	public List<JsonElement> ToolCalls { get; } = [];
	public long? PrefillTokens { get; set; }
	public long? DecodeTokens { get; set; }
	public double? TimeToFirstTokenSeconds { get; set; }
	public double? PrefillTokensPerSecond { get; set; }
	public double? DecodeTokensPerSecond { get; set; }
}

/// <summary>
/// Owns one native LiteRT-LM engine. Turns run one at a time, each in its own native conversation, which is
/// deleted (after its stream reports a terminal chunk) before the next turn starts and before the engine is.
/// </summary>
internal sealed class LiteRtLmEngine : IDisposable
{
	private readonly SemaphoreSlim _gate = new(1, 1);
	private nint _engine;

	private LiteRtLmEngine(nint engine, LiteRtLmBackend backend, LiteRtLmModelInfo info, TimeSpan loadTime)
	{
		_engine = engine;
		Backend = backend;
		Info = info;
		LoadTime = loadTime;
	}

	public LiteRtLmBackend Backend { get; }
	public LiteRtLmModelInfo Info { get; }
	public TimeSpan LoadTime { get; }

	/// <summary>Creates an engine. Blocks for seconds while the model loads; call it off the UI thread.</summary>
	public static LiteRtLmEngine Create(string modelPath, LiteRtLmBackend backend, string cacheDirectory, int? maxNumTokens)
	{
		LiteRtLmLibrary.EnsureLoaded();
		if (!File.Exists(modelPath))
			throw new InvalidOperationException($"The LiteRT-LM model file '{modelPath}' does not exist. Download or copy it before using it.");

		var info = LiteRtLmModelInfo.Read(modelPath);
		if (!info.IsLanguageModel)
			throw new InvalidOperationException($"'{Path.GetFileName(modelPath)}' is not a LiteRT-LM language model.");
		var active = info.Resolve(backend);
		var native = LiteRtLmModelInfo.ToNative(active);
		Directory.CreateDirectory(cacheDirectory);

		var started = System.Diagnostics.Stopwatch.GetTimestamp();
		LiteRtLmNative.Check(
			LiteRtLmNative.EngineSettingsCreate(modelPath, native, info.Vision ? native : null, null, out var settings),
			"litert_lm_engine_settings_create");
		try
		{
			LiteRtLmNative.Check(LiteRtLmNative.EngineSettingsSetCacheDir(settings, cacheDirectory), "litert_lm_engine_settings_set_cache_dir");
			if (maxNumTokens is { } tokens)
				LiteRtLmNative.Check(LiteRtLmNative.EngineSettingsSetMaxNumTokens(settings, tokens), "litert_lm_engine_settings_set_max_num_tokens");
			// Benchmark collection is the only native source of per-turn prefill and decode token counts.
			LiteRtLmNative.Check(LiteRtLmNative.EngineSettingsEnableBenchmark(settings), "litert_lm_engine_settings_enable_benchmark");

			var status = LiteRtLmNative.EngineCreate(settings, out var engine);
			if (status != Status.Ok)
			{
				var error = LiteRtLmException.FromLastError(status, "litert_lm_engine_create");
				throw new InvalidOperationException(
					$"LiteRT-LM could not load '{Path.GetFileName(modelPath)}' on the {active.ToString().ToUpperInvariant()}: {error.Message}", error);
			}
			return new LiteRtLmEngine(engine, active, info, System.Diagnostics.Stopwatch.GetElapsedTime(started));
		}
		finally
		{
			LiteRtLmNative.EngineSettingsDelete(settings);
		}
	}

	/// <summary>Runs one turn; <paramref name="onDelta"/> receives streamed text (false) and thoughts (true).</summary>
	public async Task<LiteRtLmTurnResult> RunAsync(LiteRtLmTurn turn, Action<string, bool>? onDelta, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			ObjectDisposedException.ThrowIf(_engine == 0, this);
			return await RunLockedAsync(turn, onDelta, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_gate.Release();
		}
	}

	private async Task<LiteRtLmTurnResult> RunLockedAsync(LiteRtLmTurn turn, Action<string, bool>? onDelta, CancellationToken cancellationToken)
	{
		var stream = new Stream();
		var handle = GCHandle.Alloc(stream);
		nint conversation;
		try
		{
			conversation = await Task.Run(() => Start(turn, GCHandle.ToIntPtr(handle)), CancellationToken.None).ConfigureAwait(false);
		}
		catch
		{
			// Start deleted the conversation, so no stream can call back with the handle.
			handle.Free();
			throw;
		}
		stream.Conversation = conversation;
		var result = new LiteRtLmTurnResult();
		try
		{
			using (cancellationToken.Register(stream.Cancel))
			{
				await foreach (var chunk in stream.Chunks.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
					Accumulate(chunk, result, onDelta);
			}
			if (stream.Error is { } error)
			{
				cancellationToken.ThrowIfCancellationRequested();
				throw LiteRtLmException.Create($"LiteRT-LM generation failed: {error}", Status.Unknown);
			}
			cancellationToken.ThrowIfCancellationRequested();
			ReadBenchmark(conversation, result);
			return result;
		}
		finally
		{
			// A conversation must not be deleted while its stream runs: stop it and wait for its terminal chunk.
			if (!stream.Terminated.IsCompleted)
			{
				stream.Cancel();
				await stream.Terminated.ConfigureAwait(false);
			}
			await Task.Run(() => LiteRtLmNative.ConversationDelete(conversation), CancellationToken.None).ConfigureAwait(false);
			handle.Free();
		}
	}

	private unsafe nint Start(LiteRtLmTurn turn, nint state)
	{
		var conversation = CreateConversation(turn);
		nint args = 0, thinking = 0;
		try
		{
			LiteRtLmNative.Check(LiteRtLmNative.OptionalArgsCreate(out args), "litert_lm_conversation_optional_args_create");
			if (turn.MaxOutputTokens is { } max)
				LiteRtLmNative.Check(LiteRtLmNative.OptionalArgsSetMaxOutputTokens(args, max), "litert_lm_conversation_optional_args_set_max_output_tokens");
			LiteRtLmNative.Check(LiteRtLmNative.ThinkingConfigCreate(out thinking), "litert_lm_thinking_config_create");
			LiteRtLmNative.Check(LiteRtLmNative.ThinkingConfigSetEnableThinking(thinking, turn.Thinking), "litert_lm_thinking_config_set_enable_thinking");
			LiteRtLmNative.Check(LiteRtLmNative.OptionalArgsSetThinkingConfig(args, thinking), "litert_lm_conversation_optional_args_set_thinking_config");
			if (turn.ResponseSchema is { } schema)
				LiteRtLmNative.Check(LiteRtLmNative.OptionalArgsSetConstraint(args, ConstraintType.JsonSchema, schema), "litert_lm_conversation_optional_args_set_constraint");
			if (turn.ToolChoiceJson is { } choice)
				LiteRtLmNative.Check(LiteRtLmNative.OptionalArgsSetToolChoice(args, choice), "litert_lm_conversation_optional_args_set_tool_choice");

			LiteRtLmNative.Check(
				LiteRtLmNative.ConversationSendMessageStream(conversation, turn.MessageJson, null, args, &OnChunk, state),
				"litert_lm_conversation_send_message_stream");
			return conversation;
		}
		catch
		{
			LiteRtLmNative.ConversationDelete(conversation);
			throw;
		}
		finally
		{
			if (thinking != 0)
				LiteRtLmNative.ThinkingConfigDelete(thinking);
			if (args != 0)
				LiteRtLmNative.OptionalArgsDelete(args);
		}
	}

	private nint CreateConversation(LiteRtLmTurn turn)
	{
		nint config = 0, session = 0, sampler = 0, thinking = 0;
		try
		{
			LiteRtLmNative.Check(LiteRtLmNative.ConversationConfigCreate(out config), "litert_lm_conversation_config_create");
			if (turn.Sampler is { } s)
			{
				LiteRtLmNative.Check(LiteRtLmNative.SessionConfigCreate(out session), "litert_lm_session_config_create");
				LiteRtLmNative.Check(LiteRtLmNative.SamplerParamsCreate(SamplerType.TopP, out sampler), "litert_lm_sampler_params_create");
				LiteRtLmNative.Check(LiteRtLmNative.SamplerParamsSetTopK(sampler, s.TopK), "litert_lm_sampler_params_set_top_k");
				LiteRtLmNative.Check(LiteRtLmNative.SamplerParamsSetTopP(sampler, s.TopP), "litert_lm_sampler_params_set_top_p");
				LiteRtLmNative.Check(LiteRtLmNative.SamplerParamsSetTemperature(sampler, s.Temperature), "litert_lm_sampler_params_set_temperature");
				LiteRtLmNative.Check(LiteRtLmNative.SamplerParamsSetSeed(sampler, s.Seed), "litert_lm_sampler_params_set_seed");
				LiteRtLmNative.Check(LiteRtLmNative.SessionConfigSetSamplerParams(session, sampler), "litert_lm_session_config_set_sampler_params");
				LiteRtLmNative.Check(LiteRtLmNative.ConversationConfigSetSessionConfig(config, session), "litert_lm_conversation_config_set_session_config");
			}
			if (turn.SystemMessageJson is { } system)
				LiteRtLmNative.Check(LiteRtLmNative.ConversationConfigSetSystemMessage(config, system), "litert_lm_conversation_config_set_system_message");
			if (turn.HistoryJson is { } history)
				LiteRtLmNative.Check(LiteRtLmNative.ConversationConfigSetMessages(config, history), "litert_lm_conversation_config_set_messages");
			if (turn.ToolsJson is { } tools)
				LiteRtLmNative.Check(LiteRtLmNative.ConversationConfigSetTools(config, tools), "litert_lm_conversation_config_set_tools");
			if (turn.ResponseSchema is not null || (turn.ToolChoiceJson is not null && Environment.GetEnvironmentVariable("LITERTLM_TOOLCHOICE_LLG") == "1"))
				LiteRtLmNative.Check(LiteRtLmNative.ConversationConfigSetConstraintProvider(config, ConstraintProviderType.LlGuidance), "litert_lm_conversation_config_set_constraint_provider");
			// A tool choice and a response schema both need the conversation's constrained decoding.
			LiteRtLmNative.Check(
				LiteRtLmNative.ConversationConfigSetEnableConstrainedDecoding(config, turn.ResponseSchema is not null || turn.ToolChoiceJson is not null),
				"litert_lm_conversation_config_set_enable_constrained_decoding");
			LiteRtLmNative.Check(LiteRtLmNative.ThinkingConfigCreate(out thinking), "litert_lm_thinking_config_create");
			LiteRtLmNative.Check(LiteRtLmNative.ThinkingConfigSetEnableThinking(thinking, turn.Thinking), "litert_lm_thinking_config_set_enable_thinking");
			LiteRtLmNative.Check(LiteRtLmNative.ConversationConfigSetThinkingConfig(config, thinking), "litert_lm_conversation_config_set_thinking_config");

			LiteRtLmNative.Check(LiteRtLmNative.ConversationCreate(_engine, config, out var conversation), "litert_lm_conversation_create");
			return conversation;
		}
		finally
		{
			if (thinking != 0) LiteRtLmNative.ThinkingConfigDelete(thinking);
			if (sampler != 0) LiteRtLmNative.SamplerParamsDelete(sampler);
			if (session != 0) LiteRtLmNative.SessionConfigDelete(session);
			if (config != 0) LiteRtLmNative.ConversationConfigDelete(config);
		}
	}

	private static void Accumulate(string chunk, LiteRtLmTurnResult result, Action<string, bool>? onDelta)
	{
		using var json = JsonDocument.Parse(chunk);
		var root = json.RootElement;
		if (root.TryGetProperty("channels", out var channels) && channels.ValueKind == JsonValueKind.Object)
		{
			foreach (var channel in channels.EnumerateObject())
			{
				if (channel.Value.ValueKind == JsonValueKind.String && channel.Value.GetString() is { Length: > 0 } thought)
				{
					result.Thoughts += thought;
					onDelta?.Invoke(thought, true);
				}
			}
		}
		if (root.TryGetProperty("content", out var content))
		{
			var delta = content.ValueKind switch
			{
				JsonValueKind.String => content.GetString() ?? "",
				JsonValueKind.Array => string.Concat(content.EnumerateArray()
					.Where(part => part.TryGetProperty("type", out var type) && type.GetString() == "text")
					.Select(part => part.GetProperty("text").GetString())),
				_ => "",
			};
			if (delta.Length > 0)
			{
				result.Text += delta;
				onDelta?.Invoke(delta, false);
			}
		}
		if (root.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array)
		{
			foreach (var call in calls.EnumerateArray())
				result.ToolCalls.Add(call.Clone());
		}
	}

	private static void ReadBenchmark(nint conversation, LiteRtLmTurnResult result)
	{
		if (LiteRtLmNative.ConversationGetBenchmarkInfo(conversation, out var info) != Status.Ok)
			return;
		try
		{
			if (LiteRtLmNative.BenchmarkInfoGetNumPrefillTurns(info, out var prefillTurns) == Status.Ok && prefillTurns > 0)
			{
				if (LiteRtLmNative.BenchmarkInfoGetPrefillTokenCountAt(info, prefillTurns - 1, out var prefill) == Status.Ok)
					result.PrefillTokens = (long)prefill;
				if (LiteRtLmNative.BenchmarkInfoGetPrefillTokensPerSecAt(info, prefillTurns - 1, out var prefillRate) == Status.Ok)
					result.PrefillTokensPerSecond = prefillRate;
			}
			if (LiteRtLmNative.BenchmarkInfoGetNumDecodeTurns(info, out var decodeTurns) == Status.Ok && decodeTurns > 0)
			{
				if (LiteRtLmNative.BenchmarkInfoGetDecodeTokenCountAt(info, decodeTurns - 1, out var decode) == Status.Ok)
					result.DecodeTokens = (long)decode;
				if (LiteRtLmNative.BenchmarkInfoGetDecodeTokensPerSecAt(info, decodeTurns - 1, out var decodeRate) == Status.Ok)
					result.DecodeTokensPerSecond = decodeRate;
			}
			if (LiteRtLmNative.BenchmarkInfoGetTimeToFirstToken(info, out var ttft) == Status.Ok)
				result.TimeToFirstTokenSeconds = ttft;
		}
		finally
		{
			LiteRtLmNative.BenchmarkInfoDelete(info);
		}
	}

	// Runs on a library-owned thread. It copies the chunk and returns; it must not throw or call into the engine.
	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static unsafe void OnChunk(nint data, nint chunk)
	{
		try
		{
			var stream = (Stream)GCHandle.FromIntPtr(data).Target!;
			LiteRtLmNative.StreamChunkIsFinal(chunk, out var isFinal);
			LiteRtLmNative.StreamChunkGetError(chunk, out var error);
			LiteRtLmNative.StreamChunkGetText(chunk, out var text);
			stream.Post(LiteRtLmNative.ReadString(text), LiteRtLmNative.ReadString(error), isFinal);
		}
		catch
		{
		}
	}

	public void Dispose()
	{
		_gate.Wait();
		try
		{
			if (_engine != 0)
			{
				LiteRtLmNative.EngineDelete(_engine);
				_engine = 0;
			}
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>Carries chunks from the native stream callback to the consuming task.</summary>
	private sealed class Stream
	{
		private readonly Lock _lock = new();
		private readonly Channel<string> _chunks = Channel.CreateUnbounded<string>(new() { SingleReader = true, SingleWriter = true });
		private readonly TaskCompletionSource _terminated = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private bool _cancelled;

		public nint Conversation { get; set; }
		public ChannelReader<string> Chunks => _chunks.Reader;
		public Task Terminated => _terminated.Task;
		public string? Error { get; private set; }

		public void Post(string? text, string? error, bool isFinal)
		{
			if (!string.IsNullOrEmpty(text))
				_chunks.Writer.TryWrite(text);
			if (error is null && !isFinal)
				return;
			lock (_lock)
			{
				Error = error;
				_chunks.Writer.TryComplete();
				_terminated.TrySetResult();
			}
		}

		// cancel_process only requests cancellation; the stream still reports its terminal chunk.
		public void Cancel()
		{
			lock (_lock)
			{
				if (_cancelled || _terminated.Task.IsCompleted || Conversation == 0)
					return;
				_cancelled = true;
				LiteRtLmNative.ConversationCancelProcess(Conversation);
			}
		}
	}
}
