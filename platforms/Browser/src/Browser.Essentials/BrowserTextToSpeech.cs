using System.Runtime.Versioning;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Media;

namespace Microsoft.Maui.Platforms.Browser.Essentials;

/// <summary>Text to speech backed by the Web Speech API (speechSynthesis).</summary>
[SupportedOSPlatform("browser")]
public class BrowserTextToSpeech : ITextToSpeech
{
	// speechSynthesis.cancel() stops all browser speech, so submit only one Essentials utterance at a time.
	static readonly SemaphoreSlim SpeechQueue = new(1, 1);

	public async Task<IEnumerable<Locale>> GetLocalesAsync()
	{
		// Locale has no public constructor, so voices cannot be surfaced through the
		// MAUI Locale type. SpeakAsync honors SpeechOptions.Volume and Pitch; a
		// specific voice can only be selected by the browser's language matching.
		await BrowserEssentials.WhenInitializedAsync().ConfigureAwait(false);
		return [];
	}

	public async Task SpeakAsync(string text, SpeechOptions? options = null, CancellationToken cancelToken = default)
	{
		await BrowserEssentials.WhenInitializedAsync().WaitAsync(cancelToken).ConfigureAwait(false);
		await SpeechQueue.WaitAsync(cancelToken).ConfigureAwait(false);
		try
		{
			cancelToken.ThrowIfCancellationRequested();
			var speech = BrowserEssentialsInterop.Speak(
				text,
				options?.Locale?.Language,
				options?.Pitch ?? -1,
				-1,
				options?.Volume ?? -1);
			using var registration = cancelToken.Register(BrowserEssentialsInterop.SpeechCancel);
			await speech.ConfigureAwait(false);
			cancelToken.ThrowIfCancellationRequested();
		}
		catch (Exception ex) when (ex.Message.Contains("unsupported", StringComparison.OrdinalIgnoreCase))
		{
			throw new FeatureNotSupportedException("The Web Speech API is not available in this browser.");
		}
		finally
		{
			SpeechQueue.Release();
		}
	}
}
