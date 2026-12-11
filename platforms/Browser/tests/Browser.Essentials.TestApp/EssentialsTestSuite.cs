using Microsoft.Maui.Accessibility;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Devices.Sensors;
using Microsoft.Maui.Networking;
using Microsoft.Maui.Media;
using Microsoft.Maui.Platforms.Browser.Essentials;
using Microsoft.Maui.Storage;
using Microsoft.JSInterop;

namespace Browser.Essentials.TestApp;

public sealed record TestResult(string Name, bool Passed, string? Error);

/// <summary>
/// In-browser test suite exercising the Browser Essentials implementations against
/// real web APIs. Executed inside the WebAssembly runtime; results are rendered to
/// the DOM and asserted by the Playwright-driven xunit project.
/// </summary>
public class EssentialsTestSuite(
	IPreferences preferences,
	ISecureStorage secureStorage,
	IClipboard clipboard,
	IConnectivity connectivity,
	IDeviceInfo deviceInfo,
	IDeviceDisplay deviceDisplay,
	IAppInfo appInfo,
	IGeolocation geolocation,
	IBattery battery,
	IFileSystem fileSystem,
	IVibration vibration,
	ITextToSpeech textToSpeech,
	IAccelerometer accelerometer,
	ISemanticScreenReader screenReader,
	IVersionTracking versionTracking,
	IContacts contacts,
	ILauncher launcher,
	IJSRuntime js)
{
	public async Task<List<TestResult>> RunRegressionAsync(string scenario)
	{
		var results = new List<TestResult>();
		await RunAsync(results, scenario, scenario switch
		{
			"battery" => CheckBatterySubscriptionAsync,
			"location" => CheckGeolocationLifecycleAsync,
			"display" => CheckDisplayLifecycleAsync,
			"motion" => CheckMotionLifecycleAsync,
			"speech" => CheckSpeechCancellationAsync,
			_ => throw new ArgumentOutOfRangeException(nameof(scenario)),
		});
		return results;
	}

	async Task CheckSpeechCancellationAsync()
	{
		using var activeCancellation = new CancellationTokenSource();
		using var queuedCancellation = new CancellationTokenSource();
		var active = textToSpeech.SpeakAsync("first", cancelToken: activeCancellation.Token);
		var queued = new BrowserTextToSpeech().SpeakAsync("second", cancelToken: queuedCancellation.Token);
		queuedCancellation.Cancel();
		await AssertThrows<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(5)));
		AssertEqual("first", await js.InvokeAsync<string>("regression.submitted"));
		AssertEqual(0, await js.InvokeAsync<int>("regression.cancelCount"));
		AssertTrue(!active.IsCompleted, "queued cancellation must not finish active speech");

		activeCancellation.Cancel();
		await AssertThrows<OperationCanceledException>(() => active.WaitAsync(TimeSpan.FromSeconds(5)));
		AssertEqual(1, await js.InvokeAsync<int>("regression.cancelCount"));

		var next = textToSpeech.SpeakAsync("third");
		await js.InvokeVoidAsync("regression.end");
		await next.WaitAsync(TimeSpan.FromSeconds(5));
		AssertEqual("first,third", await js.InvokeAsync<string>("regression.submitted"));

		var interrupted = textToSpeech.SpeakAsync("fourth");
		await js.InvokeVoidAsync("regression.interrupt");
		await AssertThrows<System.Runtime.InteropServices.JavaScript.JSException>(
			() => interrupted.WaitAsync(TimeSpan.FromSeconds(5)));
	}

	async Task CheckBatterySubscriptionAsync()
	{
		var changed = new TaskCompletionSource<BatteryInfoChangedEventArgs>();
		void OnChanged(object? sender, BatteryInfoChangedEventArgs args) => changed.TrySetResult(args);
		battery.BatteryInfoChanged += OnChanged;
		try
		{
			var info = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
			AssertEqual(0.5, info.ChargeLevel);
			AssertEqual(BatteryState.Discharging, info.State);
		}
		finally
		{
			battery.BatteryInfoChanged -= OnChanged;
		}
	}

	async Task CheckGeolocationLifecycleAsync()
	{
		using var cancellation = new CancellationTokenSource();
		var pending = geolocation.GetLocationAsync(new GeolocationRequest(), cancellation.Token);
		cancellation.Cancel();
		await AssertThrows<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
		await js.InvokeVoidAsync("regression.completeLocation");
		AssertTrue(await geolocation.GetLastKnownLocationAsync() is null, "cancelled position not cached");

		var failed = new TaskCompletionSource<bool>();
		var error = GeolocationError.Unauthorized;
		var positionChanges = 0;
		void OnFailed(object? sender, GeolocationListeningFailedEventArgs args) =>
			failed.TrySetResult(!geolocation.IsListeningForeground && args.Error == error);
		void OnPositionChanged(object? sender, GeolocationLocationChangedEventArgs args) => positionChanges++;
		geolocation.ListeningFailed += OnFailed;
		geolocation.LocationChanged += OnPositionChanged;
		try
		{
			var request = new GeolocationListeningRequest();
			AssertTrue(await geolocation.StartListeningForegroundAsync(request), "watch started");
			await js.InvokeVoidAsync("regression.denyWatch");
			AssertTrue(await failed.Task.WaitAsync(TimeSpan.FromSeconds(5)), "watch stopped before failure event");
			AssertEqual(42, await js.InvokeAsync<int>("regression.clearedWatch"));
			failed = new TaskCompletionSource<bool>();
			error = GeolocationError.PositionUnavailable;
			AssertTrue(await geolocation.StartListeningForegroundAsync(request), "watch can restart after failure");
			await js.InvokeVoidAsync("regression.unavailableWatch");
			AssertTrue(await failed.Task.WaitAsync(TimeSpan.FromSeconds(5)), "position failure is terminal");
			await js.InvokeVoidAsync("regression.completeWatch");
			AssertEqual(0, positionChanges);

			await js.InvokeVoidAsync("regression.removeGeolocation");
			await AssertThrows<FeatureNotSupportedException>(() => geolocation.StartListeningForegroundAsync(request));
			AssertTrue(!geolocation.IsListeningForeground, "unsupported watch did not leave a pending start");
		}
		finally
		{
			geolocation.ListeningFailed -= OnFailed;
			geolocation.LocationChanged -= OnPositionChanged;
			geolocation.StopListeningForeground();
		}
	}

	async Task CheckDisplayLifecycleAsync()
	{
		var display = deviceDisplay.MainDisplayInfo;
		AssertEqual(1600.0, display.Width);
		AssertEqual(1200.0, display.Height);
		AssertEqual(2.0, display.Density);
		AssertEqual(DisplayRotation.Rotation90, display.Rotation);

		try
		{
			deviceDisplay.KeepScreenOn = true;
			await UntilAsync(async () => await js.InvokeAsync<int>("regression.requests") == 1);
			deviceDisplay.KeepScreenOn = false;
			await js.InvokeVoidAsync("regression.resolveLock");
			await UntilAsync(async () => await js.InvokeAsync<int>("regression.releases") == 1);
			AssertTrue(!deviceDisplay.KeepScreenOn, "late acquisition was released");

			deviceDisplay.KeepScreenOn = true;
			await UntilAsync(() => Task.FromResult(deviceDisplay.KeepScreenOn));
			await js.InvokeVoidAsync("regression.setVisible", false);
			await UntilAsync(() => Task.FromResult(!deviceDisplay.KeepScreenOn));
			await js.InvokeVoidAsync("regression.setVisible", true);
			await UntilAsync(() => Task.FromResult(deviceDisplay.KeepScreenOn));
			AssertEqual(3, await js.InvokeAsync<int>("regression.requests"));
		}
		finally
		{
			deviceDisplay.KeepScreenOn = false;
		}
	}

	async Task CheckMotionLifecycleAsync()
	{
		var readings = 0;
		void OnReading(object? sender, AccelerometerChangedEventArgs args) => readings++;
		accelerometer.ReadingChanged += OnReading;
		try
		{
			accelerometer.Start(SensorSpeed.Default);
			accelerometer.Stop();
			await js.InvokeVoidAsync("regression.completeMotion");
			await js.InvokeVoidAsync("regression.readMotion");
			AssertEqual(0, readings);

			accelerometer.Start(SensorSpeed.Default);
			await js.InvokeVoidAsync("regression.rejectMotion");
			await UntilAsync(() => Task.FromResult(!accelerometer.IsMonitoring));
			accelerometer.Start(SensorSpeed.Default);
			await js.InvokeVoidAsync("regression.completeMotion");
			await UntilAsync(() => Task.FromResult(accelerometer.IsMonitoring));
			await js.InvokeVoidAsync("regression.readMotion");
			AssertEqual(1, readings);
		}
		finally
		{
			accelerometer.Stop();
			accelerometer.ReadingChanged -= OnReading;
		}
	}

	static async Task UntilAsync(Func<Task<bool>> condition)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		while (!await condition())
			await Task.Delay(20, timeout.Token);
	}

	public async Task<List<TestResult>> RunAsync()
	{
		var results = new List<TestResult>();
		await RunAsync(results, "Preferences: string roundtrip", () =>
		{
			preferences.Set("test-string", "hello");
			AssertEqual("hello", preferences.Get("test-string", ""));
			return Task.CompletedTask;
		});
		await RunAsync(results, "Preferences: primitive types roundtrip", () =>
		{
			preferences.Set("test-int", 42);
			preferences.Set("test-bool", true);
			preferences.Set("test-double", 3.25);
			preferences.Set("test-long", 9_876_543_210L);
			AssertEqual(42, preferences.Get("test-int", 0));
			AssertEqual(true, preferences.Get("test-bool", false));
			AssertEqual(3.25, preferences.Get("test-double", 0.0));
			AssertEqual(9_876_543_210L, preferences.Get("test-long", 0L));
			return Task.CompletedTask;
		});
		await RunAsync(results, "Preferences: DateTime roundtrip", () =>
		{
			var now = new DateTime(2026, 7, 12, 8, 30, 15, DateTimeKind.Utc);
			preferences.Set("test-date", now);
			AssertEqual(now, preferences.Get("test-date", DateTime.MinValue));
			return Task.CompletedTask;
		});
		await RunAsync(results, "Preferences: missing key returns default", () =>
		{
			AssertEqual("fallback", preferences.Get("test-does-not-exist", "fallback"));
			return Task.CompletedTask;
		});
		await RunAsync(results, "Preferences: ContainsKey/Remove", () =>
		{
			preferences.Set("test-remove", "x");
			AssertTrue(preferences.ContainsKey("test-remove"), "key should exist");
			preferences.Remove("test-remove");
			AssertTrue(!preferences.ContainsKey("test-remove"), "key should be removed");
			return Task.CompletedTask;
		});
		await RunAsync(results, "Preferences: sharedName container isolation", () =>
		{
			preferences.Set("test-shared", "a", "container1");
			preferences.Set("test-shared", "b", "container2");
			AssertEqual("a", preferences.Get("test-shared", "", "container1"));
			AssertEqual("b", preferences.Get("test-shared", "", "container2"));
			preferences.Clear("container1");
			AssertEqual("", preferences.Get("test-shared", "", "container1"));
			AssertEqual("b", preferences.Get("test-shared", "", "container2"));
			return Task.CompletedTask;
		});
		await RunAsync(results, "Preferences: delimiters and the default name do not collide", () =>
		{
			preferences.Set("b:c", "outer", "a");
			preferences.Set("c", "inner", "a:b");
			preferences.Set("name", "default");
			preferences.Set("name", "named", "_default");

			AssertEqual("outer", preferences.Get("b:c", "", "a"));
			AssertEqual("default", preferences.Get("name", ""));
			preferences.Clear("a");
			AssertEqual("inner", preferences.Get("c", "", "a:b"));
			preferences.Clear("_default");
			AssertEqual("default", preferences.Get("name", ""));
			return Task.CompletedTask;
		});
		await RunAsync(results, "SecureStorage: operations throw PlatformNotSupportedException", async () =>
		{
			await AssertThrows<PlatformNotSupportedException>(() => secureStorage.GetAsync("test-secret"));
			await AssertThrows<PlatformNotSupportedException>(() => secureStorage.SetAsync("test-secret", "x"));
			await AssertThrows<PlatformNotSupportedException>(() => Task.FromResult(secureStorage.Remove("test-secret")));
			await AssertThrows<PlatformNotSupportedException>(() => { secureStorage.RemoveAll(); return Task.CompletedTask; });
		});
		await RunAsync(results, "Clipboard: roundtrip", async () =>
		{
			await clipboard.SetTextAsync("clipboard-test-value");
			AssertEqual("clipboard-test-value", await clipboard.GetTextAsync());
			AssertTrue(clipboard.HasText, "HasText should be true after set");
		});
		await RunAsync(results, "Connectivity: reports internet access", () =>
		{
			AssertEqual(NetworkAccess.Internet, connectivity.NetworkAccess);
			AssertTrue(connectivity.ConnectionProfiles.Any(), "at least one connection profile");
			return Task.CompletedTask;
		});
		await RunAsync(results, "DeviceInfo: platform is Browser", () =>
		{
			AssertEqual("Browser", deviceInfo.Platform.ToString());
			AssertTrue(deviceInfo.Model.Length > 0, "model (browser name) non-empty");
			AssertTrue(deviceInfo.Idiom == DeviceIdiom.Desktop || deviceInfo.Idiom == DeviceIdiom.Phone, "idiom resolved");
			return Task.CompletedTask;
		});
		await RunAsync(results, "DeviceDisplay: main display info populated", () =>
		{
			var display = deviceDisplay.MainDisplayInfo;
			AssertTrue(display.Width > 0, "width > 0");
			AssertTrue(display.Height > 0, "height > 0");
			AssertTrue(display.Density > 0, "density > 0");
			return Task.CompletedTask;
		});
		await RunAsync(results, "AppInfo: populated from document", () =>
		{
			AssertTrue(appInfo.PackageName.Length > 0, "package name (hostname) non-empty");
			AssertTrue(appInfo.Name.Length > 0, "name non-empty");
			AssertTrue(appInfo.RequestedTheme is AppTheme.Light or AppTheme.Dark, "theme resolved");
			return Task.CompletedTask;
		});
		await RunAsync(results, "Geolocation: returns mocked position", async () =>
		{
			// The Playwright harness sets the context geolocation to (35.6895, 139.6917).
			var location = await geolocation.GetLocationAsync(
				new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(10)));
			AssertTrue(location is not null, "location returned");
			AssertTrue(Math.Abs(location!.Latitude - 35.6895) < 0.001, $"latitude was {location.Latitude}");
			AssertTrue(Math.Abs(location.Longitude - 139.6917) < 0.001, $"longitude was {location.Longitude}");
		});
		await RunAsync(results, "Battery: properties readable", () =>
		{
			AssertTrue(battery.ChargeLevel is >= 0 and <= 1, $"charge level was {battery.ChargeLevel}");
			_ = battery.State;
			_ = battery.PowerSource;
			AssertEqual(EnergySaverStatus.Unknown, battery.EnergySaverStatus);
			return Task.CompletedTask;
		});
		await RunAsync(results, "FileSystem: app data directory is writable", async () =>
		{
			var path = Path.Combine(fileSystem.AppDataDirectory, "test.txt");
			await File.WriteAllTextAsync(path, "file contents");
			AssertEqual("file contents", await File.ReadAllTextAsync(path));
			File.Delete(path);
		});
		await RunAsync(results, "FileSystem: app package file fetch", async () =>
		{
			using var stream = await fileSystem.OpenAppPackageFileAsync("test-asset.txt");
			using var reader = new StreamReader(stream);
			AssertEqual("package-file-marker", (await reader.ReadToEndAsync()).Trim());
			AssertTrue(await fileSystem.AppPackageFileExistsAsync("test-asset.txt"), "existing file reported");
			AssertTrue(!await fileSystem.AppPackageFileExistsAsync("no-such-file.bin"), "missing file reported");
		});
		await RunAsync(results, "VersionTracking: tracks first launch", () =>
		{
			versionTracking.Track();
			AssertTrue(versionTracking.IsFirstLaunchEver, "fresh browser context is a first launch");
			AssertTrue(versionTracking.CurrentVersion.Length > 0, "current version non-empty");
			AssertTrue(versionTracking.VersionHistory.Count == 1, "history has one entry");
			return Task.CompletedTask;
		});
		await RunAsync(results, "SemanticScreenReader: announce creates aria-live region", () =>
		{
			screenReader.Announce("test announcement");
			return Task.CompletedTask;
		});
		await RunAsync(results, "Vibration: IsSupported readable", () =>
		{
			_ = vibration.IsSupported;
			return Task.CompletedTask;
		});
		await RunAsync(results, "TextToSpeech: locales enumerable", async () =>
		{
			var locales = await textToSpeech.GetLocalesAsync();
			AssertTrue(locales is not null, "locales list returned");
		});
		await RunAsync(results, "Accelerometer: supported flag and stop are safe", () =>
		{
			_ = accelerometer.IsSupported;
			accelerometer.Stop();
			AssertTrue(!accelerometer.IsMonitoring, "not monitoring after stop");
			return Task.CompletedTask;
		});
		await RunAsync(results, "Launcher: CanOpen scheme checks", async () =>
		{
			AssertTrue(await launcher.CanOpenAsync(new Uri("https://example.com")), "https supported");
			AssertTrue(await launcher.CanOpenAsync(new Uri("mailto:user@example.com")), "mailto supported");
			AssertTrue(!await launcher.CanOpenAsync(new Uri("myapp://something")), "unknown scheme unsupported");
		});
		await RunAsync(results, "Stubs: unsupported APIs throw FeatureNotSupportedException", async () =>
		{
			try
			{
				await contacts.PickContactAsync();
				throw new InvalidOperationException("expected FeatureNotSupportedException");
			}
			catch (FeatureNotSupportedException)
			{
			}
		});
		return results;
	}

	static async Task RunAsync(List<TestResult> results, string name, Func<Task> test)
	{
		try
		{
			await test();
			results.Add(new TestResult(name, true, null));
		}
		catch (Exception ex)
		{
			results.Add(new TestResult(name, false, $"{ex.GetType().Name}: {ex.Message}"));
		}
	}

	static async Task AssertThrows<TException>(Func<Task> action) where TException : Exception
	{
		try
		{
			await action();
		}
		catch (TException)
		{
			return;
		}
		throw new InvalidOperationException($"Assertion failed: expected {typeof(TException).Name}");
	}

	static void AssertTrue(bool condition, string message)
	{
		if (!condition)
			throw new InvalidOperationException($"Assertion failed: {message}");
	}

	static void AssertEqual<T>(T? expected, T? actual)
	{
		if (!EqualityComparer<T>.Default.Equals(expected!, actual!))
			throw new InvalidOperationException($"Assertion failed: expected '{expected}', got '{actual}'");
	}
}
