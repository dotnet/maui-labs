using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using LiteRtLmNative = Com.Microsoft.Maui.Essentials.AI.Litertlm;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

/// <summary>Runs <see cref="LiteRtLmChatClient"/> requests through the LiteRT-LM bridge.</summary>
/// <remarks>
/// LiteRT-LM differences: images only in User messages and tagged with their media type (the bridge checks
/// the model's vision support), native tool history with matched call IDs, no trailing Assistant turn,
/// unbounded temperature with a separate TopP, raw schemas, the client's own model, and its own error codes.
/// </remarks>
internal sealed class LiteRtLmChatClientCore(LiteRtLmNative.LiteRtLmNativeClient native, string modelId) : AndroidChatClient(
	"LiteRT-LM",
	"litert-lm",
	typeof(LiteRtLmChatClient),
	new ChatClientMetadata(providerName: "litert-lm", defaultModelId: modelId))
{
	internal LiteRtLmNative.LiteRtLmNativeClient Native { get; } = native;

	protected override bool SendsImageMediaType => true;

	protected override bool AlwaysUsesNativeToolHistory => true;

	protected override bool AllowsTrailingAssistant => false;

	protected override AndroidNative.NativeCancellation StartGeneration(
		AndroidNative.NativeChatRequest request, ChatOptions? options, bool streaming, AndroidNative.INativeChatCallback callback) =>
		Native.Generate(request, ToTopP(options), GetConstraintSchema(options), streaming, callback);

	protected override void CloseNative() => Native.Close();

	internal override Exception CreateNativeException(AndroidNative.NativeChatError? error, CancellationToken cancellationToken) =>
		LiteRtLmChatClient.CreateNativeException(error, cancellationToken);

	// Each client runs the model file it was created with.
	protected override string? GetNativeModelId(ChatOptions? options) => null;

	protected override void ValidateSampling(ChatOptions options)
	{
		if (options.Temperature is { } temperature && (!float.IsFinite(temperature) || temperature < 0))
			throw new ArgumentOutOfRangeException(nameof(options.Temperature), "LiteRT-LM temperature must be finite and nonnegative.");

		if (options.TopP is { } topP && (!float.IsFinite(topP) || topP is < 0 or > 1))
			throw new ArgumentOutOfRangeException(nameof(options.TopP), "LiteRT-LM TopP must be between 0 and 1.");

		if (options.Seed is < int.MinValue or > int.MaxValue)
			throw new ArgumentOutOfRangeException(nameof(options.Seed), "LiteRT-LM seeds are 32-bit integers.");
	}

	// LiteRT-LM takes TopP and the response schema beside the shared request DTO.
	internal static Java.Lang.Float? ToTopP(ChatOptions? options) =>
		options?.TopP is { } topP ? Java.Lang.Float.ValueOf(topP) : null;
}
