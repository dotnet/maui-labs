package com.microsoft.maui.essentials.ai.litertlm

// Backend selection, kept free of LiteRT-LM types so JVM tests can load it.

/** Run on the model's default backend: the first CPU or GPU backend its metadata declares. */
internal const val LITERTLM_BACKEND_DEFAULT = 0
internal const val LITERTLM_BACKEND_GPU = 1
internal const val LITERTLM_BACKEND_CPU = 2

/**
 * The backend to load on. An explicit GPU or CPU request is used as is, with no fallback. The default is the
 * first CPU or GPU backend the model declares (LiteRT-LM lists a modality's backends by priority, first is
 * default), or the CPU when it declares neither.
 */
internal fun resolveBackend(requested: Int, declared: List<Int>): Int = when (requested) {
    LITERTLM_BACKEND_GPU, LITERTLM_BACKEND_CPU -> requested
    else -> declared.firstOrNull { it == LITERTLM_BACKEND_GPU || it == LITERTLM_BACKEND_CPU } ?: LITERTLM_BACKEND_CPU
}

internal fun backendName(backend: Int) = if (backend == LITERTLM_BACKEND_GPU) "GPU" else "CPU"
