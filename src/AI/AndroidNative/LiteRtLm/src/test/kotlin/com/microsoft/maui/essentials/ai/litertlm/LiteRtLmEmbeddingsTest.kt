package com.microsoft.maui.essentials.ai.litertlm

import org.junit.Assert.*
import org.junit.Test

class LiteRtLmEmbeddingsTest {
    @Test
    fun flattenStoresVectorsRowMajorInInputOrder() {
        val embeddings = flatten(listOf(floatArrayOf(1f, 2f, 3f), floatArrayOf(4f, 5f, 6f)))

        assertEquals(2, embeddings.count)
        assertEquals(3, embeddings.dimensions)
        assertArrayEquals(floatArrayOf(1f, 2f, 3f, 4f, 5f, 6f), embeddings.values, 0f)
    }

    @Test
    fun flattenRejectsVectorsOfDifferentLengths() {
        assertThrows(IllegalArgumentException::class.java) {
            flatten(listOf(floatArrayOf(1f, 2f), floatArrayOf(3f)))
        }
    }

    @Test
    fun checkVectorRejectsWhatABrokenBackendReturns() {
        checkVector(floatArrayOf(0f, 0.5f, -0.25f))
        for (invalid in listOf(floatArrayOf(), floatArrayOf(0f, 0f), floatArrayOf(Float.NaN, Float.NaN), floatArrayOf(1f, Float.POSITIVE_INFINITY))) {
            assertThrows(IllegalStateException::class.java) { checkVector(invalid) }
        }
    }
}
