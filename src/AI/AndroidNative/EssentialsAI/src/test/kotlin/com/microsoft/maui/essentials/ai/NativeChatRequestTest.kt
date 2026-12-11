package com.microsoft.maui.essentials.ai

import com.google.mlkit.genai.common.FeatureStatus
import com.google.mlkit.genai.common.GenAiException
import com.google.mlkit.genai.prompt.TextPart
import com.google.mlkit.genai.prompt.ModelPreference
import com.google.mlkit.genai.prompt.ModelReleaseStage
import com.google.mlkit.genai.prompt.GenerateContentRequest
import org.junit.Assert.*
import org.junit.Test

class NativeChatRequestTest {
    private fun message(role: String, vararg text: String) = NativeChatMessage(
        role, text.map { NativeContentPart(CONTENT_TEXT, it, null) }.toTypedArray(),
    )

    private fun request(
        vararg messages: NativeChatMessage,
        options: NativeChatOptions = NativeChatOptions(null, null, null, null, false, null),
    ) = NativeChatRequest(arrayOf(*messages), options)

    @Test
    fun structuredOutputUsesTheCallersOutputLimitUnchanged() {
        val options = NativeChatOptions(null, null, null, null, false, null).apply {
            responseSchemaJson = """{"type":"object","properties":{"value":{"type":"string"}},"required":["value"],"additionalProperties":false}"""
        }
        val unset = GenerateContentRequest.Builder(TextPart("hello")).build().maxOutputTokens
        assertEquals(unset, request(message("user", "hello"), options = options).toNative().maxOutputTokens)
        assertEquals(128, request(message("user", "hello"),
            options = NativeChatOptions(null, null, null, 128, false, null).apply {
                responseSchemaJson = options.responseSchemaJson
            }).toNative().maxOutputTokens)
        val withoutSchema = request(message("user", "hello")).toNative()
        assertEquals(GenerateContentRequest.Builder(TextPart("hello")).apply { maxOutputTokens = null }.build().maxOutputTokens,
            withoutSchema.maxOutputTokens)
    }

    @Test
    fun modelConfigurationUsesTheRequestedStageAndPreference() {
        for ((id, stage, preference) in listOf(
            Triple(null, ModelReleaseStage.STABLE, ModelPreference.FULL),
            Triple("gemini-nano", ModelReleaseStage.STABLE, ModelPreference.FULL),
            Triple("gemini-nano-full", ModelReleaseStage.STABLE, ModelPreference.FULL),
            Triple("gemini-nano-fast", ModelReleaseStage.STABLE, ModelPreference.FAST),
            Triple("gemini-nano-preview-full", ModelReleaseStage.PREVIEW, ModelPreference.FULL),
            Triple("gemini-nano-preview-fast", ModelReleaseStage.PREVIEW, ModelPreference.FAST),
        )) {
            val config = modelConfiguration(id).modelConfig
            assertEquals(stage, config.releaseStage)
            assertEquals(preference, config.preference)
        }
    }

    @Test
    fun unknownModelIdsAreRejectedRatherThanUsingAnotherModel() {
        for (id in listOf("", "nano-v3", "nano-v4-fast", "unknown")) {
            assertThrows(IllegalArgumentException::class.java) { modelConfiguration(id) }
        }
    }

    @Test
    fun userContentsAndPartsArePassedToNativeWithoutRoleTokens() {
        val result = request(
            message("user", "hello", "world"),
            message("user", "second content"),
        ).toNative()

        assertEquals(listOf(listOf("hello", "world"), listOf("second content")),
            result.contents.map { content -> content.parts.map { (it as TextPart).textString } })
        assertNull(result.systemInstruction)
        assertFalse(result.enableThinking)
    }

    @Test
    fun userAssistantConversationIsIncludedInOrderAsOrdinaryPromptText() {
        val result = request(
            message("system", "Be concise."),
            message("user", "hello", " world"),
            message("assistant", "Hello!"),
            message("user", "What did I say?"),
        ).toNative()

        val prompt = result.contents.flatMap { it.parts }
            .joinToString("") { (it as TextPart).textString }
        assertEquals("User:\nhello world\n\nAssistant:\nHello!\n\nUser:\nWhat did I say?\n\n", prompt)
        assertEquals("Be concise.", result.systemInstruction!!.textString)
        assertFalse(prompt.contains("<|"))
    }

    @Test
    fun caseVariantStandardRolesRetainInstructionsAndToolHistory() {
        val result = request(
            message("SYSTEM", "Be concise."),
            message("ASSISTANT", "Earlier answer."),
            message("TOOL", """{"type":"function_result","callId":"call-1","result":"ok"}"""),
            message("USER", "Continue."),
        ).toNative()

        assertEquals("Be concise.", result.systemInstruction!!.textString)
        val prompt = result.contents.flatMap { it.parts }
            .joinToString("") { (it as TextPart).textString }
        assertTrue(prompt.contains("Assistant:\nEarlier answer."))
        assertTrue(prompt.contains("Tool:\n"))
        assertTrue(prompt.contains("\"callId\":\"call-1\""))
        assertTrue(prompt.endsWith("User:\nContinue.\n\n"))
    }

    @Test
    fun systemInstructionAfterHistoryJoinsTheNativeInstructionInOrder() {
        val result = request(
            message("system", "Store ALPHA."),
            message("user", "Acknowledge."),
            message("assistant", "Acknowledged."),
            message("system", "Store BETA."),
            message("user", "Reply with both."),
        ).toNative()

        assertEquals("Store ALPHA.\n\nStore BETA.", result.systemInstruction!!.textString)
        val prompt = result.contents.flatMap { it.parts }
            .joinToString("") { (it as TextPart).textString }
        assertFalse(prompt.contains("Store"))
    }

    @Test
    fun profilesAiCoreDoesNotOfferReportUnavailableAndOtherErrorsStillFail() {
        val status = unofferedProfileStatus(GenAiException("Feature 645 is not available", null, AICORE_FEATURE_NOT_FOUND))
        assertEquals(FeatureStatus.UNAVAILABLE, status!!.status)
        assertFalse(status.thinkingAvailable)
        assertFalse(status.toolCallingAvailable)
        assertFalse(status.structuredOutputAvailable)
        assertNull(status.modelName)
        assertNull(unofferedProfileStatus(GenAiException("busy", null, GenAiException.ErrorCode.BUSY)))
    }

    @Test
    fun prependedOptionsInstructionsAndSystemPartsKeepTheirOrder() {
        val result = request(
            message("system", "options instructions"),
            message("system", "first system", "second part"),
            message("user", "hello"),
            message("system", "last system"),
        ).toNative()

        assertEquals("options instructions\n\nfirst systemsecond part\n\nlast system",
            result.systemInstruction!!.textString)
        assertEquals("hello", (result.contents.single().parts.single() as TextPart).textString)
    }

    @Test
    fun thinkingMapsToTheNativeFlag() {
        val request = request(message("user", "hello"),
            options = NativeChatOptions(null, null, null, null, true, null))

        assertTrue(request.toNative().enableThinking)
    }

    @Test
    fun sdkUpdateKeepsRequestsStatelessAndWithoutNativeTools() {
        val result = request(
            message("system", "Be concise."),
            message("user", "hello"),
            options = NativeChatOptions(null, null, null, null, true, null),
        ).toNative()

        assertTrue(result.dynamicTools.isNullOrEmpty())
        assertNull(result.sessionId)
        assertNull(result.cachedContextName)
        assertNull(result.promptPrefix)
        assertEquals("Be concise.", result.systemInstruction!!.textString)
        assertTrue(result.enableThinking)
    }

    @Test
    fun toolHistoryIsTextualAndUnknownRolesAreIgnored() {
        val result = request(message("user", "hello"),
            message("assistant", """{"type":"function_call","callId":"1","name":"sample","arguments":{}}"""),
            message("tool", """{"type":"function_result","callId":"1","result":"ok"}"""),
            message("custom", "ignored"), message("developer", "ignored"),
            message("user", "next")).toNative()
        val prompt = result.contents.flatMap { it.parts }.joinToString("") { (it as TextPart).textString }
        assertEquals("User:\nhello\n\nAssistant:\n" +
            """{"type":"function_call","callId":"1","name":"sample","arguments":{}}""" +
            "\n\nTool:\n" + """{"type":"function_result","callId":"1","result":"ok"}""" +
            "\n\nUser:\nnext\n\n", prompt)
    }

    @Test
    fun blankSystemChunksAreOmittedButBlankConversationTurnsRemain() {
        val result = request(message("system", " \n", "\t"), message("system"),
            message("user"), message("assistant", ""), message("user", "next"))
            .toNative()
        assertNull(result.systemInstruction)
        assertEquals(3, result.contents.size)
        assertEquals("User:\n\n\nAssistant:\n\n\nUser:\nnext\n\n",
            result.contents.flatMap { it.parts }.joinToString("") { (it as TextPart).textString })
    }

    @Test
    fun systemImagesMissingImageDataAndUnknownPartsAreRejected() {
        for (message in listOf(
            NativeChatMessage("system", arrayOf(NativeContentPart(CONTENT_IMAGE, null, byteArrayOf(1)))),
            NativeChatMessage("user", arrayOf(NativeContentPart(CONTENT_IMAGE, null, null))),
            NativeChatMessage("user", arrayOf(NativeContentPart(123, "unknown", null))),
        )) {
            assertNotNull(runCatching {
                request(message, message("user", "hello")).toNative()
            }.exceptionOrNull())
        }
    }

    @Test
    fun conversationContentIsRequired() {
        for (request in listOf(request(), request(message("system", "instructions")))) {
            assertTrue(runCatching { request.toNative() }
                .exceptionOrNull() is IllegalArgumentException)
        }
    }

    @Test
    fun supportedGenerationOptionsMapDirectlyToTheNativeRequest() {
        val result = request(message("user", "hello"),
            options = NativeChatOptions(0.3f, 12, 42, 128, false, null))
            .toNative()

        assertEquals(0.3f, result.temperature, 0f)
        assertEquals(12, result.topK)
        assertEquals(42, result.seed)
        assertEquals(128, result.maxOutputTokens)
    }

    @Test
    fun nativeBuilderOwnsGenerationValueValidation() {
        val error = runCatching {
            request(message("user", "hello"),
                options = NativeChatOptions(2f, null, null, null, false, null))
                .toNative()
        }.exceptionOrNull()

        assertTrue(error is IllegalArgumentException)
        assertEquals("temperature must be between 0 and 1", error!!.message)
    }
}
