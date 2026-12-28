#if ANDROID
namespace Microsoft.Maui.Essentials.AI.DeviceTests;

// Mapping tests need no model or native session; one idle client per provider supplies the mapping rules.
internal static class AndroidChatMapping
{
	private static readonly GeminiNanoChatClient GeminiNanoClient = new();
	private static readonly LiteRtLmChatClient LiteRtLmClient = new(
		Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath, "mapping-tests.litertlm"));

	public static GeminiNanoChatClientCore GeminiNano => GeminiNanoClient.Core;

	public static LiteRtLmChatClientCore LiteRtLm => LiteRtLmClient.Core;
}
#endif
