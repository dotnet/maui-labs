#if ANDROID
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

/// <summary>
/// Picks the Gemini Nano profile for each capability-dependent suite from what AICore advertises on this device,
/// because AICore decides which native model (and so which capabilities) each profile serves, and changes that with
/// updates. Profiles are probed once per run.
/// </summary>
internal static class GeminiNanoTestProfiles
{
	// Preference order: fast models first to keep the long live suites quick.
	private static readonly string[] ProfileIds =
		["gemini-nano-preview-fast", "gemini-nano-fast", "gemini-nano", "gemini-nano-preview-full"];

	// Used when no profile advertises the capability, so live tests fail as "not ready" like before and
	// the GeminiNanoModelProfileTests capability checks explain why.
	private const string FallbackProfileId = "gemini-nano-preview-fast";

	private static readonly Lazy<Task<IReadOnlyList<Profile>>> s_profiles = new(() => Task.Run(ProbeAsync));

	internal sealed record Profile(string ModelId, ChatModelStatus? Status, string? NativeModel, string? Error)
	{
		public bool Offers(ChatModelCapability capability) =>
			Status?.Availability == ChatModelAvailability.Available && Status.Capabilities?.Contains(capability) == true;

		public override string ToString() => Error is not null
			? $"{ModelId} -> error: {Error}"
			: $"{ModelId} -> {NativeModel ?? "(no model)"}: {Status!.Availability} [{string.Join(", ", Status.Capabilities ?? [])}]";
	}

	public static IReadOnlyList<Profile> Profiles => s_profiles.Value.GetAwaiter().GetResult();

	public static string Describe() => string.Join("; ", Profiles);

	/// <summary>The first profile that advertises every capability, or null when none does.</summary>
	public static string? Find(params ChatModelCapability[] capabilities) =>
		Profiles.FirstOrDefault(profile => capabilities.All(profile.Offers))?.ModelId;

	/// <summary>The profile for a live suite that needs these capabilities.</summary>
	public static string Select(params ChatModelCapability[] capabilities) => Find(capabilities) ?? FallbackProfileId;

	public static string ToolModelId => Select(ChatModelCapability.ToolCalling);

	/// <summary>One profile per distinct native model that advertises structured output.</summary>
	public static IReadOnlyList<string?> StructuredOutputModelIds
	{
		get
		{
			var ids = Profiles
				.Where(profile => profile.Offers(ChatModelCapability.StructuredOutput))
				.DistinctBy(profile => profile.NativeModel ?? profile.ModelId)
				.Select(profile => (string?)profile.ModelId)
				.ToArray();
			return ids.Length > 0 ? ids : [FallbackProfileId];
		}
	}

	private static async Task<IReadOnlyList<Profile>> ProbeAsync()
	{
		List<Profile> profiles = [];
		foreach (var modelId in ProfileIds)
		{
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
			try
			{
				var native = await GeminiNanoChatClient.GetNativeModelStatusAsync(modelId, timeout.Token).ConfigureAwait(false);
				var status = GeminiNanoChatClient.CreateModelStatus(native.Status, native.ThinkingAvailable,
					native.ToolCallingAvailable, native.StructuredOutputAvailable);
				profiles.Add(new(modelId, status, native.ModelName, null));
			}
			catch (Exception exception) when (exception is InvalidOperationException or OperationCanceledException)
			{
				profiles.Add(new(modelId, null, null, exception.Message));
			}
		}
		return profiles;
	}
}
#endif
