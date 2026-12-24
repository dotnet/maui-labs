using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Maui.Devices;

namespace Microsoft.Maui.Platforms.Browser.Essentials;

/// <summary>
/// Display info from window.screen and devicePixelRatio. KeepScreenOn uses the
/// Screen Wake Lock API where available (secure contexts, most modern browsers).
/// </summary>
[SupportedOSPlatform("browser")]
public class BrowserDeviceDisplay : IDeviceDisplay
{
	bool watching;

	public bool KeepScreenOn
	{
		get
		{
			BrowserEssentials.EnsureInitialized();
			return BrowserEssentialsInterop.GetWakeLock();
		}
		set
		{
			BrowserEssentials.EnsureInitialized();
			// JavaScript owns the asynchronous wake lock and its visibility lifecycle.
			_ = BrowserEssentialsInterop.SetWakeLock(value);
		}
	}

	public DisplayInfo MainDisplayInfo
	{
		get
		{
			BrowserEssentials.EnsureInitialized();
			using var doc = JsonDocument.Parse(BrowserEssentialsInterop.GetDisplayInfo());
			var root = doc.RootElement;
			var orientationType = root.GetProperty("orientation").GetString() ?? string.Empty;
			var orientation = orientationType.StartsWith("portrait", StringComparison.Ordinal)
				? DisplayOrientation.Portrait
				: DisplayOrientation.Landscape;
			var angle = root.GetProperty("angle");
			var rotation = angle.ValueKind == JsonValueKind.Number ? angle.GetInt32() switch
			{
				0 => DisplayRotation.Rotation0,
				90 => DisplayRotation.Rotation90,
				180 => DisplayRotation.Rotation180,
				270 => DisplayRotation.Rotation270,
				_ => DisplayRotation.Unknown,
			} : DisplayRotation.Unknown;
			return new DisplayInfo(
				width: root.GetProperty("width").GetDouble(),
				height: root.GetProperty("height").GetDouble(),
				density: root.GetProperty("pixelRatio").GetDouble(),
				orientation: orientation,
				rotation: rotation);
		}
	}

	public event EventHandler<DisplayInfoChangedEventArgs>? MainDisplayInfoChanged
	{
		add
		{
			EnsureWatching();
			mainDisplayInfoChanged += value;
		}
		remove => mainDisplayInfoChanged -= value;
	}

	event EventHandler<DisplayInfoChangedEventArgs>? mainDisplayInfoChanged;

	void EnsureWatching()
	{
		BrowserEssentials.EnsureInitialized();
		if (watching)
			return;
		watching = true;
		BrowserEssentialsInterop.WatchDisplay(() =>
			mainDisplayInfoChanged?.Invoke(this, new DisplayInfoChangedEventArgs(MainDisplayInfo)));
	}
}
