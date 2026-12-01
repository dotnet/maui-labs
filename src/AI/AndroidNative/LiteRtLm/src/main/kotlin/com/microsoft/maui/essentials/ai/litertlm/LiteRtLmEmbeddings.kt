package com.microsoft.maui.essentials.ai.litertlm

// Embedding result handling, kept free of LiteRT-LM types so JVM tests can load it.

/**
 * Embedding vectors in input order, stored row-major in one array: vector `i` is
 * `values[i * dimensions until (i + 1) * dimensions]`. One flat array crosses JNI with a single bulk
 * copy, where an array of arrays costs JNI calls per vector (and a copy back when passed to a callback).
 */
class NativeEmbeddings(
    val count: Int,
    val dimensions: Int,
    val values: FloatArray,
)

/**
 * Rejects vectors a backend computed wrongly rather than returning them: a model can run on a backend
 * without failing yet produce NaN for every value (LFM2.5 on a Pixel 10 GPU, whose float16 activations overflow).
 */
internal fun checkVector(vector: FloatArray, backend: Int) {
    check(vector.isNotEmpty() && vector.all { it.isFinite() } && vector.any { it != 0f }) {
        "LiteRT-LM returned an invalid embedding (empty, all zero, or not finite) on the ${backendName(backend)}; " +
            "the model may not run correctly on this backend."
    }
}

internal fun flatten(vectors: List<FloatArray>): NativeEmbeddings {
    val dimensions = vectors.firstOrNull()?.size ?: 0
    require(vectors.all { it.size == dimensions }) { "LiteRT-LM returned vectors of different lengths." }
    val values = FloatArray(vectors.size * dimensions)
    vectors.forEachIndexed { index, vector -> System.arraycopy(vector, 0, values, index * dimensions, dimensions) }
    return NativeEmbeddings(vectors.size, dimensions, values)
}
