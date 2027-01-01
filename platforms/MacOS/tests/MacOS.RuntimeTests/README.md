# Shared AppKit runtime tests

This is the renamed/generalized `LayoutRegressionTests` application, not a second
test app. Portable `MacOS.Tests` multi-targets `net10.0` and `net11.0`.
Native scenarios share one executable, project, process bootstrap and CI runner.
Every launch selects exactly one registered scenario in a fresh process.

The dialog scenarios replace the standalone `AlertRegistrationProbe` app:
`dialog-registration` checks the public typed subscription on MAUI 11 plus the
isolated AppKit compatibility proxy and singleton registration on MAUI 10.
`dialogs` runs on the newest MAUI 10 and 11 releases, first restoring only the legacy registration logic to
prove the missing service in a real window, then verifying fixed native action
sheets, prompts and alerts with visible-sheet captures and typed task results.
A timeout is a failure, not accepted baseline evidence.

The `shell-sections` baseline keeps `ShellHandler` and `ShellItemHandler` pinned
to `23ea45e98b84bfbf9dd00f4859fd4cf30d44120d`. Its `ShellSectionHandler` overlay
restores that revision's no-op `MapCurrentItem` with an exact replacement while
retaining the equivalent explicit parent traversal needed by MAUI 11, where the
old `FindParentOfType` extension is unavailable. The same concrete regression
sentinel and all 59 fixed assertions remain required.

| Scenario | Cases | Before/fixed behavior |
|---|---|---|
| `layout` | 6 | Exact missing native child failure / add, insert, replace, remove, clear, re-add |
| `contentview-clipping` | 19 | Missing bounds clip and transform redraw / clipping toggles, pan/zoom, translated fresh text, nested controls, Entry replacement, redraw cost, scale-only visibility and extent, native owner relayout, scaled collections, composite scroll cost and layout changes, Auto Layout toolbar geometry, autoresizing, scale/anchor resets, logical resizes of autoresizing children, nonuniform scale, combined rotation/mirroring with translation, and zero/collapsed transitions (200 assertions) |
| `scrollview-measure` | 7 | Horizontal ScrollView in an Auto row measured 0 tall / content-height horizontal scroller, MaximumHeightRequest clamp, star-row fill, wrapping content within WidthRequest, WidthRequest clamped by a smaller MaximumWidthRequest or larger MinimumWidthRequest, padding (17 assertions) |
| `collection-view-grid` | 4 | Incorrect composed-card measurements and grid rows / tall cards, live Span changes, resize remeasurement, and spanning headers (8 assertions) |
| `collection-view-async` | 7 | Zero-height content-sized list in Shell and an outer ScrollView / async row measurements and compositor glyphs, post-measure row resizing, layout convergence, constrained virtualization/internal scrolling, and min/max/explicit sizing, and measure/arrange convergence when an explicit width or a margined MaximumWidthRequest is narrower than the constraint, and remeasurement after an empty horizontal list is flipped to vertical before async rows arrive |
| `templates-collection` | 5 | Templated RadioButton, IndicatorTemplate, CollectionView Header/Footer BindingContext, and VSM Selected/Normal selection broken (baseline restores the pre-fix handlers from the pinned commit) / templated NSButton RadioButtons with accessibility, View -> text returning to the native radio and template-swap cleanup; IndicatorTemplate A->B->null, same-length rebind and a custom IndicatorLayout; Header/Footer BindingContext + dynamic measure; VSM/equal-item/fixed-array selection + disconnect cleanup; recycled-row selection, Header/Footer scrolled out and back, Header handler lifecycle, and an EmptyViewTemplate selector (37 assertions) |
| `shell-sections` | 1 | Lazy route target missing / section and content switching, dynamic insertion and handler lifecycle (59 assertions) |
| `shell-flyout` | 17 | A collapsed Flyout sidebar has no toggle-sidebar toolbar item to reopen it / Flyout starts closed with AppKit's toggle-sidebar item leading the toolbar; the toggle, View ▸ Show Sidebar (Control-Command-S, retitled Hide Sidebar) and dragging the divider closed update `FlyoutIsPresented`, which collapses and expands the sidebar in turn; a `FlyoutWidth` set while collapsed applies on the next native or programmatic expansion without laying the page out at a hidden width, and a dragged width is kept and the divider can be dragged again after reopening; a fixed-width (`IsSidebarResizable=false`) sidebar follows runtime `FlyoutWidth` open and collapsed; Locked cannot collapse and has no toggle or menu command, Disabled stays hidden, live switches back to Flyout restore both, and a default View menu follows Edit; a page-level `Shell.FlyoutBehavior` override, after which the sidebar's earlier open or closed state (or one the app set during it) returns unless the Shell itself forced Locked or Disabled meanwhile, also when the override is in effect at binding; Locked/Disabled write `FlyoutIsPresented` back in both round trips and when it is set from code; an explicitly placed toggle follows the behavior; with a utility panel key the command acts on the main Shell window, not the first one, and is disabled with no eligible window; rebinding the handler between Disabled, Locked and Flyout Shells without touching the previous Shell, and with the new Shell's own width and resizability; the custom (`UseNativeSidebar=false`) sidebar reopens and is dragged with its header and rows arranged at the sidebar width; a held width clamped to 150-400 and aligned to the display's pixels, released for dragging after reopening; `IncludeDefaultViewMenu=false` (138 assertions) |
| `shell-flyout-background` | 8 | The sidebar material covers `Shell.FlyoutBackgroundColor` under the title bar / a DynamicResource FlyoutBackgroundColor fills the whole custom sidebar column, the strip under the traffic lights included, in light and after a live dark theme switch; a gradient `FlyoutBackground` wins over the color top to bottom; emptying the assigned gradient's stops falls back to the color and changing an assigned SolidColorBrush's Color repaints, also after an equal brush replaces it; a gradient emptied on a worker thread repaints on the main thread; clearing both brings the material back; a native source-list Flyout sidebar opened after starting collapsed; a disconnected handler reused for another Shell paints its new sidebar (18 assertions) |
| `shell-flyout-reopen-width` | 4 | A Flyout sidebar collapsed again while the toggle animates it open reopens at its partly opened width (the 150 pt minimum) from then on / after the toggle or FlyoutIsPresented interrupts the reopening, in a window narrowed from Locked to Flyout, the toggle and FlyoutIsPresented reopen it at FlyoutWidth, and a dragged width is the one kept; it can still be dragged afterwards; a FlyoutWidth set while it reopens is the width kept (9 assertions) |
| `dialog-registration` | 1 | Typed MAUI 11 subscription or isolated MAUI 10 proxy, with singleton registration |
| `essentials-registration` | 4 | Automatic AppKit Essentials registration, explicit calls before, after, and twice without replacing app overrides, and MAUI 10 view capture with an app-provided `IScreenshot` |
| `dialogs` | 3 | Missing consumed subscription / native action sheets, prompts and alerts |
| `window-page-reset` | 1 | Native button opens nested modal sheets, then resets Window.Page and verifies both sheets and MAUI modal state are cleared through the GA modal platform contract |
| `picker` | 19 | Unselected null-title Picker displays January / selection, title, items and native activation transitions |
| `background-reset` | 4 | Cleared Grid background keeps its colour / direct clears, DataTrigger exit, ContentView, Picker and ImageButton (10 assertions) |
| `border-rendering` | 19 | Re-measured Border, half-clipped stroke and ignored Path `Aspect` (one combined baseline) / parent-kept measure through a plain content host, gradient background masked to the shape, stroke inset, gradient stroke, unclipped Shadow with clipped content, Frame border/corners/background/HasShadow and BorderColor re-inset, Ellipse clip origin, Path `Aspect`, content clip independent of the child's own Clip and TranslationX, bounds-only changes, gradient shape Background behind the Fill and a Background without a Fill, MAUI 10/11 standalone stroke inset, custom shape platform views (including one with its own drawable), a click through the content host, Border/Frame shadows with their own Clip, a layer tint kept across resizes, a custom shape that throws during a resize and recovers (60 assertions) |
| `border-label-measure` | 5 | Rows re-measured at their final width keep the badge arrangement of an interim, narrower measure (a pill narrower than its padding, a badge cut to "NS…") when a responsive hero swaps its layout in `SizeChanged` / pill Border + `Auto,*` Grid + single-line truncated FormattedText badges in a `*,Auto` Grid and a stack match the same badges laid out from scratch and MAUI's offered width, across wide → narrow → wide → narrow window resizes, and an unchanged uneven TableView row measured once per arrange (38 assertions) |
| `tap-buttons` | 3 | Left click routed to secondary recognizer / primary, secondary and dynamic `Buttons` changes |
| `focus-state` | 5 | Entry is first responder but `IsFocused` stays false / Entry, focus moves, Editor, `Unfocus()` with ordered Focused/Unfocused events, focus redirected from an `Unfocused` handler (13 assertions) |
| `window-reopen` | 7 | `Application.ActivateWindow` leaves a minimized window in the Dock / activation restores a minimized or inactive window; Dock reopen preserves visible-window defaults, reuses minimized or hidden windows, creates a fresh window after the last close, and cannot reopen during termination (20 assertions) |
| `open-urls` | 4 | AppKit doesn't receive URL opens / cold and warm lifecycle events, explicit app-link forwarding and native file callbacks (12 assertions) |
| `window-view` | 13 | Native resize leaves the MAUI frame stale and a replaced handler's shadow mappings and late disconnect clear the shadow of the handler that took over its cached native view (one combined baseline) / frame round-trip, mapper customizations, container constraints and dynamic nested children, physical RTL scroll and swipe placement, anchored rotation, and compositor pixels for repeated clipped shadow attachment, unclipped shadow direction on flipped and unflipped views, negative-Z children over gradients, and a replacement handler's shadow surviving the replaced handler's mappings and late disconnect (44 assertions) |
| `control-leading-edge` | 6 | Fill NSSwitch spans its whole slot / Switch, Stepper and CheckBox keep their intrinsic width at the leading edge, End/Center options and WidthRequest are honored, right-to-left stacks (22 assertions) |
| `carousel-peek` | 3 | PeekAreaInsets and ItemSpacing ignored, every item as wide as the carousel / insets narrow each item and show the neighbours, spacing, snapping on the item pitch, the last item resting at the leading inset, live inset, asymmetric inset and ItemsLayout changes (23 assertions) |
| `swipe-view-measure` | 3 | SwipeView without a HeightRequest measured 0 tall / content-height measure, content arrange, HeightRequest and padding (9 assertions) |
| `swipe-view-offset` | 5 | Swiping replaces the content's own frame / padded content keeps its frame inside a host that carries the pan offset, relayout while open, close, padding change, content moved into the new container when a handler is reconnected (14 assertions) |
| `date-time-picker-measure` | 3 | TimePicker stays narrower than its text / remeasured after Format and value changes, DatePicker with a time, WidthRequest (9 assertions) |
| `web-view-sizing` | 3 | WebView ignores HeightRequest / Width/HeightRequest, minimum and maximum clamps, 400 point default (8 assertions) |
| `web-view-app-package` | 4 | Relative Source never loads / page and style sheet from the app package, relative links, query and fragment (also unencoded), HtmlWebViewSource default, relative and package-root base URL, script in a page without a base URL cannot read package files, `about:blank` base has no package access (10 assertions) |
| `web-view-file-access` | 3 | A file URL outside the app package loads and exposes its folder / only package files load, symlink and .. escapes, query/fragment on file URLs, unresolved or outside base URLs (8 assertions) |
| `hybrid-web-view` | 1 | The standard MAUI handler cannot create a native view / packaged HTML and CSS plus the MAUI script, raw messages, evaluation and typed calls both ways (including non-Latin-1 arguments and results), global lexical function/object lookup, invalid method names, exceptions in both directions, null/undefined, concurrent invokes and disconnect cancellation, untrusted frame rejection, traversal/symlink 404s, and direct scheme-handler POSTs proving foreign Origin rejection despite a trusted Referer (30 assertions) |
| `web-view-read-access` | 5 | A file URL in a directory added with `ConfigureMacOSWebView` does not load / it loads with read access to the whole directory and not beyond, symlink escapes and a directory link retargeted to Caches are refused, `HtmlWebViewSource` based there gets no read access, a `/System/Volumes/Data` spelling resolves like its firmlinked path but a distinct Data-volume folder is not aliased, an `HtmlWebViewSource` shown after a directory page cannot read the directory, also through back, forward, script `history.forward()` and a script history jump, with no events for the backend's blank page, two markups set back to back, a cancelled back past the blank page, cancelled markup keeping the page, script forward to markup based on the same URL, options compose and freeze, shared folders and their Data-volume spellings are refused (25 assertions) |
| `dispatcher-timer` | 4 | A non-repeating timer restarted from its own Tick never ticks again / one-shot ticks once and stops, Stop and Start inside Tick, Start alone inside Tick, repeating timer stopped from Tick (11 assertions) |
| `blazor-web-view-registration` | 4 | `AddMauiBlazorWebView()` alone leaves MAUI's handler for `BlazorWebView` / the AppKit handler is selected with only the package referenced, in either call order and with the legacy `AddMacOSBlazorWebView()`, and an app-registered handler (type, factory or concrete control) is kept (10 assertions on MAUI 11) |
| `orientation-sensor` | 1 | OrientationSensor.Default has no implementation / unsupported sensor that throws FeatureNotSupportedException on Start (6 assertions) |
| `permissions` | 1 | Static permissions use the portable throwing implementation / MAUI 11 facade registration, camera authorization, Photos and Contacts status conversions, distinct location levels, cancelled native location request, missing microphone usage key, ungated battery and custom permissions (15 assertions; MAUI 11 only) |
| `bundle-resources` | 4 | Linked image missing / processed resources, embedded fonts, view capture, assets loaded from the app bundle, and an `AppIcon.icns` composed by Resizetizer from `Color`, a background and a scaled `ForegroundFile` (40 assertions) |
| `text-controls` | 19 | Label measured at the parent's width before clamping WidthRequest / constrained wrapping, explicit requests larger than the constraint, vertical glyph pixels, multiline tail truncation, inherited span styles and span TextTransform, mapping order, one-build attachment/HTML import caching and same-direction recycling, Label/Entry rebinding, built-in pair kerning at zero spacing, parent and grandparent RTL alignment with natural bidi and no ancestor subscriptions, typing into and restyling a focused Entry, Editor measurement and AutoSize (Disabled, TextChanges, placeholder, MaxLength), live Button themes, rounded ImageButton external-shadow pixels and Slider track fill (102 assertions) |
| `media-capture` | 1 | Camera-equipped, pre-authorized runner records and verifies a non-empty native `.mov` before deleting it |
| `menu-localization` | 5 per launch | English defaults in a German app / native bundle localization, app overrides, localized app names, responder actions, custom-menu replacement, generated File Close and toolbar More labels, and option resets |
| `menus-toolbar` | 11 | Root/current Shell, FlyoutPage and TabbedPage menus; live child insert/remove and accelerator edits; same-title coalescing; merged Edit shortcut precedence and the page re-map path; generated Close ⌘W; cached Shell flyout templates, footer budget and disconnect/reconnect; titlebar geometry; context flyouts and font-icon tinting; More overflow icons, explicit-layout claims and close/reopen with a reused secondary item (76 assertions) |
| `toolbar-enablement` | 1 | Live `CanExecuteChanged` updates for native toolbar icons, text buttons and More entries, including WindowServer pixel checks for icon dimming (9 assertions) |
| `maps` | 4 | `UseMauiMaps` after `UseMauiAppMacOS` leaves .NET MAUI's Map handler, which throws on AppKit / the backend's Map and Pin handlers in both registration orders; MapType, scroll, zoom, traffic and user-location flags with live changes; `MoveToRegion` from before the handler existed and after, with `VisibleRegion` following; pins as `MKPointAnnotation`s added, moved, renamed, removed, cleared and re-added in place; disconnect removes them; handlers the app registers for Map, Pin and MapElement after both calls, or for IMap, IMapPin and IMapElement with or without UseMauiMaps, stay (22 assertions) |
| `map-overlays` | 8 | The Map's `MapElements` aren't drawn / Polyline, Polygon and Circle as ordered `MKOverlay`s with their stroke, width and fill, the polygon's fill in WindowServer pixels; live fill, stroke, geopath, radius, center and `IsVisible` changes keep the overlay order, elements added and removed; real clicks raise `MapClicked` at the clicked coordinate and the polygon's, circle's and (within the hit width) polyline's `Clicked`, not a hidden polyline's; clicks follow MapKit's projected shapes (a polyline across 180° is hit there, not at Greenwich, a 500 km circle at 70°N where it is drawn, and a polyline 20 points away north-up and at a 90° heading); a real click on a pin never reaches the map and, in a key window, selects it and raises `MarkerClicked` (reported as blocked, and failing when `CI=true`, if WindowServer won't make the runner key); a pin selected from code raises `MarkerClicked` once, its popover callout shows the label and address and raises `InfoWindowClicked`, deselecting closes it, `HideInfoWindow` keeps the pin deselected, `ShowInfoWindow`/`HideInfoWindow`; disconnecting removes overlays, pins, the delegate and the click recognizer and raises no more events; a MarkerClicked subscriber that removes the pin or calls `HideInfoWindow()` gets no callout (31 assertions) |
| `window-titlebar` | 11 | `Window.TitleBar` has no platform view / a plain root shows it inline (full-size content, transparent titlebar, hidden native title, no separator, height max(measured, native band)) while its toolbar is empty, and as a fixed-height bottom titlebar accessory (`fullScreenMinHeight` = height, re-measured) once Back, items, search or More appear, at once and without animation (also after `PopToRootAsync`); the page-title toolbar item is left out while it is visible; a collision matrix at 900/600/420 pt in LTR and RTL (no passthrough frame over a toolbar item or the traffic lights, every item's centre hits it, the TitleBar title is the only visible title); hit tests (passthrough Lead and search, title and empty band drag, the close light); the default template's Windows space replaced by the traffic-light inset inline and 0 stacked; light and dark WindowServer pixels, also for a TitleBar shorter than the native band (keeping its translation); page, IgnoreSafeArea and overlay rectangles below the TitleBar (also while its height changes with an overlay open), sheets below it (also an open sheet as the TitleBar grows, shrinks, goes, or after a resize, and a tall sheet fitted below it), nothing reserved with `FullSizeContentView=false` and no window move or resize on mode switches there; the double-click action (None, Maximize, Minimize) through the argument domain; `IsVisible`, replace, remove, re-add with FlowDirection, key-window active state, moving between windows, collection of a removed TitleBar; full screen in both modes; a sheet in a window away from the screen origin still attaching below the TitleBar (window coordinates); and every no-TitleBar rectangle and chrome flag back after hiding or removing it (71 assertions) |
| `window-titlebar-split` | 8 | `Window.TitleBar` has no platform view / Shell, a native-sidebar FlyoutPage and `NativeSidebarFlyoutPageHandler` show it stacked over the detail column with the system sidebar toggle unchanged, Shell's top tabs and an IgnoreSafeArea page below it, and no mode flip when the sidebar collapses or expands; a non-native FlyoutPage with an empty toolbar is a plain root with an inline TitleBar, its flyout pane and detail both below the band and clear of every passthrough frame; split → plain re-installs the plain content view without the split toolbar items and goes inline, plain → split (with a tracking separator for the new split view) and split → plain with an open overlay modal clear it (19 assertions) |
| `window-titlebar-blazor` | 3 | `Window.TitleBar` has no platform view / with a BlazorWebView page the titlebar drag overlay is removed and automatic insets drop to 0 while a TitleBar is visible (inline and stacked), whose passthrough button gets the click and below which the web view starts; hiding a stacked TitleBar reinstalls the overlay and inset at the current chrome height, and both follow the toolbar while it is hidden (a MAUI toolbar change or View > Hide Toolbar); a web view that was off screen when it was hidden, also when hidden and navigated away in one callback, gets them back; without the TitleBar the overlay drags in the band while the page below it gets its clicks; turning full-size content off clears the inset, also for a stacked TitleBar (12 assertions) |

The `picker` scenario covers the native state transitions of the AppKit Picker
handler; `bundle-resources` verifies MAUI resources in the packaged application.
`menu-localization` also consumes the actual NuGet packages. It launches fresh
processes with `-AppleLanguages` for German, French, Dutch, English and an unsupported
language, then verifies an English-only host under German preferences and a partial
host strings override, followed by default menus again to check resource isolation.
Custom English and localized Window menus must take over AppKit's native Window
role, not merely suppress the default menu's visible title; both replacements are
checked by native menu identity.
Set `RUNTIME_TEST_PACKAGES` to a directory containing the
backend and Essentials `.nupkg` files (default: `artifacts/runtime-packages`).

`media-capture` is not part of the hosted matrix because hosted macOS runners
have no camera. The conditional `camera-runtime` job requires a self-hosted
runner labeled `macOS` and `camera`, Xcode 27 selected, a connected camera, and
camera access already granted to `com.microsoft.maui.appkit.runtimetests`.
Enable it with the repository variable `MAUI_APPKIT_CAMERA_TESTS=1`. The
scenario clicks the native Stop button, verifies a non-empty movie, records
evidence, and deletes the captured file.

## Run on macOS

Use the repository .NET 11 SDK, its pinned macOS workload, and Xcode 27.2:

```sh
export NUGET_PACKAGES="$PWD/.packages"
./eng/common/dotnet.sh workload install macos --from-rollback-file eng/workloads/dotnet11-ga.json
python3 -B platforms/MacOS/tests/MacOS.RuntimeTests/run.py \
  --scenario layout --evidence "$PWD/artifacts/layout-run"
```

The default run targets `net11.0-macos`. Passing a MAUI 10 version with
`--maui-version` selects `net10.0-macos`, keeping the release compatibility lane
without enabling any MAUI 10 private workaround in the .NET 11 build.
Hosted CI uses `xcode-27` with Xcode 27.2 for both MAUI 10 and MAUI 11.
Before a MAUI 10 run, install
`dotnet workload install macos maui --from-rollback-file eng/workloads/dotnet11-ga-macos-net10.json`
to select the servicing macOS pack `27.2.10000`. Restore
`eng/workloads/dotnet11-ga.json` before running MAUI 11. The runner explicitly
enables Xcode validation, which matches the workload's required major/minor
version; a different major/minor is not accepted as a native pass.

The bundle-resource driver also checks real raw-asset processing separately
from synthetic processed-item metadata: explicit logical names win over source
links, default names remain filenames, and linked image paths are normalized
before resizing. These targets can be exercised without native linking, but
only the full driver verifies the packaged app, runtime fonts, screenshots,
incremental bundles and publish output.

Use a new evidence directory for each run. CI uses the `native-runtime` matrix in
`ci-macos-appkit.yml`. Python contract tests need no native SDK:

```sh
python3 -B -m unittest discover -s platforms/MacOS/tests/MacOS.RuntimeTests -p 'test_*.py'
```

The executable accepts `--list` (JSON metadata), or exactly
`--scenario <id> --evidence <directory>`. Unknown/empty selectors fail before
native startup. Duplicate registrations and non-positive expected counts fail.
Scenario ids start with a lowercase ASCII letter and contain only lowercase
ASCII letters, digits and hyphens.

## Add a scenario, not a project or job

Put a module and `scenario.json` in `Scenarios/<id>/`. A module initializer
registers **metadata and a factory only**, never an app/view before native init:

```csharp
[ModuleInitializer]
public static void Register() => ScenarioRegistry.Register(
    new("my-scenario", ExpectedCases: 1,
        CreateDelegate: context => new MyScenario().CreateDelegate(context),
        ExpectedAssertions: 59));
```

`RuntimeScenario` declares a positive `ExpectedCases`, optional exact
`ExpectedAssertions`, and `TimeoutSeconds` (default 90). Specify exactly one of
`CreateDelegate` or `RunManaged`. Managed-only callbacks skip AppKit initialization;
the host completes their result after the callback returns.

For real MAUI window scenarios derive a fixture from `MauiRuntimeScenario`:

- `Prepare(context)` executes after `NSApplication.Init` but before the native loop.
- `Configure(builder)` adds custom handlers/services before app creation.
- `CreateWindow(activationState)` supplies the real MAUI Window/Shell/page root.
- `Task RunAsync(context, window)` starts from `MacOSMauiApplication.OnStarted`.
  Await all queued work, including final disconnect assertions, before returning.

The shared adapter owns the MAUI Application/delegate, `UseMauiAppMacOS`,
Essentials registration, and completion. Advanced fixtures may instead return
their own `NSApplicationDelegate` (the existing layout fixture keeps that lifecycle)
or `MacOSMauiApplication`. They must call `context.Complete()` only after all work.
The host retains/disposes the delegate and owns native initialization and watchdog.

`context.Assert(condition, message, failureId)` records actual assertions.
`context.Pass(caseName)` records a unique completed case and requires new assertions
since the preceding case. `Complete` requires positive assertions and exactly the
declared case count, plus the exact assertion count when specified. Thus a
59-assertion fixture can declare one case, call `Assert` 59 times, then `Pass` once.
Layout retains six cases; case counts are not assertion counts.
Picker retains its 19 state-transition cases, `states.jsonl`, initial/final
native captures and the exact `BASELINE_563` sentinel. Its shared MAUI adapter
creates the same real window, rather than simulating a handler in isolation.
The Picker contract requires all 31 assertions. Its exit-42 baseline is deliberately
exact: the pinned handler displays January while the managed picker is unselected.
A different mismatch fails normally, not as a successful reproduction of #563.
The bundle-resources scenario verifies package-provided assets in the published
application bundle and requires all 26 assertions.

Exceptions go to `context.Fail` (exit 1). A deliberately observed regression can
call `BaselineFailure(id, message)` (exit 42), after recording its concrete
predicate through `Assert`. A timeout is never a baseline success. The first
terminal result wins atomically; `result.json` and process exit must agree.
`WriteJson`, `AppendJson`, `EvidencePath` and `Capture` provide isolated evidence.
Native captures are composited onto white, not claimed as full-screen screenshots.
WindowServer captures are converted from the display profile to sRGB before
saving and checking pixel colors, keeping exact marker assertions independent
of a developer's display color profile.
Call `Capture` and access native UI state only on AppKit's main thread, including
after asynchronous work. JSON file writers have no additional AppKit affinity.
`FlushMainQueueAsync()` drains two native dispatch turns, not a timed sleep.

The `contentview-clipping` scenario uses `CaptureWindowBitmap`, a WindowServer
compositor capture, rather than `CacheDisplay` (which can force the very redraw
under test). It waits up to five seconds for a full-size window at nominal or
backing resolution and an independent
cyan text control in every capture; a locked display or invalid capture fails,
never counts as an exit-42 reproduction. Glyph assertions scan the expected text
regions. Ten out-and-back cycles alternate two strings with distinct glyph counts
to detect blank or stale text. Repeated zoom uses a short, fully visible string:
clipping a longer string can decrease its pixel count even when scaling works.
Zoom captures poll for a changed glyph mask with a bounded deadline while
retaining strict glyph-area growth and the independent visible-text control.
Changed capture dimensions are rejected, not treated as changed glyphs.
Nested ContentViews, Grid, Label and Entry are
followed by batches of 10, 100 and 500 three-property transform updates, with and
without 64 extra labels. `redraw-cost.jsonl` records timings, synchronous/settled
Label draws, draw depth and UI-thread ownership; timings are observations, not a
performance pass threshold. Native-positive scaling preserves logical Bounds
while transforming Frame, so AppKit's visibility calculations agree with the
rendered scale. No descendant traversal or forced synchronous display is needed.
Layer transforms retain rotation, collapsed/mirrored scales and externally
managed containers' existing behavior; those special paths are not evidence of
the cold-text positive-scale fix.

The item tests assert the entire anchored transformed frame, unchanged logical
size, scale and translation resets, native-owner relayout with an unchanged
transform, and a scaled CollectionView's logical item size and rendered text.
Native layout owners use `SetLayoutFrame` to pass logical rectangles through
the connected handler; layout sizing uses Bounds rather than the physical Frame.
Scaling legitimately changes the physical frame; an unchanged-frame
assertion would not test that implementation correctly. The final cases expose
a newly created off-window label by scale alone, verify its native VisibleRect
and glyph pixels, repeat exposure/reset, change anchors, and exercise independent
ScaleX/ScaleY updates. Nested Label and Entry rendering is also checked during
scale, not only after resetting it.
An autoresizing child must retain its logical frame across repeated scaling,
and ten compositor-paced scale updates record actual glyphs and draw counts in
`paced-cost.jsonl`, separately from coalesced update batches.
A cold coloured marker must occupy exactly its expected single-scale region
and area; Entry password/plain replacement must retain native geometry and text.

Combined positive scale, translation and a 180-degree rotation, followed by
mirrored scale with translation, must match an independently constructed,
layer-only native AppKit reference using an asymmetric two-color marker. Zero
scale and collapsed visibility must remove every marker pixel, then restore the
exact prior raster. These cases distinguish single scaling, orientation and
anchor placement from double scaling or misplaced translation; they do not
claim exhaustive 3D rotation coverage.

The combined marker also requires exact single-scale pixel areas and placement
in a 60x30-point region calculated independently from MAUI's untransformed
arranged rectangle. Transform updates occur after attachment/layout settles;
the unique yellow corner isolates zero-scale checks from the earlier lime marker.

The scenario requires all 200 assertions and 19 cases. Native scroll notifications
must not re-arrange unchanged composite item roots, while an ItemsLayout change
must reposition those same roots. Auto Layout-owned toolbar
content must retain its resolved Frame/Bounds while transformed and resized;
these externally owned views use the existing layer-only transform path.
The exact pre-fix overlay still exits 42
only for the original observed clipping plus translated-text failures; it stops
there and does not claim to reproduce the later scale/item cases.

## Runner manifest and baseline

The manifest's `name`, `expectedCases` and optional `expectedAssertions` must match
the compiled registration. `evidence` lists required nonempty files for both runs;
`fixedEvidence` adds success-only files. The runner also verifies `--list` and
unknown-selector rejection against the actual compiled host.

A `baseline` declares exact `exitCode`, `outcome`, `failureId` and `message`.
Source overlays accept either one exact `replace: {old, new}`, or `commit` (full
immutable SHA) plus `source`. Multiple production files can be listed in
`baseline.overlays`. Only production sources change: host and fixture stay
identical. Files are restored in `finally`, including after setup/build failures.
Missing result/evidence, arbitrary nonzero exits, or a different assertion fail CI.
Without `baseline`, a manifest runs only its fixed verification.

Add a row to the **existing** CI matrix with `scenario` and optional `maui-version`.
The runner passes `MicrosoftMauiControlsVersion` as a global MSBuild property; it
does not change central package versions or feeds.

## Assets, package consumers and staged scenarios

`RuntimeTestScenario=<id>` compiles only that module. Building without it registers
all modules. Optional `Scenarios/<id>/*.props` and `*.targets` imports scope fixture
assets/build behavior. Imports are limited to the module's root directory;
root-level imports may explicitly import nested fixture files. Do not change other
modules or copy shipping resources by hand.
Set `RuntimeTestsUseProjectReferences=false` for a package-consumer scenario
and supply its package references through the selected module's props, including
both backend and Essentials used by the shared bootstrap. Keep shipping NuGet
buildTransitive targets authoritative.

A manifest may specify a module-local Python `driver`. Its `run(runner)` composes
shared primitives instead of cloning bootstrap/build/CI code:

- `runner.build(stage, properties={}, publish=False, configuration="Debug",
  extra_args=(), app_root=None)` captures logs/binlog and returns `BuildOutput`
  (`executable`, actual `bundle`, `log`, `binlog`). Per-stage MSBuild overrides
  support package versions/sources and historical targets.
  The host records the Apple SDK's resolved `AppBundleDir` and `_NativeExecutable`
  after the requested Build or Publish target (not the intermediate Build within
  Publish); the runner owns that selector and requires fresh metadata and existing outputs.
  Publishing without an installer may retain the normal `.app` output location:
  the runner does not assume a `publish` directory or copy the bundle.
  Optional `app_root` constrains the reported bundle, rather than overriding discovery.
- `runner.launch(output, stage, expectation=None, required_evidence=())` starts
  a fresh owned process, enforces deadlines, exit/result/counts and required files.
- `with runner.baseline_sources(): ...` applies/restores declared source overlays.
- `runner.command(args, log, timeout=600)` supports additional package/inventory
  stages with explicit failure and owned-process timeout cleanup.

Use unique stage names for clean/incremental/publish runs. A driver cannot finish
without a verified fixed launch; a declared baseline must also be verified.
Actual bundle inventories and stage-specific behavior assertions belong in the
scenario, not in a replacement probe project.
