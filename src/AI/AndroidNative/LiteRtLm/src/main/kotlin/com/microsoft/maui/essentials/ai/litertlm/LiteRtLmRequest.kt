@file:JvmName("LiteRtLmRequest")

package com.microsoft.maui.essentials.ai.litertlm

import com.microsoft.maui.essentials.ai.*

import org.json.JSONArray
import org.json.JSONObject

// The request mapping uses no LiteRT-LM types: LiteRT-LM 0.20.0 ships Java 25 class files,
// which the JVM unit tests (run on the build's JDK 17/21) cannot load.

/** What a .litertlm file's metadata says the model supports. */
internal class LiteRtLmModelCapabilities(
    val toolCalling: Boolean,
    val thinking: Boolean,
    val vision: Boolean,
    /** The backends the model declares for text, by priority, as LITERTLM_BACKEND_* values. */
    val backends: List<Int>,
    val sampler: LiteRtLmSampler?,
)

private const val DEFAULT_TOP_K = 40
private const val DEFAULT_TOP_P = 0.95
private const val DEFAULT_TEMPERATURE = 0.8

internal data class LiteRtLmSampler(val topK: Int, val topP: Double, val temperature: Double, val seed: Int)

internal sealed interface LiteRtLmContent {
    data class Text(val text: String) : LiteRtLmContent
    class Image(val bytes: ByteArray) : LiteRtLmContent
    data class ToolResult(val name: String, val value: Any?) : LiteRtLmContent
}

internal data class LiteRtLmCall(val name: String, val arguments: Map<String, Any?>)

internal class LiteRtLmMessage(
    val role: String,
    val contents: List<LiteRtLmContent>,
    val calls: List<LiteRtLmCall> = emptyList(),
)

/** A request in LiteRT-LM's conversation form: instructions, history, and the message to send. */
internal class LiteRtLmTurn(
    val systemInstruction: String?,
    val history: List<LiteRtLmMessage>,
    val message: LiteRtLmMessage,
    val tools: List<String>,
    val sampler: LiteRtLmSampler?,
    val maxOutputTokens: Int?,
    val thinking: Boolean,
)

internal fun NativeChatRequest.toLiteRtLmTurn(capabilities: LiteRtLmModelCapabilities, topP: Float?): LiteRtLmTurn {
    val instructions = mutableListOf<String>()
    val conversation = mutableListOf<LiteRtLmMessage>()
    val callNames = mutableMapOf<String, String>()
    for (message in messages) {
        when (val role = message.role.lowercase()) {
            "system" -> {
                val instruction = message.parts.joinToString("") { part ->
                    require(part.kind == CONTENT_TEXT) { "LiteRT-LM system instructions support text only." }
                    part.text.orEmpty()
                }
                if (instruction.isNotBlank()) instructions.add(instruction)
            }
            "user" -> conversation += LiteRtLmMessage(role, message.parts.map { part ->
                when (part.kind) {
                    CONTENT_TEXT -> LiteRtLmContent.Text(part.text.orEmpty())
                    CONTENT_IMAGE -> {
                        require(capabilities.vision) {
                            "The LiteRT-LM model does not accept image input (${part.text ?: "image"} DataContent)."
                        }
                        LiteRtLmContent.Image(requireNotNull(part.image) { "Image part has no data." })
                    }
                    else -> throw IllegalArgumentException("Unsupported LiteRT-LM user content kind '${part.kind}'.")
                }
            }.ifEmpty { listOf(LiteRtLmContent.Text("")) })
            "assistant" -> {
                val contents = mutableListOf<LiteRtLmContent>()
                val calls = mutableListOf<LiteRtLmCall>()
                for (part in message.parts) {
                    when (part.kind) {
                        CONTENT_TEXT -> contents += LiteRtLmContent.Text(part.text.orEmpty())
                        CONTENT_FUNCTION_CALL -> {
                            val call = JSONObject(requireNotNull(part.text))
                            val id = call.getString("callId")
                            val name = call.getString("name")
                            require(callNames.put(id, name) == null) { "Duplicate function call ID '$id' in history." }
                            @Suppress("UNCHECKED_CAST")
                            calls += LiteRtLmCall(name,
                                if (call.isNull("arguments")) emptyMap()
                                else jsonToKotlin(call.getJSONObject("arguments")) as Map<String, Any?>)
                        }
                        else -> throw IllegalArgumentException("Unsupported LiteRT-LM assistant content kind '${part.kind}'.")
                    }
                }
                if (contents.isEmpty() && calls.isEmpty()) contents += LiteRtLmContent.Text("")
                conversation += LiteRtLmMessage(role, contents, calls)
            }
            "tool" -> conversation += LiteRtLmMessage(role, message.parts.map { part ->
                require(part.kind == CONTENT_FUNCTION_RESULT) { "LiteRT-LM tool messages support function results only." }
                val result = JSONObject(requireNotNull(part.text))
                val id = result.getString("callId")
                val name = requireNotNull(callNames[id]) { "Tool result '$id' has no matching function call in history." }
                LiteRtLmContent.ToolResult(name, jsonToKotlin(result.opt("result") ?: JSONObject.NULL))
            })
        }
    }
    require(conversation.isNotEmpty()) { "At least one user or assistant message is required." }
    require(conversation.last().role != "assistant") {
        "LiteRT-LM replies to a trailing User or Tool message; this conversation ends with an Assistant message."
    }
    require(!options.enableThinking || capabilities.thinking) { "The LiteRT-LM model does not support thinking output." }

    // LiteRT-LM takes all sampling values together, so unset values keep the model's own defaults. Model files
    // without usable defaults (some declare greedy decoding with topK 0) get LiteRT-LM's documented example values.
    val sampler = if (options.temperature != null || options.topK != null || topP != null || options.seed != null) {
        val defaults = capabilities.sampler
        LiteRtLmSampler(
            options.topK ?: defaults?.topK?.takeIf { it > 0 } ?: DEFAULT_TOP_K,
            topP?.toDouble() ?: defaults?.topP?.takeIf { it > 0 && it <= 1 } ?: DEFAULT_TOP_P,
            options.temperature?.toDouble() ?: defaults?.temperature?.takeIf { it >= 0 } ?: DEFAULT_TEMPERATURE,
            options.seed ?: 0,
        )
    } else null

    return LiteRtLmTurn(
        systemInstruction = instructions.takeIf { it.isNotEmpty() }?.joinToString("\n\n"),
        history = conversation.dropLast(1),
        message = conversation.last(),
        tools = options.toolsJson?.let { json ->
            JSONArray(json).let { tools -> (0 until tools.length()).map { tools.getJSONObject(it).toString() } }
        }.orEmpty(),
        sampler = sampler,
        maxOutputTokens = options.maxOutputTokens,
        thinking = options.enableThinking,
    )
}

internal fun jsonToKotlin(value: Any?): Any? = when (value) {
    null, JSONObject.NULL -> null
    is JSONObject -> value.keys().asSequence().associateWith { jsonToKotlin(value.get(it)) }
    is JSONArray -> (0 until value.length()).map { jsonToKotlin(value.get(it)) }
    else -> value
}
