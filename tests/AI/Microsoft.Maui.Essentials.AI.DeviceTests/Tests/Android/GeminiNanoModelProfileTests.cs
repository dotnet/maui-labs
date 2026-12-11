#if ANDROID
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

[Collection(nameof(GeminiNanoCollection))]
public sealed class GeminiNanoModelProfileTests(ITestOutputHelper output)
{
	[Fact]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task GetResponseAsync_ModelSelectionChangesPerRequestWithoutChangingTheDefault()
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
		using var client = new GeminiNanoChatClient();
		string? defaultModel = null;
		foreach (var modelId in new string?[] { "gemini-nano", "gemini-nano-preview-fast", "gemini-nano-full", null })
		{
			var status = await GeminiNanoChatClient.GetModelStatusAsync(modelId, timeout.Token);
			if (status.Availability != ChatModelAvailability.Available)
			{
				output.WriteLine($"PROFILE_SWITCH {modelId ?? "(default)"}: {status.Availability}");
				continue;
			}
			var response = await client.GetResponseAsync(
				[new ChatMessage(ChatRole.User, "Reply with OK.")],
				new ChatOptions { ModelId = modelId, Temperature = 0, MaxOutputTokens = 16 },
				timeout.Token);
			output.WriteLine("PROFILE_SWITCH " + JsonSerializer.Serialize(new
			{
				RequestedModelId = modelId,
				ActualModelId = response.ModelId,
				response.Text,
			}));
			Assert.False(string.IsNullOrWhiteSpace(response.ModelId));
			if (modelId == "gemini-nano")
				defaultModel = response.ModelId;
			else if (modelId is null or "gemini-nano-full" && defaultModel is not null)
				Assert.Equal(defaultModel, response.ModelId);
		}
		Assert.Equal("gemini-nano", client.GetService<ChatClientMetadata>()?.DefaultModelId);
	}

	[Theory]
	[InlineData("gemini-nano")]
	[InlineData("gemini-nano-full")]
	[InlineData("gemini-nano-fast")]
	[InlineData("gemini-nano-preview-full")]
	[InlineData("gemini-nano-preview-fast")]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public async Task CheckAndRunProfile_ReportsActualNativeModel(string modelId)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
		// A profile AICore doesn't offer on this device (its error 606) reports Unavailable rather than failing.
		var status = await GeminiNanoChatClient.GetModelStatusAsync(modelId, timeout.Token);
		output.WriteLine("PROFILE_STATUS " + JsonSerializer.Serialize(new
		{
			RequestedModelId = modelId,
			Availability = status.Availability.ToString(),
			Capabilities = status.Capabilities?.Select(capability => capability.ToString()).ToArray(),
		}));
		if (status.Availability != ChatModelAvailability.Available)
			return;

		using var client = new GeminiNanoChatClient();
		var elapsed = Stopwatch.StartNew();
		var response = await client.GetResponseAsync(
			[new ChatMessage(ChatRole.User, "Briefly introduce yourself, then calculate 17 times 23.")],
			new ChatOptions { ModelId = modelId, Temperature = 0, MaxOutputTokens = 96, Seed = 42 },
			timeout.Token);
		output.WriteLine("PROFILE_RESPONSE " + JsonSerializer.Serialize(new
		{
			RequestedModelId = modelId,
			ActualModelId = response.ModelId,
			response.Text,
			FinishReason = response.FinishReason?.ToString(),
			ElapsedMilliseconds = elapsed.ElapsedMilliseconds,
		}));
		Assert.False(string.IsNullOrWhiteSpace(response.ModelId));
	}

	// The live reasoning and structured-output suites pick their profiles by these capabilities; when no profile
	// offers one, they fail as "not ready" and this test says why. ToolProfile_AdvertisesNativeToolCalling covers tools.
	[Theory]
	[InlineData(ChatModelCapability.Reasoning)]
	[InlineData(ChatModelCapability.StructuredOutput)]
	[Trait(TestTraits.RequiresModel, TestTraits.True)]
	public void CapabilityProfile_IsAdvertisedByADownloadedProfile(ChatModelCapability capability)
	{
		foreach (var profile in GeminiNanoTestProfiles.Profiles)
			output.WriteLine($"PROFILE {profile}");
		Assert.True(GeminiNanoTestProfiles.Find(capability) is not null,
			$"No Gemini Nano profile on this device is downloaded and advertises {capability}: {GeminiNanoTestProfiles.Describe()}");
	}
}
#endif
