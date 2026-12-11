package com.microsoft.maui.essentials.ai.litertlm

import com.microsoft.maui.essentials.ai.*

import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class LiteRtLmTurnTest {
    private val capabilities = LiteRtLmModelCapabilities(
        toolCalling = true, thinking = false, vision = false, backends = listOf(LITERTLM_BACKEND_CPU, LITERTLM_BACKEND_GPU),
        sampler = LiteRtLmSampler(20, 0.95, 0.6, 0),
    )

    private fun text(value: String) = NativeContentPart(CONTENT_TEXT, value, null)

    private fun message(role: String, vararg parts: NativeContentPart) = NativeChatMessage(role, arrayOf(*parts))

    private fun options(
        temperature: Float? = null,
        topK: Int? = null,
        seed: Int? = null,
        maxOutputTokens: Int? = null,
        thinking: Boolean = false,
    ) = NativeChatOptions(temperature, topK, seed, maxOutputTokens, thinking, null)

    private fun request(vararg messages: NativeChatMessage, options: NativeChatOptions = options()) =
        NativeChatRequest(arrayOf(*messages), options)

    @Test
    fun hoistsSystemInstructionsAndSendsOnlyTheLastMessage() {
        val turn = request(
            message("system", text("Be "), text("concise.")),
            message("user", text("hello")),
            message("system", text("  ")),
            message("assistant", text("Hi!")),
            message("system", text("Answer in English.")),
            message("user", text("What did I say?")),
        ).toLiteRtLmTurn(capabilities, null)

        assertEquals("Be concise.\n\nAnswer in English.", turn.systemInstruction)
        assertEquals(listOf("user", "assistant"), turn.history.map { it.role })
        assertEquals(listOf(LiteRtLmContent.Text("hello")), turn.history[0].contents)
        assertEquals(listOf(LiteRtLmContent.Text("Hi!")), turn.history[1].contents)
        assertEquals("user", turn.message.role)
        assertEquals(listOf(LiteRtLmContent.Text("What did I say?")), turn.message.contents)
        assertNull(turn.sampler)
        assertNull(turn.maxOutputTokens)
        assertFalse(turn.thinking)
    }

    @Test
    fun replaysToolCallsAndResultsWithNamesResolvedFromCallIds() {
        val turn = request(
            message("user", text("Find orchard.")),
            message("assistant",
                NativeContentPart(CONTENT_FUNCTION_CALL,
                    """{"type":"function_call","callId":"c1","name":"lookup","arguments":{"key":"orchard","limit":2}}""", null)),
            message("tool",
                NativeContentPart(CONTENT_FUNCTION_RESULT, """{"type":"function_result","callId":"c1","result":{"value":"secret"}}""", null)),
            options = options().apply {
                toolsJson = """[{"name":"lookup","description":"Find a value.","parameters":{"type":"object","properties":{"key":{"type":"string"}}}}]"""
            },
        ).toLiteRtLmTurn(capabilities, null)

        val call = turn.history[1].calls.single()
        assertEquals("lookup", call.name)
        assertEquals("orchard", call.arguments["key"])
        assertEquals(2, (call.arguments["limit"] as Number).toInt())
        assertEquals("tool", turn.message.role)
        assertEquals(LiteRtLmContent.ToolResult("lookup", mapOf("value" to "secret")), turn.message.contents.single())
        assertEquals("lookup", JSONObject(turn.tools.single()).getString("name"))
    }

    @Test
    fun rejectsResultsWithoutCallsAndTrailingAssistantMessages() {
        assertThrows(IllegalArgumentException::class.java) {
            request(
                message("user", text("hi")),
                message("tool", NativeContentPart(CONTENT_FUNCTION_RESULT, """{"callId":"missing","result":1}""", null)),
            ).toLiteRtLmTurn(capabilities, null)
        }
        assertThrows(IllegalArgumentException::class.java) {
            request(message("user", text("hi")), message("assistant", text("Hello"))).toLiteRtLmTurn(capabilities, null)
        }
        assertThrows(IllegalArgumentException::class.java) {
            request(message("system", text("Only instructions."))).toLiteRtLmTurn(capabilities, null)
        }
    }

    @Test
    fun samplingUsesModelDefaultsForUnsetValues() {
        val turn = request(message("user", text("hi")), options = options(topK = 5, maxOutputTokens = 64))
            .toLiteRtLmTurn(capabilities, null)
        val sampler = turn.sampler!!
        assertEquals(5, sampler.topK)
        assertEquals(0.95, sampler.topP, 1e-6)
        assertEquals(0.6, sampler.temperature, 1e-6)
        assertEquals(0, sampler.seed)
        assertEquals(64, turn.maxOutputTokens)

        val greedy = request(message("user", text("hi")), options = options(temperature = 0f, seed = 7))
            .toLiteRtLmTurn(capabilities, 0.5f).sampler!!
        assertEquals(0.0, greedy.temperature, 0.0)
        assertEquals(0.5, greedy.topP, 1e-6)
        assertEquals(7, greedy.seed)

        // Some model files declare greedy defaults (topK 0), which LiteRT-LM's SamplerConfig rejects.
        val noDefaults = LiteRtLmModelCapabilities(false, false, false, listOf(LITERTLM_BACKEND_CPU), LiteRtLmSampler(0, 0.0, 0.0, 0))
        val fallback = request(message("user", text("hi")), options = options(temperature = 0.3f))
            .toLiteRtLmTurn(noDefaults, null).sampler!!
        assertEquals(40, fallback.topK)
        assertEquals(0.95, fallback.topP, 1e-6)
        assertEquals(0.3, fallback.temperature, 1e-6)
    }

    @Test
    fun rejectsCapabilitiesTheModelLacks() {
        assertThrows(IllegalArgumentException::class.java) {
            request(message("user", text("hi")), options = options(thinking = true)).toLiteRtLmTurn(capabilities, null)
        }
        assertThrows(IllegalArgumentException::class.java) {
            request(message("user", NativeContentPart(CONTENT_IMAGE, null, byteArrayOf(1)))).toLiteRtLmTurn(capabilities, null)
        }

    }
}
