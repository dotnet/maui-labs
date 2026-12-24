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
        checkVector(floatArrayOf(0f, 0.5f, -0.25f), LITERTLM_BACKEND_GPU)
        for (invalid in listOf(floatArrayOf(), floatArrayOf(0f, 0f), floatArrayOf(Float.NaN, Float.NaN), floatArrayOf(1f, Float.POSITIVE_INFINITY))) {
            val error = assertThrows(IllegalStateException::class.java) { checkVector(invalid, LITERTLM_BACKEND_GPU) }
            assertTrue(error.message!!.contains("GPU"))
        }
    }

    @Test
    fun defaultBackendIsTheFirstOneTheModelDeclares() {
        assertEquals(LITERTLM_BACKEND_CPU, resolveBackend(LITERTLM_BACKEND_DEFAULT, listOf(LITERTLM_BACKEND_CPU, LITERTLM_BACKEND_GPU)))
        assertEquals(LITERTLM_BACKEND_GPU, resolveBackend(LITERTLM_BACKEND_DEFAULT, listOf(LITERTLM_BACKEND_GPU, LITERTLM_BACKEND_CPU)))
        assertEquals(LITERTLM_BACKEND_CPU, resolveBackend(LITERTLM_BACKEND_DEFAULT, emptyList()))
    }

    @Test
    fun explicitBackendIsUsedEvenWhenTheModelDoesNotDeclareIt() {
        assertEquals(LITERTLM_BACKEND_GPU, resolveBackend(LITERTLM_BACKEND_GPU, listOf(LITERTLM_BACKEND_CPU)))
        assertEquals(LITERTLM_BACKEND_CPU, resolveBackend(LITERTLM_BACKEND_CPU, listOf(LITERTLM_BACKEND_GPU)))
    }
}
