using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

/// <summary>
/// Separates what the provider controls from what the model does with it. A live check of model behavior fails only
/// when no model-free contract check proves the provider sent the input natively; otherwise it is reported, because
/// whether a given on-device model follows an input it received is model quality, which changes with model updates.
/// </summary>
internal static class ModelQuality
{
	public static void Check(bool followed, bool contractCovered, ITestOutputHelper? output, string observation)
	{
		output?.WriteLine($"MODEL_QUALITY {(followed ? "followed" : "not followed")}: {observation}");
		if (!contractCovered)
			Assert.True(followed, observation);
	}
}
