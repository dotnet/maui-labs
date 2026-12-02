using System.Text.Json;
using System.Text.Json.Nodes;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

/// <summary>Runs <see cref="GeminiNanoChatClient"/> requests through the ML Kit bridge.</summary>
/// <remarks>
/// Gemini Nano differences: images in Assistant history, tool history replayed as text unless tools are
/// registered, MEAI tool and response schemas normalized for ML Kit, a 0...1 temperature, and ML Kit error codes.
/// </remarks>
internal sealed class GeminiNanoChatClientCore() : AndroidChatClient(
	"Gemini Nano",
	"mlkit",
	typeof(GeminiNanoChatClient),
	new ChatClientMetadata(providerName: "google", defaultModelId: GeminiNanoChatClient.DefaultModelId))
{
	private static readonly AIJsonSchemaTransformCache SchemaTransformCache = new(new()
	{
		DisallowAdditionalProperties = true,
		RequireAllProperties = true,
		MoveDefaultKeywordToDescription = true,
	});
	// ML Kit tool schemas cannot express closed objects or $schema. Arguments bind by name,
	// so closed-object markers from strict MEAI and [AIToolSource] tools are safe to drop.
	// The native bridge still rejects every other keyword it cannot represent.
	private static readonly AIJsonSchemaTransformCache ToolSchemaTransformCache = new(new()
	{
		TransformSchemaNode = static (_, node) =>
		{
			if (node is JsonObject schema)
			{
				schema.Remove("$schema");
				if (schema["additionalProperties"] is JsonValue additional &&
					additional.TryGetValue<bool>(out var allowed) && !allowed)
					schema.Remove("additionalProperties");
			}
			return node;
		},
	});
	private readonly AndroidNative.GeminiNanoNativeClient _native = new();

	protected override bool AllowsAssistantImages => true;

	protected override AndroidNative.NativeCancellation StartGeneration(
		AndroidNative.NativeChatRequest request, ChatOptions? options, bool streaming, AndroidNative.INativeChatCallback callback) =>
		_native.Generate(request, streaming, callback);

	protected override void CloseNative() => _native.Close();

	internal override Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken) =>
		GeminiNanoChatClient.CreateNativeException(error, cancellationToken);

	protected override void ConfigureRequest(AndroidNative.NativeChatRequest request, string? responseSchema)
	{
		try
		{
			// The native setter rejects schemas ML Kit cannot represent, before any inference.
			request.Options.ResponseSchemaJson = responseSchema;
		}
		catch (Java.Lang.IllegalArgumentException exception)
		{
			throw new NotSupportedException($"Gemini Nano cannot represent this JSON schema: {exception.Message}", exception);
		}
	}

	protected override IEnumerable<AIFunctionDeclaration> SelectFunctions(IEnumerable<AITool> tools) =>
		tools.OfType<AIFunction>();

	protected override JsonElement GetFunctionSchema(AIFunctionDeclaration function) =>
		ToolSchemaTransformCache.GetOrCreateTransformedSchema((AIFunction)function);

	protected override string GetResponseSchema(ChatResponseFormatJson format, JsonElement schema) =>
		SchemaTransformCache.GetOrCreateTransformedSchema(format)?.GetRawText()
			?? throw new InvalidOperationException("Failed to transform JSON schema for Gemini Nano structured output.");

	protected override void ValidateSampling(ChatOptions options)
	{
		if (options.Temperature is { } temperature && (!float.IsFinite(temperature) || temperature is < 0 or > 1))
			throw new ArgumentOutOfRangeException(nameof(options.Temperature), "ML Kit temperature must be between 0 and 1.");
	}
}
