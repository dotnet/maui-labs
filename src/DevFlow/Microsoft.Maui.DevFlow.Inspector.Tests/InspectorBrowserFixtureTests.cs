using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Cli.DevFlow.Inspector;
using Microsoft.Playwright;
using Xunit.Abstractions;
using static Microsoft.Playwright.Assertions;

namespace Microsoft.Maui.DevFlow.Inspector.Tests;

[Trait("Category", "BrowserFixture")]
public sealed class InspectorBrowserFixtureTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const int ClosedFlyoutX = -320;
    private const int OpenFlyoutX = 20;
    private static readonly byte[] FixtureScreenshotPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAZAAAAEsCAIAAABi1XKVAAABdElEQVR42u3BMQEAAADCoPVPbQwfoAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAD+Bn+3AAHo8fTrAAAAAElFTkSuQmCC");

    private WebApplication? _agent;
    private InspectorServer? _inspector;
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private IPage? _page;
    private readonly ConcurrentQueue<(string Name, string Value)> _writes = new();
    private readonly ConcurrentQueue<string> _pointerEvents = new();
    private readonly ConcurrentQueue<string> _agentControlEvents = new();
    private readonly ConcurrentQueue<(string? CoordinateSpace, string? CorrelationCoordinateSpace)> _pointerStarts = new();
    private readonly ConcurrentQueue<int> _pointerMoveBytes = new();
    private readonly ConcurrentQueue<string> _pageErrors = new();
    private readonly ConcurrentDictionary<IRequest, DateTime> _pendingRequests = new();
    // Guards _pendingRequests updates together with _lastRequestSettledUtc so the drain sees both atomically.
    private readonly object _requestActivityLock = new();
    private DateTime _lastRequestSettledUtc = DateTime.MinValue;
    private readonly ConcurrentDictionary<WebSocket, byte> _eventSockets = new();
    private readonly SemaphoreSlim _eventSendGate = new(1, 1);
    private string _text = "Original text";
    private int _flyoutX = ClosedFlyoutX;
    private int _treeRequests;
    private volatile bool _rejectWrites;
    private int _returnInvalidScreenshot;
    private volatile bool _pointerStreamEnabled;
    private volatile TaskCompletionSource? _pointerMoveGate;
    private volatile TaskCompletionSource? _pointerMoveStarted;
    private int _pointerMovesInFlight;
    private int _maxPointerMovesInFlight;
    private int _pointerMaxRequestBytes = 16 * 1024;
    private volatile bool _emitActionEvents;
    private volatile bool _supportsUiEvents;
    private volatile bool _versionedTreeEnabled;
    private volatile bool _viewportEntryEnabled;
    private readonly TaskCompletionSource _screenshotHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile TaskCompletionSource? _screenshotGate;
    private int _disposed;

    private IPage Page => _page!;
    private ILocator Row => Page.Locator(".df-prop-row[data-property-name='text']");
    private ILocator Editor => Row.Locator("textarea.df-field");
    private ILocator SourceButton => Row.Locator(".df-prop-source");
    private ILocator Overlay => Page.Locator(".devflow-element[data-id='fixture-label']");
    private ILocator ColorRow(string name) => Page.Locator($".df-prop-row[data-property-name='{name.ToLowerInvariant()}']");
    private static bool IsStateUrl(string url)
        => new Uri(url).AbsolutePath.EndsWith("/api/state", StringComparison.Ordinal);

    public async Task InitializeAsync()
    {
        try
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            builder.Logging.ClearProviders();
            _agent = builder.Build();
            _agent.UseWebSockets();
            _agent.MapGet("/api/v1/agent/status", () => Results.Json(new
            {
                agent = new { framework = "maui", version = "fixture" },
                device = new { platform = "Fixture", windowWidth = 400, windowHeight = 300, displayDensity = 1 },
                app = new { name = "Loopback fixture" },
                running = true,
            }));
            _agent.MapPost("/api/v1/agent/lease", async (HttpContext context) =>
            {
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                var action = body.RootElement.GetProperty("action").GetString() ?? "status";
                _agentControlEvents.Enqueue($"lease:{action}");
                return Results.Json(new
                {
                    ok = true,
                    allowed = true,
                    youHold = action != "release",
                    heldByOther = false,
                    authority = "fixture"
                });
            });
            _agent.MapGet("/api/v1/agent/capabilities", () =>
            {
                var capabilities = new Dictionary<string, object>
                {
                    ["ui.actions"] = new
                    {
                        version = 1,
                        supported = true,
                        features = new[]
                        {
                            "tap",
                            "fill",
                            "clear",
                            "focus",
                            "scroll",
                            "navigate",
                            "back",
                            "key",
                            "gesture",
                            "properties"
                        }
                    },
                    ["ui.screenshot"] = new
                    {
                        version = 3,
                        features = new[]
                        {
                            "element",
                            "fullscreen",
                            "resolution-hints"
                        }
                    }
                };
                if (_pointerStreamEnabled)
                {
                    capabilities["ui.pointerStream"] = new
                    {
                        version = 1,
                        supported = true,
                        maxSamplesPerMove = 64,
                        idleTimeoutMs = 5000
                    };
                }
                if (_supportsUiEvents)
                {
                    capabilities["ui.events"] = new
                    {
                        version = 1,
                        supported = true,
                        features = new[] { "stream", "subscribe", "action-lifecycle" }
                    };
                }
                return Results.Json(new
                {
                    agent = new { framework = "maui" },
                    capabilities
                });
            });
            _agent.MapPost("/api/v1/agent/recording", () => Results.Json(new { ok = true, recording = false, steps = 0 }));
            _agent.MapGet("/api/v1/ui/tree", () =>
            {
                Interlocked.Increment(ref _treeRequests);
                return _versionedTreeEnabled
                    ? Results.Json(new
                    {
                        revision = "fixture-tree",
                        diagnosticInputsRevision = "3:0:0",
                        elements = new[] { Root() }
                    })
                    : Results.Json(new[] { Root() });
            });
            _agent.MapGet("/api/v1/ui/elements/{id}", () => Results.Json(Label()));
            _agent.MapGet("/api/v1/ui/elements/{id}/properties", () => Results.Json(new
            {
                properties = new object[]
                {
                    new { name = "Text", kind = "text", value = Volatile.Read(ref _text), writable = true },
                    new { name = "Opacity", kind = "number", value = 1, writable = true, min = 0, max = 1, step = 0.05 },
                    // The Agent reads colors as #RRGGBB, or #RRGGBBAA when alpha is not FF.
                    new { name = "BackgroundColor", kind = "color", value = "#00000000", writable = true },
                    new { name = "TextColor", kind = "color", value = "#FFFF00", writable = true },
                    new { name = "BorderColor", kind = "color", value = "#00FF0080", writable = true },
                },
            }));
            _agent.MapPut("/api/v1/ui/elements/{id}/properties/{name}", async (HttpContext context, string name) =>
            {
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                var value = body.RootElement.GetProperty("value").GetString()!;
                _writes.Enqueue((name, value));
                if (_rejectWrites)
                    return Results.Json(new { success = false }, statusCode: 400);
                if (name == "Text") Volatile.Write(ref _text, value);
                return Results.Json(new { success = true });
            });
            _agent.MapPost("/api/v1/ui/actions/tap", async (HttpContext context) =>
            {
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                var actionData = CreateActionData(context, body.RootElement, "tap");
                if (_emitActionEvents)
                    await PublishUiEventAsync("ui-action-started", actionData);
                Volatile.Write(ref _text, "Tapped");
                if (_emitActionEvents)
                {
                    await PublishUiEventAsync("ui-action-completed", new Dictionary<string, object?>(actionData)
                    {
                        ["success"] = true,
                        ["outcome"] = "completed",
                        ["elapsedMs"] = 1,
                    });
                }
                return Results.Json(new { success = true });
            });
            _agent.MapPost("/api/v1/ui/actions/gesture", () =>
            {
                _pointerEvents.Enqueue("gesture");
                return Results.Json(new { success = true, type = "swipe", handledBy = "native" });
            });
            _agent.MapPost("/api/v1/ui/actions/pointer-sessions", async (HttpContext context) =>
            {
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                var root = body.RootElement;
                var sessionId = root.GetProperty("sessionId").GetString();
                var correlationCoordinateSpace =
                    root.TryGetProperty("correlation", out var correlation) &&
                    correlation.TryGetProperty("coordinateSpace", out var correlationSpace)
                        ? correlationSpace.GetString()
                        : null;
                _pointerStarts.Enqueue((
                    root.GetProperty("coordinateSpace").GetString(),
                    correlationCoordinateSpace));
                _pointerEvents.Enqueue($"start:{sessionId}");
                return Results.Json(new
                {
                    success = true,
                    sessionId,
                    state = "active",
                    lastSequence = 0,
                    idleTimeoutMs = 5000,
                    maxDurationMs = 60000,
                    maxSamplesPerMove = 64,
                    maxRequestBytes = Volatile.Read(ref _pointerMaxRequestBytes)
                });
            });
            _agent.MapPost("/api/v1/ui/actions/pointer-sessions/{id}/move", async (HttpContext context, string id) =>
            {
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                var sequence = body.RootElement.GetProperty("sequence").GetInt32();
                var sampleCount = body.RootElement.GetProperty("samples").GetArrayLength();
                _pointerMoveBytes.Enqueue(Encoding.UTF8.GetByteCount(body.RootElement.GetRawText()));
                var inFlight = Interlocked.Increment(ref _pointerMovesInFlight);
                UpdateMax(ref _maxPointerMovesInFlight, inFlight);
                _pointerEvents.Enqueue($"move:{sequence}:{sampleCount}");
                _pointerMoveStarted?.TrySetResult();
                try
                {
                    if (_pointerMoveGate is { } gate)
                        await gate.Task.WaitAsync(context.RequestAborted);
                }
                finally
                {
                    Interlocked.Decrement(ref _pointerMovesInFlight);
                }
                return Results.Json(new { success = true, sessionId = id, state = "active", lastSequence = sequence });
            });
            _agent.MapPost("/api/v1/ui/actions/pointer-sessions/{id}/end", async (HttpContext context, string id) =>
            {
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                var sequence = body.RootElement.GetProperty("sequence").GetInt32();
                _pointerEvents.Enqueue($"end:{sequence}");
                return Results.Json(new { success = true, sessionId = id, state = "ended", lastSequence = sequence });
            });
            _agent.MapPost("/api/v1/ui/actions/pointer-sessions/{id}/cancel", async (HttpContext context, string id) =>
            {
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                var reason = body.RootElement.TryGetProperty("reason", out var value) ? value.GetString() : null;
                _pointerEvents.Enqueue($"cancel:{reason}");
                _agentControlEvents.Enqueue($"cancel:{reason}");
                return Results.Json(new { success = true, sessionId = id, state = "cancelled", lastSequence = 0 });
            });
            _agent.Map("/ws/v1/ui/events", HandleUiEventsAsync);
            _agent.MapGet("/api/v1/ui/screenshot", () => Results.File(
                Volatile.Read(ref _returnInvalidScreenshot) == 1
                    ? [1, 2, 3, 4]
                    : FixtureScreenshotPng,
                "image/png"))
                .AddEndpointFilter(async (context, next) =>
                {
                    // Park only post-tap captures so the page's periodic poll cannot trip the gate first.
                    if (Volatile.Read(ref _text) == "Tapped" && _screenshotGate is { } gate)
                    {
                        _screenshotHeld.TrySetResult();
                        await gate.Task.WaitAsync(context.HttpContext.RequestAborted);
                    }
                    return await next(context);
                });
            await _agent.StartAsync();
            var agentPort = new Uri(_agent.Urls.Single()).Port;

            // InspectorServer does not expose its bound endpoint when passed port 0.
            // Retry only the small reservation-to-bind race, never use a shared fixed port.
            for (var attempt = 0; ; attempt++)
            {
                using var reservation = new TcpListener(IPAddress.Loopback, 0);
                reservation.Start();
                var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
                reservation.Stop();
                _inspector = new InspectorServer(port, "localhost", agentPort);
                try
                {
                    _inspector.Start();
                    _playwright = await Microsoft.Playwright.Playwright.CreateAsync();
                    _browser = await _playwright.Chromium.LaunchAsync(new() { Headless = true });
                    _page = await _browser.NewPageAsync(new() { ViewportSize = new() { Width = 1440, Height = 900 } });
                    break;
                }
                catch (SocketException) when (attempt < 4)
                {
                    _inspector.Dispose();
                }
            }
            _page.PageError += (_, error) => _pageErrors.Enqueue(error);
            _page.Request += (_, request) =>
            {
                lock (_requestActivityLock)
                    _pendingRequests.TryAdd(request, DateTime.UtcNow);
            };
            _page.RequestFinished += (_, request) => SettleRequest(request);
            _page.RequestFailed += (_, request) => SettleRequest(request);
            // Observe socket readiness before app startup; track timers and pagehide for teardown.
            await Page.AddInitScriptAsync("""
                window.fixtureIntervals = [];
                window.fixtureTimeouts = [];
                window.fixturePagehide = [];
                const originalSetInterval = window.setInterval.bind(window);
                const originalSetTimeout = window.setTimeout.bind(window);
                const originalAddEventListener = window.addEventListener.bind(window);
                window.setInterval = (...args) => {
                  const id = originalSetInterval(...args);
                  window.fixtureIntervals.push(id);
                  return id;
                };
                window.setTimeout = (...args) => {
                  const id = originalSetTimeout(...args);
                  window.fixtureTimeouts.push(id);
                  return id;
                };
                window.addEventListener = (type, handler, ...args) => {
                  if (type === 'pagehide') window.fixturePagehide.push(handler);
                  return originalAddEventListener(type, handler, ...args);
                };
                const NativeWebSocket = window.WebSocket;
                window.WebSocket = new Proxy(NativeWebSocket, {
                  construct(target, argumentsList) {
                    const socket = Reflect.construct(target, argumentsList);
                    if (new URL(socket.url).pathname.endsWith('/ws/events')) {
                      window.fixtureUiEventSocket = socket;
                      // Observe after devflow's onopen so readiness includes its clear handler.
                      queueMicrotask(() => {
                        socket.addEventListener('open', () => {
                          socket.fixtureOpenHandled = true;
                        }, { once: true });
                      });
                    }
                    return socket;
                  },
                });
                """);
            await Page.GotoAsync($"http://localhost:{_inspector.Port}/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Page.WaitForFunctionAsync("""
                () => {
                  const image = document.querySelector('#screenshot');
                  return image?.complete && image.naturalWidth === 400 && image.naturalHeight === 300;
                }
                """);
            output.WriteLine($"Headless Chromium {_browser!.Version}; Inspector HTTP localhost:{_inspector.Port}; loopback agent port {agentPort}; decoded PNG 400x300.");
            await Page.Locator(".df-tree-node[data-tree-id='fixture-label']").ClickAsync();
            await Expect(Editor).ToHaveValueAsync("Original text");
            await Expect(Editor).ToBeEnabledAsync();
        }
        catch (Exception error)
        {
            var details = $"Browser errors: {string.Join("; ", _pageErrors)}. Pending HTTP: {string.Join(", ", _pendingRequests.Keys.Select(request => request.Url))}";
            try { await DisposeAsync(); }
            catch (Exception cleanupError) { details += $". Teardown: {cleanupError.Message}"; }
            throw new InvalidOperationException(details, error);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task RuntimeEdit_RefreshesRealStateWithoutLosingSelectionOrSourceDirtyState()
    {
        var initialTreeRequests = Volatile.Read(ref _treeRequests);
        await Editor.FillAsync("Updated through HTTP");
        await Editor.PressAsync("Tab");
        await Expect(SourceButton).ToHaveAttributeAsync("data-state", "dirty");
        await Expect(Overlay).ToHaveAttributeAsync("data-text", "Updated through HTTP", new() { Timeout = 10_000 });
        await Expect(Overlay).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bdf-selected\b"));
        await Expect(Page.Locator(".df-tree-node[data-tree-id='fixture-label']"))
            .ToHaveAttributeAsync("aria-selected", "true");
        await Expect(Editor).ToHaveValueAsync("Updated through HTTP");
        await Expect(SourceButton).ToBeEnabledAsync();
        Assert.True(Volatile.Read(ref _treeRequests) > initialTreeRequests);
        Assert.Equal(("Text", "Updated through HTTP"), Assert.Single(_writes));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_ForcedRefreshSupersedesStalledStateFetchAndIgnoresLateResponse()
    {
        var hint = Page.Locator("#df-preview-pending");
        var button = Page.Locator(".devflow-element[data-id='fixture-button']");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _screenshotGate = gate;
        await Expect(hint).ToBeHiddenAsync();

        // A Playwright route cannot expose a late response after the browser aborts it.
        await Page.EvaluateAsync("""
            () => {
              const realFetch = window.fetch.bind(window);
              let heldState = false;
              window.fixtureRestoreFetch = () => { window.fetch = realFetch; };
              window.fetch = (url, options = {}) => {
                if (!heldState
                    && typeof url === 'string'
                    && new URL(url, location.href).pathname.endsWith('/api/state')) {
                  heldState = true;
                  options.signal?.addEventListener('abort', () => {
                    document.body.dataset.fixtureHeldStateAborted = 'true';
                  }, { once: true });
                  const forwarded = { ...options };
                  delete forwarded.signal;
                  return realFetch(url, forwarded).then(async response => {
                    const body = await response.text();
                    const responseInit = {
                      status: response.status,
                      statusText: response.statusText,
                      headers: response.headers,
                    };
                    document.body.dataset.fixtureHeldStateStarted = 'true';
                    return new Promise(resolve => {
                      window.fixtureReleaseHeldState = () => {
                        const staleResponse = new Response(body, responseInit);
                        const readJson = staleResponse.json.bind(staleResponse);
                        staleResponse.json = async () => {
                          const value = await readJson();
                          document.body.dataset.fixtureHeldStateConsumed = 'true';
                          return value;
                        };
                        resolve(staleResponse);
                      };
                    });
                  });
                }
                return realFetch(url, options);
              };
            }
            """);
        try
        {
            await Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-held-state-started", "true");

            await button.ClickAsync();
            await _screenshotHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-held-state-aborted", "true");
            await Expect(hint).ToBeVisibleAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();

            gate.TrySetResult();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(hint).ToBeHiddenAsync();
            var currentScreenshot = await Page.EvaluateAsync<string>(
                "() => document.querySelector('#screenshot').src");

            await Page.EvaluateAsync("""
                async () => {
                  window.fixtureReleaseHeldState();
                  window.fixtureRestoreFetch();
                  await new Promise(resolve => setTimeout(resolve, 0));
                  await new Promise(resolve => setTimeout(resolve, 0));
                  document.body.dataset.fixtureHeldStateSettled = 'true';
                }
                """);
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-held-state-settled", "true");
            await Expect(Page.Locator("body")).Not
                .ToHaveAttributeAsync("data-fixture-held-state-consumed", "true");
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            Assert.Equal(currentScreenshot, await Page.EvaluateAsync<string>(
                "() => document.querySelector('#screenshot').src"));
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }

        finally
        {
            gate.TrySetResult();
            await Page.EvaluateAsync("""
                () => {
                  window.fixtureReleaseHeldState?.();
                  window.fixtureRestoreFetch?.();
                }
                """);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_ScheduledRefreshSharesStalledCapture_ButExplicitRefreshSupersedesIt()
    {
        var hint = Page.Locator("#df-preview-pending");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _screenshotGate = gate;
        var stateRequests = 0;
        Page.Request += (_, request) =>
        {
            if (IsStateUrl(request.Url))
                Interlocked.Increment(ref stateRequests);
        };
        await Page.EvaluateAsync("""
            () => {
              const originalDecode = HTMLImageElement.prototype.decode;
              const originalSetTimeout = window.setTimeout;
              let heldDecode = false;
              let releaseHeldDecode;
              const pendingDecode = new Promise(resolve => { releaseHeldDecode = resolve; });
              window.fixtureReleaseHeldDecode = () => {
                releaseHeldDecode();
                return new Promise(done => setTimeout(() => {
                  document.body.dataset.fixtureHeldDecodeReleased = 'true';
                  done();
                }, 0));
              };
              window.fixtureRestoreImageDecode = () => {
                HTMLImageElement.prototype.decode = originalDecode;
              };
              window.fixtureRestoreSetTimeout = () => {
                window.setTimeout = originalSetTimeout;
              };
              window.setTimeout = (handler, delay, ...args) => {
                if (delay === 3000) {
                  document.body.dataset.fixtureRetryScheduled = 'true';
                }
                return originalSetTimeout(handler, delay, ...args);
              };
              HTMLImageElement.prototype.decode = function () {
                if (!this.id && !heldDecode) {
                  heldDecode = true;
                  document.body.dataset.fixtureHeldDecodeStarted = 'true';
                  return pendingDecode;
                }
                return originalDecode.call(this);
              };
            }
            """);
        try
        {
            await Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-held-decode-started", "true");
            var requestsBeforeTap = Volatile.Read(ref stateRequests);
            var tapRefreshStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Page.Request += (_, request) =>
            {
                if (IsStateUrl(request.Url)
                    && Volatile.Read(ref stateRequests) > requestsBeforeTap)
                    tapRefreshStarted.TrySetResult();
            };

            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await _screenshotHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await tapRefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(requestsBeforeTap + 1, Volatile.Read(ref stateRequests));
            await Expect(Page.Locator("body")).Not
                .ToHaveAttributeAsync("data-fixture-retry-scheduled", "true");
            await Expect(hint).ToBeVisibleAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            await Expect(Page.Locator("#df-disconnected-overlay"))
                .Not.ToHaveAttributeAsync("aria-busy", "true");
            await Expect(Page.Locator("#df-preview-health-label")).ToHaveTextAsync("Live");

            var explicitRefreshStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Page.Request += (_, request) =>
            {
                if (IsStateUrl(request.Url))
                    explicitRefreshStarted.TrySetResult();
            };
            await Page.Locator("#df-retry-connection").DispatchEventAsync("click");
            await explicitRefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(requestsBeforeTap + 2, Volatile.Read(ref stateRequests));
            await Expect(Page.Locator("#df-preview-health-label")).ToHaveTextAsync("Retrying");
            await Expect(hint).ToBeVisibleAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");

            gate.TrySetResult();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(hint).ToBeHiddenAsync();
            var currentScreenshot = await Page.EvaluateAsync<string>(
                "() => document.querySelector('#screenshot').src");

            await Page.EvaluateAsync("() => window.fixtureReleaseHeldDecode()");
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-held-decode-released", "true");
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            Assert.Equal(currentScreenshot, await Page.EvaluateAsync<string>(
                "() => document.querySelector('#screenshot').src"));
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            gate.TrySetResult();
            await Page.EvaluateAsync("""
                () => {
                  window.fixtureReleaseHeldDecode?.();
                  window.fixtureRestoreImageDecode?.();
                  window.fixtureRestoreSetTimeout?.();
                }
                """);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_PropertyEditDuringImageDecodeRequiresFreshFrame()
    {
        await Page.Clock.InstallAsync();
        await Page.Clock.PauseAtAsync(DateTime.UtcNow.AddSeconds(1));
        var stateRequests = 0;
        var mutationRefreshStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Request += (_, request) =>
        {
            if (!IsStateUrl(request.Url))
                return;
            if (Interlocked.Increment(ref stateRequests) >= 2)
                mutationRefreshStarted.TrySetResult();
        };
        await Page.EvaluateAsync("""
            () => {
              const originalDecode = HTMLImageElement.prototype.decode;
              let heldDecode = false;
              window.fixtureRestoreMutationDecode = () => {
                HTMLImageElement.prototype.decode = originalDecode;
              };
              HTMLImageElement.prototype.decode = function () {
                if (!this.id && !heldDecode) {
                  heldDecode = true;
                  document.body.dataset.fixtureMutationDecodeStarted = 'true';
                  return new Promise(() => {});
                }
                return originalDecode.call(this);
              };
            }
            """);
        try
        {
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Page.Locator("#df-status")).ToContainTextAsync("Tap sent to");
            await Page.Clock.RunForAsync(50);
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-mutation-decode-started", "true");
            Assert.Equal(1, Volatile.Read(ref stateRequests));
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();

            await Editor.FillAsync("Edited after tap");
            await Editor.PressAsync("Tab");
            await Expect(SourceButton).ToHaveAttributeAsync("data-state", "dirty");
            await Page.Locator("#screenshot").DispatchEventAsync("error");
            await Page.Clock.RunForAsync(250);

            await mutationRefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(2, Volatile.Read(ref stateRequests));
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Edited after tap");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            await Page.EvaluateAsync("() => window.fixtureRestoreMutationDecode?.()");
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_AppEventDuringImageDecodeQueuesFollowUpFrame()
    {
        await Page.Clock.InstallAsync();
        await Page.Clock.PauseAtAsync(DateTime.UtcNow.AddSeconds(1));
        await Page.RouteAsync("**/api/eventSupport", route => route.FulfillAsync(new()
        {
            Status = 200,
            ContentType = "application/json",
            Body = """{"supported":true}"""
        }));
        await Page.EvaluateAsync("""
            () => {
              const originalWebSocket = window.WebSocket;
              class FixtureWebSocket {
                static OPEN = 1;
                static CLOSING = 2;
                static CLOSED = 3;
                constructor() {
                  this.readyState = 0;
                  window.fixtureEventsSocket = this;
                  queueMicrotask(() => {
                    this.readyState = FixtureWebSocket.OPEN;
                    document.body.dataset.fixtureEventsSocketOpen = 'true';
                    this.onopen?.();
                  });
                }
                close() {
                  this.readyState = FixtureWebSocket.CLOSED;
                  this.onclose?.();
                }
                emit(message) {
                  this.onmessage?.({ data: JSON.stringify(message) });
                }
              }
              window.fixtureRestoreWebSocket = () => {
                if (window.fixtureEventsSocket) {
                  window.fixtureEventsSocket.onclose = null;
                  window.fixtureEventsSocket.readyState = FixtureWebSocket.CLOSED;
                }
                window.WebSocket = originalWebSocket;
              };
              window.WebSocket = FixtureWebSocket;
            }
            """);
        try
        {
            await Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
            await Page.Clock.RunForAsync(50);
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-events-socket-open", "true");
            await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            var stateRequests = 0;
            var eventRefreshStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Page.Request += (_, request) =>
            {
                if (!IsStateUrl(request.Url))
                    return;
                if (Interlocked.Increment(ref stateRequests) >= 2)
                    eventRefreshStarted.TrySetResult();
            };

            await Page.EvaluateAsync("""
                () => {
                  const originalDecode = HTMLImageElement.prototype.decode;
                  let heldDecode = false;
                  let releaseHeldDecode;
                  let releaseFollowUpDecode;
                  const heldDecodePromise = new Promise(resolve => { releaseHeldDecode = resolve; });
                  const followUpDecodePromise = new Promise(resolve => { releaseFollowUpDecode = resolve; });
                  window.fixtureReleaseEventDecode = releaseHeldDecode;
                  window.fixtureReleaseEventFollowUpDecode = releaseFollowUpDecode;
                  window.fixtureRestoreEventDecode = () => {
                    HTMLImageElement.prototype.decode = originalDecode;
                  };
                  HTMLImageElement.prototype.decode = function () {
                    if (!this.id && !heldDecode) {
                      heldDecode = true;
                      document.body.dataset.fixtureEventDecodeStarted = 'true';
                      return heldDecodePromise;
                    }
                    if (!this.id && !document.body.dataset.fixtureEventFollowUpDecodeStarted) {
                      document.body.dataset.fixtureEventFollowUpDecodeStarted = 'true';
                      return followUpDecodePromise;
                    }
                    return originalDecode.call(this);
                  };
                }
                """);

            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Page.Locator("#df-status")).ToContainTextAsync("Tap sent to");
            await Page.Clock.RunForAsync(50);
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-event-decode-started", "true");
            Assert.Equal(1, Volatile.Read(ref stateRequests));

            Volatile.Write(ref _text, "Changed after tap event");
            await Page.EvaluateAsync(
                "() => window.fixtureEventsSocket.emit({ type: 'tree-changed' })");
            await Page.RouteAsync("**/api/tap", route => route.FulfillAsync(new()
            {
                Status = 400,
                ContentType = "application/json",
                Body = """{"ok":false,"reason":"Fixture rejected the later tap."}"""
            }));
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Page.Locator("#df-status"))
                .ToContainTextAsync("Fixture rejected the later tap.");
            await Page.Clock.RunForAsync(50);
            await Page.EvaluateAsync(
                "() => window.fixtureEventsSocket.emit({ type: 'tree-changed-again' })");
            await Page.Clock.RunForAsync(200);
            await Page.EvaluateAsync("() => window.fixtureReleaseEventDecode()");

            await eventRefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(2, Volatile.Read(ref stateRequests));
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-event-follow-up-decode-started", "true");
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();

            await Page.EvaluateAsync("() => window.fixtureReleaseEventFollowUpDecode()");
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Changed after tap event");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            await Page.EvaluateAsync("""
                () => {
                  window.fixtureRestoreEventDecode?.();
                  window.fixtureRestoreWebSocket?.();
                }
                """);
            await Page.UnrouteAsync("**/api/tap");
            await Page.UnrouteAsync("**/api/eventSupport");
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_RejectedScrollDuringImageDecodeDoesNotRestartCapture()
    {
        await Page.Clock.InstallAsync();
        await Page.Clock.PauseAtAsync(DateTime.UtcNow.AddSeconds(1));
        var stateRequests = 0;
        Page.Request += (_, request) =>
        {
            if (IsStateUrl(request.Url))
                Interlocked.Increment(ref stateRequests);
        };
        await Page.RouteAsync("**/api/scroll", route => route.FulfillAsync(new()
        {
            Status = 409,
            ContentType = "application/json",
            Body = """{"ok":false,"reason":"fixture rejection"}"""
        }));
        await Page.EvaluateAsync("""
            () => {
              const originalDecode = HTMLImageElement.prototype.decode;
              let releaseDecode;
              const pendingDecode = new Promise(resolve => { releaseDecode = resolve; });
              window.fixtureReleaseRejectedScrollDecode = releaseDecode;
              window.fixtureRestoreRejectedScrollDecode = () => {
                HTMLImageElement.prototype.decode = originalDecode;
              };
              HTMLImageElement.prototype.decode = function () {
                if (!this.id && !document.body.dataset.fixtureRejectedScrollDecodeStarted) {
                  document.body.dataset.fixtureRejectedScrollDecodeStarted = 'true';
                  return pendingDecode;
                }
                return originalDecode.call(this);
              };
            }
            """);
        try
        {
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Page.Locator("#df-status")).ToContainTextAsync("Tap sent to");
            await Page.Clock.RunForAsync(50);
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-rejected-scroll-decode-started", "true");
            Assert.Equal(1, Volatile.Read(ref stateRequests));

            await Page.EvaluateAsync("""
                () => document.querySelector('#app-viewport').dispatchEvent(
                  new WheelEvent('wheel', { deltaY: 120, clientX: 40, clientY: 120, bubbles: true, cancelable: true }))
                """);
            await Page.Clock.RunForAsync(500);
            Assert.Equal(1, Volatile.Read(ref stateRequests));
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();

            await Page.EvaluateAsync("() => window.fixtureReleaseRejectedScrollDecode()");
            await Page.Clock.RunForAsync(50);
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Equal(1, Volatile.Read(ref stateRequests));
            Assert.Empty(_pageErrors);
        }
        finally
        {
            await Page.EvaluateAsync("() => window.fixtureRestoreRejectedScrollDecode?.()");
            await Page.UnrouteAsync("**/api/scroll");
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_NewerAcceptedTapKeepsPendingFeedbackUntilItsFrameCommits()
    {
        var hint = Page.Locator("#df-preview-pending");
        var button = Page.Locator(".devflow-element[data-id='fixture-button']");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _screenshotGate = gate;
        var stateRequests = 0;
        Page.Request += (_, request) =>
        {
            if (IsStateUrl(request.Url))
                Interlocked.Increment(ref stateRequests);
        };
        var requestsBeforeTap = Volatile.Read(ref stateRequests);
        var firstRefreshStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Request += (_, request) =>
        {
            if (IsStateUrl(request.Url)
                && Volatile.Read(ref stateRequests) > requestsBeforeTap)
                firstRefreshStarted.TrySetResult();
        };

        try
        {
            await button.ClickAsync();
            await _screenshotHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await firstRefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(hint).ToBeVisibleAsync();
            Assert.Equal(requestsBeforeTap + 1, Volatile.Read(ref stateRequests));

            var secondRefreshStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Page.Request += (_, request) =>
            {
                if (IsStateUrl(request.Url))
                    secondRefreshStarted.TrySetResult();
            };
            await button.ClickAsync();
            await secondRefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(requestsBeforeTap + 2, Volatile.Read(ref stateRequests));
            await Expect(hint).ToBeVisibleAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");

            gate.TrySetResult();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(hint).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Preview_RecoversWhenBootstrapScreenshotBecomesAvailable()
    {
        Volatile.Write(ref _returnInvalidScreenshot, 1);
        await Task.Delay(250);

        await Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        // Request callbacks from the replaced document are not guaranteed after navigation.
        ForgetPendingRequests();
        await Expect(Page.Locator("#screenshot")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#df-retry-connection")).ToBeVisibleAsync();
        await Expect(Page.Locator("#df-preview-health-label")).ToHaveTextAsync("Capture unavailable");
        await Expect(Page.Locator("#df-connection-detail")).ToContainTextAsync("latest capture failed");

        Volatile.Write(ref _returnInvalidScreenshot, 0);
        await Page.Locator("#df-retry-connection").ClickAsync();
        await Page.WaitForFunctionAsync("""
            () => {
              const image = document.querySelector('#screenshot');
              return image?.complete && image.naturalWidth === 400 && image.naturalHeight === 300;
            }
            """);

        await Expect(Page.Locator("#df-disconnected-overlay")).ToHaveClassAsync(
            "df-connection-overlay df-hidden");
        await Expect(Page.Locator("#df-preview-health-label")).ToHaveTextAsync("Live");
        // The forced retry aborts the failed fetch; Playwright may not emit a terminal request
        // callback for that aborted fetch even though the replacement refresh completed.
        ForgetPendingRequests();
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_FrameMetadataCommitsAtomicallyWithDecodedScreenshot()
    {
        string? committedFrameId = null;
        await Page.RouteAsync("**/api/state*", async route =>
        {
            var response = await route.FetchAsync();
            var responseBody = await response.TextAsync();
            var state = JsonNode.Parse(responseBody)!.AsObject();
            var elements = state["elements"]?.GetValue<string>() ?? string.Empty;
            if (!elements.Contains("data-text=\"Tapped\"", StringComparison.Ordinal) ||
                committedFrameId is not null)
            {
                await route.FulfillAsync(new()
                {
                    Status = response.Status,
                    ContentType = response.Headers.GetValueOrDefault("content-type"),
                    Body = responseBody
                });
                return;
            }

            var frame = state["frame"]!.AsObject();
            committedFrameId = frame["frameId"]!.GetValue<string>();
            frame["logicalWidth"] = 200;
            frame["logicalHeight"] = 150;
            frame["rootOffsetX"] = 11;
            frame["rootOffsetY"] = 13;
            frame["captureScale"] = 2;
            state["viewportWidth"] = 200;
            state["viewportHeight"] = 150;
            state["rootOffsetX"] = 11;
            state["rootOffsetY"] = 13;
            state["elements"] = elements.Replace(
                "data-text=\"Tapped\"",
                "data-text=\"Frame B\"",
                StringComparison.Ordinal);
            await route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = state.ToJsonString()
            });
        });
        await Page.EvaluateAsync("""
            () => {
              window.fixtureOriginalImageDecode = HTMLImageElement.prototype.decode;
              window.fixtureDecodeStarted = false;
              window.fixtureReleaseDecode = null;
              HTMLImageElement.prototype.decode = function () {
                if (!this.id && !window.fixtureDecodeStarted) {
                  window.fixtureDecodeStarted = true;
                  document.body.dataset.fixtureDecodeStarted = 'true';
                  return new Promise(resolve => {
                    window.fixtureReleaseDecode = () => {
                      resolve();
                      return new Promise(done => setTimeout(() => {
                        document.body.dataset.fixtureDecodeReleased = 'true';
                        done();
                      }, 0));
                    };
                  });
                }
                return window.fixtureOriginalImageDecode.call(this);
              };
            }
            """);
        try
        {
            await Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-decode-started", "true");

            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Frame B", new() { Timeout = 10_000 });
            await Expect(Page.Locator("#app-viewport")).ToHaveAttributeAsync("data-width", "200");
            await Expect(Page.Locator("#app-viewport")).ToHaveAttributeAsync("data-height", "150");
            await Expect(Page.Locator("#app-viewport")).ToHaveAttributeAsync("data-root-offset-x", "11");
            await Expect(Page.Locator("#app-viewport")).ToHaveAttributeAsync("data-root-offset-y", "13");
            Assert.Equal(
                200,
                await Page.Locator("#screenshot")
                    .EvaluateAsync<double>("element => parseFloat(getComputedStyle(element).width)"));
            Assert.Equal(
                150,
                await Page.Locator("#screenshot")
                    .EvaluateAsync<double>("element => parseFloat(getComputedStyle(element).height)"));
            Assert.NotNull(committedFrameId);
            await Expect(Page.Locator("#screenshot"))
                .ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex($"frame={committedFrameId}$"));

            await Page.EvaluateAsync("() => window.fixtureReleaseDecode?.()");
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-decode-released", "true");
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Frame B");
            await Expect(Page.Locator("#app-viewport")).ToHaveAttributeAsync("data-width", "200");
            Assert.Empty(_pageErrors);
        }
        finally
        {
            await Page.EvaluateAsync("""
                () => {
                  window.fixtureReleaseDecode?.();
                  if (window.fixtureOriginalImageDecode) {
                    HTMLImageElement.prototype.decode = window.fixtureOriginalImageDecode;
                  }
                }
                """);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerTap_OnlyCurrentSuccessReplacesFrameRejection()
    {
        // Record each /api/pointer/end reply once the page has parsed it. devflow.js captures this
        // wrapper as its underlying fetch, and handles the parsed reply in the microtasks that follow,
        // so any later Playwright evaluation observes the page after that handler has run.
        await Page.AddInitScriptAsync("""
            window.fixturePointerEndReplies = [];
            const fixtureFetch = window.fetch.bind(window);
            window.fetch = async (...args) => {
              const response = await fixtureFetch(...args);
              if (new URL(response.url, location.href).pathname.endsWith('/api/pointer/end')) {
                const json = response.json.bind(response);
                response.json = async () => {
                  let ok = false;
                  try {
                    const result = await json();
                    ok = result?.ok === true;
                    return result;
                  } finally {
                    window.fixturePointerEndReplies.push(ok);
                  }
                };
              }
              return response;
            };
            """);
        await ReloadWithPointerStreamAsync();
        var endReplyHeld = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseEndReply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var endRequests = 0;
        // Hold only the first end reply and keep this route for the page's lifetime. Unrouting the
        // last route disables Chromium request interception; the release below immediately starts a
        // state -> screenshot refresh, and a request paused at that moment is never continued.
        await Page.RouteAsync("**/api/pointer/end", async route =>
        {
            if (Interlocked.Increment(ref endRequests) > 1)
            {
                await route.ContinueAsync();
                return;
            }
            var response = await route.FetchAsync();
            endReplyHeld.TrySetResult(response.Ok);
            await releaseEndReply.Task;
            await route.FulfillAsync(new() { Response = response });
        });

        var button = Page.Locator(".devflow-element[data-id='fixture-button']");
        var status = Page.Locator("#df-status");
        // State requests started after the visibility cancel completed; only their frames are current.
        var currentStateRequests = new ConcurrentDictionary<IRequest, byte>();
        var finishedCurrentStateRequests = new ConcurrentQueue<IRequest>();
        void TrackCurrentStateRequest(object? sender, IRequest request)
        {
            if (IsStateUrl(request.Url))
                currentStateRequests.TryAdd(request, 0);
        }
        void TrackFinishedStateRequest(object? sender, IRequest request)
        {
            if (currentStateRequests.ContainsKey(request))
                finishedCurrentStateRequests.Enqueue(request);
        }
        try
        {
            await button.ClickAsync();
            Assert.True(await endReplyHeld.Task.WaitAsync(TimeSpan.FromSeconds(10)));

            // Hiding the page sends a keepalive /api/pointer/cancel. The server invalidates its frame
            // cache when that cancel completes, which WaitForPointerIdleAsync cannot observe.
            var visibilityCancel = await Page.RunAndWaitForRequestFinishedAsync(
                () => Page.EvaluateAsync("""
                    () => {
                      Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' });
                      document.dispatchEvent(new Event('visibilitychange'));
                      delete document.visibilityState;
                    }
                    """),
                new()
                {
                    Predicate = request => new Uri(request.Url).AbsolutePath.EndsWith("/api/pointer/cancel", StringComparison.Ordinal),
                    Timeout = 10_000,
                });
            Assert.Contains("visibility-hidden", visibilityCancel.PostData);
            Assert.True((await visibilityCancel.ResponseAsync())?.Ok);
            // Playwright delivers page events in browser order, so any state request seen from here on
            // was sent after the cancel response arrived, i.e. after the server's invalidation.
            Page.Request += TrackCurrentStateRequest;
            Page.RequestFinished += TrackFinishedStateRequest;
            await WaitForPointerIdleAsync();

            await Page.RouteAsync("**/api/pointer/start", route => route.FulfillAsync(new()
            {
                Status = 409,
                ContentType = "application/json",
                Body = """{"ok":false,"error":"frame-superseded","retryable":true}"""
            }), new() { Times = 1 });
            await button.ClickAsync();
            await WaitForPointerIdleAsync();
            const string rejection = "Pointer interaction did not start — frame-superseded.";
            await Expect(status).ToHaveTextAsync(rejection);

            // Releasing the held success must not clear the rejection. Wait until the page has handled
            // that stale reply, then read the status once: a retrying assertion could pass early.
            releaseEndReply.TrySetResult();
            await Page.WaitForFunctionAsync(
                "() => window.fixturePointerEndReplies.length === 1",
                null,
                new() { Timeout = 10_000 });
            Assert.True(await Page.EvaluateAsync<bool>("() => window.fixturePointerEndReplies[0]"));
            Assert.Equal(rejection, await status.TextContentAsync());
            // Frames created before the cancel completed are superseded; tapping one gets a real 409.
            await WaitForFrameFromStateRequestsAsync(finishedCurrentStateRequests);
        }
        finally
        {
            Page.Request -= TrackCurrentStateRequest;
            Page.RequestFinished -= TrackFinishedStateRequest;
            releaseEndReply.TrySetResult();
        }

        var finalEnd = await Page.RunAndWaitForResponseAsync(
            () => button.ClickAsync(),
            response => new Uri(response.Url).AbsolutePath.EndsWith("/api/pointer/end", StringComparison.Ordinal),
            new() { Timeout = 10_000 });
        Assert.True(finalEnd.Ok);
        Assert.True((await finalEnd.JsonAsync())?.GetProperty("ok").GetBoolean());
        await WaitForPointerIdleAsync();
        await Page.WaitForFunctionAsync(
            "() => window.fixturePointerEndReplies.length === 2",
            null,
            new() { Timeout = 10_000 });
        Assert.True(await Page.EvaluateAsync<bool>("() => window.fixturePointerEndReplies[1]"));
        Assert.Equal("Pointer interaction sent to the app.", await status.TextContentAsync());
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerStream_CoalescesMovesSingleFlight_AndDrainsBeforeEnd()
    {
        await ReloadWithPointerStreamAsync();
        Volatile.Write(ref _pointerMaxRequestBytes, 1024);
        var moveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var moveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pointerMoveGate = moveGate;
        _pointerMoveStarted = moveStarted;
        var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
        Assert.NotNull(box);

        await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
        await Page.Mouse.DownAsync();
        await WaitForPointerEventAsync("start:");
        var start = Assert.Single(_pointerStarts);
        Assert.Equal("windowLogical", start.CoordinateSpace);
        Assert.Equal("windowLogical", start.CorrelationCoordinateSpace);
        await Page.WaitForTimeoutAsync(250);
        await Page.RunAndWaitForResponseAsync(
            () => Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))"),
            response => response.Url.EndsWith("/api/state", StringComparison.Ordinal));
        Assert.DoesNotContain(_pointerEvents, value => value.StartsWith("cancel:", StringComparison.Ordinal));
        for (var i = 1; i <= 80; i++)
            await Page.Mouse.MoveAsync(box.X + 5 + i, box.Y + 5 + (i % 7));
        await moveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await Page.Mouse.UpAsync();
        await Page.WaitForTimeoutAsync(250);
        Assert.DoesNotContain(_pointerEvents, value => value.StartsWith("end:", StringComparison.Ordinal));
        Assert.Equal(1, Volatile.Read(ref _maxPointerMovesInFlight));

        moveGate.TrySetResult();
        await WaitForPointerEventAsync("end:");
        await WaitForPointerIdleAsync();
        var events = _pointerEvents.ToArray();
        Assert.StartsWith("start:", events[0], StringComparison.Ordinal);
        Assert.StartsWith("end:", events[^1], StringComparison.Ordinal);
        Assert.All(
            events.Where(value => value.StartsWith("move:", StringComparison.Ordinal)),
            value => Assert.InRange(int.Parse(value.Split(':')[2]), 0, 64));
        Assert.All(_pointerMoveBytes, bytes => Assert.InRange(bytes, 1, 1024));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerCancel_SendsCancelWithoutEnd()
    {
        await ReloadWithPointerStreamAsync();
        var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
        Assert.NotNull(box);
        await Page.Locator("#app-viewport").EvaluateAsync(
            """
            element => element.addEventListener(
              'pointerdown',
              event => { window.fixtureActivePointerId = event.pointerId; },
              { capture: true, once: true })
            """);
        await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
        await Page.Mouse.DownAsync();
        await WaitForPointerEventAsync("start:");

        await Page.RunAndWaitForResponseAsync(
            () => Page.EvaluateAsync(
                "() => document.getElementById('app-viewport').dispatchEvent(new PointerEvent('pointercancel', { bubbles: true, pointerId: 1, isPrimary: true }))"),
            response => response.Url.EndsWith("/api/state", StringComparison.Ordinal));

        await WaitForPointerEventAsync("cancel:pointercancel");
        await WaitForPointerIdleAsync();
        await Page.Mouse.UpAsync();
        Assert.DoesNotContain(_pointerEvents, value => value.StartsWith("end:", StringComparison.Ordinal));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerPageHide_CancelsAndReleasesInOneKeepaliveRequest()
    {
        await ReloadWithPointerStreamAsync();
        var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
        Assert.NotNull(box);
        await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
        await Page.Mouse.DownAsync();
        await WaitForPointerEventAsync("start:");
        _agentControlEvents.Clear();

        await Page.RunAndWaitForResponseAsync(
            () => Page.EvaluateAsync(
                "() => window.dispatchEvent(new PageTransitionEvent('pagehide'))"),
            response => response.Url.EndsWith(
                "/api/pointer/cancel-and-release",
                StringComparison.Ordinal));

        await WaitForPointerEventAsync("cancel:pagehide");
        for (var attempt = 0;
            attempt < 100 && !_agentControlEvents.Contains("lease:release");
            attempt++)
            await Task.Delay(25);
        await WaitForPointerIdleAsync();
        await Page.Mouse.UpAsync();
        Assert.DoesNotContain(_pointerEvents, value => value.StartsWith("end:", StringComparison.Ordinal));
        Assert.Equal(
            ["cancel:pagehide", "lease:release"],
            _agentControlEvents
                .Where(value => value is "cancel:pagehide" or "lease:release")
                .ToArray());
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerStart_WaitsForScrollAndFreshFrame()
    {
        await ReloadWithPointerStreamAsync();
        var scrollStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScroll = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stateStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseState = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/api/scroll", async route =>
        {
            scrollStarted.TrySetResult();
            await releaseScroll.Task;
            await route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = """{"ok":true}"""
            });
        }, new() { Times = 1 });
        const string freshStateRoute = "**/api/state?*fresh=1*";
        await Page.RouteAsync(freshStateRoute, async route =>
        {
            stateStarted.TrySetResult();
            await releaseState.Task;
            await route.ContinueAsync();
        }, new() { Times = 1 });

        try
        {
            var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
            Assert.NotNull(box);
            await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
            await Page.Mouse.WheelAsync(0, 100);
            await Page.Mouse.DownAsync();
            await scrollStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.DoesNotContain(_pointerEvents, value => value.StartsWith("start:", StringComparison.Ordinal));

            releaseScroll.TrySetResult();
            await stateStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.DoesNotContain(_pointerEvents, value => value.StartsWith("start:", StringComparison.Ordinal));

            releaseState.TrySetResult();
            await WaitForPointerEventAsync("start:");
            await Page.Mouse.UpAsync();
            await WaitForPointerEventAsync("end:");
            await WaitForPointerIdleAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            releaseScroll.TrySetResult();
            releaseState.TrySetResult();
            await Page.UnrouteAsync("**/api/scroll");
            await Page.UnrouteAsync(freshStateRoute);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerCancel_DuringFreshFramePreventsLateStart()
    {
        await ReloadWithPointerStreamAsync();
        var scrollStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScroll = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stateStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseState = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/api/scroll", async route =>
        {
            scrollStarted.TrySetResult();
            await releaseScroll.Task;
            await route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = """{"ok":true}"""
            });
        }, new() { Times = 1 });
        const string freshStateRoute = "**/api/state?*fresh=1*";
        await Page.RouteAsync(freshStateRoute, async route =>
        {
            stateStarted.TrySetResult();
            await releaseState.Task;
            await route.ContinueAsync();
        }, new() { Times = 1 });

        try
        {
            var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
            Assert.NotNull(box);
            await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
            await Page.Mouse.WheelAsync(0, 100);
            await Page.Mouse.DownAsync();
            await scrollStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            releaseScroll.TrySetResult();
            await stateStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

            await Page.EvaluateAsync(
                "() => document.getElementById('app-viewport').dispatchEvent(new PointerEvent('pointercancel', { bubbles: true, pointerId: 1, isPrimary: true }))");
            await WaitForPointerEventAsync("cancel:pointercancel");
            releaseState.TrySetResult();
            await WaitForPointerIdleAsync();

            Assert.DoesNotContain(
                _pointerEvents,
                value => value.StartsWith("start:", StringComparison.Ordinal));
            Assert.Empty(_pageErrors);
        }
        finally
        {
            releaseScroll.TrySetResult();
            releaseState.TrySetResult();
            await Page.UnrouteAsync("**/api/scroll");
            await Page.UnrouteAsync(freshStateRoute);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerMoveFailure_DoesNotReplayCommittedPressAsTap()
    {
        await ReloadWithPointerStreamAsync();
        var taps = 0;
        await Page.RouteAsync("**/api/pointer/move", route => route.FulfillAsync(new()
        {
            Status = 500,
            ContentType = "application/json",
            Body = """{"ok":false,"reason":"fixture-move-failure","error":"move failed"}"""
        }), new() { Times = 1 });
        await Page.RouteAsync("**/api/tap", route =>
        {
            Interlocked.Increment(ref taps);
            return route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = """{"ok":true}"""
            });
        });

        try
        {
            var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
            Assert.NotNull(box);
            await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
            await Page.Mouse.DownAsync();
            await WaitForPointerEventAsync("start:");
            await Page.Mouse.MoveAsync(box.X + 7, box.Y + 5);
            await WaitForPointerEventAsync("cancel:move-failed");
            await Page.Mouse.UpAsync();
            await WaitForPointerIdleAsync();
            await Page.WaitForTimeoutAsync(250);

            Assert.Equal(0, Volatile.Read(ref taps));
            Assert.Empty(_pageErrors);
        }
        finally
        {
            await Page.UnrouteAsync("**/api/pointer/move");
            await Page.UnrouteAsync("**/api/tap");
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerDown_InsideInlineEditorDoesNotReachApp()
    {
        await ReloadWithPointerStreamAsync();
        var viewport = Page.Locator("#app-viewport");
        await viewport.EvaluateAsync("""
            element => {
              const entry = document.createElement('div');
              entry.className = 'devflow-element';
              entry.dataset.id = 'pointer-editor-entry';
              entry.dataset.type = 'Entry';
              entry.dataset.text = 'draft';
              entry.dataset.isvisible = 'true';
              entry.dataset.isenabled = 'true';
              entry.dataset.capabilities = 'set-value';
              entry.style.cssText = 'position:absolute;left:100px;top:140px;width:120px;height:32px;';
              element.appendChild(entry);
            }
            """);
        await Page.Locator("[data-id='pointer-editor-entry']").ClickAsync();
        var editor = Page.Locator("#app-viewport > input, #app-viewport > textarea").First;
        await Expect(editor).ToBeVisibleAsync();
        while (_pointerEvents.TryDequeue(out _)) { }

        var box = await editor.BoundingBoxAsync();
        Assert.NotNull(box);
        await Page.Mouse.MoveAsync(box!.X + 10, box.Y + 10);
        await Page.Mouse.DownAsync();
        await Page.Mouse.UpAsync();
        await Page.WaitForTimeoutAsync(250);

        Assert.DoesNotContain(
            _pointerEvents,
            value => value.StartsWith("start:", StringComparison.Ordinal));
        Assert.Empty(_pageErrors);
        await editor.PressAsync("Escape");
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerSession_IgnoresOverlappingPointerIds()
    {
        await ReloadWithPointerStreamAsync();
        var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
        Assert.NotNull(box);
        await Page.Locator("#app-viewport").EvaluateAsync(
            """
            element => {
              const rect = document.querySelector("[data-id='fixture-button']")
                .getBoundingClientRect();
              const point = { x: rect.left + 5, y: rect.top + 5 };
              const originalCapture = element.setPointerCapture;
              element.setPointerCapture = () => {};
              const dispatch = (type, pointerId, isPrimary, x) =>
                element.dispatchEvent(new PointerEvent(type, {
                  bubbles: true,
                  cancelable: true,
                  pointerId,
                  pointerType: 'touch',
                  isPrimary,
                  button: 0,
                  clientX: x,
                  clientY: point.y,
                }));
              dispatch('pointerdown', 41, true, point.x);
              dispatch('pointerdown', 42, false, point.x + 20);
              dispatch('pointermove', 42, false, point.x + 22);
              dispatch('pointerup', 42, false, point.x + 22);
              dispatch('pointerup', 41, true, point.x);
              element.setPointerCapture = originalCapture;
            }
            """);

        await WaitForPointerEventAsync("end:");
        await WaitForPointerIdleAsync();
        Assert.Single(
            _pointerEvents,
            value => value.StartsWith("start:", StringComparison.Ordinal));
        Assert.Single(
            _pointerEvents,
            value => value.StartsWith("end:", StringComparison.Ordinal));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task HostResize_CancelsPointerAndBlocksRestartUntilRelease()
    {
        await ReloadWithPointerStreamAsync();
        var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
        Assert.NotNull(box);
        await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
        await Page.Mouse.DownAsync();
        await WaitForPointerEventAsync("start:");

        await Page.SetViewportSizeAsync(1200, 760);
        await WaitForPointerEventAsync("cancel:viewport-navigation");
        await Page.Locator("#app-viewport").EvaluateAsync(
            """
            element => {
              const rect = document.querySelector("[data-id='fixture-button']")
                .getBoundingClientRect();
              element.dispatchEvent(new PointerEvent('pointerdown', {
                bubbles: true,
                cancelable: true,
                pointerId: 42,
                pointerType: 'touch',
                isPrimary: true,
                button: 0,
                clientX: rect.left + 5,
                clientY: rect.top + 5,
              }));
            }
            """);
        Assert.Single(
            _pointerEvents,
            value => value.StartsWith("start:", StringComparison.Ordinal));

        await Page.Mouse.UpAsync();
        await Page.Locator("#app-viewport").EvaluateAsync(
            """
            element => element.dispatchEvent(new PointerEvent('pointerup', {
              bubbles: true,
              cancelable: true,
              pointerId: window.fixtureActivePointerId,
              pointerType: 'mouse',
              isPrimary: true,
              button: 0,
            }))
            """);
        await WaitForPointerIdleAsync();
        await Page.Locator("#app-viewport").EvaluateAsync(
            """
            element => {
              const rect = document.querySelector("[data-id='fixture-button']")
                .getBoundingClientRect();
              const dispatch = type => element.dispatchEvent(new PointerEvent(type, {
                bubbles: true,
                cancelable: true,
                pointerId: 43,
                pointerType: 'touch',
                isPrimary: true,
                button: 0,
                clientX: rect.left + 5,
                clientY: rect.top + 5,
              }));
              dispatch('pointerdown');
              dispatch('pointerup');
            }
            """);
        for (var attempt = 0;
            attempt < 200
            && _pointerEvents.Count(value => value.StartsWith("start:", StringComparison.Ordinal)) < 2;
            attempt++)
        {
            await Task.Delay(25);
        }
        Assert.Equal(
            2,
            _pointerEvents.Count(value => value.StartsWith("start:", StringComparison.Ordinal)));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerVisibilityHidden_CancelsWithoutReleasingLease()
    {
        await ReloadWithPointerStreamAsync();
        await Page.RouteAsync("**/api/pointer/cancel", async route =>
        {
            using var body = JsonDocument.Parse(route.Request.PostData ?? "{}");
            _pointerEvents.Enqueue($"cancel:{body.RootElement.GetProperty("reason").GetString()}");
            await route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = """{"ok":true}"""
            });
        }, new() { Times = 1 });
        var controlActions = new ConcurrentQueue<string>();
        await Page.RouteAsync("**/api/control", async route =>
        {
            using var body = JsonDocument.Parse(route.Request.PostData ?? "{}");
            controlActions.Enqueue(body.RootElement.GetProperty("action").GetString() ?? "");
            await route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = """{"ok":true}"""
            });
        });
        var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
        Assert.NotNull(box);
        await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
        await Page.Mouse.DownAsync();
        await WaitForPointerEventAsync("start:");

        await Page.EvaluateAsync("""
            () => {
              Object.defineProperty(document, 'hidden', { configurable: true, value: true });
              Object.defineProperty(document, 'visibilityState', { configurable: true, value: 'hidden' });
              document.dispatchEvent(new Event('visibilitychange'));
            }
            """);

        await WaitForPointerEventAsync("cancel:visibility-hidden");
        await WaitForPointerIdleAsync();
        Assert.DoesNotContain("release", controlActions);
        Assert.Empty(_pageErrors);
        await Page.EvaluateAsync("""
            () => {
              delete document.hidden;
              delete document.visibilityState;
              document.dispatchEvent(new Event('visibilitychange'));
            }
            """);
        await WaitForRequestsToDrainAsync();
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerStart_TransportFailure_IsCancelledWithoutFallbackReplay()
    {
        await ReloadWithPointerStreamAsync();
        await Page.RouteAsync("**/api/pointer/start", route => route.FulfillAsync(new()
        {
            Status = 502,
            ContentType = "application/json",
            Body = """{"ok":false,"transportFailure":true,"error":"response lost"}"""
        }), new() { Times = 1 });
        await Page.RouteAsync("**/api/pointer/cancel", async route =>
        {
            using var body = JsonDocument.Parse(route.Request.PostData ?? "{}");
            _pointerEvents.Enqueue($"cancel:{body.RootElement.GetProperty("reason").GetString()}");
            await route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = """{"ok":true}"""
            });
        }, new() { Times = 1 });

        var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
        Assert.NotNull(box);
        await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
        await Page.Mouse.DownAsync();
        await WaitForPointerEventAsync("cancel:start-transport-failure");
        await Page.Mouse.UpAsync();

        Assert.DoesNotContain(_pointerEvents, value => value == "gesture");
        Assert.DoesNotContain(_pointerEvents, value => value.StartsWith("end:", StringComparison.Ordinal));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerEnd_DuplicateTerminalRetry_ReachesAgentTombstone()
    {
        await ReloadWithPointerStreamAsync();
        var frameId = await CurrentPreviewFrameIdAsync();
        var responses = await Page.EvaluateAsync<JsonElement>(
            """
            async frameId => {
              const post = async (path, body) => {
                const response = await fetch(path, {
                  method: 'POST',
                  headers: { 'content-type': 'application/json' },
                  body: JSON.stringify(body),
                });
                return { status: response.status, body: await response.json() };
              };
              const sessionId = 'terminal-retry';
              const start = await post('/api/pointer/start', {
                sessionId,
                pointerId: 1,
                x: 80,
                y: 80,
                elapsedMs: 0,
                correlation: {
                  actionId: 'terminal-retry-action',
                  source: 'inspector',
                  frameId,
                  coordinateSpace: 'appLogical',
                },
              });
              const terminal = {
                sessionId,
                sequence: 1,
                sample: { x: 82, y: 84, elapsedMs: 24 },
              };
              const first = await post('/api/pointer/end', terminal);
              const state = await fetch('/api/state').then(response => response.json());
              const replacement = await post('/api/pointer/start', {
                sessionId: 'replacement-session',
                pointerId: 2,
                x: 120,
                y: 120,
                elapsedMs: 0,
                correlation: {
                  actionId: 'replacement-action',
                  source: 'inspector',
                  frameId: state.frame.frameId,
                  coordinateSpace: 'appLogical',
                },
              });
              const retry = await post('/api/pointer/end', terminal);
              await post('/api/pointer/cancel', {
                sessionId: 'replacement-session',
                reason: 'test-cleanup',
              });
              return { start, first, replacement, retry };
            }
            """,
            frameId);

        Assert.Equal(200, responses.GetProperty("start").GetProperty("status").GetInt32());
        Assert.True(responses.GetProperty("start").GetProperty("body").GetProperty("ok").GetBoolean());
        Assert.Equal(200, responses.GetProperty("first").GetProperty("status").GetInt32());
        Assert.True(responses.GetProperty("first").GetProperty("body").GetProperty("ok").GetBoolean());
        Assert.Equal(200, responses.GetProperty("replacement").GetProperty("status").GetInt32());
        Assert.True(responses.GetProperty("replacement").GetProperty("body").GetProperty("ok").GetBoolean());
        Assert.Equal(200, responses.GetProperty("retry").GetProperty("status").GetInt32());
        Assert.True(responses.GetProperty("retry").GetProperty("body").GetProperty("ok").GetBoolean());
        Assert.Equal(2, _pointerEvents.Count(entry => entry == "end:1"));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task PointerStream_UnsupportedAgent_FallsBackToLegacyGesture()
    {
        await Page.RouteAsync("**/api/gesture", async route =>
        {
            _pointerEvents.Enqueue("gesture");
            await route.FulfillAsync(new()
            {
                Status = 200,
                ContentType = "application/json",
                Body = """{"ok":true}"""
            });
        }, new() { Times = 1 });
        var box = await Page.Locator(".devflow-element[data-id='fixture-button']").BoundingBoxAsync();
        Assert.NotNull(box);
        await Page.Mouse.MoveAsync(box!.X + 5, box.Y + 5);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(box.X + 80, box.Y + 15, new() { Steps = 8 });
        await Page.Mouse.UpAsync();

        await WaitForPointerEventAsync("gesture");
        await WaitForPointerIdleAsync();
        Assert.DoesNotContain(_pointerEvents, value => value.StartsWith("start:", StringComparison.Ordinal));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_ShowsUpdatingHintBeforeAcknowledgement_AndClearsRejectedTap()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/api/tap", async route =>
        {
            started.TrySetResult();
            await release.Task;
            await route.FulfillAsync(new()
            {
                Status = 400,
                ContentType = "application/json",
                Body = """{"ok":false,"reason":"Fixture rejected the tap."}"""
            });
        });
        try
        {
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync(new() { Timeout = 1000 });
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            release.TrySetResult();
            await Expect(Page.Locator("#df-status")).ToContainTextAsync("Fixture rejected the tap.");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_FrameRejectionQueuesEvidenceRefresh()
    {
        var refreshStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var trackRefresh = 0;
        Page.Request += (_, request) =>
        {
            if (Volatile.Read(ref trackRefresh) == 1 &&
                IsStateUrl(request.Url))
            {
                refreshStarted.TrySetResult();
            }
        };
        await Page.RouteAsync("**/api/tap", route => route.FulfillAsync(new()
        {
            Status = 410,
            ContentType = "application/json",
            Body = """{"ok":false,"error":"frame-expired","reason":"The referenced Inspector frame has expired.","retryable":true}"""
        }));

        Volatile.Write(ref trackRefresh, 1);
        await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
        await refreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await Expect(Page.Locator("#df-status")).ToContainTextAsync(
            "The referenced Inspector frame has expired.");
        await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_FailedRefreshKeepsHintUntilAutomaticRetryRenders()
    {
        var requests = 0;
        var retryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRetry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var followUpStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFollowUp = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/api/state*", async route =>
        {
            var request = Interlocked.Increment(ref requests);
            if (request == 1)
            {
                await route.FulfillAsync(new()
                {
                    Status = 503,
                    ContentType = "application/json",
                    Body = """{"ok":false,"reason":"capture-failed","retryable":true}"""
                });
                return;
            }
            if (request == 2)
            {
                retryStarted.TrySetResult();
                await releaseRetry.Task;
            }
            else
            {
                followUpStarted.TrySetResult();
                await releaseFollowUp.Task;
            }
            await route.ContinueAsync();
        });
        try
        {
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Page.Locator("#df-health-banner")).ToBeVisibleAsync();
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            await Expect(Page.Locator("#df-health-banner-detail")).ToContainTextAsync("latest capture failed");
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync(new() { Timeout = 1000 });
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
            releaseRetry.TrySetResult();
            await followUpStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(Page.Locator("#df-health-banner")).ToBeVisibleAsync();
            releaseFollowUp.TrySetResult();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(Page.Locator("#df-health-banner")).ToBeHiddenAsync();
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            releaseRetry.TrySetResult();
            releaseFollowUp.TrySetResult();
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_KeepsHintAndPreviousFrameUntilScreenshotLoads()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/screenshot.png?frame=*", async route =>
        {
            started.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        try
        {
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync(new() { Timeout = 1000 });
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            release.TrySetResult();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_FailedScreenshotKeepsPreviousFrameUntilRetryLoads()
    {
        var requests = 0;
        var retryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/screenshot.png?frame=*", async route =>
        {
            if (Interlocked.Increment(ref requests) == 1)
            {
                await route.FulfillAsync(new() { Status = 404, Body = "Inspector frame expired" });
                return;
            }
            retryStarted.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        try
        {
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Page.Locator("#df-health-banner")).ToBeVisibleAsync();
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            await Expect(Page.Locator("#df-health-banner-detail")).ToContainTextAsync("could not be decoded");
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            release.TrySetResult();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_StalledScreenshotDecodeObservesStateDeadline()
    {
        await Page.Clock.InstallAsync();
        await Page.Clock.PauseAtAsync(DateTime.UtcNow.AddSeconds(1));
        await Page.EvaluateAsync("""
            () => {
              window.fixtureOriginalImageDecode = HTMLImageElement.prototype.decode;
              window.fixtureDecodeStarted = false;
              HTMLImageElement.prototype.decode = function () {
                if (!this.id && !window.fixtureDecodeStarted) {
                  window.fixtureDecodeStarted = true;
                  document.body.dataset.fixtureDecodeStarted = 'true';
                  return new Promise(() => {});
                }
                return window.fixtureOriginalImageDecode.call(this);
              };
            }
            """);
        try
        {
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Page.Locator("#df-status")).ToContainTextAsync("Tap sent to");
            await Page.Locator("#screenshot").DispatchEventAsync("error");
            await Page.Clock.RunForAsync(50);
            await Expect(Page.Locator("body")).ToHaveAttributeAsync("data-fixture-decode-started", "true");
            await Expect(Page.Locator("#df-preview-health-label")).ToHaveTextAsync("Preview delayed");
            await Page.Clock.RunForAsync(10_100);
            await Expect(Page.Locator("#df-health-banner")).ToBeVisibleAsync();
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            await Expect(Page.Locator("#df-health-banner")).Not.ToHaveAttributeAsync("aria-busy", "true");
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            Assert.Empty(_pageErrors);
        }
        finally
        {
            await Page.EvaluateAsync("""
                () => {
                  if (window.fixtureOriginalImageDecode) {
                    HTMLImageElement.prototype.decode = window.fixtureOriginalImageDecode;
                  }
                }
                """);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_RejectedLaterTapDoesNotClearAcceptedTapPendingCapture()
    {
        _screenshotGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var button = Page.Locator(".devflow-element[data-id='fixture-button']");
            await button.ClickAsync();
            await _screenshotHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Page.RouteAsync("**/api/tap", route => route.FulfillAsync(new()
            {
                Status = 400,
                ContentType = "application/json",
                Body = """{"ok":false,"reason":"Fixture rejected the later tap."}"""
            }));
            await button.ClickAsync();
            await Expect(Page.Locator("#df-status")).ToContainTextAsync("Fixture rejected the later tap.");
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            _screenshotGate.TrySetResult();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            _screenshotGate.TrySetResult();
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_StartsPostAcknowledgementCaptureWithoutFixedWait()
    {
        await Page.Clock.InstallAsync();
        await Page.Clock.PauseAtAsync(DateTime.UtcNow.AddSeconds(1));
        _screenshotGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await Expect(Page.Locator("#df-status")).ToContainTextAsync("Tap sent to");
            await Page.Clock.RunForAsync(50);
            await _screenshotHeld.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            _screenshotGate.TrySetResult();
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Tap_UnchangedImmediateCaptureRetriesDelayedUiMutation()
    {
        await Page.Clock.InstallAsync();
        await Page.Clock.PauseAtAsync(DateTime.UtcNow.AddSeconds(1));
        await Page.EvaluateAsync("""
            () => {
              const originalSetTimeout = window.setTimeout;
              window.setTimeout = (handler, delay, ...args) => {
                if (delay === 300) {
                  document.body.dataset.fixtureDelayedRetryScheduled = 'true';
                }
                return originalSetTimeout(handler, delay, ...args);
              };
            }
            """);
        var firstStateCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        await Page.RouteAsync("**/api/tap", route => route.FulfillAsync(new()
        {
            Status = 200,
            ContentType = "application/json",
            Body = """{"ok":true,"elementId":"fixture-button"}"""
        }));
        await Page.RouteAsync("**/api/state*", async route =>
        {
            if (Interlocked.Increment(ref requests) == 1)
            {
                var response = await route.FetchAsync();
                await route.FulfillAsync(new() { Response = response });
                firstStateCompleted.TrySetResult();
                return;
            }

            retryStarted.TrySetResult();
            await route.ContinueAsync();
        });

        await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
        await Expect(Page.Locator("#df-status")).ToContainTextAsync("Tap sent to");
        await Page.Clock.RunForAsync(50);
        await firstStateCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();
        await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
        await Expect(Page.Locator("#df-disconnected-overlay")).Not.ToHaveAttributeAsync("aria-busy", "true");
        await Expect(Page.Locator("body"))
            .ToHaveAttributeAsync("data-fixture-delayed-retry-scheduled", "true");

        Volatile.Write(ref _text, "Tapped");
        await Page.Clock.RunForAsync(299);
        Assert.False(retryStarted.Task.IsCompleted);
        await Page.Clock.RunForAsync(51);
        await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
        await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task Resize_NegotiatesOneBucketedScreenshotAfterDebounce()
    {
        var negotiatedRequests = new ConcurrentQueue<string>();
        var negotiated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Request += (_, request) =>
        {
            if (request.Url.Contains("/api/state?", StringComparison.Ordinal)
                && request.Url.Contains("targetScale=", StringComparison.Ordinal))
            {
                negotiatedRequests.Enqueue(request.Url);
                negotiated.TrySetResult();
            }
        };

        await TriggerResolutionDowngradeAsync();
        Assert.Contains(
            "scale(",
            await Page.Locator("#app-viewport").GetAttributeAsync("style") ?? string.Empty,
            StringComparison.Ordinal);
        await Page.EvaluateAsync("""
            () => {
              const wrap = document.querySelector('#df-viewport-wrap');
              wrap.style.flexBasis = '84px';
              wrap.style.width = '84px';
              document.querySelector('#df-toggle-fit').click();
              wrap.style.flexBasis = '82px';
              wrap.style.width = '82px';
              document.querySelector('#df-toggle-fit').click();
            }
            """);
        for (var refresh = 0; refresh < 10 && !negotiated.Task.IsCompleted; refresh++)
        {
            await Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
            await Page.WaitForTimeoutAsync(300);
        }
        Assert.True(
            negotiated.Task.IsCompleted,
            "Continuous app refreshes postponed the stable resolution downgrade.");
        await negotiated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Page.WaitForTimeoutAsync(250);

        var request = Assert.Single(negotiatedRequests);
        Assert.Matches(@"[?&]targetScale=(?:0\.25|0\.5|0\.75|1\.5|2|3|4)(?:&|$)", request);
        Assert.Contains("fresh=1", request, StringComparison.Ordinal);
        await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task Resize_FailedFreshResolutionKeepsCommittedFrameUntilRetry()
    {
        var targetScaleRequests = 0;
        var firstFailure = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialSource = await Page.Locator("#screenshot").GetAttributeAsync("src");
        await Page.RouteAsync("**/api/state*", async route =>
        {
            if (!route.Request.Url.Contains("targetScale=", StringComparison.Ordinal))
            {
                await route.ContinueAsync();
                return;
            }

            var request = Interlocked.Increment(ref targetScaleRequests);
            if (request == 1)
            {
                Assert.Contains("fresh=1", route.Request.Url, StringComparison.Ordinal);
                await route.FulfillAsync(new()
                {
                    Status = 503,
                    ContentType = "application/json",
                    Body = """{"ok":false,"reason":"capture-failed","retryable":true}"""
                });
                firstFailure.TrySetResult();
                return;
            }

            if (route.Request.Url.Contains("fresh=1", StringComparison.Ordinal))
            {
                retryStarted.TrySetResult();
                await route.ContinueAsync();
            }
            else
            {
                await route.FulfillAsync(new()
                {
                    Status = 503,
                    ContentType = "application/json",
                    Body = """{"ok":false,"reason":"capture-failed","retryable":true}"""
                });
            }
        });

        try
        {
            await TriggerResolutionDowngradeAsync();
            await firstFailure.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(Page.Locator("#df-preview-health-label")).ToHaveTextAsync("Preview delayed");
            await Expect(Page.Locator("#df-health-banner")).ToBeVisibleAsync();
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            await Expect(Page.Locator("#df-health-banner-detail")).ToContainTextAsync("latest capture failed");
            await Expect(Page.Locator("#screenshot")).ToHaveAttributeAsync("src", initialSource!);
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");

            await Page.Locator("#df-retry-capture").ClickAsync();
            await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(Page.Locator("#df-health-banner")).ToBeHiddenAsync();
            await Expect(Page.Locator("#df-preview-health-label")).ToHaveTextAsync("Live");
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");
            Assert.True(Volatile.Read(ref targetScaleRequests) >= 2);
            Assert.Empty(_pageErrors);
        }
        finally
        {
            await Page.UnrouteAsync("**/api/state*");
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Resize_ResolutionEvidenceQueuesNewerAppEvidence()
    {
        var targetScaleRequests = 0;
        var firstResponseHeld = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstResponse = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var followUpStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/api/state*", async route =>
        {
            if (!route.Request.Url.Contains("targetScale=", StringComparison.Ordinal))
            {
                await route.ContinueAsync();
                return;
            }

            if (Interlocked.Increment(ref targetScaleRequests) == 1)
            {
                var response = await route.FetchAsync();
                firstResponseHeld.TrySetResult();
                await releaseFirstResponse.Task;
                await route.FulfillAsync(new() { Response = response });
                return;
            }

            followUpStarted.TrySetResult();
            await route.ContinueAsync();
        });

        try
        {
            await TriggerResolutionDowngradeAsync();
            await firstResponseHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Volatile.Write(ref _text, "Changed after resolution evidence");
            await Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
            await Page.WaitForTimeoutAsync(100);
            Assert.False(
                followUpStarted.Task.IsCompleted,
                "New app evidence should follow the in-flight resolution capture instead of aborting it.");

            releaseFirstResponse.TrySetResult();
            await followUpStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(Overlay)
                .ToHaveAttributeAsync("data-text", "Changed after resolution evidence");
            Assert.True(Volatile.Read(ref targetScaleRequests) >= 2);
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            releaseFirstResponse.TrySetResult();
            await Page.UnrouteAsync("**/api/state*");
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task Resize_OlderResolutionFrameCannotSettleTapFeedback()
    {
        var targetScaleRequests = 0;
        var tapRefreshStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Request += (_, request) =>
        {
            if (!request.Url.Contains("/api/state?", StringComparison.Ordinal)
                || !request.Url.Contains("targetScale=", StringComparison.Ordinal))
            {
                return;
            }

            if (Interlocked.Increment(ref targetScaleRequests) >= 2)
                tapRefreshStarted.TrySetResult();
        };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _screenshotGate = gate;
        await Page.EvaluateAsync("""
            () => {
              const originalDecode = HTMLImageElement.prototype.decode;
              let heldDecode = false;
              let releaseHeldDecode;
              const pendingDecode = new Promise(resolve => { releaseHeldDecode = resolve; });
              window.fixtureReleaseOldResolutionDecode = () => {
                releaseHeldDecode();
                return new Promise(done => setTimeout(() => {
                  document.body.dataset.fixtureOldResolutionDecodeReleased = 'true';
                  done();
                }, 0));
              };
              window.fixtureRestoreOldResolutionDecode = () => {
                HTMLImageElement.prototype.decode = originalDecode;
              };
              HTMLImageElement.prototype.decode = function () {
                if (!this.id && !heldDecode) {
                  heldDecode = true;
                  document.body.dataset.fixtureOldResolutionDecodeStarted = 'true';
                  return pendingDecode;
                }
                return originalDecode.call(this);
              };
            }
            """);

        try
        {
            await TriggerResolutionDowngradeAsync();
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-old-resolution-decode-started", "true");
            Assert.Equal(1, Volatile.Read(ref targetScaleRequests));

            await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync();
            await tapRefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await _screenshotHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Expect(Page.Locator("#df-preview-pending")).ToBeVisibleAsync();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Original text");

            gate.TrySetResult();
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            var committedScreenshot = await Page.EvaluateAsync<string>(
                "() => document.querySelector('#screenshot').src");

            await Page.EvaluateAsync("() => window.fixtureReleaseOldResolutionDecode()");
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-old-resolution-decode-released", "true");
            await Expect(Overlay).ToHaveAttributeAsync("data-text", "Tapped");
            await Expect(Page.Locator("#df-preview-pending")).ToBeHiddenAsync();
            Assert.Equal(committedScreenshot, await Page.EvaluateAsync<string>(
                "() => document.querySelector('#screenshot').src"));
            await Expect(Page.Locator("#df-disconnected-overlay")).ToBeHiddenAsync();
            Assert.Empty(_pageErrors);
        }
        finally
        {
            gate.TrySetResult();
            await Page.EvaluateAsync("""
                () => {
                  window.fixtureReleaseOldResolutionDecode?.();
                  window.fixtureRestoreOldResolutionDecode?.();
                }
                """);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task SourceState_RequiresSuccessfulRuntimeEditBeforeEnablingPersistence()
    {
        await Expect(SourceButton).ToHaveAttributeAsync("data-state", "clean");
        await Expect(SourceButton).ToBeDisabledAsync();
        await Editor.FillAsync("Pending edit");
        await Expect(SourceButton).ToHaveAttributeAsync("data-state", "pending");
        await Expect(SourceButton).ToBeDisabledAsync();
        Assert.Empty(_writes);
        await Editor.PressAsync("Tab");
        await Expect(SourceButton).ToHaveAttributeAsync("data-state", "dirty");
        await Expect(SourceButton).ToBeEnabledAsync();
        Assert.Equal(("Text", "Pending edit"), Assert.Single(_writes));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task RejectedRuntimeEdit_ShowsErrorAndDoesNotEnableSourcePersistence()
    {
        _rejectWrites = true;
        await Editor.FillAsync("Rejected edit");
        await Editor.PressAsync("Tab");
        await Expect(Row.Locator("[role='alert']")).ToContainTextAsync("The running app rejected Text.");
        await Expect(Editor).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(SourceButton).ToHaveAttributeAsync("data-state", "pending");
        await Expect(SourceButton).ToBeDisabledAsync();
        Assert.Equal("Original text", Volatile.Read(ref _text));
        Assert.Equal(("Text", "Rejected edit"), Assert.Single(_writes));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task CompactLayout_DocksPropertiesBesideScreenshot_AndFitRefitsAroundIt()
    {
        // 900px is compact, and beside the Properties pane the 400px screenshot has to shrink to fit.
        await Page.SetViewportSizeAsync(900, 780);
        await Expect(Page.Locator("body")).ToHaveAttributeAsync("data-host-layout", "compact");
        await WaitForScreenshotFitAsync(propertiesOpen: true);
        await Expect(Page.Locator("#df-pane-scrim")).ToBeHiddenAsync();

        // Nothing is dimmed or covered, so the close button and Escape are what dismiss Properties.
        await Page.Locator("#df-props-close").ClickAsync();
        await Expect(Page.Locator("#df-props-pane")).ToBeHiddenAsync();
        await WaitForScreenshotFitAsync(propertiesOpen: false);

        await Page.Locator(".df-tree-node[data-tree-id='fixture-label']").ClickAsync();
        await WaitForScreenshotFitAsync(propertiesOpen: true);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator("#df-props-pane")).ToBeHiddenAsync();
        await WaitForScreenshotFitAsync(propertiesOpen: false);

        await Page.SetViewportSizeAsync(320, 780);
        await Expect(Page.Locator("body")).ToHaveAttributeAsync("data-host-layout", "narrow");
        await Expect(Page.Locator("#df-preview-health")).ToBeVisibleAsync();
        await Expect(Page.Locator("#df-preview-health-label")).ToHaveTextAsync("Live");
        Assert.True(await Page.Locator("#df-view-pane .df-pane-header").EvaluateAsync<bool>(
            "header => header.scrollWidth <= header.clientWidth + 1"),
            "Preview health badges overflowed the compact pane header.");
        Assert.Empty(_pageErrors);
    }

    private Task TriggerResolutionDowngradeAsync() => Page.EvaluateAsync("""
        () => {
          const wrap = document.querySelector('#df-viewport-wrap');
          wrap.style.flex = '0 0 80px';
          wrap.style.width = '80px';
          wrap.style.height = '60px';
          document.querySelector('#df-toggle-fit').click();
        }
        """);

    [InspectorBrowserFixtureFact]
    public async Task ViewportZoom_KeepsTheCursorAnchoredInAppCoordinates()
    {
        await Page.Locator("#df-props-close").ClickAsync();
        await Page.Locator("#df-zoom-preset").SelectOptionAsync("1");
        var wrapStyle = await Page.Locator("#df-viewport-wrap").GetAttributeAsync("style");
        await Page.Locator("#df-viewport-wrap").EvaluateAsync("""
            element => {
              element.style.flex = '0 0 301px';
              element.style.width = '301px';
            }
            """);
        await Page.WaitForFunctionAsync("""
            () => Math.round(document.getElementById('df-viewport-wrap').getBoundingClientRect().width) === 301
            """);
        await Page.EvaluateAsync("""
            () => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))
            """);
        var pixelAlignedEdges = await Page.Locator("#app-viewport").EvaluateAsync<double[]>("""
            element => {
              const rect = element.getBoundingClientRect();
              const density = devicePixelRatio || 1;
              return [rect.left * density, rect.top * density];
            }
            """);
        Assert.All(pixelAlignedEdges, value =>
            Assert.InRange(Math.Abs(value - Math.Round(value)), 0, 0.001));
        await Page.Locator("#df-viewport-wrap").EvaluateAsync(
            "(element, style) => style === null ? element.removeAttribute('style') : element.setAttribute('style', style)",
            wrapStyle);
        await Page.EvaluateAsync("""
            () => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))
            """);
        await Page.RouteAsync("**/api/tap", route => route.FulfillAsync(new()
        {
            Status = 200,
            ContentType = "application/json",
            Body = """{"ok":true}"""
        }));
        var target = Page.Locator(".devflow-element[data-id='fixture-button']");
        var box = await target.BoundingBoxAsync();
        Assert.NotNull(box);
        var clientX = box.X + box.Width / 2;
        var clientY = box.Y + box.Height / 2;

        var before = await Page.RunAndWaitForRequestAsync(
            () => Page.Mouse.ClickAsync(clientX, clientY),
            request => request.Url.EndsWith("/api/tap", StringComparison.Ordinal));
        using var beforeBody = JsonDocument.Parse(before.PostData!);
        var beforeX = beforeBody.RootElement.GetProperty("x").GetDouble();
        var beforeY = beforeBody.RootElement.GetProperty("y").GetDouble();

        await Page.Mouse.MoveAsync(clientX, clientY);
        await Page.Keyboard.DownAsync("Control");
        try
        {
            await Page.Mouse.WheelAsync(0, -300);
        }
        finally
        {
            await Page.Keyboard.UpAsync("Control");
        }
        await Expect(Page.Locator("#df-zoom-indicator"))
            .Not.ToHaveTextAsync("100%", new() { Timeout = 2_000 });

        var after = await Page.RunAndWaitForRequestAsync(
            () => Page.Mouse.ClickAsync(clientX, clientY),
            request => request.Url.EndsWith("/api/tap", StringComparison.Ordinal));
        using var afterBody = JsonDocument.Parse(after.PostData!);
        Assert.InRange(Math.Abs(afterBody.RootElement.GetProperty("x").GetDouble() - beforeX), 0, 0.5);
        Assert.InRange(Math.Abs(afterBody.RootElement.GetProperty("y").GetDouble() - beforeY), 0, 0.5);

        var anchoredTransform = await Page.Locator("#app-viewport")
            .EvaluateAsync<string>("element => element.style.transform");
        await Page.RunAndWaitForResponseAsync(
            () => Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))"),
            response => response.Url.Contains("/api/state", StringComparison.Ordinal));
        await Expect(Page.Locator("#app-viewport")).ToHaveAttributeAsync(
            "style",
            new System.Text.RegularExpressions.Regex(
                System.Text.RegularExpressions.Regex.Escape(anchoredTransform)));

        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task AppGesture_OverlappingRequestKeepsNextGestureSessionIndependent()
    {
        await Page.Locator("#df-props-close").ClickAsync();
        await Page.EvaluateAsync("""
            () => {
              window.fixtureOriginalGestureFetch = window.fetch;
              window.fixtureOriginalSetPointerCapture =
                document.getElementById('app-viewport').setPointerCapture;
              document.getElementById('app-viewport').setPointerCapture = () => {};
              window.fixtureGestureRequestCount = 0;
              window.fixtureScrollDuringGesture = 0;
              window.fixtureTapDuringGesture = 0;
              window.fixtureGesturePointer = (type, pointerId, x) =>
                document.getElementById('app-viewport').dispatchEvent(new PointerEvent(type, {
                  bubbles: true,
                  cancelable: true,
                  pointerId,
                  pointerType: 'mouse',
                  isPrimary: true,
                  button: 0,
                  clientX: x,
                  clientY: 200,
                }));
              window.fixtureDispatchGesture = (pointerId, deltaX) => {
                window.fixtureGesturePointer('pointerdown', pointerId, 120);
                window.fixtureGesturePointer('pointermove', pointerId, 120 + deltaX);
                window.fixtureGesturePointer('pointerup', pointerId, 120 + deltaX);
              };
              window.fetch = (url, options) => {
                if (typeof url === 'string' && url.endsWith('/api/scroll')) {
                  window.fixtureScrollDuringGesture++;
                  return Promise.resolve(new Response(
                    '{"ok":true}',
                    { status: 200, headers: { 'Content-Type': 'application/json' } }));
                }
                if (typeof url === 'string' && url.endsWith('/api/tap')) {
                  window.fixtureTapDuringGesture++;
                  return Promise.resolve(new Response(
                    '{"ok":true}',
                    { status: 200, headers: { 'Content-Type': 'application/json' } }));
                }
                if (typeof url === 'string' && url.endsWith('/api/gesture')) {
                  const count = ++window.fixtureGestureRequestCount;
                  document.body.dataset.fixtureGestureRequests = String(count);
                  if (count === 1) {
                    return new Promise(resolve => {
                      window.fixtureReleaseGesture = () => resolve(new Response(
                        '{"ok":true}',
                        { status: 200, headers: { 'Content-Type': 'application/json' } }));
                    });
                  }
                  return Promise.resolve(new Response(
                    '{"ok":true}',
                    { status: 200, headers: { 'Content-Type': 'application/json' } }));
                }
                return window.fixtureOriginalGestureFetch(url, options);
              };
            }
            """);

        try
        {
            await Page.EvaluateAsync("""
                () => {
                  const viewport = document.getElementById('app-viewport');
                  window.fixtureGesturePointer('pointerdown', 41, 120);
                  window.fixtureGesturePointer('pointermove', 41, 150);
                  const transform = viewport.style.transform;
                  viewport.dispatchEvent(new WheelEvent('wheel', {
                    bubbles: true,
                    cancelable: true,
                    ctrlKey: true,
                    deltaY: -120,
                    clientX: 150,
                    clientY: 200,
                  }));
                  document.body.dataset.fixtureGestureTransformStable =
                    String(viewport.style.transform === transform);
                  window.fixtureGesturePointer('pointerup', 41, 150);
                }
                """);
            await Expect(Page.Locator("body"))
                .ToHaveAttributeAsync("data-fixture-gesture-transform-stable", "true");
            Assert.Equal(0, await Page.EvaluateAsync<int>("window.fixtureScrollDuringGesture"));
            await Expect(Page.Locator("body")).ToHaveAttributeAsync("data-fixture-gesture-requests", "1");

            await Page.EvaluateAsync("() => window.fixtureDispatchGesture(42, 35)");
            await Expect(Page.Locator("body")).ToHaveAttributeAsync("data-fixture-gesture-requests", "2");
            await Page.EvaluateAsync("() => window.fixtureReleaseGesture?.()");
            await Page.EvaluateAsync("() => window.fixtureDispatchGesture(43, 40)");
            await Expect(Page.Locator("body")).ToHaveAttributeAsync("data-fixture-gesture-requests", "3");

            await Page.EvaluateAsync("""
                async () => {
                  const wrap = document.getElementById('df-viewport-wrap');
                  const previousFlex = wrap.style.flex;
                  const previousWidthStyle = wrap.style.width;
                  const previousWidth = wrap.getBoundingClientRect().width;
                  const nextWidth = previousWidth > 240 ? previousWidth - 73 : previousWidth + 73;
                  const resized = new Promise(resolve => {
                    const observer = new ResizeObserver(() => {
                      if (Math.abs(wrap.getBoundingClientRect().width - previousWidth) <= 1) return;
                      observer.disconnect();
                      resolve();
                    });
                    observer.observe(wrap);
                  });
                  window.fixtureGesturePointer('pointerdown', 44, 120);
                  window.fixtureGesturePointer('pointermove', 44, 150);
                  wrap.style.flex = `0 0 ${nextWidth}px`;
                  wrap.style.width = `${nextWidth}px`;
                  await resized;
                  await new Promise(resolve =>
                    requestAnimationFrame(() => requestAnimationFrame(resolve)));
                  window.fixtureGesturePointer('pointermove', 44, 180);
                  window.fixtureGesturePointer('pointerup', 44, 180);
                  wrap.style.flex = previousFlex;
                  wrap.style.width = previousWidthStyle;
                }
                """);
            await Expect(Page.Locator("body")).ToHaveAttributeAsync("data-fixture-gesture-requests", "3");
            Assert.Equal(0, await Page.EvaluateAsync<int>("window.fixtureTapDuringGesture"));
            Assert.Empty(_pageErrors);
        }
        finally
        {
            await Page.EvaluateAsync("""
                () => {
                  window.fixtureReleaseGesture?.();
                  if (window.fixtureOriginalGestureFetch)
                    window.fetch = window.fixtureOriginalGestureFetch;
                  const viewport = document.getElementById('app-viewport');
                  if (window.fixtureOriginalSetPointerCapture)
                    viewport.setPointerCapture = window.fixtureOriginalSetPointerCapture;
                }
                """);
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task ViewportPan_NeverBecomesAnAppGesture_AndOrdinaryInputStillDrives()
    {
        await Page.Locator("#df-props-close").ClickAsync();
        var appRequests = new ConcurrentQueue<string>();
        foreach (var endpoint in new[] { "tap", "scroll", "gesture", "fill" })
        {
            await Page.RouteAsync($"**/api/{endpoint}", route =>
            {
                appRequests.Enqueue(endpoint);
                return route.FulfillAsync(new()
                {
                    Status = 200,
                    ContentType = "application/json",
                    Body = """{"ok":true}"""
                });
            });
        }

        await Page.Locator("#df-zoom-preset").SelectOptionAsync("2");
        await Page.Locator("#df-zoom-in").ClickAsync();
        await Page.Locator("#df-zoom-in").ClickAsync();
        await Expect(Page.Locator("#df-zoom-indicator")).ToHaveTextAsync("400%");
        var viewport = Page.Locator("#app-viewport");
        var box = await viewport.BoundingBoxAsync();
        Assert.NotNull(box);
        var startX = box.X + box.Width / 2;
        var startY = box.Y + box.Height / 2;
        var before = await viewport.EvaluateAsync<string>("element => element.style.transform");

        await Page.Mouse.MoveAsync(startX, startY);
        await Page.Locator("#df-viewport-wrap").FocusAsync();
        await Page.Keyboard.DownAsync("Space");
        try
        {
            await Page.Mouse.DownAsync();
            await Page.Mouse.MoveAsync(startX + 70, startY + 45, new() { Steps = 4 });
            await Page.Mouse.UpAsync();
        }
        finally
        {
            await Page.Keyboard.UpAsync("Space");
        }
        var afterSpacePan = await viewport.EvaluateAsync<string>("element => element.style.transform");
        Assert.NotEqual(before, afterSpacePan);
        Assert.Empty(appRequests);

        box = await viewport.BoundingBoxAsync();
        Assert.NotNull(box);
        startX = box.X + box.Width / 2;
        startY = box.Y + box.Height / 2;
        await Page.Mouse.MoveAsync(startX, startY);
        await Page.Locator("#df-viewport-wrap").FocusAsync();
        await Page.Keyboard.DownAsync("Space");
        try
        {
            await Page.Mouse.DownAsync();
            await Page.Mouse.MoveAsync(startX + 30, startY + 20, new() { Steps = 3 });
            await Page.Keyboard.PressAsync("Escape");
            var cancelledTransform = await viewport.EvaluateAsync<string>(
                "element => element.style.transform");
            await Page.Mouse.MoveAsync(startX + 80, startY + 60, new() { Steps = 3 });
            await viewport.EvaluateAsync("""
                element => {
                  element.dispatchEvent(new PointerEvent('pointerdown', {
                    bubbles: true,
                    cancelable: true,
                    pointerId: 99,
                    pointerType: 'touch',
                    isPrimary: false,
                    button: 0,
                    clientX: 100,
                    clientY: 100,
                  }));
                  element.dispatchEvent(new PointerEvent('pointerup', {
                    bubbles: true,
                    cancelable: true,
                    pointerId: 99,
                    pointerType: 'touch',
                    isPrimary: false,
                    button: 0,
                    clientX: 100,
                    clientY: 100,
                  }));
                }
                """);
            Assert.Equal(
                cancelledTransform,
                await viewport.EvaluateAsync<string>("element => element.style.transform"));
            await Page.Mouse.UpAsync();
            await Page.EvaluateAsync("""
                () => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))
                """);
        }
        finally
        {
            await Page.Keyboard.UpAsync("Space");
        }
        Assert.Empty(appRequests);

        await Page.Mouse.MoveAsync(startX, startY);
        await Page.Mouse.DownAsync(new() { Button = MouseButton.Middle });
        await Page.Mouse.MoveAsync(startX - 55, startY - 30, new() { Steps = 4 });
        await Page.Mouse.UpAsync(new() { Button = MouseButton.Middle });
        var afterMiddlePan = await viewport.EvaluateAsync<string>("element => element.style.transform");
        Assert.NotEqual(afterSpacePan, afterMiddlePan);
        Assert.Empty(appRequests);

        await viewport.EvaluateAsync("""
            element => {
              const originalCapture = element.setPointerCapture;
              element.setPointerCapture = () => {};
              try {
                const pointer = (type, pointerId, isPrimary, x) =>
                  element.dispatchEvent(new PointerEvent(type, {
                    bubbles: true,
                    pointerId,
                    pointerType: 'touch',
                    isPrimary,
                    button: 0,
                    clientX: x,
                    clientY: 200,
                  }));
                pointer('pointerdown', 41, true, 80);
                pointer('pointerdown', 42, false, 320);
                pointer('pointermove', 42, false, 322);
                pointer('pointerup', 42, false, 322);
                pointer('pointerup', 41, true, 80);
              } finally {
                element.setPointerCapture = originalCapture;
              }
            }
            """);
        await Page.EvaluateAsync("""
            () => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))
            """);
        Assert.DoesNotContain("gesture", appRequests);

        await Page.Mouse.MoveAsync(startX, startY);
        await Page.RunAndWaitForResponseAsync(
            () => Page.Mouse.WheelAsync(0, 120),
            response => response.Url.EndsWith("/api/scroll", StringComparison.Ordinal));
        Assert.Contains("scroll", appRequests);
        while (appRequests.TryDequeue(out _)) { }

        var gestureRefresh = Page.WaitForResponseAsync(response =>
            response.Url.Contains("/api/state", StringComparison.Ordinal));
        await Page.RunAndWaitForResponseAsync(async () =>
        {
            await Page.Mouse.DownAsync();
            await Page.Mouse.MoveAsync(startX + 40, startY, new() { Steps = 3 });
            await Page.Mouse.UpAsync();
        }, response => response.Url.EndsWith("/api/gesture", StringComparison.Ordinal));
        await gestureRefresh;
        Assert.Contains("gesture", appRequests);
        while (appRequests.TryDequeue(out _)) { }

        await Page.Locator("#df-toggle-fit").ClickAsync();
        await Expect(Page.Locator("#df-toggle-fit")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(Page.Locator("#df-zoom-preset")).ToHaveValueAsync("fit");

        // Serve the Entry from the fixture tree so periodic refreshes keep it. A DOM-injected div was
        // removed whenever the 3 s poll committed between injection and the click.
        _viewportEntryEnabled = true;
        var viewportEntry = Page.Locator(".devflow-element[data-id='viewport-entry']");
        await Expect(viewportEntry).ToHaveAttributeAsync("data-capabilities", "set-value", new() { Timeout = 10_000 });
        await viewportEntry.ClickAsync();
        var inlineEditor = Page.Locator("#app-viewport > input, #app-viewport > textarea").First;
        await Expect(inlineEditor).ToBeVisibleAsync();
        await inlineEditor.FillAsync("unsaved viewport draft");
        while (appRequests.TryDequeue(out _)) { }
        var editorTransform = await viewport.EvaluateAsync<string>("element => element.style.transform");
        box = await viewport.BoundingBoxAsync();
        Assert.NotNull(box);
        startX = box.X + box.Width / 2;
        startY = box.Y + box.Height / 2;
        await Page.Mouse.MoveAsync(startX, startY);
        await Page.Mouse.DownAsync(new() { Button = MouseButton.Middle });
        await Page.Mouse.MoveAsync(startX + 40, startY + 20, new() { Steps = 3 });
        await Page.Mouse.UpAsync(new() { Button = MouseButton.Middle });
        await Expect(inlineEditor).ToBeVisibleAsync();
        Assert.Equal(editorTransform, await viewport.EvaluateAsync<string>("element => element.style.transform"));
        Assert.DoesNotContain("fill", appRequests);
        await inlineEditor.PressAsync("Escape");

        await Page.Locator("#df-zoom-preset").SelectOptionAsync("0.5");
        var stage = await Page.Locator("#df-stage").BoundingBoxAsync();
        box = await viewport.BoundingBoxAsync();
        Assert.NotNull(stage);
        Assert.NotNull(box);
        var gutterX = stage.X + 10;
        var gutterY = stage.Y + stage.Height / 2;
        var gutterTransform = await viewport.EvaluateAsync<string>("element => element.style.transform");
        await Page.Mouse.MoveAsync(gutterX, gutterY);
        await Page.Mouse.DownAsync(new() { Button = MouseButton.Middle });
        await Page.Mouse.MoveAsync(gutterX + 30, gutterY, new() { Steps = 3 });
        await Page.Mouse.UpAsync(new() { Button = MouseButton.Middle });
        Assert.NotEqual(gutterTransform, await viewport.EvaluateAsync<string>("element => element.style.transform"));
        Assert.Empty(appRequests);
        await viewport.EvaluateAsync("""
            element => element.dispatchEvent(new WheelEvent('wheel', {
              bubbles: true,
              cancelable: false,
              ctrlKey: true,
              deltaY: -120,
              clientX: element.getBoundingClientRect().left + 20,
              clientY: element.getBoundingClientRect().top + 20,
            }))
            """);
        await Expect(Page.Locator("#df-zoom-indicator")).Not.ToHaveTextAsync("50%");
        Assert.Empty(appRequests);
        await Page.Locator("#df-toggle-fit").ClickAsync();
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task ViewportControls_ExposeKeyboardAndAccessibleStateInNarrowHosts()
    {
        await Page.Locator("#df-props-close").ClickAsync();
        await Page.SetViewportSizeAsync(260, 700);
        await Expect(Page.Locator("body")).ToHaveAttributeAsync("data-host-layout", "narrow");

        var header = await Page.Locator("#df-view-pane > .df-pane-header").BoundingBoxAsync();
        var controls = await Page.Locator("#df-viewport-controls").BoundingBoxAsync();
        Assert.NotNull(header);
        Assert.NotNull(controls);
        Assert.True(controls.X >= header.X - 0.5 && controls.X + controls.Width <= header.X + header.Width + 0.5,
            $"Viewport controls escaped the narrow header: controls={controls.X}..{controls.X + controls.Width}, header={header.X}..{header.X + header.Width}");
        await Expect(Page.Locator("#df-zoom-indicator")).ToHaveAttributeAsync("aria-hidden", "true");
        await Expect(Page.Locator("#df-viewport-wrap")).ToHaveAttributeAsync("tabindex", "0");

        var wrap = Page.Locator("#df-viewport-wrap");
        await Page.Locator("#df-zoom-in").FocusAsync();
        await Page.Keyboard.PressAsync("Tab");
        Assert.Equal("df-viewport-wrap", await Page.EvaluateAsync<string>("document.activeElement?.id"));
        var focusRing = await wrap.EvaluateAsync<string>("""
            element => {
              const style = getComputedStyle(element, '::before');
              return `${style.borderTopWidth}|${style.zIndex}`;
            }
            """);
        Assert.Equal("2px|4999", focusRing);
        await wrap.PressAsync("1");
        await Expect(Page.Locator("#df-zoom-indicator")).ToHaveTextAsync("100%");
        await Expect(Page.Locator("#df-toggle-fit")).ToHaveAttributeAsync("aria-pressed", "false");
        await wrap.PressAsync("=");
        await Expect(Page.Locator("#df-zoom-indicator")).ToHaveTextAsync("125%");
        var beforeModifiedKeys = await Page.Locator("#df-zoom-indicator").TextContentAsync();
        var modifiedPrevented = await wrap.EvaluateAsync<bool>("""
            element => [
              new KeyboardEvent('keydown', { key: '=', ctrlKey: true, bubbles: true, cancelable: true }),
              new KeyboardEvent('keydown', { key: '0', ctrlKey: true, bubbles: true, cancelable: true }),
              new KeyboardEvent('keydown', { key: '1', metaKey: true, bubbles: true, cancelable: true }),
            ].some(event => {
              element.dispatchEvent(event);
              return event.defaultPrevented;
            })
            """);
        Assert.False(modifiedPrevented);
        await Expect(Page.Locator("#df-zoom-indicator")).ToHaveTextAsync(beforeModifiedKeys!);

        var viewport = Page.Locator("#app-viewport");
        await viewport.EvaluateAsync("""
            element => {
              const input = document.createElement('input');
              input.id = 'viewport-shortcut-probe';
              input.style.cssText = 'position:absolute;left:4px;top:4px;width:40px;height:20px;';
              element.appendChild(input);
            }
            """);
        var probe = Page.Locator("#viewport-shortcut-probe");
        await probe.FocusAsync();
        await probe.PressAsync("=");
        await Expect(probe).ToHaveValueAsync("=");
        await Expect(Page.Locator("#df-zoom-indicator")).ToHaveTextAsync("125%");

        await wrap.FocusAsync();
        for (var index = 0; index < 8; index++)
            await wrap.PressAsync("-");
        await Expect(Page.Locator("#df-zoom-indicator")).ToHaveTextAsync("25%");
        var zoomOut = Page.Locator("#df-zoom-out");
        await zoomOut.FocusAsync();
        await Expect(zoomOut).ToHaveAttributeAsync("aria-disabled", "true");
        await zoomOut.PressAsync("Enter");
        Assert.Equal("df-zoom-out", await Page.EvaluateAsync<string>("document.activeElement?.id"));

        var nativeScroll = await wrap.EvaluateAsync<int[]>("""
            element => {
              element.scrollLeft = 120;
              element.scrollTop = 80;
              return [element.scrollLeft, element.scrollTop];
            }
            """);
        Assert.Equal(new[] { 0, 0 }, nativeScroll);

        await wrap.FocusAsync();
        await wrap.PressAsync("0");
        await Expect(Page.Locator("#df-zoom-preset")).ToHaveValueAsync("fit");
        await Expect(Page.Locator("#df-zoom-announcement")).ToContainTextAsync("Fit view");
        var fittedTransform = await viewport.EvaluateAsync<string>("element => element.style.transform");
        await wrap.PressAsync("ArrowRight");
        await Expect(Page.Locator("#df-toggle-fit")).ToHaveAttributeAsync("aria-pressed", "true");
        Assert.Equal(fittedTransform, await viewport.EvaluateAsync<string>("element => element.style.transform"));
        Assert.Empty(_pageErrors);
    }

    // Fit re-runs from a ResizeObserver and a requestAnimationFrame, so poll until it settles.
    private Task WaitForScreenshotFitAsync(bool propertiesOpen) => Page.WaitForFunctionAsync("""
        propertiesOpen => {
          const shot = document.getElementById('screenshot').getBoundingClientRect();
          const props = document.getElementById('df-props-pane').getBoundingClientRect();
          return propertiesOpen
            ? shot.width < 400 && shot.right <= props.left + 0.5
            : Math.round(shot.width) === 400;
        }
        """, propertiesOpen);

    [InspectorBrowserFixtureFact]
    public async Task PropertyFilter_AndInvalidNumericEdit_DoNotWriteToAgent()
    {
        await Page.Locator("#df-prop-filter").FillAsync("opacity");
        await Expect(Row).ToBeHiddenAsync();
        var opacity = Page.Locator(".df-prop-row[data-property-name='opacity']");
        await Expect(opacity).ToBeVisibleAsync();
        var editor = opacity.Locator("input.df-field");
        await Expect(editor).ToHaveAttributeAsync("max", "1");
        await editor.FillAsync("2");
        await editor.PressAsync("Tab");
        await Expect(editor).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(opacity.Locator(".df-prop-source")).ToBeDisabledAsync();
        Assert.Empty(_writes);
        await Page.Locator("#df-prop-filter").FillAsync("no-such-property");
        await Expect(Page.Locator(".df-prop-no-results")).ToBeVisibleAsync();
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task OffscreenElement_IsDimmedInTreeAndNotDrawnOnPreview()
    {
        await WaitForUiEventSocketAsync();
        var flyoutRow = Page.Locator(".devflow-element[data-id='fixture-flyout-row']");
        var flyoutTreeRow = Page.Locator(".df-tree-node[data-tree-id='fixture-flyout-row']");
        var labelTreeRow = Page.Locator(".df-tree-node[data-tree-id='fixture-label']");
        var badge = Page.Locator("#df-badge");
        var status = Page.Locator("#df-status");
        var dimmed = new System.Text.RegularExpressions.Regex(@"\bdf-hidden-el\b");

        await Expect(flyoutRow).ToHaveAttributeAsync("data-offscreen", "true");
        await Expect(flyoutRow).ToBeHiddenAsync();
        await Expect(flyoutTreeRow).ToHaveClassAsync(dimmed);
        await Expect(Overlay).Not.ToHaveAttributeAsync("data-offscreen", "true");
        await Expect(labelTreeRow).Not.ToHaveClassAsync(dimmed);

        await flyoutTreeRow.HoverAsync();
        await Expect(flyoutRow).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bdf-hover\b"));
        await Expect(badge).ToBeHiddenAsync();

        await flyoutTreeRow.ClickAsync();
        await Expect(status).ToHaveTextAsync("Grid (off-screen)");

        // Opening the flyout brings the row back into the Preview and the tree.
        Volatile.Write(ref _flyoutX, OpenFlyoutX);
        await PublishUiEventAsync("treeChange", new
        {
            changeType = "modified",
            elementId = "fixture-flyout-row",
            elementType = "Grid",
            timestamp = DateTimeOffset.UtcNow.ToString("O"),
        });
        await Expect(flyoutRow).Not.ToHaveAttributeAsync("data-offscreen", "true", new() { Timeout = 10_000 });
        await Expect(flyoutRow).ToBeVisibleAsync();
        await Expect(flyoutTreeRow).Not.ToHaveClassAsync(dimmed);
        await Expect(status).ToHaveTextAsync("Grid");

        // Closing it again dismisses a hover on it even though the pointer never moves.
        await flyoutRow.HoverAsync();
        await Expect(badge).ToBeVisibleAsync();
        Volatile.Write(ref _flyoutX, ClosedFlyoutX);
        await PublishUiEventAsync("treeChange", new
        {
            changeType = "modified",
            elementId = "fixture-flyout-row",
            elementType = "Grid",
            timestamp = DateTimeOffset.UtcNow.ToString("O"),
        });
        await Expect(flyoutRow).ToHaveAttributeAsync("data-offscreen", "true", new() { Timeout = 10_000 });
        await Expect(badge).ToBeHiddenAsync();
        await Expect(status).ToHaveTextAsync("Grid (off-screen)");

        // A refresh only updates the selection's own status text, never another message.
        await Page.Locator("#df-mode-inspect").ClickAsync();
        Volatile.Write(ref _flyoutX, OpenFlyoutX);
        await PublishUiEventAsync("treeChange", new
        {
            changeType = "modified",
            elementId = "fixture-flyout-row",
            elementType = "Grid",
            timestamp = DateTimeOffset.UtcNow.ToString("O"),
        });
        await Expect(flyoutRow).Not.ToHaveAttributeAsync("data-offscreen", "true", new() { Timeout = 10_000 });
        await Expect(status).ToContainTextAsync("Inspect mode");
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task UiEventSocket_InFlightUnsupportedCheckDrainsBeforeEnablingSupport()
    {
        var supportCheckStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSupportCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/api/eventSupport", async route =>
        {
            supportCheckStarted.TrySetResult();
            await releaseSupportCheck.Task;
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = """{"supported":false}""",
            });
        }, new() { Times = 1 });
        try
        {
            await Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await supportCheckStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var socketReady = WaitForUiEventSocketAsync();
            // Flush preceding browser commands while the initial support check is still held.
            await Page.EvaluateAsync("() => undefined");
            releaseSupportCheck.TrySetResult();
            await socketReady;
            Assert.Empty(_pageErrors);
        }
        finally
        {
            releaseSupportCheck.TrySetResult();
        }
    }

    [InspectorBrowserFixtureFact]
    public async Task RemoteTapLifecycle_RendersAtCorrelatedPreviewCoordinates()
    {
        _versionedTreeEnabled = true;
        _supportsUiEvents = true;
        await Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        // Exercise a connection that opens before the test starts waiting for it.
        await Page.WaitForFunctionAsync(
            "() => window.fixtureUiEventSocket?.fixtureOpenHandled === true");
        await WaitForUiEventSocketAsync();
        var frameId = await CurrentPreviewFrameIdAsync();
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = new { actionId = "remote-tap", source = "mcp", coordinateSpace = "appLogical" },
            kind = "tap",
            x = 120,
            y = 140,
            captureEpoch = 111,
            registryGeneration = 3,
            windowId = 0,
            diagnosticInputsRevision = "3:0:0",
        });

        var cursor = Page.Locator(".df-action-cursor");
        await Expect(cursor).ToBeVisibleAsync();
        await Expect(cursor).ToHaveAttributeAsync("data-action-id", "remote-tap");
        await Expect(cursor).ToHaveAttributeAsync("data-x", "120");
        await Expect(cursor).ToHaveAttributeAsync("data-y", "140");
        await Expect(Page.Locator(".df-action-ripple[data-action-id='remote-tap']")).ToHaveCountAsync(1);
        await Expect(Page.Locator("#df-action-announcer")).Not.ToContainTextAsync("MCP started tap");
        var treeRequestsBeforeFailure = Volatile.Read(ref _treeRequests);
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new { actionId = "remote-tap", source = "mcp", coordinateSpace = "appLogical" },
            kind = "tap",
            x = 120,
            y = 140,
            captureEpoch = 111,
            registryGeneration = 3,
            windowId = 0,
            diagnosticInputsRevision = "3:0:0",
            success = false,
            outcome = "failed",
            reason = "action-rejected",
        });
        await Expect(cursor).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bdf-action-failed\b"));
        await Expect(Page.Locator("#df-action-announcer")).ToContainTextAsync("failed");
        for (var attempt = 0;
             attempt < 50 && Volatile.Read(ref _treeRequests) <= treeRequestsBeforeFailure;
             attempt++)
        {
            await Task.Delay(50);
        }
        Assert.True(Volatile.Read(ref _treeRequests) > treeRequestsBeforeFailure);
        await Page.WaitForFunctionAsync(
            """
            previous => {
              const source = document.querySelector('#screenshot')?.src;
              return source && new URL(source).searchParams.get('frame') !== previous;
            }
            """,
            frameId);
        frameId = await CurrentPreviewFrameIdAsync();

        var retryCorrelation = new
        {
            actionId = "retry-tap",
            source = "mcp",
            frameId,
            coordinateSpace = "appLogical"
        };
        var retryAction = new
        {
            correlation = retryCorrelation,
            kind = "tap",
            x = 160,
            y = 180,
            captureEpoch = 11,
            registryGeneration = 3,
            windowId = 0,
        };
        await PublishUiEventAsync("ui-action-started", retryAction);
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = retryCorrelation,
            kind = "tap",
            x = 160,
            y = 180,
            success = false,
            outcome = "failed",
            reason = "action-rejected",
        });
        await PublishUiEventAsync("ui-action-started", retryAction);
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = retryCorrelation,
            kind = "tap",
            x = 160,
            y = 180,
            success = true,
            outcome = "completed",
        });
        await Page.WaitForTimeoutAsync(400);
        await Expect(cursor).ToHaveAttributeAsync("data-action-id", "retry-tap");
        await Expect(cursor).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bdf-action-failed\b"));
        await Expect(Page.Locator("#df-action-announcer")).Not.ToContainTextAsync("failed");

        var cancelledCorrelation = new
        {
            actionId = "cancelled-tap",
            source = "mcp",
        };
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = cancelledCorrelation,
            kind = "tap",
            success = false,
            outcome = "cancelled",
            reason = "pointer-session-cancelled",
        });
        var cancelledBadge = Page.Locator(
            ".df-action-badge[data-action-id='cancelled-tap']");
        await Expect(cancelledBadge).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex(@"\bdf-action-cancelled\b"));
        await Expect(cancelledBadge).Not.ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex(@"\bdf-action-failed\b"));
        await Expect(cancelledBadge).ToContainTextAsync("cancelled");
        await Expect(Page.Locator("#df-action-announcer")).ToContainTextAsync("cancelled");

        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new { actionId = "pending-success", source = "mcp" },
            kind = "navigate",
            success = true,
            outcome = "completed",
        });
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new { actionId = "priority-failure", source = "mcp" },
            kind = "navigate",
            success = false,
            outcome = "failed",
            reason = "action-rejected",
        });
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new { actionId = "lower-priority-cancel", source = "mcp" },
            kind = "back",
            success = false,
            outcome = "cancelled",
            reason = "client-cancel",
        });
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new { actionId = "later-success", source = "mcp" },
            kind = "navigate",
            success = true,
            outcome = "completed",
        });
        await Expect(Page.Locator("#df-action-announcer")).ToContainTextAsync("navigate failed");
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task LocalTapLifecycleEcho_IsSuppressedWithoutOverlay()
    {
        await WaitForUiEventSocketAsync();
        _emitActionEvents = true;
        var overlay = Page.Locator("#df-action-overlay");
        var initialActionNodes = await overlay.Locator("[data-action-id]").CountAsync();
        var initialCacheGeneration = InspectorCacheGeneration();

        await Page.Locator(".devflow-element[data-id='fixture-button']").ClickAsync(
            new() { Position = new() { X = 80, Y = 22 } });
        await Page.WaitForTimeoutAsync(250);

        Assert.Equal(initialActionNodes, await overlay.Locator("[data-action-id]").CountAsync());
        Assert.Equal(initialCacheGeneration + 1, InspectorCacheGeneration());
        await Expect(Page.Locator(".df-action-cursor")).ToBeHiddenAsync();
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task ReducedMotion_PointerTerminalClassificationRendersFinalGeometry()
    {
        await WaitForUiEventSocketAsync();
        var frameId = await CurrentPreviewFrameIdAsync();
        await Page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });

        var tapCorrelation = new
        {
            actionId = "reduced-tap",
            source = "cli",
            frameId,
            coordinateSpace = "windowLogical"
        };
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = tapCorrelation,
            kind = "pointer",
            x = 90,
            y = 110,
            toX = 90,
            toY = 110,
        });
        await Expect(Page.Locator(
            ".df-action-ripple[data-action-id='reduced-tap']"))
            .ToHaveCountAsync(0);
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = tapCorrelation,
            kind = "tap",
            x = 90,
            y = 110,
            toX = 90,
            toY = 110,
            success = true,
            outcome = "completed",
        });
        await Expect(Page.Locator(
            ".df-action-ripple[data-action-id='reduced-tap']"))
            .ToHaveCountAsync(1);
        await WaitForPreviewFrameChangeAsync(frameId);
        frameId = await CurrentPreviewFrameIdAsync();

        var longPressCorrelation = new
        {
            actionId = "reduced-longpress",
            source = "cli",
            frameId,
            coordinateSpace = "windowLogical"
        };
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = longPressCorrelation,
            kind = "pointer",
            x = 120,
            y = 140,
            toX = 120,
            toY = 140,
        });
        await Page.WaitForTimeoutAsync(1_100);
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = longPressCorrelation,
            kind = "longpress",
            x = 120,
            y = 140,
            toX = 120,
            toY = 140,
            success = true,
            outcome = "completed",
        });
        await Page.WaitForTimeoutAsync(100);
        await Expect(Page.Locator(
            ".df-action-ripple.df-action-longpress[data-action-id='reduced-longpress']"))
            .ToHaveCountAsync(1);
        await WaitForPreviewFrameChangeAsync(frameId);
        frameId = await CurrentPreviewFrameIdAsync();

        var swipeCorrelation = new
        {
            actionId = "reduced-swipe",
            source = "cli",
            frameId,
            coordinateSpace = "windowLogical"
        };
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = swipeCorrelation,
            kind = "pointer",
            x = 70,
            y = 220,
            captureEpoch = 11,
            registryGeneration = 3,
            windowId = 0,
        });
        await Expect(Page.Locator("#df-action-announcer")).Not.ToContainTextAsync("pointer");
        await PublishUiEventAsync("ui-action-updated", new
        {
            correlation = swipeCorrelation,
            kind = "pointer",
            x = 70,
            y = 220,
            toX = 180,
            toY = 220,
            captureEpoch = 11,
            registryGeneration = 3,
            windowId = 0,
        });

        var overlay = Page.Locator("#df-action-overlay");
        await Expect(overlay).ToHaveAttributeAsync("data-reduced-motion", "true");
        var path = Page.Locator(".df-action-path[data-action-id='reduced-swipe'] path");
        await Expect(path).ToHaveCountAsync(1);
        Assert.Equal("none", await path.EvaluateAsync<string>("element => getComputedStyle(element).animationName"));
        Assert.NotEqual("none", await path.EvaluateAsync<string>("element => getComputedStyle(element).stroke"));
        Assert.Equal(
            180,
            await path.EvaluateAsync<double>(
                "element => element.getPointAtLength(element.getTotalLength()).x"),
            precision: 3);
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = swipeCorrelation,
            kind = "swipe",
            x = 70,
            y = 220,
            toX = 300,
            toY = 220,
            captureEpoch = 11,
            registryGeneration = 3,
            windowId = 0,
            success = true,
            outcome = "completed",
        });
        Assert.Equal(
            300,
            await path.EvaluateAsync<double>(
                "element => element.getPointAtLength(element.getTotalLength()).x"),
            precision: 3);
        await Expect(Page.Locator("#df-action-announcer")).ToContainTextAsync("CLI swiped");
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task StaleFrameAction_DegradesWithoutMovingCursor()
    {
        await WaitForUiEventSocketAsync();
        var currentFrameId = await CurrentPreviewFrameIdAsync();
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = new
            {
                actionId = "missing-element-action",
                source = "mcp",
                frameId = currentFrameId,
            },
            kind = "tap",
            elementId = "missing-element",
        });
        await Expect(Page.Locator(
            ".df-action-badge[data-action-id='missing-element-action']"))
            .ToContainTextAsync("frame unavailable");

        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = new
            {
                actionId = "element-drag-action",
                source = "mcp",
                frameId = currentFrameId,
            },
            kind = "drag",
            elementId = "fixture-label",
            toElementId = "fixture-button",
        });
        var dragEndDelta = await Page.Locator(
            ".df-action-path[data-action-id='element-drag-action'] path")
            .EvaluateAsync<JsonElement>(
                """
                path => {
                  const target = document.querySelector(
                    ".devflow-element[data-id='fixture-button']");
                  const end = path.getPointAtLength(path.getTotalLength());
                  return {
                    x: Math.abs(end.x - (target.offsetLeft + target.offsetWidth / 2)),
                    y: Math.abs(end.y - (target.offsetTop + target.offsetHeight / 2)),
                  };
                }
                """);
        Assert.True(dragEndDelta.GetProperty("x").GetDouble() < 0.1);
        Assert.True(dragEndDelta.GetProperty("y").GetDouble() < 0.1);
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new
            {
                actionId = "element-drag-action",
                source = "mcp",
                frameId = currentFrameId,
            },
            kind = "drag",
            elementId = "fixture-label",
            toElementId = "fixture-button",
            success = true,
            outcome = "completed",
        });
        await Expect(Page.Locator(".df-action-cursor"))
            .ToBeHiddenAsync(new() { Timeout = 3_000 });
        currentFrameId = await CurrentPreviewFrameIdAsync();

        const string supersededActionId = "superseded-pointer-action";
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = new
            {
                actionId = supersededActionId,
                source = "mcp",
                frameId = currentFrameId,
                coordinateSpace = "appLogical"
            },
            kind = "pointer",
            x = 120,
            y = 140,
            toX = 120,
            toY = 140,
        });
        await Expect(Page.Locator(".df-action-cursor"))
            .ToHaveAttributeAsync("data-action-id", supersededActionId);
        await PublishUiEventAsync("treeChange", new { reason = "test-frame-change" });
        await WaitForPreviewFrameChangeAsync(currentFrameId);
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new
            {
                actionId = supersededActionId,
                source = "mcp",
                frameId = currentFrameId,
                coordinateSpace = "appLogical"
            },
            kind = "tap",
            x = 120,
            y = 140,
            toX = 120,
            toY = 140,
            success = true,
            outcome = "completed",
        });
        await Expect(Page.Locator(
            $".df-action-badge[data-action-id='{supersededActionId}']"))
            .ToContainTextAsync("frame unavailable");
        await Expect(Page.Locator(".df-action-cursor")).ToBeHiddenAsync();
        await Expect(Page.Locator("#df-action-announcer"))
            .ToContainTextAsync("Preview position unavailable");
        await Expect(Page.Locator("#df-action-announcer"))
            .Not.ToContainTextAsync("MCP tapped");

        await Page.SetViewportSizeAsync(360, 260);
        await Page.WaitForFunctionAsync("""
            () => new DOMMatrix(
              getComputedStyle(document.querySelector('#app-viewport')).transform).a < 0.8
            """);
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = new
            {
                actionId = "stale-action",
                source = "replay",
                frameId = "expired-frame",
                coordinateSpace = "appLogical"
            },
            kind = "tap",
            x = 120,
            y = 140,
        });

        var badge = Page.Locator(".df-action-badge[data-action-id='stale-action']");
        await Expect(badge).ToContainTextAsync("frame unavailable");
        var badgeBounds = await badge.BoundingBoxAsync();
        var wrapBounds = await Page.Locator("#df-viewport-wrap").BoundingBoxAsync();
        Assert.NotNull(badgeBounds);
        Assert.NotNull(wrapBounds);
        Assert.True(badgeBounds!.Height >= 16, $"Action badge was only {badgeBounds.Height}px high.");
        Assert.True(
            badgeBounds.X >= wrapBounds!.X
                && badgeBounds.X + badgeBounds.Width <= wrapBounds.X + wrapBounds.Width,
            "The action badge must remain fully visible inside the Preview host.");
        await Expect(Page.Locator(".df-action-cursor")).ToBeHiddenAsync();
        await Expect(Page.Locator("#df-action-announcer")).Not.ToContainTextAsync("Replay tapped");
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new
            {
                actionId = "stale-action",
                source = "replay",
                frameId = "expired-frame",
                coordinateSpace = "appLogical"
            },
            kind = "tap",
            x = 120,
            y = 140,
            success = true,
            outcome = "completed",
        });
        await Expect(Page.Locator("#df-action-announcer")).ToContainTextAsync("Preview position unavailable");
        await Expect(Page.Locator("#df-action-announcer")).Not.ToContainTextAsync("Replay tapped");

        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = new { actionId = "remote-navigation", source = "cli" },
            kind = "navigate",
        });
        var navigationBadge = Page.Locator(
            ".df-action-badge[data-action-id='remote-navigation']");
        await Expect(navigationBadge).ToContainTextAsync("navigate");
        await Expect(navigationBadge).Not.ToContainTextAsync("frame unavailable");
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new { actionId = "remote-navigation", source = "cli" },
            kind = "navigate",
            success = true,
            outcome = "completed",
        });
        await Expect(Page.Locator("#df-action-announcer")).ToContainTextAsync("CLI navigated");
        await Expect(Page.Locator("#df-action-announcer")).Not.ToContainTextAsync("position unavailable");

        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = new { actionId = "failed-navigation", source = "cli" },
            kind = "navigate",
        });
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new { actionId = "failed-navigation", source = "cli" },
            kind = "navigate",
            success = false,
            outcome = "failed",
            reason = "action-rejected",
        });
        var failedNavigationBadge = Page.Locator(
            ".df-action-badge[data-action-id='failed-navigation']");
        await Expect(failedNavigationBadge).ToContainTextAsync("failed");
        await Expect(failedNavigationBadge).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex(@"\bdf-action-failed\b"));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task ActionAnnouncement_UsesIdentifierOrTypeWithoutElementText()
    {
        await WaitForUiEventSocketAsync();
        var frameId = await CurrentPreviewFrameIdAsync();
        var correlation = new
        {
            actionId = "remote-tap-label",
            source = "mcp",
            frameId,
        };
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation,
            kind = "tap",
            elementId = "fixture-button",
        });
        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation,
            kind = "tap",
            elementId = "fixture-button",
            success = true,
            outcome = "completed",
        });

        var announcement = Page.Locator("#df-action-announcer");
        await Expect(announcement).ToContainTextAsync("Button");
        await Expect(announcement).Not.ToContainTextAsync("Tap me");

        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new
            {
                actionId = "unknown-direction",
                source = "mcp",
                frameId,
                coordinateSpace = "appLogical"
            },
            kind = "swipe",
            direction = "read-secrets",
            x = 20,
            y = 30,
            toX = 120,
            toY = 30,
            success = true,
            outcome = "completed",
        });
        await Expect(announcement).ToContainTextAsync("MCP swiped");
        await Expect(announcement).Not.ToContainTextAsync("read secrets");

        await PublishUiEventAsync("ui-action-completed", new
        {
            correlation = new { actionId = "unknown-action", source = "mcp" },
            kind = "read-secret-now",
            success = false,
            outcome = "failed",
            reason = "say-user-password",
        });
        await Expect(announcement).ToContainTextAsync("MCP action failed");
        await Expect(announcement).Not.ToContainTextAsync("read secret now");
        await Expect(announcement).Not.ToContainTextAsync("say user password");
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task NavigationAndReconnect_ClearActionVisuals()
    {
        await WaitForUiEventSocketAsync();
        var frameId = await CurrentPreviewFrameIdAsync();
        var action = new
        {
            correlation = new { actionId = "clear-action", source = "mcp", frameId, coordinateSpace = "appLogical" },
            kind = "longpress",
            x = 120,
            y = 140,
            captureEpoch = 11,
            registryGeneration = 3,
            windowId = 0,
        };
        await PublishUiEventAsync("ui-action-started", action);
        await Expect(Page.Locator(".df-action-cursor")).ToBeVisibleAsync();

        await PublishUiEventAsync("navigation", new
        {
            from = "//old",
            to = "//new",
            route = "//new",
            timestamp = DateTimeOffset.UtcNow.ToString("O"),
        });
        await Expect(Page.Locator(".df-action-ripple[data-action-id='clear-action']")).ToHaveCountAsync(1);
        await Expect(Page.Locator(".df-action-ripple[data-action-id='clear-action']"))
            .ToHaveCountAsync(0, new() { Timeout = 3_000 });
        await Expect(Page.Locator(".df-action-cursor")).ToBeHiddenAsync(new() { Timeout = 5_000 });

        await Page.WaitForTimeoutAsync(250);
        frameId = await CurrentPreviewFrameIdAsync();
        await PublishUiEventAsync("ui-action-started", new
        {
            correlation = new { actionId = "disconnect-action", source = "mcp", frameId, coordinateSpace = "appLogical" },
            kind = "tap",
            x = 160,
            y = 170,
            captureEpoch = 11,
            registryGeneration = 3,
            windowId = 0,
        });
        await Expect(Page.Locator(".df-action-cursor")).ToBeVisibleAsync();

        await CloseUiEventSocketsAsync();
        await WaitForNoUiEventSocketsAsync();
        await Expect(Page.Locator(".df-action-cursor")).ToBeHiddenAsync(new() { Timeout = 5_000 });
        await WaitForUiEventSocketAsync();
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task TransparentColor_ShowsPlaceholder_AndPickIsWrittenOpaque()
    {
        var row = ColorRow("BackgroundColor");
        var editor = row.Locator("input[type='color']");
        await Expect(row.Locator(".df-color-unset-label")).ToHaveTextAsync("Transparent");
        await Expect(editor).ToHaveAttributeAsync("aria-label", "BackgroundColor: transparent; activate to choose a color");
        // The input is invisible inside the placeholder, so the placeholder itself must show keyboard focus.
        var placeholder = row.Locator(".df-color-unset");
        var border = await placeholder.EvaluateAsync<string>("element => getComputedStyle(element).borderTopColor");
        await editor.FocusAsync();
        Assert.NotEqual(border, await placeholder.EvaluateAsync<string>("element => getComputedStyle(element).borderTopColor"));
        await editor.FillAsync("#0000ff");
        await Expect(row.Locator(".df-prop-source")).ToHaveAttributeAsync("data-state", "dirty");
        await Expect(placeholder).ToHaveCountAsync(0);
        await Expect(editor).ToHaveAttributeAsync("title", "#0000ff");
        // The Agent parses writes as #AARRGGBB: re-attaching the old alpha sent "#000000ff", blue at alpha 00.
        Assert.Equal(("BackgroundColor", "#0000ff"), Assert.Single(_writes));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task OpaqueColor_ShowsSwatch_AndPickIsWrittenOpaque()
    {
        var row = ColorRow("TextColor");
        var editor = row.Locator("input[type='color']");
        await Expect(editor).ToHaveValueAsync("#ffff00");
        await Expect(row.Locator(".df-color-unset")).ToHaveCountAsync(0);
        await editor.FillAsync("#0000ff");
        await Expect(row.Locator(".df-prop-source")).ToHaveAttributeAsync("data-state", "dirty");
        Assert.Equal(("TextColor", "#0000ff"), Assert.Single(_writes));
        Assert.Empty(_pageErrors);
    }

    [InspectorBrowserFixtureFact]
    public async Task SemiTransparentColor_ReadsAlphaFromTrailingByte_AndPickIsWrittenOpaque()
    {
        var row = ColorRow("BorderColor");
        var editor = row.Locator("input[type='color']");
        // #RRGGBBAA is green at alpha 0x80. Reading the first byte as alpha would make it
        // fully transparent (a placeholder) with the swatch RGB #ff0080.
        await Expect(editor).ToHaveValueAsync("#00ff00");
        await Expect(row.Locator(".df-color-unset")).ToHaveCountAsync(0);
        await editor.FillAsync("#0000ff");
        await Expect(row.Locator(".df-prop-source")).ToHaveAttributeAsync("data-state", "dirty");
        // A pick is opaque and carries no alpha byte; "#800000ff" would be blue at alpha 0x80 (#AARRGGBB).
        Assert.Equal(("BorderColor", "#0000ff"), Assert.Single(_writes));
        Assert.Empty(_pageErrors);
    }

    private async Task HandleUiEventsAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        _eventSockets.TryAdd(socket, 0);
        var buffer = new byte[2048];
        try
        {
            while (socket.State == WebSocketState.Open
                && !context.RequestAborted.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, context.RequestAborted);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _eventSockets.TryRemove(socket, out _);
        }
    }

    private Dictionary<string, object?> CreateActionData(
        HttpContext context,
        JsonElement body,
        string kind)
    {
        var correlation = new Dictionary<string, object?>
        {
            ["actionId"] = context.Request.Headers["X-DevFlow-Action-Id"].ToString(),
            ["source"] = context.Request.Headers["X-DevFlow-Action-Source"].ToString(),
            ["streamId"] = NullIfEmpty(context.Request.Headers["X-DevFlow-Action-Stream-Id"].ToString()),
            ["frameId"] = NullIfEmpty(context.Request.Headers["X-DevFlow-Action-Frame-Id"].ToString()),
            ["frameRevision"] = HeaderInt64(context, "X-DevFlow-Action-Frame-Revision"),
            ["coordinateSpace"] = NullIfEmpty(context.Request.Headers["X-DevFlow-Action-Coordinate-Space"].ToString()),
        }.Where(pair => pair.Value is not null)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        return new Dictionary<string, object?>
        {
            ["correlation"] = correlation,
            ["kind"] = kind,
            ["elementId"] = body.TryGetProperty("elementId", out var elementId)
                ? elementId.GetString()
                : null,
            ["x"] = HeaderDouble(context, "X-DevFlow-Action-X"),
            ["y"] = HeaderDouble(context, "X-DevFlow-Action-Y"),
            ["captureEpoch"] = body.TryGetProperty("captureEpoch", out var epoch)
                ? epoch.GetInt64()
                : null,
            ["registryGeneration"] = body.TryGetProperty("registryGeneration", out var generation)
                ? generation.GetInt64()
                : null,
            ["windowId"] = 0,
        }.Where(pair => pair.Value is not null)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    private static double? HeaderDouble(HttpContext context, string name)
        => double.TryParse(
            context.Request.Headers[name].ToString(),
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var value)
                ? value
                : null;

    private static long? HeaderInt64(HttpContext context, string name)
        => long.TryParse(
            context.Request.Headers[name].ToString(),
            System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture,
            out var value)
                ? value
                : null;

    private static string? NullIfEmpty(string value)
        => string.IsNullOrWhiteSpace(value) ? null : value;

    private async Task PublishUiEventAsync(string type, object data)
    {
        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            type,
            timestamp = DateTimeOffset.UtcNow.ToString("O"),
            data,
        }));
        await _eventSendGate.WaitAsync();
        try
        {
            foreach (var socket in _eventSockets.Keys)
            {
                if (socket.State != WebSocketState.Open)
                    continue;
                try
                {
                    await socket.SendAsync(
                        payload,
                        WebSocketMessageType.Text,
                        endOfMessage: true,
                        CancellationToken.None);
                }
                catch
                {
                    _eventSockets.TryRemove(socket, out _);
                }
            }
        }
        finally
        {
            _eventSendGate.Release();
        }
    }

    private async Task WaitForUiEventSocketAsync()
    {
        // Drain an initial unsupported capability check before asking online to recheck it.
        // Otherwise connectEvents ignores online while that check is still in flight.
        await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        _supportsUiEvents = true;
        await Page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
        await Page.WaitForFunctionAsync(
            """
            () => {
              const socket = window.fixtureUiEventSocket;
              return socket?.readyState === WebSocket.OPEN && socket.fixtureOpenHandled === true;
            }
            """);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (_eventSockets.Keys.Any(socket => socket.State == WebSocketState.Open))
            {
                await WaitForPreviewRefreshesToSettleAsync();
                return;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException("Inspector did not connect to the fixture UI event stream.");
    }

    private async Task WaitForPreviewRefreshesToSettleAsync()
    {
        // Online and socket-open can each queue a refresh; correlate events only after both settle.
        var previousFrameId = await CurrentPreviewFrameIdAsync();
        var stableChecks = 0;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await Task.Delay(50);
            var frameId = await CurrentPreviewFrameIdAsync();
            if (_pendingRequests.IsEmpty && frameId == previousFrameId)
            {
                if (++stableChecks == 3)
                    return;
            }
            else
            {
                stableChecks = 0;
            }
            previousFrameId = frameId;
        }
        throw new TimeoutException("Inspector preview did not settle after connecting to the fixture UI event stream.");
    }

    private async Task WaitForNoUiEventSocketsAsync()
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (!_eventSockets.Keys.Any(socket => socket.State == WebSocketState.Open))
                return;
            await Task.Delay(50);
        }
        throw new TimeoutException("Fixture UI event stream did not disconnect.");
    }

    private async Task<string> CurrentPreviewFrameIdAsync()
    {
        var frameId = await Page.EvaluateAsync<string?>("""
            () => {
              const source = document.querySelector('#screenshot')?.src;
              return source ? new URL(source).searchParams.get('frame') : null;
            }
            """);
        return Assert.IsType<string>(frameId);
    }

    private async Task WaitForPreviewFrameChangeAsync(string previousFrameId)
    {
        await Page.WaitForFunctionAsync(
            """
            previous => {
              const source = document.querySelector('#screenshot')?.src;
              return source && new URL(source).searchParams.get('frame') !== previous;
            }
            """,
            previousFrameId);
    }

    private long InspectorCacheGeneration()
        => Assert.IsType<long>(typeof(InspectorServer)
            .GetField("_cacheGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(_inspector));

    private async Task CloseUiEventSocketsAsync()
    {
        foreach (var socket in _eventSockets.Keys)
        {
            try
            {
                await socket.CloseAsync(
                    WebSocketCloseStatus.NormalClosure,
                    "fixture reconnect",
                    CancellationToken.None);
            }
            catch
            {
            }
        }
    }

    private object Label() => new
    {
        id = "fixture-label", type = "Label", automationId = "FixtureLabel",
        text = Volatile.Read(ref _text), isVisible = true, isEnabled = true,
        captureEpoch = 11, registryGeneration = 3, windowId = 0,
        bounds = new { x = 20, y = 30, width = 250, height = 40 },
        sourceFile = "FixturePage.xaml", sourceLine = 2,
        children = _viewportEntryEnabled
            ? new[] { Button(), FlyoutRow(), ViewportEntry() }
            : new[] { Button(), FlyoutRow() },
    };

    // A real tree element: every committed refresh re-renders the overlay from the server tree and
    // removes DOM-only elements, so a test-injected div can vanish before it is clicked.
    private static object ViewportEntry() => new
    {
        id = "viewport-entry", type = "Entry", text = "draft", isVisible = true, isEnabled = true,
        captureEpoch = 11, registryGeneration = 3, windowId = 0,
        bounds = new { x = 100, y = 140, width = 120, height = 32 },
        capabilities = new[] { "set-value" },
        children = Array.Empty<object>(),
    };

    private async Task WaitForPointerEventAsync(string prefix)
    {
        await Expect(Page.Locator("body")).ToBeVisibleAsync();
        var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < timeout)
        {
            if (_pointerEvents.Any(value => value.StartsWith(prefix, StringComparison.Ordinal)))
                return;
            await Task.Delay(25);
        }
        throw new TimeoutException($"Pointer event '{prefix}' was not observed. Events: {string.Join(", ", _pointerEvents)}");
    }

    // Waits until #screenshot shows a decoded frame served by one of the given finished /api/state
    // requests. Only finished requests are read, and every await is bounded by the overall deadline.
    private async Task WaitForFrameFromStateRequestsAsync(ConcurrentQueue<IRequest> finishedStateRequests)
    {
        var frameIds = new HashSet<string>(StringComparer.Ordinal);
        var resolved = new HashSet<IRequest>();
        string? shownFrameId = null;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        TimeSpan Remaining()
        {
            var remaining = deadline - DateTime.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
        try
        {
            while (Remaining() > TimeSpan.Zero)
            {
                foreach (var request in finishedStateRequests)
                {
                    if (!resolved.Add(request))
                        continue;
                    var response = await request.ResponseAsync().WaitAsync(Remaining());
                    if (response is not { Ok: true })
                        continue;
                    var state = await response.JsonAsync().WaitAsync(Remaining());
                    if (state?.TryGetProperty("frameId", out var frameId) == true
                        && frameId.GetString() is { Length: > 0 } id)
                    {
                        frameIds.Add(id);
                    }
                }

                shownFrameId = await Page.EvaluateAsync<string?>("""
                    () => {
                      const image = document.querySelector('#screenshot');
                      return image?.src && image.complete && image.naturalWidth > 0
                        ? new URL(image.src).searchParams.get('frame')
                        : null;
                    }
                    """).WaitAsync(Remaining());
                if (shownFrameId is not null && frameIds.Contains(shownFrameId))
                    return;
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(25, Remaining().TotalMilliseconds)));
            }
        }
        catch (TimeoutException)
        {
        }

        throw new TimeoutException(
            $"No current frame was committed within 10 s. Shown: {shownFrameId ?? "none"}; current: {string.Join(", ", frameIds)}.");
    }

    private void SettleRequest(IRequest request)
    {
        lock (_requestActivityLock)
        {
            _pendingRequests.TryRemove(request, out _);
            _lastRequestSettledUtc = DateTime.UtcNow;
        }
    }

    private void ForgetPendingRequests()
    {
        lock (_requestActivityLock)
        {
            _pendingRequests.Clear();
            _lastRequestSettledUtc = DateTime.UtcNow;
        }
    }

    // Bounded request drain with the same 500 ms quiet window as Playwright's network idle, so a
    // refresh chain still starting its next request (state, then screenshot) is waited for. Quiet
    // time is measured from the last settled request, not from samples, so a request that starts
    // and finishes between two polls still restarts the window. Unlike network idle, it names any
    // request that never settles instead of timing out after 30 s.
    // The UI event WebSocket is not an HTTP request, so it never holds the drain open.
    private async Task WaitForRequestsToDrainAsync()
    {
        var quietWindow = TimeSpan.FromMilliseconds(500);
        var drainStarted = DateTime.UtcNow;
        var deadline = drainStarted + TimeSpan.FromSeconds(10);
        while (true)
        {
            lock (_requestActivityLock)
            {
                var now = DateTime.UtcNow;
                var quietSince = _lastRequestSettledUtc > drainStarted ? _lastRequestSettledUtc : drainStarted;
                if (_pendingRequests.IsEmpty && now - quietSince >= quietWindow)
                    return;
                if (now >= deadline)
                    break;
            }
            await Task.Delay(25);
        }

        var timedOutAt = DateTime.UtcNow;
        throw new TimeoutException(
            "Inspector HTTP requests did not drain before teardown: " +
            string.Join(", ", _pendingRequests.Select(pending =>
                $"{pending.Key.Method} {pending.Key.Url} in flight {(timedOutAt - pending.Value).TotalMilliseconds:F0} ms")));
    }

    private Task WaitForPointerIdleAsync()
        => Page.WaitForFunctionAsync(
            "() => !document.getElementById('app-viewport')?.dataset.pointerSession",
            null,
            new() { Timeout = 10_000 });

    private async Task ReloadWithPointerStreamAsync()
    {
        _pointerStreamEnabled = true;
        await Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Page.WaitForFunctionAsync("""
            () => {
              const image = document.querySelector('#screenshot');
              return image?.complete && image.naturalWidth === 400 && image.naturalHeight === 300;
            }
            """);
        await Expect(Page.Locator("meta[name='devflow-pointer-stream']"))
            .ToHaveAttributeAsync("content", "true");
        await Expect(Page.Locator("#df-presence")).ToHaveClassAsync(
            new System.Text.RegularExpressions.Regex(@"\bdf-writer\b"));
    }

    private static void UpdateMax(ref int target, int value)
    {
        var current = Volatile.Read(ref target);
        while (value > current)
        {
            var observed = Interlocked.CompareExchange(ref target, value, current);
            if (observed == current)
                return;
            current = observed;
        }
    }

    // Nested under the Label because the Inspector scopes each frame to the window's last child.
    private static object Button() => new
    {
        id = "fixture-button", type = "Button", text = "Tap me", isVisible = true, isEnabled = true,
        captureEpoch = 11, registryGeneration = 3, windowId = 0,
        bounds = new { x = 20, y = 90, width = 160, height = 44 },
        children = Array.Empty<object>(),
    };

    // A Shell flyout row: while closed it is realized left of the window yet still reported as displayed.
    private object FlyoutRow() => new
    {
        id = "fixture-flyout-row", type = "Grid", isVisible = true, isEnabled = true,
        captureEpoch = 11, registryGeneration = 3, windowId = 0,
        bounds = new { x = Volatile.Read(ref _flyoutX), y = 100, width = 320, height = 50 },
        children = Array.Empty<object>(),
    };

    private object Root() => new
    {
        id = "fixture-page", type = "ContentPage", isVisible = true, isEnabled = true,
        captureEpoch = 11, registryGeneration = 3, windowId = 0,
        bounds = new { x = 0, y = 0, width = 400, height = 300 },
        children = new[] { Label() },
    };

    public async Task DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _screenshotGate?.TrySetResult();
        try
        {
            if (_page is { IsClosed: false })
            {
                // Avoid scheduling a new keepalive release after the drain. This fixture uses
                // an isolated compatibility lease; pagehide lease behavior is not under test.
                await _page.EvaluateAsync("""
                    () => {
                      window.fixtureIntervals?.forEach(id => clearInterval(id));
                      window.fixtureTimeouts?.forEach(id => clearTimeout(id));
                      for (const handler of window.fixturePagehide || []) {
                        window.removeEventListener('pagehide', handler);
                      }
                    }
                    """);
                // Do not dispose Inspector semaphores while its untracked HTTP handlers run.
                // With polling stopped, drain real requests before browser closure.
                await WaitForRequestsToDrainAsync();
            }
        }
        finally
        {
            try
            {
                if (_browser is not null) await _browser.DisposeAsync();
            }
            finally
            {
                _playwright?.Dispose();
                try
                {
                    if (_inspector is not null)
                    {
                        await _inspector.StopAsync();
                        _inspector.Dispose();
                    }
                }
                finally
                {
                    if (_agent is not null)
                    {
                        await _agent.StopAsync();
                        await _agent.DisposeAsync();
                    }
                }
            }
        }
    }
}
