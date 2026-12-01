package com.microsoft.maui.essentials.ai.litertlm

import com.microsoft.maui.essentials.ai.*

import com.google.ai.edge.litertlm.Backend
import com.google.ai.edge.litertlm.BackendType
import com.google.ai.edge.litertlm.EmbeddingEngine
import com.google.ai.edge.litertlm.EmbeddingEngineConfig
import com.google.ai.edge.litertlm.EmbeddingOptions
import com.google.ai.edge.litertlm.InputData
import com.google.ai.edge.litertlm.Modality
import com.google.ai.edge.litertlm.ModelInfo
import com.google.ai.edge.litertlm.ModelType
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.io.File
import java.util.concurrent.CancellationException
import java.util.concurrent.atomic.AtomicBoolean

interface NativeEmbeddingCallback {
    fun onComplete(embeddings: NativeEmbeddings)
    fun onError(error: NativeChatError)
}

/** An embedding model's metadata. */
class NativeEmbeddingModelInfo(
    /** The vector length, or 0 when the model doesn't declare it. */
    val dimensions: Int,
)

internal fun readEmbeddingInfo(modelPath: String): Pair<NativeEmbeddingModelInfo, Boolean> =
    ModelInfo.from(modelPath).use { info ->
        require(info.modelType == ModelType.EMBEDDING) {
            "'${File(modelPath).name}' is not a LiteRT-LM embedding model (model type ${info.modelType})."
        }
        val backends = info.supportedBackends(Modality.TEXT)
        NativeEmbeddingModelInfo((info as ModelInfo.Embedding).dimension() ?: 0) to
            (backends.isEmpty() || BackendType.GPU in backends)
    }

/**
 * Owns one LiteRT-LM embedding engine for one model file. Requests run one at a time; a batch
 * is computed in a single native call.
 */
class LiteRtLmNativeEmbedder(
    private val modelPath: String,
    private val backend: Int,
    private val cacheDir: String?,
    private val maxInputTokens: Int?,
) {
    private val operationJob = SupervisorJob()
    private val operationScope = CoroutineScope(operationJob + Dispatchers.IO)
    private val closed = AtomicBoolean()
    private val mutex = Mutex()
    private var engine: EmbeddingEngine? = null

    /** The backend the engine runs on, or [LITERTLM_BACKEND_AUTO] before the model is loaded. */
    @Volatile
    var activeBackend: Int = LITERTLM_BACKEND_AUTO
        private set

    /** The loaded model's metadata, or null before the model is loaded. */
    @Volatile
    var modelInfo: NativeEmbeddingModelInfo? = null
        private set

    fun load(callback: NativeLoadCallback): NativeCancellation =
        launch(callback::onError) {
            mutex.withLock { ensureLoaded() }
            val backend = activeBackend
            return@launch { callback.onComplete(backend) }
        }

    /**
     * Embeds each text. [outputSize] truncates vectors for models trained with nested (Matryoshka)
     * dimensions; null keeps the model's size. [normalize] null keeps the model's default.
     */
    fun embed(
        texts: Array<String>,
        normalize: Boolean?,
        outputSize: Int?,
        callback: NativeEmbeddingCallback,
    ): NativeCancellation =
        launch(callback::onError) {
            val vectors = mutex.withLock {
                val engine = ensureLoaded()
                ensureActive()
                val options = EmbeddingOptions(normalize, null, outputSize, null)
                flatten(engine.computeEmbeddingBatch(texts.map { listOf(InputData.Text(it)) }, options).map { it.embedding })
            }
            return@launch { callback.onComplete(vectors) }
        }

    fun close() {
        runBlocking {
            closed.set(true)
            operationJob.cancelAndJoin()
            mutex.withLock {
                engine?.close()
                engine = null
                activeBackend = LITERTLM_BACKEND_AUTO
            }
        }
    }

    // Reports exactly once: the success report the body returns, or the first failure or cancellation.
    private fun launch(
        onError: (NativeChatError) -> Unit,
        body: suspend CoroutineScope.() -> () -> Unit,
    ): NativeCancellation {
        val terminated = AtomicBoolean()
        fun fail(cause: Throwable) {
            if (terminated.compareAndSet(false, true)) onError(toLiteRtLmError(cause))
        }
        if (closed.get()) {
            fail(CancellationException("LiteRT-LM embedder is closed."))
            return NativeCancellation(null)
        }
        val job = operationScope.launch {
            try {
                // Native calls block, so cancellation is only observed once they return.
                val report = body()
                ensureActive()
                if (terminated.compareAndSet(false, true)) report()
            } catch (cause: Throwable) {
                fail(cause)
            }
        }
        job.invokeOnCompletion { cause -> if (cause != null) fail(cause) }
        if (closed.get()) job.cancel()
        return NativeCancellation(job)
    }

    private fun ensureLoaded(): EmbeddingEngine {
        engine?.let { return it }
        requireModelFile(modelPath)
        val (info, gpuSupported) = readEmbeddingInfo(modelPath)
        val (loaded, active) = loadOnBestBackend(
            modelPath,
            backend,
            gpuSupported,
            create = { createEngine(it) },
            probe = { checkVector(it.computeEmbedding(listOf(InputData.Text("Hi"))).embedding) },
        )
        engine = loaded
        modelInfo = info
        activeBackend = active
        return loaded
    }

    private fun createEngine(backend: Int): EmbeddingEngine {
        val nativeBackend = if (backend == LITERTLM_BACKEND_GPU) Backend.GPU() else Backend.CPU()
        val engine = EmbeddingEngine(EmbeddingEngineConfig(modelPath, nativeBackend, null, null, cacheDir, null, maxInputTokens))
        try {
            engine.initialize()
        } catch (cause: Throwable) {
            engine.close()
            throw cause
        }
        return engine
    }
}
