@file:JvmName("LiteRtLmNative")
@file:OptIn(ExperimentalApi::class)

package com.microsoft.maui.essentials.ai.litertlm

import com.microsoft.maui.essentials.ai.*

import com.google.ai.edge.litertlm.Backend
import com.google.ai.edge.litertlm.BackendType
import com.google.ai.edge.litertlm.Content
import com.google.ai.edge.litertlm.Contents
import com.google.ai.edge.litertlm.Conversation
import com.google.ai.edge.litertlm.ConversationConfig
import com.google.ai.edge.litertlm.Engine
import com.google.ai.edge.litertlm.EngineConfig
import com.google.ai.edge.litertlm.ExperimentalApi
import com.google.ai.edge.litertlm.ExperimentalFlags
import com.google.ai.edge.litertlm.Message
import com.google.ai.edge.litertlm.MessageCallback
import com.google.ai.edge.litertlm.Modality
import com.google.ai.edge.litertlm.ModelInfo
import com.google.ai.edge.litertlm.ModelType
import com.google.ai.edge.litertlm.OpenApiTool
import com.google.ai.edge.litertlm.ResponseFormat
import com.google.ai.edge.litertlm.SamplerConfig
import com.google.ai.edge.litertlm.ThinkingConfig
import com.google.ai.edge.litertlm.ToolCall
import com.google.ai.edge.litertlm.tool
import com.google.gson.Gson
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.util.UUID
import java.util.concurrent.atomic.AtomicBoolean

internal const val LITERTLM_BACKEND_AUTO = 0
internal const val LITERTLM_BACKEND_GPU = 1
internal const val LITERTLM_BACKEND_CPU = 2

// NativeModelStatus.status values for LiteRT-LM model files.
internal const val LITERTLM_STATUS_UNAVAILABLE = 0
internal const val LITERTLM_STATUS_MISSING = 1
internal const val LITERTLM_STATUS_AVAILABLE = 3

private const val ERROR_CANCELLED = 7
private const val ERROR_UNSUPPORTED = 3

internal fun readCapabilities(modelPath: String): LiteRtLmModelCapabilities =
    ModelInfo.from(modelPath).use { info ->
        require(info.modelType == ModelType.LLM) {
            "'${File(modelPath).name}' is not a LiteRT-LM language model (model type ${info.modelType})."
        }
        val llm = info as ModelInfo.Llm
        val backends = info.supportedBackends(Modality.TEXT)
        LiteRtLmModelCapabilities(
            toolCalling = llm.supportsFunctionCalling(),
            thinking = llm.supportsThinking(),
            vision = info.inputModalities().vision,
            gpu = backends.isEmpty() || BackendType.GPU in backends,
            sampler = llm.defaultSamplerParams()?.let {
                LiteRtLmSampler(it.topK, it.topP.toDouble(), it.temperature.toDouble(), 0)
            },
        )
    }

/** Reads a model file's metadata without loading its weights. */
fun checkLiteRtLmStatus(modelPath: String, callback: NativeCheckStatusCallback): NativeCancellation {
    val terminated = AtomicBoolean()
    val job = CoroutineScope(SupervisorJob() + Dispatchers.IO).launch {
        val status = try {
            if (!File(modelPath).isFile) {
                NativeModelStatus(LITERTLM_STATUS_MISSING, false, null)
            } else {
                val capabilities = try {
                    readCapabilities(modelPath)
                } catch (cause: CancellationException) {
                    throw cause
                } catch (_: Exception) {
                    null
                }
                if (capabilities == null) {
                    NativeModelStatus(LITERTLM_STATUS_UNAVAILABLE, false, null)
                } else {
                    NativeModelStatus(LITERTLM_STATUS_AVAILABLE, capabilities.thinking, null).apply {
                        toolCallingAvailable = capabilities.toolCalling
                        structuredOutputAvailable = true
                        imageInputAvailable = capabilities.vision
                    }
                }
            }
        } catch (cause: Throwable) {
            if (terminated.compareAndSet(false, true)) callback.onError(toLiteRtLmError(cause))
            return@launch
        }
        if (terminated.compareAndSet(false, true)) callback.onComplete(status)
    }
    job.invokeOnCompletion { cause ->
        if (cause != null && terminated.compareAndSet(false, true)) callback.onError(toLiteRtLmError(cause))
    }
    return NativeCancellation(job)
}

internal fun requireModelFile(modelPath: String) =
    check(File(modelPath).isFile) {
        "The LiteRT-LM model file '$modelPath' does not exist. Download or copy it before using it."
    }

/**
 * Creates a model runtime on the requested backend. Auto tries the GPU when the model supports it, checks it
 * with [probe] (a GPU runtime can initialize and still fail on first use), and falls back to the CPU.
 */
internal fun <T : AutoCloseable> loadOnBestBackend(
    modelPath: String,
    backend: Int,
    gpuSupported: Boolean,
    create: (Int) -> T,
    probe: (T) -> Unit,
): Pair<T, Int> {
    val candidates = when (backend) {
        LITERTLM_BACKEND_GPU -> listOf(LITERTLM_BACKEND_GPU)
        LITERTLM_BACKEND_CPU -> listOf(LITERTLM_BACKEND_CPU)
        else -> if (gpuSupported) listOf(LITERTLM_BACKEND_GPU, LITERTLM_BACKEND_CPU) else listOf(LITERTLM_BACKEND_CPU)
    }
    val failures = mutableListOf<String>()
    for (candidate in candidates) {
        var runtime: T? = null
        try {
            runtime = create(candidate)
            if (candidate == LITERTLM_BACKEND_GPU) probe(runtime)
            return runtime to candidate
        } catch (cause: CancellationException) {
            runtime?.close()
            throw cause
        } catch (cause: Throwable) {
            runtime?.close()
            val name = if (candidate == LITERTLM_BACKEND_GPU) "GPU" else "CPU"
            failures += "$name: ${cause.message ?: cause}"
        }
    }
    throw IllegalStateException("LiteRT-LM could not load '${File(modelPath).name}' (${failures.joinToString("; ")}).")
}

interface NativeLoadCallback {
    fun onComplete(backend: Int)
    fun onError(error: NativeChatError)
}

internal fun toLiteRtLmError(exception: Throwable): NativeChatError = when (exception) {
    is CancellationException, is java.util.concurrent.CancellationException ->
        NativeChatError(exception.message ?: "LiteRT-LM operation cancelled.", ERROR_CANCELLED, null)
    // Request checks that depend on the loaded model's capabilities.
    is IllegalArgumentException -> NativeChatError(exception.message ?: exception.toString(), ERROR_UNSUPPORTED, null)
    else -> NativeChatError(exception.message ?: exception.toString(), 0, null)
}

/**
 * Owns one LiteRT-LM engine for one model file. Requests run one at a time, each in a new
 * conversation built from the supplied history; tool calls are returned, never executed here.
 */
class LiteRtLmNativeClient(
    private val modelPath: String,
    private val backend: Int,
    private val cacheDir: String?,
    private val maxNumTokens: Int?,
    private val modelName: String,
) {
    private class LoadedEngine(
        val engine: Engine,
        val backend: Int,
        val capabilities: LiteRtLmModelCapabilities,
    )

    private val operationJob = SupervisorJob()
    private val operationScope = CoroutineScope(operationJob + Dispatchers.IO)
    private val closed = AtomicBoolean()
    private val mutex = Mutex()
    private val gson = Gson()
    private var loaded: LoadedEngine? = null

    /** The backend the engine runs on, or [LITERTLM_BACKEND_AUTO] before the model is loaded. */
    @Volatile
    var activeBackend: Int = LITERTLM_BACKEND_AUTO
        private set

    fun load(callback: NativeLoadCallback): NativeCancellation {
        val terminated = AtomicBoolean()
        fun fail(cause: Throwable) {
            if (terminated.compareAndSet(false, true)) callback.onError(toLiteRtLmError(cause))
        }
        if (closed.get()) {
            fail(CancellationException("LiteRT-LM client is closed."))
            return NativeCancellation(null)
        }
        val job = operationScope.launch {
            val backend = try {
                // Loading blocks in native code, so cancellation is only observed once it returns.
                mutex.withLock { ensureLoaded().backend }.also { ensureActive() }
            } catch (cause: Throwable) {
                fail(cause)
                return@launch
            }
            if (terminated.compareAndSet(false, true)) callback.onComplete(backend)
        }
        job.invokeOnCompletion { cause -> if (cause != null) fail(cause) }
        if (closed.get()) job.cancel()
        return NativeCancellation(job)
    }

    fun generate(
        request: NativeChatRequest,
        topP: Float?,
        responseSchemaJson: String?,
        streaming: Boolean,
        callback: NativeChatCallback,
    ): NativeCancellation {
        val terminated = AtomicBoolean()
        fun fail(cause: Throwable) {
            if (terminated.compareAndSet(false, true)) callback.onError(toLiteRtLmError(cause))
        }
        if (closed.get()) {
            fail(CancellationException("LiteRT-LM client is closed."))
            return NativeCancellation(null)
        }

        val job = operationScope.launch {
            val response = try {
                mutex.withLock {
                    val engine = ensureLoaded()
                    ensureActive()
                    val turn = request.toLiteRtLmTurn(engine.capabilities, topP)
                    if (responseSchemaJson != null && turn.tools.isNotEmpty()) {
                        // A JSON-constrained turn can't call tools, so the model first decides on tools
                        // without the schema; only a final answer is generated under it.
                        val toolTurn = runTurn(engine.engine, turn, null, streaming = false, callback)
                        if (toolTurn.functionCalls.isNotEmpty()) {
                            if (streaming) {
                                toolTurn.thoughts.forEach { callback.onThought(it, modelName) }
                                if (toolTurn.text.isNotEmpty()) callback.onText(toolTurn.text, modelName)
                            }
                            return@withLock toolTurn
                        }
                        val answer = runTurn(engine.engine, turn, responseSchemaJson, streaming, callback)
                        answer.withUsage(toolTurn)
                    } else {
                        runTurn(engine.engine, turn, responseSchemaJson, streaming, callback)
                    }
                }
            } catch (cause: Throwable) {
                fail(cause)
                return@launch
            }
            if (terminated.compareAndSet(false, true)) callback.onComplete(response)
        }
        job.invokeOnCompletion { cause -> if (cause != null) fail(cause) }
        if (closed.get()) job.cancel()
        return NativeCancellation(job)
    }

    fun close() {
        runBlocking {
            closed.set(true)
            operationJob.cancelAndJoin()
            mutex.withLock {
                loaded?.engine?.close()
                loaded = null
                activeBackend = LITERTLM_BACKEND_AUTO
            }
        }
    }

    private fun ensureLoaded(): LoadedEngine {
        loaded?.let { return it }
        requireModelFile(modelPath)
        val capabilities = readCapabilities(modelPath)
        val (engine, active) = loadOnBestBackend(
            modelPath,
            backend,
            capabilities.gpu,
            create = { createEngine(it, capabilities) },
            probe = ::probe,
        )
        return LoadedEngine(engine, active, capabilities).also {
            loaded = it
            activeBackend = active
        }
    }

    private fun createEngine(backend: Int, capabilities: LiteRtLmModelCapabilities): Engine {
        val nativeBackend = if (backend == LITERTLM_BACKEND_GPU) Backend.GPU() else Backend.CPU()
        val config = EngineConfig(
            modelPath,
            nativeBackend,
            if (capabilities.vision) nativeBackend else null,
            null,
            maxNumTokens,
            null,
            cacheDir,
        )
        val engine = Engine(config)
        // Benchmark collection is the only native source of per-turn prefill and decode token counts.
        // The flag is process-wide and read only while the engine initializes.
        synchronized(ExperimentalFlags) {
            val previous = ExperimentalFlags.enableBenchmark
            ExperimentalFlags.enableBenchmark = true
            try {
                engine.initialize()
            } catch (cause: Throwable) {
                engine.close()
                throw cause
            } finally {
                ExperimentalFlags.enableBenchmark = previous
            }
        }
        return engine
    }

    private fun probe(engine: Engine) {
        engine.createConversation(ConversationConfig(maxOutputToken = 1)).use { it.sendMessage("Hi") }
    }

    private suspend fun runTurn(
        engine: Engine,
        turn: LiteRtLmTurn,
        responseSchemaJson: String?,
        streaming: Boolean,
        callback: NativeChatCallback,
    ): NativeChatResponse {
        val conversation = engine.createConversation(turn.config(responseSchemaJson != null))
        try {
            return collect(conversation, turn, responseSchemaJson?.let(ResponseFormat::json), streaming, callback)
        } finally {
            withContext(NonCancellable) { conversation.close() }
        }
    }

    private suspend fun collect(
        conversation: Conversation,
        turn: LiteRtLmTurn,
        responseFormat: ResponseFormat?,
        streaming: Boolean,
        callback: NativeChatCallback,
    ): NativeChatResponse {
        val events = Channel<Message>(Channel.UNLIMITED)
        conversation.sendMessageAsync(
            turn.message.native(),
            object : MessageCallback {
                override fun onMessage(message: Message) {
                    events.trySend(message)
                }

                override fun onDone() {
                    events.close()
                }

                override fun onError(throwable: Throwable) {
                    events.close(throwable)
                }
            },
            emptyMap(),
            null,
            null,
            null,
            turn.maxOutputTokens,
            ThinkingConfig(enableThinking = turn.thinking),
            responseFormat,
        )

        val text = StringBuilder()
        val thoughts = StringBuilder()
        val calls = mutableListOf<NativeFunctionCall>()
        try {
            for (message in events) {
                for ((_, thought) in message.channels) {
                    if (thought.isEmpty()) continue
                    thoughts.append(thought)
                    if (streaming) callback.onThought(thought, modelName)
                }
                val delta = message.contents.contents.joinToString("") { (it as? Content.Text)?.text.orEmpty() }
                if (delta.isNotEmpty()) {
                    text.append(delta)
                    if (streaming) callback.onText(delta, modelName)
                }
                for (call in message.toolCalls) {
                    calls += NativeFunctionCall(UUID.randomUUID().toString(), call.name, gson.toJson(call.arguments))
                }
            }
        } catch (cause: CancellationException) {
            // Native generation keeps the conversation busy until it reports a terminal callback.
            withContext(NonCancellable) {
                try {
                    conversation.cancelProcess()
                    for (unused in events) Unit
                } catch (_: Throwable) {
                }
            }
            throw cause
        }

        val benchmark = try {
            conversation.getBenchmarkInfo()
        } catch (_: Throwable) {
            null
        }
        return NativeChatResponse(
            text.toString(),
            if (thoughts.isEmpty()) emptyArray() else arrayOf(thoughts.toString()),
            FINISH_UNSPECIFIED,
            modelName,
            benchmark?.lastPrefillTokenCount ?: -1,
        ).apply {
            functionCalls = calls.toTypedArray()
            outputTokens = benchmark?.lastDecodeTokenCount ?: -1
        }
    }

    private fun NativeChatResponse.withUsage(previous: NativeChatResponse): NativeChatResponse {
        fun sum(a: Int, b: Int) = if (a < 0 || b < 0) -1 else a + b
        return NativeChatResponse(text, thoughts, finishReason, modelName, sum(inputTokens, previous.inputTokens)).also {
            it.functionCalls = functionCalls
            it.outputTokens = sum(outputTokens, previous.outputTokens)
        }
    }

}

/** Describes a tool to the model; the .NET caller executes the calls the model returns. */
private class DeclaredTool(private val description: String) : OpenApiTool {
    override fun getToolDescriptionJsonString() = description

    override fun execute(paramsJsonString: String): String =
        throw UnsupportedOperationException("LiteRT-LM tool calls are returned to the caller, not executed natively.")
}

private fun LiteRtLmTurn.config(responseFormat: Boolean) = ConversationConfig(
    systemInstruction = systemInstruction?.let { Contents.of(it) },
    initialMessages = history.map { it.native() },
    tools = tools.map { tool(DeclaredTool(it)) },
    samplerConfig = sampler?.let { SamplerConfig(it.topK, it.topP, it.temperature, it.seed) },
    automaticToolCalling = false,
    maxOutputToken = maxOutputTokens,
    thinkingConfig = ThinkingConfig(enableThinking = thinking),
    enableResponseFormat = responseFormat,
)

private fun LiteRtLmMessage.native(): Message {
    val contents = Contents.of(contents.map { content ->
        when (content) {
            is LiteRtLmContent.Text -> Content.Text(content.text)
            is LiteRtLmContent.Image -> Content.ImageBytes(content.bytes)
            is LiteRtLmContent.ToolResult -> Content.ToolResponse(content.name, content.value)
        }
    })
    return when (role) {
        "user" -> Message.user(contents)
        "tool" -> Message.tool(contents)
        else -> Message.model(contents, calls.map { ToolCall(it.name, it.arguments) })
    }
}
