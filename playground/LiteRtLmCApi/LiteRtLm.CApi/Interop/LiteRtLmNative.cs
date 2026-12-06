using System.Runtime.InteropServices;

namespace LiteRtLm.CApi.Interop;

// P/Invoke declarations for the LiteRT-LM C API 1.1.0 (litert_lm_c_api-1.1.0.zip, LiteRT-LM v0.20.1).
// Only the functions the chat client and embedding generator use are declared. Every handle is an
// opaque pointer; every C bool is one byte; every C enum is a 32-bit int.
internal static unsafe partial class LiteRtLmNative
{
	// The runtime resolves the name from the app's native libraries (runtimes/<rid>/native in the package):
	// liblitert-lm.so (Android, Linux), liblitert-lm.dylib (macOS), litert-lm.dll (Windows). iOS links the
	// dynamic CLiteRTLM.framework from Google's xcframework, which is loaded by its install name.
#if IOS
	internal const string Library = "@rpath/CLiteRTLM.framework/CLiteRTLM";
#else
	internal const string Library = "litert-lm";
#endif

	internal const int ExpectedMajor = 1;
	internal const int ExpectedMinor = 1;

	// error_reporter.h
	[LibraryImport(Library, EntryPoint = "litert_lm_get_last_error_message")]
	internal static partial byte* GetLastErrorMessage();

	// engine.h: version and logging
	[LibraryImport(Library, EntryPoint = "litert_lm_get_api_version")]
	internal static partial Status GetApiVersion(out int major, out int minor, out int patch);

	[LibraryImport(Library, EntryPoint = "litert_lm_set_min_log_level")]
	internal static partial Status SetMinLogLevel(LogSeverity level);

	// engine.h: sampler and session config
	[LibraryImport(Library, EntryPoint = "litert_lm_sampler_params_create")]
	internal static partial Status SamplerParamsCreate(SamplerType type, out nint parameters);

	[LibraryImport(Library, EntryPoint = "litert_lm_sampler_params_delete")]
	internal static partial void SamplerParamsDelete(nint parameters);

	[LibraryImport(Library, EntryPoint = "litert_lm_sampler_params_set_top_k")]
	internal static partial Status SamplerParamsSetTopK(nint parameters, int topK);

	[LibraryImport(Library, EntryPoint = "litert_lm_sampler_params_set_top_p")]
	internal static partial Status SamplerParamsSetTopP(nint parameters, float topP);

	[LibraryImport(Library, EntryPoint = "litert_lm_sampler_params_set_temperature")]
	internal static partial Status SamplerParamsSetTemperature(nint parameters, float temperature);

	[LibraryImport(Library, EntryPoint = "litert_lm_sampler_params_set_seed")]
	internal static partial Status SamplerParamsSetSeed(nint parameters, int seed);

	[LibraryImport(Library, EntryPoint = "litert_lm_session_config_create")]
	internal static partial Status SessionConfigCreate(out nint config);

	[LibraryImport(Library, EntryPoint = "litert_lm_session_config_delete")]
	internal static partial void SessionConfigDelete(nint config);

	[LibraryImport(Library, EntryPoint = "litert_lm_session_config_set_sampler_params")]
	internal static partial Status SessionConfigSetSamplerParams(nint config, nint samplerParams);

	// engine.h: engine settings and engine
	[LibraryImport(Library, EntryPoint = "litert_lm_engine_settings_create", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status EngineSettingsCreate(string modelPath, string? backend, string? visionBackend, string? audioBackend, out nint settings);

	[LibraryImport(Library, EntryPoint = "litert_lm_engine_settings_delete")]
	internal static partial void EngineSettingsDelete(nint settings);

	[LibraryImport(Library, EntryPoint = "litert_lm_engine_settings_set_max_num_tokens")]
	internal static partial Status EngineSettingsSetMaxNumTokens(nint settings, int maxNumTokens);

	[LibraryImport(Library, EntryPoint = "litert_lm_engine_settings_set_cache_dir", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status EngineSettingsSetCacheDir(nint settings, string cacheDir);

	[LibraryImport(Library, EntryPoint = "litert_lm_engine_settings_enable_benchmark")]
	internal static partial Status EngineSettingsEnableBenchmark(nint settings);

	[LibraryImport(Library, EntryPoint = "litert_lm_engine_create")]
	internal static partial Status EngineCreate(nint settings, out nint engine);

	[LibraryImport(Library, EntryPoint = "litert_lm_engine_delete")]
	internal static partial void EngineDelete(nint engine);

	// engine.h: benchmark info and stream chunks
	[LibraryImport(Library, EntryPoint = "litert_lm_benchmark_info_delete")]
	internal static partial void BenchmarkInfoDelete(nint info);

	[LibraryImport(Library, EntryPoint = "litert_lm_benchmark_info_get_time_to_first_token")]
	internal static partial Status BenchmarkInfoGetTimeToFirstToken(nint info, out double seconds);

	[LibraryImport(Library, EntryPoint = "litert_lm_benchmark_info_get_num_prefill_turns")]
	internal static partial Status BenchmarkInfoGetNumPrefillTurns(nint info, out nuint count);

	[LibraryImport(Library, EntryPoint = "litert_lm_benchmark_info_get_num_decode_turns")]
	internal static partial Status BenchmarkInfoGetNumDecodeTurns(nint info, out nuint count);

	[LibraryImport(Library, EntryPoint = "litert_lm_benchmark_info_get_prefill_token_count_at")]
	internal static partial Status BenchmarkInfoGetPrefillTokenCountAt(nint info, nuint index, out nuint count);

	[LibraryImport(Library, EntryPoint = "litert_lm_benchmark_info_get_decode_token_count_at")]
	internal static partial Status BenchmarkInfoGetDecodeTokenCountAt(nint info, nuint index, out nuint count);

	[LibraryImport(Library, EntryPoint = "litert_lm_benchmark_info_get_prefill_tokens_per_sec_at")]
	internal static partial Status BenchmarkInfoGetPrefillTokensPerSecAt(nint info, nuint index, out double tokensPerSecond);

	[LibraryImport(Library, EntryPoint = "litert_lm_benchmark_info_get_decode_tokens_per_sec_at")]
	internal static partial Status BenchmarkInfoGetDecodeTokensPerSecAt(nint info, nuint index, out double tokensPerSecond);

	[LibraryImport(Library, EntryPoint = "litert_lm_stream_chunk_get_text")]
	internal static partial Status StreamChunkGetText(nint chunk, out byte* text);

	[LibraryImport(Library, EntryPoint = "litert_lm_stream_chunk_is_final")]
	internal static partial Status StreamChunkIsFinal(nint chunk, [MarshalAs(UnmanagedType.U1)] out bool isFinal);

	[LibraryImport(Library, EntryPoint = "litert_lm_stream_chunk_get_error")]
	internal static partial Status StreamChunkGetError(nint chunk, out byte* error);

	[LibraryImport(Library, EntryPoint = "litert_lm_input_data_create")]
	internal static partial Status InputDataCreate(InputDataType type, void* data, nuint size, out nint inputData);

	[LibraryImport(Library, EntryPoint = "litert_lm_input_data_delete")]
	internal static partial void InputDataDelete(nint inputData);

	// conversation.h
	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_create")]
	internal static partial Status ConversationConfigCreate(out nint config);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_delete")]
	internal static partial void ConversationConfigDelete(nint config);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_set_session_config")]
	internal static partial Status ConversationConfigSetSessionConfig(nint config, nint sessionConfig);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_set_system_message", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status ConversationConfigSetSystemMessage(nint config, string systemMessageJson);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_set_tools", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status ConversationConfigSetTools(nint config, string toolsJson);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_set_messages", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status ConversationConfigSetMessages(nint config, string messagesJson);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_set_enable_constrained_decoding")]
	internal static partial Status ConversationConfigSetEnableConstrainedDecoding(nint config, [MarshalAs(UnmanagedType.U1)] bool enable);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_set_constraint_provider")]
	internal static partial Status ConversationConfigSetConstraintProvider(nint config, ConstraintProviderType provider);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_config_set_thinking_config")]
	internal static partial Status ConversationConfigSetThinkingConfig(nint config, nint thinkingConfig);

	[LibraryImport(Library, EntryPoint = "litert_lm_thinking_config_create")]
	internal static partial Status ThinkingConfigCreate(out nint config);

	[LibraryImport(Library, EntryPoint = "litert_lm_thinking_config_delete")]
	internal static partial void ThinkingConfigDelete(nint config);

	[LibraryImport(Library, EntryPoint = "litert_lm_thinking_config_set_enable_thinking")]
	internal static partial Status ThinkingConfigSetEnableThinking(nint config, [MarshalAs(UnmanagedType.U1)] bool enable);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_optional_args_create")]
	internal static partial Status OptionalArgsCreate(out nint args);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_optional_args_delete")]
	internal static partial void OptionalArgsDelete(nint args);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_optional_args_set_max_output_tokens")]
	internal static partial Status OptionalArgsSetMaxOutputTokens(nint args, int maxOutputTokens);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_optional_args_set_thinking_config")]
	internal static partial Status OptionalArgsSetThinkingConfig(nint args, nint thinkingConfig);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_optional_args_set_constraint", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status OptionalArgsSetConstraint(nint args, ConstraintType type, string constraint);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_optional_args_set_tool_choice", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status OptionalArgsSetToolChoice(nint args, string? toolChoiceJson);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_create")]
	internal static partial Status ConversationCreate(nint engine, nint config, out nint conversation);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_delete")]
	internal static partial void ConversationDelete(nint conversation);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_send_message_stream", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status ConversationSendMessageStream(
		nint conversation, string messageJson, string? extraContext, nint optionalArgs,
		delegate* unmanaged[Cdecl]<nint, nint, void> callback, nint callbackData);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_cancel_process")]
	internal static partial Status ConversationCancelProcess(nint conversation);

	[LibraryImport(Library, EntryPoint = "litert_lm_conversation_get_benchmark_info")]
	internal static partial Status ConversationGetBenchmarkInfo(nint conversation, out nint info);

	// model_info.h
	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_create", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status LoadedFileCreate(string path, out nint loadedFile);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_delete")]
	internal static partial void LoadedFileDelete(nint loadedFile);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_model_type")]
	internal static partial Status LoadedFileModelType(nint loadedFile, out ModelType type);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_supports_thinking")]
	internal static partial Status LoadedFileSupportsThinking(nint loadedFile, [MarshalAs(UnmanagedType.U1)] out bool supported);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_supports_function_calling")]
	internal static partial Status LoadedFileSupportsFunctionCalling(nint loadedFile, [MarshalAs(UnmanagedType.U1)] out bool supported);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_supports_input_modality")]
	internal static partial Status LoadedFileSupportsInputModality(nint loadedFile, Modality modality, [MarshalAs(UnmanagedType.U1)] out bool supported);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_modality_supported_backends")]
	internal static partial Status LoadedFileModalitySupportedBackends(nint loadedFile, Modality modality, BackendType* backends, nuint maxSize, out nuint count);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_sampler_temperature")]
	internal static partial Status LoadedFileSamplerTemperature(nint loadedFile, out float temperature);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_sampler_top_k")]
	internal static partial Status LoadedFileSamplerTopK(nint loadedFile, out int topK);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_sampler_top_p")]
	internal static partial Status LoadedFileSamplerTopP(nint loadedFile, out float topP);

	[LibraryImport(Library, EntryPoint = "litert_lm_loaded_file_embedding_dimension")]
	internal static partial Status LoadedFileEmbeddingDimension(nint loadedFile, out int dimension);

	// embedding_engine.h
	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_engine_settings_create", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status EmbeddingEngineSettingsCreate(string modelPath, string? backend, string? visionBackend, string? audioBackend, out nint settings);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_engine_settings_delete")]
	internal static partial void EmbeddingEngineSettingsDelete(nint settings);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_engine_settings_set_cache_dir", StringMarshalling = StringMarshalling.Utf8)]
	internal static partial Status EmbeddingEngineSettingsSetCacheDir(nint settings, string cacheDir);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_engine_settings_set_max_input_length")]
	internal static partial Status EmbeddingEngineSettingsSetMaxInputLength(nint settings, int maxInputLength);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_engine_create")]
	internal static partial Status EmbeddingEngineCreate(nint settings, out nint engine);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_engine_delete")]
	internal static partial void EmbeddingEngineDelete(nint engine);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_options_create")]
	internal static partial Status EmbeddingOptionsCreate(out nint options);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_options_delete")]
	internal static partial void EmbeddingOptionsDelete(nint options);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_options_set_normalize")]
	internal static partial Status EmbeddingOptionsSetNormalize(nint options, [MarshalAs(UnmanagedType.U1)] bool normalize);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_options_set_output_size")]
	internal static partial Status EmbeddingOptionsSetOutputSize(nint options, int outputSize);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_engine_compute_embedding_batch")]
	internal static partial Status EmbeddingEngineComputeEmbeddingBatch(
		nint engine, nint** inputsBatch, nuint* numInputsPerBatch, nuint batchSize, nint options, out nint responses);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_responses_delete")]
	internal static partial void EmbeddingResponsesDelete(nint responses);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_responses_get_size")]
	internal static partial Status EmbeddingResponsesGetSize(nint responses, out nuint size);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_responses_get_at")]
	internal static partial Status EmbeddingResponsesGetAt(nint responses, nuint index, out nint response);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_response_get_size")]
	internal static partial Status EmbeddingResponseGetSize(nint response, out nuint size);

	[LibraryImport(Library, EntryPoint = "litert_lm_embedding_response_get_values")]
	internal static partial Status EmbeddingResponseGetValues(nint response, out float* values);

	/// <summary>Reads a library-owned, NUL-terminated UTF-8 string, or <see langword="null"/>.</summary>
	internal static string? ReadString(byte* value) =>
		value is null ? null : Marshal.PtrToStringUTF8((nint)value);

	/// <summary>Throws the library's thread-local error for a failed status. Call on the failing thread.</summary>
	internal static void Check(Status status, string function)
	{
		if (status != Status.Ok)
			throw LiteRtLmException.FromLastError(status, function);
	}
}

internal enum Status
{
	Ok = 0,
	Cancelled = 1,
	Unknown = 2,
	InvalidArgument = 3,
	DeadlineExceeded = 4,
	NotFound = 5,
	AlreadyExists = 6,
	PermissionDenied = 7,
	ResourceExhausted = 8,
	FailedPrecondition = 9,
	Aborted = 10,
	OutOfRange = 11,
	Unimplemented = 12,
	Internal = 13,
	Unavailable = 14,
	DataLoss = 15,
	Unauthenticated = 16,
}

internal enum LogSeverity { Verbose = 0, Debug = 1, Info = 2, Warning = 3, Error = 4, Fatal = 5, Silent = 1000 }

internal enum SamplerType { Unspecified = 0, TopK = 1, TopP = 2, Greedy = 3 }

internal enum InputDataType { Text = 0, Image = 1, ImageEnd = 2, Audio = 3, AudioEnd = 4 }

internal enum ConstraintType { None = 0, Regex = 1, JsonSchema = 2 }

internal enum ConstraintProviderType { None = 0, LlGuidance = 1 }

internal enum Modality { Text = 0, Vision = 1, Audio = 2, Video = 3 }

internal enum BackendType { Unspecified = 0, Cpu = 1, Gpu = 2, Npu = 3 }

internal enum ModelType { Unknown = 0, Llm = 1, Embedding = 2 }
