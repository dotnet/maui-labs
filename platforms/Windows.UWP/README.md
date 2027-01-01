# .NET MAUI backend for UWP (experimental)

> **Early prototype.** Hosting, content pages, layouts and the controls listed below are
> implemented. The sample and basic controls were verified in Debug on Windows; tappable borders,
> layouts and image hosts also have native focus regression checks. Image sources and custom font
> rendering remain unverified. Navigation and dialogs have been tried in the Windows sample.
> Animation, transitions and pickers have been tried in the Windows sample. Pickers still need
> accessibility and Xbox validation. The Essentials foundation was confirmed on PC. CollectionView
> has not yet been validated on Windows, Xbox or Native AOT. Shell and the five Essentials
> foundation services are implemented but still need broader runtime validation. WebView uses
> WebView2. BlazorWebView is an optional experimental integration; HybridWebView is not supported.

## Supported controls

Label, Button, Entry, Editor, Switch, CheckBox, Slider, ProgressBar, ActivityIndicator,
Image, Border, ScrollView, Picker, DatePicker, TimePicker, the native XAML shapes
`Ellipse`, `Line`, `Path`, `Polygon`, `Polyline`, `Rectangle` and `RoundRectangle`, and layouts,
plus visibility, enabled state, opacity, solid backgrounds
and `AutomationId`. Label, Button, Entry and Editor also map text colour, font size and fonts
registered with `ConfigureFonts`.

CollectionView has an experimental vertical-list handler described below. Shell supports
core flyout and section selection, routed page navigation, and back handling.

**WebView** uses the WinUI 2 UWP WebView2 control and requires the WebView2 Runtime. It does not
fall back to WebView 1. URL and inline HTML sources, navigation events,
back/forward/reload, and JavaScript evaluation are mapped. A base URI for inline HTML must be
absolute. Setting a persistent custom user agent is unsupported and throws
`NotSupportedException`. Browser rendering, link behavior, keyboard/gamepad interaction and
accessibility need broader Windows validation; Xbox compatibility has not been verified.

**BlazorWebView** is in the optional `Windows.UWP.BlazorWebView` project. Add a project reference
and call `.UseUwpBlazorWebView()` after `.UseMauiAppUwp<TApp>()`; use
`UWPBlazorWebView` with a packaged host page and `_framework/blazor.webview.js`. The optional
project keeps Blazor dependencies out of ordinary WebView consumers. This WebView2 bridge
opens external links with the system and raises the Blazor initialization callbacks. MAUI's
`UrlLoading` customization event is not surfaced because its event arguments are not publicly
constructible to a standalone backend. The sample uses the Razor SDK to collect static assets and
enables reflection-based JSON serialization for Blazor's IPC. It preserves the counter component's
public constructors and properties for Native AOT; other components used with Native AOT may also
need explicit preservation. The counter was exercised in isolated x64 Windows Debug and Native AOT
gallery probes; Xbox has not been verified. HybridWebView is not supported.

- **Image**: file, URI and stream sources, and font glyphs. No SVG. Remote URIs need the
  `internetClient` capability. A `MauiImage` isn't processed; add the file to the app package.
- **Border**: solid strokes, rectangle or `RoundRectangle` shapes. No gradients, dashes, other
  shapes or clipping of content to rounded corners.
- **Shapes**: the built-in shapes use native UWP XAML path geometry, including line, quadratic,
  cubic and elliptical arc segments. Solid fills and strokes, stroke thickness, dash patterns,
  line caps, joins and miter limits are mapped. Gradient paints throw `NotSupportedException`;
  shape backgrounds are not mapped. GraphicsView remains deferred. Shape rendering has not yet
  been runtime-validated on Windows or Xbox.
- **Fonts**: packaged `.ttf`/`.otf` files are demonstrated; embedded-resource fonts are unverified.
- **Tap gestures**: single and double tap. Tappable layouts, borders and images also accept
  Enter, Space or gamepad A (single tap only); tappable labels are pointer/touch only. No pan,
  swipe, pinch or drag.
- **Picker**: a native ComboBox, including dynamic items, display bindings, selection and
  `IsOpen`. **DatePicker / TimePicker**: formatted buttons with native picker flyouts; null stays
  empty until confirmed, and time selection preserves existing seconds and fractional seconds.
  Custom formats use the current culture. The time flyout selects hours and minutes only.
  Changing a date, time or date bound while its flyout is open reopens the flyout with the new
  value. When a date bound is null, the native flyout initially covers 100 years either side of
  today, extended to include the selected date and the other bound. A confirmed date is clamped
  to the specified bounds. Dates whose local offset would overflow `DateTimeOffset`, or whose local
  calendar day does not exist, are rejected rather than silently shifted. Native calendar range and
  behavior at extreme dates are unverified.

Not yet mapped: Label backgrounds, gradients, control-specific colours (other than
ActivityIndicator), button borders and padding, and keyboard types.

## CollectionView

The experimental handler uses UWP `ListView` containers and realizes MAUI item views as
containers enter the viewport. It supports a vertical linear list, `ItemsSource`, templates
and template selectors, observable changes, single/multiple/no selection, scroll notifications,
and `ScrollTo` by index or item. Without an item template, an item's string representation is
shown. Programmatic scrolling to an unrealized item requires animation; non-animated requests
for an unrealized item throw. Start, center and end alignment of an unrealized item occurs after
the native list realizes it.

Collections must serialize notifications and must not mutate concurrently with initial
enumeration or a reset. Notifications from a background thread are dispatched to the UI
thread. CollectionView should have a bounded height; placing it inside an unconstrained
`ScrollView` can defeat virtualization.

Grouping, grid and horizontal layouts, item spacing, snap points, headers, footers, empty
views, remaining-item thresholds, `MeasureFirstItem`, and non-default items-updating scroll
modes are not implemented and are rejected explicitly. Legacy ListView and CarouselView are
not implemented. Null items cannot be selected. Native scrolling and update positioning follow
UWP behavior and still need validation on Windows. The list has not been verified for screen
readers, physical gamepad navigation or Xbox. No Xbox-specific warning is added without evidence
of a platform-specific limitation.

## Navigation

- **NavigationPage**: push and pop, a bar with title and back button, `HasNavigationBar`,
  `HasBackButton`, `BarBackgroundColor` and `BarTextColor`. No toolbar items or title views.
  Animated pushes and pops fade in the new page when Windows animations are enabled.
- **TabbedPage**: a XAML `Pivot`; a gamepad switches tabs with LB/RB. Supports text colours,
  but not bar backgrounds or tab icons.
- **FlyoutPage**: a XAML `SplitView` with a menu button. No swipe gesture.
- **Back**: the system back button (gamepad B on Xbox), Alt+Left and the keyboard Back key
  dismiss an open dialog or picker, close an open navigation flyout, then call MAUI's back handling.
  At the root the request is left to the system.

**Shell**: native UWP flyout, section tabs, and selected-page host. Absolute Shell routes are used
for flyout and section selection; Shell's own `GoToAsync` implementation handles route registration,
query values and back-stack behavior. The sample covers two flyout items, sections, a registered
detail route and a query value. Search, toolbar items and title views, flyout header/footer/item
templates, menu-item activation, custom flyout brushes/images, tab styling and nested Shell
hierarchies are not implemented. Unsupported flyout templates, title views, custom brushes/images
and toolbar items throw `NotSupportedException` instead of being silently ignored.

> **Xbox warning (not yet verified on console):** Shell flyout focus/selection, Pivot section
> navigation and Shell route back behavior have only been implemented against UWP XAML controls.
> Validate each with a physical Xbox controller before relying on them; desktop gamepad emulation
> does not prove Xbox compatibility.

## Dialogs and modal pages

Not yet verified on a device.

- **DisplayAlert, DisplayActionSheet, DisplayPromptAsync**: a XAML `ContentDialog`. Only one
  is open at a time; later requests wait. Back cancels the open dialog without leaving the page.
- **Modal pages**: shown over the window's page, which is hidden so a gamepad can't reach it.
  Back goes to the top modal page first, and pops it unless MAUI handles it. Transparent modals
  are not supported. On .NET 11, animated modal pushes and pops fade in the revealed page.
  On .NET 10, modal navigation remains immediate because the MAUI modal events do not expose
  the caller's `animated` flag.

## View animations

MAUI animations use a UI-thread ticker. Opacity, translation, scale, rotation, 3D rotation and
transform anchors map to UWP XAML. Navigation fades are skipped for `animated: false` and when
Windows animations are disabled. The sample's **Animate this button** exercises view animations.

On .NET 10, dialogs need runtime code generation. With Native AOT (`PublishAot`) the build warns
`MAUIUWP001`, and dialog tasks never complete. Use .NET 11 for dialogs with Native AOT.

## Optional Essentials foundation

Reference `src/Windows.UWP.Essentials/Windows.UWP.Essentials.csproj` in addition to the backend,
then opt in before building the app:

```csharp
MauiApp.CreateBuilder().UseMauiAppUwp<App>().UseUwpEssentials().Build();
```

The extension registers AppInfo, DeviceInfo, DeviceDisplay, FileSystem and Preferences; existing
DI registrations take precedence. Other Essentials services are not provided. Device platform is
`DevicePlatform.Create("UWP")`; Xbox reports the TV idiom when Windows identifies the Xbox family.
Preferences use app-local settings, including named local containers; they do not roam or share
between apps. File access is restricted to package-relative paths. Display information and
keep-screen-on require the UI thread; refresh rate is reported as 0 when unavailable.

These services and their Native AOT and Xbox behavior still need runtime validation. No additional
Xbox warning is asserted without evidence of an Xbox-specific limitation.

## Run the sample

Open `Windows.UWP.slnx` in Visual Studio with the UWP workload, set `Windows.UWP.Sample` as the
startup project, choose the `x64` platform and the `Windows.UWP.Sample (Package)` launch profile,
and press F5. Use the Shell flyout to open grouped controls, pickers, Essentials, navigation,
dialogs, collection, shapes, WebView and BlazorWebView pages. The Navigation page opens the
standalone tabbed, flyout and Shell demos; their close buttons return to the gallery. Debug checks
are available on the **Debug checks** page. After deployment you can also start **MAUI UWP Sample**
from the Start menu.

The sample's `Program.cs` initializes UWP and starts `App`, which handles activation and Debug
launch arguments. `MauiProgram.cs` configures the MAUI app, Essentials, BlazorWebView and fonts.
Sample pages, Razor components and Debug checks are organized in `Pages`, `BlazorComponents`
and `TestScenarios`, respectively.

`dotnet run` is not supported: it does not register the app package, and a UWP app needs package
identity to open a window.

Startup exceptions are written to the debug output and to `maui-uwp-sample.log` in
`%LOCALAPPDATA%\Packages\<package family name>\LocalState` (or `%TEMP%` if the exe ran without a
package). Crashes before managed code starts appear only in Event Viewer.

### Focus regression checks

Activate the deployed Debug package with the launch argument `--focus-tests` (using
`IApplicationActivationManager.ActivateApplication`). This runs native directional focus checks
on the UI thread after rendering, including scrolling/resizing, disabled/collapsed cards, recognizer
removal, content/source replacement, nested button hit testing, layout/image hosts and handler disconnection. It displays
the Controls page without the gallery and writes `focus-navigation-checks.log` to the package's `LocalState`
folder, then logs key releases and taps for interactive input checks. Ordinary launches and
Release builds do not run this harness.

### Navigation regression checks

The back routing (root, pop, open flyout, tabs) has unit tests that run on any OS:

```
dotnet test platforms/Windows.UWP/tests/Navigation.Tests/Windows.UWP.Navigation.Tests.csproj
```

Native behaviour needs Windows: activate the deployed Debug package with `--navigation-tests`.
This checks push/pop completion, the bar's back button, focus after push and pop, tab selection
in both directions, flyout dismissal, modal pages, dialogs, transforms and UI-thread animation
ticks, and picker selection, cancellation, confirmation, formatting and disconnection, then
writes `navigation-checks.log` to `LocalState`. View animation checks are skipped
when Windows animations are disabled. Repeat with Windows animation effects turned off to check
that navigation and modal changes are immediate.
Gamepad B itself still needs a manual check.
Manually check picker focus, confirmation, cancellation and back/B with a keyboard and physical
controller, including accessibility announcements for an empty date or time.

### Shell checks

From the Navigation page, open **the Shell demo**. Verify the workspace and reports flyout items,
section tabs, navigation to the detail route, the displayed query value, Shell back navigation,
and return to the gallery. Repeat navigation and switch sections before leaving the demo to
check that only the selected Shell page is hosted.

On **Debug checks**, click **Run Shell checks (Debug)** or activate the deployed Debug package with `--shell-tests` to
exercise route selection, native Pivot selection, query delivery, back navigation, native flyout
dismissal, invalid routes, repeated page hosting and cleanup. Results are written to
`LocalState/shell-checks.log`. The implementation uses UWP XAML flyout and Pivot controls;
physical controller focus, flyout selection, Pivot navigation and gamepad B on Xbox still require
manual validation.

### WebView checks

Open **WebView** from the gallery. Verify inline HTML, JavaScript evaluation,
absolute URL navigation, back/forward, reload, and navigation status. On **Debug checks**, click **Run WebView checks
(Debug)** or activate the deployed Debug package with `--webview-tests` to check UWP WebView2
hosting, JavaScript evaluation and source replacement. Results are written to
`LocalState/webview-checks.log`.

Open **BlazorWebView** from the gallery. Verify the host page and framework script
load, the counter renders, and clicking its button updates the component. Xbox focus and gamepad
behavior are not verified.

### Essentials regression checks

Activate the deployed Debug package with `--essentials-tests` to exercise the five facades,
display requests, package files and preference types. Results are written to
`LocalState/essentials-checks.log`. To check persistence across a restart, run
`--essentials-write-tests`, restart the app, and run `--essentials-read-tests`.

### CollectionView regression checks

Open **CollectionView** from the gallery. It starts with 1,000 bound items and
provides controls for changing selection mode, mutating the source, scrolling and counting
realized containers. With a bounded viewport, **Count realized** should report substantially
fewer than 1,000. Check keyboard and physical gamepad focus and selection separately.

Click **Run CollectionView checks (Debug)** on the Debug checks page, or activate the deployed
Debug package with `--collection-tests`, to exercise native realization, template changes,
selection, selection-based Remove, Replace and Move buttons, collection mutations, scrolling, source
replacement, background updates, first attachment, same-view assignment, rebinding and
disconnect/reconnect. Results are written to `LocalState/collection-checks.log`.

### Gallery checks

Click **Run gallery checks (Debug)** on the Debug checks page, or launch with `--gallery-tests`.
This visits each gallery page, exercises representative controls and the Blazor counter, and
checks navigation and returning from the standalone demos. Results are in
`LocalState/gallery-checks.log`.

Windows desktop validation includes injected D-pad/left-stick/A virtual keys, Enter, Space,
Shift+Tab and clicks on the card's text and padding. These checks do not constitute physical
controller or Xbox validation.

### Visual Studio diagnostics and Hot Reload

The sample enables `EnableUwpXamlDiagnostics` in Debug. This allows built-in COM and dynamic
code in the **JIT Debug process** so Visual Studio's XAML diagnostics can attach. It retains
the UWP `PublishAot` metadata; a Debug build is not a Native AOT publish. The backend remains
`IsAotCompatible`, and Release retains Native AOT defaults. Diagnostics attachment with this
configuration still needs Windows verification.

Other source-tree consumers can opt in before importing the backend's
`buildTransitive/Microsoft.Maui.Platforms.Windows.UWP.targets`:

```xml
<PropertyGroup Condition="'$(Configuration)' == 'Debug'">
  <EnableUwpXamlDiagnostics>true</EnableUwpXamlDiagnostics>
</PropertyGroup>
```

This setting is restricted to Debug UWP executables and rejects publishing. Publish Release
with diagnostics disabled: Native AOT does not support built-in COM or managed Edit and Continue.
To opt out in the sample, set `EnableUwpXamlDiagnostics=false`. If F5 then breaks with
`NotSupportedException: Built-in COM has been disabled`, disable Visual Studio's XAML diagnostics.

| Capability | Scope |
|------------|-------|
| Live Visual Tree / Live Property Explorer | Debug compatibility path; attachment and property editing require Windows verification |
| Native UWP XAML Hot Reload | Requires native XAML sources and compatible Visual Studio tooling; not implemented by this switch |
| Managed C# Hot Reload | Depends on Visual Studio's UWP debugger support and supported edits; rebuilding the MAUI view hierarchy is not implemented |
| MAUI XAML Hot Reload | Not integrated with this backend |
| Native AOT diagnostics / managed Hot Reload | Not enabled by this Debug mode |

The sample constructs its MAUI UI in C#, so there is no native XAML document for XAML Hot Reload.
Changing a label's C# initializer does not automatically reconstruct an existing view. Verify
Live Visual Tree attachment and a property edit separately from any Hot Reload experiment.

#### Native exceptions during diagnostics attachment

For a native exception that the managed debugger cannot inspect, use the sample's
**Windows.UWP.Sample (Native Diagnostics)** profile with Debug/x64. This enables native
debugging alongside managed debugging; it is an investigation profile, not a crash fix.

1. Stop the previous session, restart F5, and record the sample's PID from Visual Studio's
   Processes window. At the first `winrt::hresult_error`, copy the Call Stack with
   **Show External Code** enabled and capture the HRESULT/message from Locals if available.
   The exception type alone does not identify the failure and may be a handled first-chance exception.
2. If execution reaches `0xC000027B`, capture the native stack and use **Debug > Save Dump As**
   to save a dump with heap while paused. This is a stowed exception; the original error may
   be stored separately from the current stack. Open the dump in WinDbg and run `!analyze -v`
   to obtain the underlying error and relevant module information.
3. `0xC0000602` is a fail-fast exception. Record the PID and subsequent process-exit output;
   a genuine fail-fast terminates its process. If the app appears to remain open, verify
   whether it is the same process or a restarted instance. Do not assume the exception is harmless.
4. Compare the same build with Visual Studio XAML diagnostics enabled and disabled.
   Check whether Live Visual Tree actually populates after Continue; the in-app toolbar alone
   does not prove successful attachment. Confirm the deployed app's runtimeconfig has
   `System.Runtime.InteropServices.BuiltInComInterop.IsSupported` and
   `System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported` set to `true`
   for the Debug compatibility mode.

Report the original HRESULT/message, native stack/modules, PID/exit observations, and the
diagnostics comparison. Keep dumps local unless sharing them securely: heap dumps can contain
sensitive application data. Do not suppress fail-fast or add COM workarounds without identifying
whether the failing code belongs to the backend, CsWinRT, or Visual Studio's injected tooling.

Install Visual Studio's modern .NET UWP tooling and Windows SDK **10.0.26100.0 or newer**,
including its UWP debugging components. Both backend targets and the sample compile
against SDK 26100. The declared minimum OS version remains 17763; that is not the SDK
version used to compile or debug. Runtime compatibility with that minimum is unverified.

```csharp
MauiApp.CreateBuilder().UseMauiAppUwp<App>().Build();
```

See the sample's `App.cs` for the UWP entry point.

## MAUI assemblies

MAUI's Windows assemblies target WinUI 3, which UWP cannot use. Targeting an older
Windows SDK avoided those assemblies in CLI builds, but Visual Studio's modern UWP
tooling rejects that configuration.

`Windows.UWP.MauiDependencies` resolves MAUI in portable `net10.0` and `net11.0`
projects. Its packages are private so Windows projects do not reselect WinUI assets.
`NeutralMauiReferences.targets` supplies the resolved managed assemblies and localized
resources to the backend and sample, which target `windows10.0.26100.0`. Localized
assemblies are copied as reference satellites rather than `Content`, so Windows resource
(PRI) indexing does not treat their culture folders as language resources without a default.

For a project-reference consumer, follow the sample: reference the backend and import
`src/Windows.UWP/buildTransitive/NeutralMauiReferences.targets`. Do not add a direct
`Microsoft.Maui.Controls` package reference to the UWP app, since that would select
WinUI again. This source-tree integration is experimental; the backend is not packable
and these dependency targets are not yet a standalone NuGet consumer solution.

If Visual Studio still reports a missing `Microsoft.UniversalCRT.Debug` SDK after
retargeting, check the selected Windows SDK installation and its debugging components
in Visual Studio Installer. Do not disable UWP validation or enable mixed WinUI/UWP
projections to hide the error.

## Xbox warnings

The analyzer reports C# usage of MAUI APIs that may not work on Xbox. Usage that appears only
in XAML is not detected. The list is a starting point and has not been verified on a console.
The three UI picker controls have not been verified on Xbox; no new warning is asserted for them
without evidence of an Xbox-specific limitation.

| ID | Area |
|----|------|
| `MAUIXBOX001` | Clipboard and sharing |
| `MAUIXBOX002` | Media and file pickers |
| `MAUIXBOX003` | Email, SMS, phone dialer and contacts |
| `MAUIXBOX004` | Geolocation and geocoding |
| `MAUIXBOX005` | Motion and environment sensors |
| `MAUIXBOX006` | Vibration, haptics and flashlight |
| `MAUIXBOX007` | App actions |
| `MAUIXBOX008` | Window sizing, position and multiple windows |
| `MAUIXBOX009` | Pointer and drag-and-drop gestures |
| `MAUIXBOX010` | WebView and BlazorWebView focus/input compatibility (unverified on Xbox) |

To silence all of them:

```xml
<PropertyGroup>
  <IgnoreXboxWarnings>true</IgnoreXboxWarnings>
</PropertyGroup>
```

To silence one, use `NoWarn`, `.editorconfig` or `#pragma warning disable`.

The property comes from the package's `buildTransitive` targets. A project that uses a
`ProjectReference` instead must import those targets and reference the analyzer itself.
