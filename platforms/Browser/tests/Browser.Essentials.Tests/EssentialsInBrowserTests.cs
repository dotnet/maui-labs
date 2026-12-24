using System.Text.Json;
using Microsoft.Playwright;

namespace Browser.Essentials.Tests;

/// <summary>
/// Asserts the results of the in-browser Essentials test suite
/// (see Browser.Essentials.TestApp/EssentialsTestSuite.cs), which runs inside the
/// WebAssembly runtime against real browser APIs in headless Chromium.
/// </summary>
public class EssentialsInBrowserTests : IClassFixture<TestAppFixture>
{
	readonly TestAppFixture fixture;

	public EssentialsInBrowserTests(TestAppFixture fixture) => this.fixture = fixture;

	[BrowserTestsFact]
	public void SuiteRanExpectedNumberOfTests()
	{
		Assert.True(fixture.Results.Count >= 20,
			$"Expected at least 20 in-browser tests, got {fixture.Results.Count}.");
	}

	[BrowserTestsFact]
	public void AllInBrowserTestsPass()
	{
		var failures = fixture.Results.Where(r => !r.Passed).ToList();
		Assert.True(failures.Count == 0,
			"In-browser test failures:\n" + string.Join("\n", failures.Select(f => $"  {f.Name}: {f.Error}")));
	}

	[BrowserTestsFact]
	public async Task AnnounceCreatedAriaLiveRegion()
	{
		// The suite calls ISemanticScreenReader.Announce, which lazily creates the region.
		var region = await fixture.Page.QuerySelectorAsync("[aria-live='polite']");
		Assert.NotNull(region);
	}

	[BrowserTestsFact]
	public async Task WebLaunchReportsSuccessAndIsolatesTheOpener()
	{
		foreach (var button in new[] { "#open-browser", "#open-launcher" })
		{
			var page = await fixture.Page.Context.NewPageAsync();
			IPage? popup = null;
			try
			{
				await page.GotoAsync(fixture.Page.Url);
				popup = await page.RunAndWaitForPopupAsync(() => page.Locator(button).ClickAsync());
				await popup.WaitForURLAsync("**/test-asset.txt");
				await Assertions.Expect(page.Locator("#open-result")).ToHaveTextAsync("opened");
				Assert.True(await popup.EvaluateAsync<bool>("window.opener === null"));
			}
			finally
			{
				if (popup is not null)
					await popup.CloseAsync();
				await page.CloseAsync();
			}
		}
	}

	[BrowserTestsFact]
	public async Task WebLaunchReportsFailureWhenPopupIsBlocked()
	{
		var page = await fixture.Page.Context.NewPageAsync();
		try
		{
			await page.AddInitScriptAsync("window.open = () => null;");
			await page.GotoAsync(fixture.Page.Url);
			await page.Locator("#open-browser").ClickAsync();
			await Assertions.Expect(page.Locator("#open-result")).ToHaveTextAsync("not opened");
		}
		finally
		{
			await page.CloseAsync();
		}
	}

	[BrowserTestsFact]
	public async Task FileLaunchDownloadsHtmlWithoutOpeningATab()
	{
		var page = await fixture.Page.Context.NewPageAsync();
		try
		{
			await page.GotoAsync(fixture.Page.Url);
			var pageCount = page.Context.Pages.Count;
			var download = await page.RunAndWaitForDownloadAsync(() => page.Locator("#open-file").ClickAsync());
			Assert.Equal("launch-test.html", download.SuggestedFilename);
			Assert.Equal("<p>launcher test</p>", await File.ReadAllTextAsync(await download.PathAsync()));
			Assert.Equal(pageCount, page.Context.Pages.Count);
			await Assertions.Expect(page.Locator("#open-result")).ToHaveTextAsync("opened");
		}
		finally
		{
			await page.CloseAsync();
		}
	}

	[BrowserTestsFact]
	public async Task FilePickerSettlesWhenReadingOrOpeningFails()
	{
		var page = await fixture.Page.Context.NewPageAsync();
		try
		{
			await page.AddInitScriptAsync("File.prototype.arrayBuffer = () => Promise.reject(new Error('File read failed'));");
			await page.GotoAsync(fixture.Page.Url);
			var chooser = await page.RunAndWaitForFileChooserAsync(() => page.Locator("#pick-file").ClickAsync());
			await chooser.SetFilesAsync(new FilePayload { Name = "test.txt", MimeType = "text/plain", Buffer = [65] });
			await Assertions.Expect(page.Locator("#open-result")).ToContainTextAsync("File read failed");
			await Assertions.Expect(page.Locator("input[type=file]")).ToHaveCountAsync(0);

			await page.EvaluateAsync("() => { HTMLInputElement.prototype.showPicker = () => { throw new DOMException('Picker blocked', 'NotAllowedError'); }; }");
			await page.Locator("#pick-file").ClickAsync();
			await Assertions.Expect(page.Locator("#open-result")).ToContainTextAsync("Picker blocked");
			await Assertions.Expect(page.Locator("input[type=file]")).ToHaveCountAsync(0);
		}
		finally
		{
			await page.CloseAsync();
		}
	}

	[BrowserTestsFact]
	public async Task FilePickerKeepsBothFilesWithTheSameName()
	{
		var page = await fixture.Page.Context.NewPageAsync();
		try
		{
			await page.GotoAsync(fixture.Page.Url);
			var chooser = await page.RunAndWaitForFileChooserAsync(() => page.Locator("#pick-files").ClickAsync());
			await chooser.SetFilesAsync([
				new FilePayload { Name = "test.txt", MimeType = "text/plain", Buffer = [65] },
				new FilePayload { Name = "test.txt", MimeType = "text/plain", Buffer = [66] },
			]);
			await Assertions.Expect(page.Locator("#open-result")).ToHaveTextAsync("test.txt:A,test.txt:B");
		}
		finally
		{
			await page.CloseAsync();
		}
	}

	[BrowserTestsFact]
	public Task BatteryEventsStartWithoutReadingAProperty() => RunLifecycleRegressionAsync("battery", """
		const manager = Object.assign(new EventTarget(), { level: 1, charging: false });
		navigator.getBattery = async () => {
			setTimeout(() => {
				manager.level = 0.5;
				manager.dispatchEvent(new Event('levelchange'));
			}, 0);
			return manager;
		};
		""");

	[BrowserTestsFact]
	public Task LocationCancellationAndWatchFailureStopTheManagedOperation() => RunLifecycleRegressionAsync("location", """
		let onPosition, onWatchPosition, onError, cleared;
		navigator.geolocation.getCurrentPosition = success => { onPosition = success; };
		navigator.geolocation.watchPosition = (success, error) => { onWatchPosition = success; onError = error; return 42; };
		navigator.geolocation.clearWatch = id => { cleared = id; };
		const position = () => ({ coords: { latitude: 40, longitude: 50, accuracy: 10 }, timestamp: Date.now() });
		globalThis.regression = {
			async completeLocation() {
				onPosition(position());
				await new Promise(resolve => setTimeout(resolve, 0));
			},
			denyWatch: () => onError({ code: 1 }),
			unavailableWatch: () => onError({ code: 2, message: 'Temporary permission service failure' }),
			completeWatch: () => onWatchPosition(position()),
			removeGeolocation() { Object.defineProperty(navigator, 'geolocation', { value: undefined }); },
			clearedWatch: () => cleared,
		};
		""");

	[BrowserTestsFact]
	public Task DisplayReportsPhysicalPixelsAndReconcilesPendingWakeLocks() => RunLifecycleRegressionAsync("display", """
		Object.defineProperty(window, 'devicePixelRatio', { value: 2 });
		Object.defineProperties(screen, {
			width: { value: 800 }, height: { value: 600 },
			orientation: { value: { type: 'landscape-primary', angle: 90 } },
		});
		let requests = 0, releases = 0, visible = true, resolveFirstLock;
		const sentinel = () => ({
			released: false,
			async release() { this.released = true; releases++; },
		});
		Object.defineProperty(navigator, 'wakeLock', { value: {
			request() {
				return ++requests === 1
					? new Promise(resolve => { resolveFirstLock = resolve; })
					: Promise.resolve(sentinel());
			},
		} });
		Object.defineProperty(document, 'visibilityState', { get: () => visible ? 'visible' : 'hidden' });
		globalThis.regression = {
			requests: () => requests,
			releases: () => releases,
			resolveLock: () => resolveFirstLock(sentinel()),
			setVisible(value) { visible = value; document.dispatchEvent(new Event('visibilitychange')); },
		};
		""");

	[BrowserTestsFact]
	public Task MotionPermissionCannotRestartAStoppedSensor() => RunLifecycleRegressionAsync("motion", """
		let grant, reject;
		window.DeviceMotionEvent.requestPermission = () => new Promise((resolve, fail) => {
			grant = resolve;
			reject = fail;
		});
		const nextTurn = () => new Promise(resolve => setTimeout(resolve, 0));
		globalThis.regression = {
			async completeMotion() { grant('granted'); await nextTurn(); },
			async rejectMotion() { reject(new DOMException('Denied', 'NotAllowedError')); await nextTurn(); },
			readMotion() {
				const evt = new Event('devicemotion');
				Object.defineProperty(evt, 'accelerationIncludingGravity', { value: { x: 1, y: 2, z: 3 } });
				window.dispatchEvent(evt);
			},
		};
		""");

	[BrowserTestsFact]
	public Task SpeechCancellationDoesNotInterruptAnUnrelatedRequest() => RunLifecycleRegressionAsync("speech", """
		const submitted = [];
		let utterance, cancelCount = 0;
		Object.defineProperty(window, 'speechSynthesis', { value: {
			getVoices: () => [],
			speak(value) { utterance = value; submitted.push(value.text); },
			cancel() { cancelCount++; utterance = null; },
		} });
		globalThis.regression = {
			submitted: () => submitted.join(','),
			cancelCount: () => cancelCount,
			end: () => utterance.onend(),
			interrupt: () => utterance.onerror({ error: 'interrupted' }),
		};
		""");

	async Task RunLifecycleRegressionAsync(string scenario, string setup)
	{
		var page = await fixture.Page.Context.NewPageAsync();
		try
		{
			await page.AddInitScriptAsync(setup);
			await page.GotoAsync($"{fixture.Page.Url}#regression-{scenario}");
			var json = await page.Locator("#test-results[data-done='true']").TextContentAsync(new() { Timeout = 20_000 });
			var result = Assert.Single(JsonSerializer.Deserialize<List<InBrowserTestResult>>(json!)!);
			Assert.Equal(scenario, result.Name);
			Assert.True(result.Passed, result.Error);
		}
		finally
		{
			await page.CloseAsync();
		}
	}
}
