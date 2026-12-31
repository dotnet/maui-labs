# .NET MAUI for macOS (AppKit)

A native [.NET MAUI](https://dot.net/maui) backend for macOS using AppKit — not Mac Catalyst.

This backend lets MAUI applications run as true native macOS apps that use AppKit controls
(`NSWindow`, `NSButton`, `NSScrollView`, etc.) and follow standard macOS UI conventions
(menu bar, toolbar, sidebar flyout, native dialogs, etc.).

Dialog registration supports both the nested MAUI 10.0.41-10.0.60 subscription
interface and the top-level interface in 10.0.70+. An unrecognized contract fails
during registration instead of leaving alert, prompt, or action-sheet tasks pending.

AppKit reports the native window frame after creation and on move and resize,
with positions relative to the primary screen's top left. Layouts and content
views support linear and radial backgrounds, measure content within size requests,
and mirror child frames in right-to-left layouts. Layouts, content views and borders
arrange their children again whenever their parent measures them differently, even
when it keeps their frame. Frame-managed views support
anchored 2D rotation. Native shadows remain visible when generic view content is
clipped, and gradient backgrounds stay behind children at every MAUI Z-index.
Native scrolling and swipe offsets remain in physical coordinates in RTL layouts.

> **Inspiration:** Originally based on the
> [shinyorg/mauiplatforms](https://github.com/shinyorg/mauiplatforms) project. The Xamarin.Forms
> [`Xamarin.Forms.Platform.MacOS`](https://github.com/xamarin/Xamarin.Forms/tree/5.0.0/Xamarin.Forms.ControlGallery.MacOS)
> backend is also a useful historical reference for AppKit control mappings, although this
> project uses MAUI's modern handler architecture rather than the legacy renderer model.

## Packages

| Package | Description |
| --- | --- |
| `Microsoft.Maui.Platforms.MacOS` | Core handlers, hosting, platform services, and the AppKit Essentials dependency |
| `Microsoft.Maui.Platforms.MacOS.Essentials` | MAUI Essentials implementations (clipboard, preferences, sensors, …); included by the core package |
| `Microsoft.Maui.Platforms.MacOS.BlazorWebView` | Blazor Hybrid (`BlazorWebView`) support |

### Upgrade note

Older projects and templates may reference AppKit and AppKit Essentials separately.
Upgrade both references together, or remove the explicit
`Microsoft.Maui.Platforms.MacOS.Essentials` reference (and its central version pin
if unused) so the core package selects its Essentials dependency. If upgrading
the core package alone produces `NU1605`, align the versions rather than suppressing
the downgrade warning. Existing `AddMacOSEssentials()` calls remain safe.

## Permissions

On .NET 11, static `Permissions.CheckStatusAsync<T>()` and `RequestAsync<T>()` use the
native macOS location, camera, microphone, Photos, Contacts, Calendar, Reminders, and
notification authorization APIs. Other standard permissions return `Granted` when there is
no desktop prompt or `Unknown` when the backend cannot determine access. Custom permission
types keep their own implementations. Direct permission-instance methods and MAUI 10's static
facade cannot be intercepted by the backend.

An undetermined permission request checks its usage description before calling macOS and
throws `PermissionException` when missing: `NSLocationUsageDescription`,
`NSCameraUsageDescription`, `NSMicrophoneUsageDescription`, `NSPhotoLibraryUsageDescription`
or `NSPhotoLibraryAddUsageDescription`, `NSContactsUsageDescription`,
`NSCalendarsFullAccessUsageDescription`, `NSCalendarsWriteOnlyAccessUsageDescription`, and
`NSRemindersFullAccessUsageDescription`, as applicable. Sandboxed apps must also declare the
corresponding location, camera, audio-input, photos-library, addressbook, or calendars
entitlement. A missing sandbox entitlement reports `Denied` on check and throws
`PermissionException` on request instead of prompting. If entitlements cannot be inspected,
the check returns `Unknown` and the request throws. Hardened-runtime camera and microphone
entitlements may also be required by macOS. Location can return `Disabled` if system location
services are off. An unanswered request waits for the authorization change; backend cancellation
or app termination completes it with the current status. MAUI's static permission API does not expose
a cancellation token. When Core Location reports when-in-use access,
`LocationWhenInUse` is granted and `LocationAlways` is denied; an already determined result is
returned without another prompt. Granting authorization does not guarantee hardware or data are
available.

## Text controls

Labels measure wrapped text within requested/maximum widths, vertically align padded text,
and support multiline tail truncation with `MaxLines`. Formatted spans inherit unset font,
color, paragraph and `TextTransform` properties from their label; all text mappings preserve the complete style.
Like the base AppKit measure and other MAUI platforms, explicit `WidthRequest`/`HeightRequest` values are
reported even when larger than the offered constraint, still clamped by minimum/maximum requests.
Identical render inputs reuse attributed text, and paragraph-only HTML changes reuse the imported
document. Same-direction recycling does not rebuild text.
Label and Entry Start/End alignment follows effective parent flow direction, including runtime
changes, through the `FlowDirection` mapping that Controls raises on affected descendants (no
ancestor subscriptions). Restyling a focused Entry (for example from a `Focused` visual state)
restyles the text being edited without ending the edit or moving the caret. Text fields, paragraphs and Entry field editors retain natural writing direction so
Hebrew/Arabic and Latin text order punctuation correctly regardless of layout flow.
Zero character spacing leaves built-in pair kerning enabled for labels, spans, HTML and other text controls.
Editors measure their text (or placeholder) with a six-point vertical inset. With
`AutoSize="TextChanges"` they re-measure as text, placeholder or `MaxLength` truncation changes;
with `AutoSize="Disabled"` they keep their size, as in Controls.
Button attributed titles update on live theme changes. ImageButtons are borderless and honor
MAUI padding, background and border properties; rounded clipping preserves an external rounded
shadow through the shared clip-aware shadow helper. That helper now honors `layer.CornerRadius` for
any clipped view, so the bounds mask and shadow path are rounded exactly as Core Animation's own
corner clipping would be. Slider `MinimumTrackColor` maps to native track
fill; maximum-track and thumb colors retain AppKit defaults (no native tint properties).
The `text-controls` runtime scenario covers these behaviors, including glyph-pixel alignment.

## Shell navigation

Shell displays native segmented tabs for a `TabBar` (including a single tab) and for
`FlyoutItem`s with multiple visible sections. The strip scrolls horizontally when
the tabs do not fit a narrow window. Section titles, enabled/visible state, collection
changes and selection update the strip without creating inactive pages.
`Shell.TabBarIsVisible` on the displayed page or its ShellContent, Tab, ShellItem
or Shell hides the strip; the most specific explicitly set value wins. Shell
also presents `FlyoutContent`, `FlyoutHeader` and `FlyoutFooter` in the native sidebar.
`FlyoutBehavior` follows iOS and Mac Catalyst: `Locked` keeps the sidebar open,
`Disabled` hides it, and `Flyout` makes it collapsible. A `Flyout` sidebar opens and
closes with `FlyoutIsPresented`, and AppKit's toggle-sidebar toolbar button,
View ▸ Show Sidebar (⌃⌘S) and dragging the divider closed update `FlyoutIsPresented`
in turn. See [the sidebar guide](docs/guides/sidebar.md#collapsing-the-sidebar).
**Behavior change:** `Flyout` is Shell's default and now starts collapsed, because
`FlyoutIsPresented` defaults to `false`. Set `FlyoutBehavior = FlyoutBehavior.Locked`
to keep the previous always-open sidebar.
Shell and current-page `MenuBarItems` are merged into the native menu bar with
live items, accelerators, enabled state and navigation changes. View
`ContextFlyout` menus update on opening; secondary `ToolbarItems` appear in a
More menu and font icons render as native toolbar images. Text, icons, and More
menu entries reflect `ToolbarItem.IsEnabled`, including live changes to `Command.CanExecute`.
Keyboard accelerators honor their explicit modifiers (specify `Cmd` for ⌘).
**Behavior change:** a page's `Edit` or `Window` menu now extends the native menu
instead of replacing it, and its shortcuts win over the standard commands; see
[the menu bar guide](docs/guides/menu-bar.md).
**Behavior change:** the standard window titlebar is now opaque by default
(`TitlebarTransparent=false`; previously `true`). To restore the old translucent
look, call `MacOSWindow.SetTitlebarTransparent(window, true)` on your MAUI Window.

Portable presentation tests run with
`dotnet test platforms/MacOS/tests/MacOS.Tests/MacOS.Tests.csproj`.
The shared `MacOS.RuntimeTests` host runs the `shell-tabs` scenario in an isolated
real AppKit process. Its `native-runtime` CI matrix row uploads screenshots, native
attachment traces and exact results as `appkit-runtime-shell-tabs-default`.
Run it through `tests/MacOS.RuntimeTests/run.py --scenario shell-tabs --evidence <new-directory>`
on macOS. The identical fixture checks a pinned two-file production overlay from
`b0767ac6` for exactly three mounts per native click, then the current source for one.
The original `9206e7c` missing-tabs proof remains historical, not this overlay's baseline.
The scenario also checks that the selected tab and displayed native page agree
after programmatic selection, hiding/removing the active section, and handler
rebinding, and that queued work is ignored after disconnect.
Native tab clicks use the same queued section refresh as programmatic selection.
The harness counts native attachments across recreated handlers to verify that
new and cached pages are displayed once per click, and checks narrow tabs and
explicit wide-sidebar presentation with titles and system icons.
Same-page refreshes retain valid native views while updating layout and chrome;
the native tests also cover remounts, handler/context replacement, and navigation
to a different destination during lazy page creation.
The scenario requires exactly 63 assertions; lower section navigation requires 59.
Wide/narrow checks explicitly select Locked at 1000 DIP and Disabled at 480 DIP,
not an automatic resize policy. Native sidebar title/icon/bounds checks are not
pixel proof: `CacheDisplay` omits the vibrancy/sidebar region.
Compilation and portable tests alone do not establish native rendering.

## Shell section navigation

Shell observes section and content selection changes, including `GoToAsync` and
programmatic `CurrentItem` updates. The selected lazy page is created and hosted
without requiring a manual handler refresh; unselected templates remain lazy.
The shared `MacOS.RuntimeTests` host's `shell-sections` scenario exercises the
pre-fix Shell handlers and the current code through full MAUI/AppKit startup.
The `native-runtime` CI matrix uploads screenshots, navigation state and all 59
assertions as `appkit-runtime-shell-sections-default`. See the
[shared runner](tests/MacOS.RuntimeTests/README.md) for local macOS usage.

## Control sizing and resources

- `Switch`, `Stepper` and `CheckBox` keep their native intrinsic width at the leading edge of the space they fill, like
  their UIKit counterparts, unless a `WidthRequest` or another `HorizontalOptions` says otherwise. In a right-to-left
  layout the control sits at the right once the backend mirrors frames for `FlowDirection` (#977); until then it sits at
  the left, like the rest of the unmirrored layout.
- `SwipeView` measures and arranges its content. `DatePicker` and `TimePicker` measure the native picker's cell, so the
  control grows when `Format` or the value changes the elements it shows.
- `WebView` and `BlazorWebView` size by `WidthRequest`/`HeightRequest` and the minimum and maximum requests; without a
  request they take the space offered (400 points when unconstrained).
- `HybridWebView` is registered by `UseMauiAppMacOS`. Its `HybridRoot` and `DefaultFile` load `MauiAsset` content
  under an app-local `app://` origin. The standard MAUI bridge provides raw messages, script evaluation, and typed
  invocation in both directions. The desktop MAUI assemblies don't expose a usable `WebResourceRequested` contract;
  app-defined resource interception and platform-specific initialization event data are not supported on AppKit.
  Invocation names are ASCII JavaScript identifiers or dotted identifier paths (including `$` and `_`); they resolve
  global `const`/`let` bindings as well as `window` properties. Arbitrary JavaScript expressions are rejected.
  The served MAUI script omits Android's redundant body-copy header so non-Latin-1 invocation arguments
  work with WebKit's fetch; the AppKit bridge reads the UTF-8 POST body.
- A relative `WebView.Source` (or a `file:` URL, with its query and fragment) loads from the app package (the bundle's
  `Resources`, where `MauiAsset` files go) with read access to it; paths are resolved with symbolic links followed and
  nothing else loads unless the app adds a directory of its own with
  `builder.ConfigureMacOSWebView(o => o.AddReadAccessDirectory(path))`. A `file:` URL inside it then loads with read
  access to that whole directory; folders shared with other apps or users, such as `~/Library/Caches` itself or
  `/Users/Shared`, are refused, and markup shown after a page from the directory cannot read it. An
  `HtmlWebViewSource` without a `BaseUrl` resolves relative links against the package, the macOS counterpart of the bundle
  root MAUI's iOS WebView uses, so such a page is not isolated: it can load package files (its script cannot read them
  directly); set `BaseUrl = "about:blank"` for untrusted markup. A relative `BaseUrl` is resolved in the package, or is
  `about:blank` when it is not there. See [WebView files](docs/guides/controls.md#webview-files).
- `OrientationSensor` is registered as an unsupported sensor (`IsSupported` is `false`, `Start` throws
  `FeatureNotSupportedException`) like the other motion sensors.
- `MauiIcon` honors `Color`, `ForegroundFile` and `ForegroundScale` when it builds `AppIcon.icns` (through MAUI's
  Resizetizer). Without Resizetizer a plain icon file is scaled as is; `ForegroundFile` or `Color` fails with
  `MAUIAPPKIT003`, and `TintColor`, `BaseSize` and `ForegroundScale` are ignored with warning `MAUIAPPKIT004`.

## Templates and collection controls

- `RadioButton` keeps native `NSButton` radios for plain text, and renders its
  `ControlTemplate` (or `RadioButton.DefaultTemplate` for `View` content) with
  `GroupName` and `Checked`/`Unchecked` visual states when templated. When
  `Content` changes from a `View` back to text, the injected default template is
  removed and the native radio returns; an explicit template is kept.
- `IndicatorView` supports `IndicatorTemplate` (including `Position`/`Count`
  updates) and restores native dots when `IndicatorTemplate` is cleared to `null`.
  A custom `IndicatorLayout` is hosted as-is, as on iOS and Android. Native dots
  honour `MaximumVisible` and `HideSingle`; because `HideSingle` defaults to
  `true`, a single-page indicator renders nothing and measures 0 high.
- `CollectionView` `Header`/`Footer` views and `HeaderTemplate`/`FooterTemplate`
  inherit and track the `CollectionView`'s `BindingContext`, including after
  scrolling out of view and back. `EmptyViewTemplate` may be a
  `DataTemplateSelector`.
- `CollectionView` applies `Selected`/`Normal` visual states for `Single` and
  `Multiple` selection and suppresses the default selection tint when the item
  template defines a `Selected` background setter.

## Borders, Frame and shapes

`Border` draws like iOS: its background (solid or gradient) fills the stroke shape, the stroke
(solid or gradient, dashed in multiples of `StrokeThickness`) lies inside the bounds, and the
content is clipped inside the stroke by a host view filling the border, independent of the content's own
`Clip` and transforms. A `Shadow` follows the shape: the border never masks its own layer, and a `Clip`
on the border casts the shadow outside the clip, as for any other view. The obsolete `Frame` renders as
on iOS (5-point default `CornerRadius`, 1-point `BorderColor`, `HasShadow`). Shapes draw with
MAUI's `ShapeDrawable`, including gradient fills and strokes, `FillRule`, a `Background` behind the
`Fill` (or filling the shape when there is no `Fill`), and `Aspect` and the stroke inset (MAUI 10 and 11
semantics), which MAUI only applies in its platform builds and the backend applies itself. A custom
`ShapeViewHandler` that creates its own platform view still draws the shape, under any drawable it set.
A custom shape that throws while a border resizes is logged instead of terminating the app. The
`border-rendering` native scenario covers these.

## Maps

.NET MAUI's `Map` (`Microsoft.Maui.Controls.Maps`) works with no extra setup: the backend package depends on it and
registers AppKit handlers for `Map` (an `MKMapView`), `Pin` (an `MKPointAnnotation`) and the `Polyline`, `Polygon` and
`Circle` map elements (`MKOverlay`s), also when the app calls `UseMauiMaps()` before or after `UseMauiAppMacOS`; a
handler the app registers for one of these controls, or for `IMap`, `IMapPin` or `IMapElement`, is kept. As on iOS,
`MapType`, `IsShowingUser`, `IsScrollEnabled`, `IsZoomEnabled`, `IsTrafficEnabled`, `MoveToRegion` (also from a page's
constructor) and `VisibleRegion` are mapped; pins show their `Label`, `Address` and `Location`, and elements their
geometry, `StrokeColor`, `StrokeWidth`, `FillColor` and `IsVisible`, following changes. A click on the map raises
`MapClicked` with its location and the topmost element's `Clicked` event (a polyline counts within 44 points), a click
on a pin raises `MarkerClicked`, and the pin's callout, a popover with its label and address since AppKit's
`MKMarkerAnnotationView` shows none, raises `InfoWindowClicked`; `HideInfoWindow`, `ShowInfoWindow()` and
`HideInfoWindow()` work as on iOS. `IsShowingUser` asks for when-in-use location access, so the app's `Info.plist` needs
`NSLocationWhenInUseUsageDescription` and `NSLocationUsageDescription` (macOS's location prompt reads the latter first
and falls back to the former). A map sizes like a `WebView`. Clustering, pin images, `MapLongClicked` and `MapStyle` are
not mapped. The backend's own `MapView` control is unchanged. The `maps` and `map-overlays` native scenarios cover this.

## Handler mapper customization

Register new keys with `AppendToMapping` on the standard `Microsoft.Maui.Handlers`
mapper for `ActivityIndicator`, `CheckBox`, `DatePicker`, `Editor`, `Entry`, `Label`,
`RadioButton`, `Slider`, `Switch`, and `TimePicker`. These registrations can run
before or after `UseMauiAppMacOS`. The callback receives the actual AppKit handler;
pattern-match `PlatformView` to the native type. Use `UpdateValue(key)` to rerun a
custom mapping.

The same controls also support new standard command keys, except for `CheckBox`
(whose stock command mapper casts to MAUI's concrete `CheckBoxHandler`) and
`DatePicker` (whose stock command mapper expects an `IPicker` view). Use the
backend command mappers for native commands.

AppKit still owns its existing keys. `Entry.Text` and `Slider.Value` also run the
standard mapper after the AppKit update because MAUI's default implementations
are no-ops here. Register `Entry.Text` customizations after `UseMauiAppMacOS`
because MAUI Controls replaces its stock Text mapping during hosting.
`ModifyMapping` on either key adds behavior but cannot suppress or replace the
AppKit update. Toggling `Entry.IsPassword` reapplies the AppKit Entry mappings,
including customizations of existing keys such as `Placeholder`, and the forwarded
keys to the replacement text field. Callbacks added to the standard `CheckBox.Color`
mapping run on connect. There, only MAUI's own redirect of `Color` to `Foreground`, which
asks for the `Foreground` the connect pass has just mapped, is skipped: a callback that
changes the color or `IsChecked` still updates the native tint, and a replacement that
sets the tint itself keeps it. An AppKit mapping for `Color` takes precedence over the
standard one on connect and updates.

`Picker`, `ProgressBar`, and `Stepper` use stock property mappers that cast to
concrete MAUI handlers despite their interface-typed public mapper fields.
`Button`, `Image`, and `ImageButton` depend on stock image-loading services or
handler contracts. For these controls, and to replace an existing AppKit mapping,
use the backend's own mapper.

## Prerequisites

- .NET SDK `11.0.100`
- GA rollback manifest `eng/workloads/dotnet11-ga.json` with the `macos`
  workload (`27.2.11039`)
- macOS 14 (Sonoma) or later
- Xcode 27.2 for native build and runtime validation
- Xcode command line tools (`sips` / `iconutil` are used by the icon build target)

The packages include both `net10.0-macos` (MAUI 10.0.110 by default) and
`net11.0-macos` (MAUI 11.0.10). Native application validation requires the Xcode
version pinned by each Apple pack: Xcode 27.2 for both the net10 servicing pack
(`27.2.10000`) and the net11 pack (`27.2.11039`). Install the net10 lane with
`dotnet workload install macos maui --from-rollback-file eng/workloads/dotnet11-ga-macos-net10.json`.
Switch back to `eng/workloads/dotnet11-ga.json` for net11 builds. The root SDK stays
at .NET 11; the compatibility manifest selects the released .NET 10 Apple pack.
A successful
library build is not a native application or resource-bundle pass.

Source-based net10 AppKit heads must align their direct MAUI references with
`$(MacOSMaui10Version)` rather than the repository-wide 10.0.41 baseline. The
AppKit samples import `platforms/MacOS/MacOS.Versions.props`, which keeps that
override scoped to AppKit consumers.

On .NET 11, AppKit uses public platform contracts for dialogs, gesture lifecycle,
assembly-aware font registration, view screenshots, and standard `BlazorWebView`
hosting. Essentials static facades use the application's DI provider; .NET 10
retains its reflection compatibility path. The existing AppKit screenshot
overload, raw asset logical names and filename defaults, and native `.icns`
packaging remain available. .NET 11 images and fonts use their processed
outputs; .NET 10 retains source image packaging and its static web asset bridge.
Both generations track native resource outputs for stale-file removal, normalize
Unicode logical paths, and reject resource-name collisions. Referenced-library
resources retain Apple's library-resource packaging.
Embedded fonts resolve an exact manifest path before a unique basename fallback;
ambiguous matches fail explicitly instead of depending on manifest ordering.

Blazor root-component replacements and clears are serialized through the same
managed reconciler used by GTK. The shared regression tests hold asynchronous
adds/removals open and verify selector reuse, no duplicate operations, and recovery
after a renderer failure. They do not prove native WebKit behavior.
On .NET 11, referencing the BlazorWebView package and calling the standard `AddMauiBlazorWebView()` is enough:
`UseMauiAppMacOS` finds the package and selects its handler for `BlazorWebView`, whichever call comes first. On .NET 10,
`builder.AddMacOSBlazorWebView()` registers the required Blazor services and the `MacOSBlazorWebView` handler; on .NET 11
it remains for existing apps. Native JavaScript messages are dispatched on the AppKit main thread.
The `blazor-web-view-registration` native scenario covers the registration.

The AppKit workflow accepts pull requests targeting `main` or the GTK stack branch,
`redth-maui-net11-gtk`. Portable contracts run independently of native build jobs;
native and package-consumer jobs retain Xcode validation. .NET 11 jobs use the
hosted [`xcode-27` image](https://github.com/actions/runner-images/blob/main/images/macos/xcode-27-arm64-Readme.md)
with Xcode 27.2 explicitly selected. .NET 10 uses the same image and Xcode with
the AppKit-specific servicing rollback manifest. The sample, every non-camera
native scenario, DevFlow integration, and package-only resource acceptance run
for both framework generations.
Camera validation is opt-in on a camera-equipped self-hosted runner
(`MAUI_APPKIT_CAMERA_TESTS=1`).

Run package-only resource acceptance with
`pwsh eng/smoke-tests/community-resource-acceptance.ps1 -Backend appkit -AppKitTargetFramework net10.0-macos -KeepArtifacts`
(or `net11.0-macos`) after selecting the corresponding workload manifest.
Build the platform demo with
`dotnet build platforms/MacOS/samples/MacOS.Sample/MacOS.Sample.csproj -f net10.0-macos`
or `-f net11.0-macos`.

## Quick start

### Option 1: Use the template (recommended)

```bash
# Install the template
dotnet new install Microsoft.Maui.Platforms.MacOS.Templates --prerelease

# Create a new macOS MAUI app
dotnet new maui-macos -n MyApp.MacOS
cd MyApp.MacOS
dotnet run
```

### Option 2: Add to an existing project manually

#### 1. Project file

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0-macos</TargetFramework>
    <OutputType>Exe</OutputType>
    <UseMaui>true</UseMaui>
    <SingleProject>true</SingleProject>
    <SupportedOSPlatformVersion>14.0</SupportedOSPlatformVersion>

    <ApplicationTitle>My macOS App</ApplicationTitle>
    <ApplicationId>com.example.myapp</ApplicationId>
    <ApplicationManifest>Info.plist</ApplicationManifest>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Maui.Controls" Version="$(MauiVersion)" />
    <PackageReference Include="Microsoft.Maui.Platforms.MacOS" Version="*" />
  </ItemGroup>

  <ItemGroup>
    <MauiIcon Include="Resources\AppIcon\appicon.png" />
    <MauiImage Include="Resources\Images\*" />
    <MauiFont Include="Resources\Fonts\*" />
    <MauiAsset Include="Resources\Raw\**\*" LogicalName="%(RecursiveDir)%(Filename)%(Extension)" />
    <MauiSplashScreen Include="Resources\Splash\splash.png" />
  </ItemGroup>
</Project>
```

Photo capture uses the native ImageKit picture taker. Apps that call
`MediaPicker.CapturePhotoAsync` or `CaptureVideoAsync` must include an
`NSCameraUsageDescription` entry in `Info.plist`; the template includes a
default explanation that applications should customize. Video capture uses an
AVFoundation camera session and movie-file output, with native Stop and Cancel
actions. It records camera-only `.mov` files, so it does not request microphone
permission. Cancelled, failed, empty, or timed-out recordings delete their
partial cache files. Camera permission denial is reported explicitly.

#### 2. `Main.cs`

```csharp
using AppKit;

public class MainClass
{
    static void Main(string[] args)
    {
        NSApplication.Init();
        NSApplication.SharedApplication.Delegate = new MauiMacOSApp();
        NSApplication.Main(args);
    }
}
```

#### 3. `MauiMacOSApp.cs`

```csharp
using Foundation;
using Microsoft.Maui.Platforms.MacOS.Platform;

[Register("MauiMacOSApp")]
public class MauiMacOSApp : MacOSMauiApplication
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
```

#### 4. `MauiProgram.cs`

```csharp
using Microsoft.Maui.Platforms.MacOS.Hosting;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiAppMacOS<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        return builder.Build();
    }
}
```

`UseMauiAppMacOS<App>()` registers AppKit Essentials. Existing calls to
`AddMacOSEssentials()` are safe to keep, but are no longer needed. Register app-specific
services before the backend to keep them in place, or register replacements after it
using the usual MAUI dependency injection APIs.

#### 5. `App.cs`

```csharp
public class App : Application
{
    protected override Window CreateWindow(IActivationState? activationState)
        => new Window(new MainPage());
}
```

### Opened URLs

Register each custom scheme in the app's `Info.plist`:

```xml
<key>CFBundleURLTypes</key>
<array>
  <dict>
    <key>CFBundleURLSchemes</key>
    <array><string>myapp</string></array>
  </dict>
</array>
```

Register a lifecycle handler and forward links to MAUI's app-link callback when
needed, as on iOS:

```csharp
using Microsoft.Maui.LifecycleEvents;

builder.ConfigureLifecycleEvents(events => events.AddMacOS(mac => mac.OpenUrls((_, urls) =>
{
    foreach (var url in urls)
    {
        if (Uri.TryCreate(url.AbsoluteString, UriKind.Absolute, out var uri))
            Application.Current?.SendOnAppLinkRequestReceived(uri);
    }
})));
```

Non-file URLs received before startup completes are delivered after the MAUI
window is created. File URLs are sent to the app delegate's `OpenFiles` or
`OpenFile` override, not to the lifecycle event. Scheme ownership is managed
by macOS, so use a scheme unique to your app.

## Building / running the sample

```bash
dotnet build platforms/MacOS/MacOS.slnx
dotnet run --project platforms/MacOS/samples/MacOS.Sample/
```

## Native runtime scenarios

On macOS, run a registered scenario through the shared native host:

```bash
export NUGET_PACKAGES="$PWD/.packages"
python3 -B platforms/MacOS/tests/MacOS.RuntimeTests/run.py \
  --scenario layout --evidence "$PWD/artifacts/layout-run"
```

It opens an AppKit window and mutates a MAUI layout after its handler connects.
It checks nested child bounds, native insertion order, replacement, removal,
clear, and re-addition without resizing the window. Failures exit with code 1;
success prints a `PASS` line for each of the six cases and exits with code 0. A 90-second
watchdog fails a hung run.
This executable uses the AppKit main thread and is not a `dotnet test` project.
Building it on Windows does not validate AppKit behavior. For a before/after
comparison, run the same executable with `LayoutHandler`'s constructor passing
only `Mapper` (the original behavior), then with `Mapper, CommandMapper`.
The original behavior must fail the first dynamic addition check.

The shared `AppKit runtime` CI matrix performs that comparison on a
GitHub-hosted macOS runner. Its `appkit-runtime-layout-default` artifact contains both
process logs, native view screenshots and managed/native bounds after addition.
Screenshots use Aqua appearance and composite transparent view backgrounds over
white so native text remains readable in dark artifact viewers.
The required evidence directory also receives strict machine-readable terminal
results and assertion counts. Hosted execution is distinct from a local desktop run.
See [the shared host contract](tests/MacOS.RuntimeTests/README.md) to add a scenario,
version matrix entry or scoped fixture assets without another application/project.
Portable `MacOS.Tests` remains independent of native AppKit execution.

The same host also registers `dialog-registration` (the public typed MAUI 11
contract, the isolated MAUI 10 compatibility proxy, and singleton semantics) and
`dialogs` (real Page action sheet, prompt
and alert completion with native-sheet screenshots). The AppKit workflow
runs every native scenario on the newest MAUI 10 (`$(MacOSMaui10Version)`) and
MAUI 11 (`$(MacOSMaui11Version)`) releases; native dialogs use an exact
missing-subscription baseline and bounded fixed run.

## Unit tests

The platform-neutral tests exercise the backend's managed lifecycle code using real MAUI
windows and handlers. They target `net10.0` and `net11.0` and do not require AppKit,
Xcode, or MAUI workloads:

```bash
dotnet test platforms/MacOS/tests/MacOS.Tests/MacOS.Tests.csproj
```

The AppKit CI workflow and official macOS product build also run these tests.
Native window notifications and rendering still require testing in a running macOS app.

### Bundled resources

On .NET 11, the package consumes Resizetizer's `MauiProcessedImage`,
`MauiProcessedFont`, and `MauiProcessedAsset` outputs as Apple SDK
`BundleResource` items, including files linked from outside the head project.
Images are bundled as `Contents/Resources/Images/<filename>` and fonts as
`Contents/Resources/Fonts/<filename>`. Raw assets use `LogicalName` relative to
`Contents/Resources` (or the filename when no logical name is supplied), matching
`IFileSystem.OpenAppPackageFileAsync`. Backslashes in logical names are normalized.
The MAUI mapping replaces the SDK's default resource entry for the same source file;
unrelated `BundleResource` items are unchanged.
For apps that intentionally manage all these paths using custom `BundleResource` items,
set `EnableMacOSMauiResourceMapping` to `false` to retain that mapping instead.

Images are processed by Resizetizer, including resizing and SVG conversion, before
Apple collects bundle resources. Native resource outputs, including unpacked library
resources, participate in MSBuild's incremental clean so renamed or removed assets
do not survive in the next app bundle. A missing Apple SDK per-library resource
cache invalidates its matching native stamp so unchanged publish builds retain
referenced resources rather than treating an incomplete cache as up to date. The
MAUI 10 compatibility target retains the prior raw-item mapping and is isolated
from the .NET 11 path. Image names and font names must be unique within their respective bundle directories.
Use `LogicalName` to preserve nested raw-asset paths.

`MauiSplashScreen` uses the same standard item syntax and is promoted through the
image pipeline so its processed image is available in `Contents/Resources/Images`.
Native macOS does not define an operating-system launch-screen contract, so AppKit
does not automatically display that image before the first window.

On .NET 11, Razor static web assets are converted by the standard MAUI Blazor targets
and flow through `MauiProcessedAsset`. .NET 10 uses the compatibility static web
asset bridge; neither framework requires a manual `BundleResource` glob for `wwwroot`.

The standalone package-resource acceptance gate uses supported `dotnet publish`,
expands the resulting `.pkg` with `pkgutil --expand-full` without installing it,
and verifies the installed payload's resource bytes and stale-file removal before
checking collision rejection. Logical names use macOS's decomposed Unicode form:
`productbuild` normalizes its BOM names, and mismatched physical filenames can be
omitted from the installer payload on case-sensitive filesystems. Canonically
equivalent names are compared without changing resource bytes. Distinct resource
files targeting the same bundle path fail with `MAUIAPPKIT001` rather than allowing
the native SDK to silently select one. Apple SDK `27.2.11039` does not support
`publish --no-build`: it invokes `Build` through `GetApplicationArtifactsDependsOn`
and fails with `NETSDK1085` ([upstream explanation](https://github.com/dotnet/macios/issues/19132)).
That unsupported operation is not an AppKit acceptance requirement; GTK and WPF
retain their strict successful no-build publish checks.

The `bundle-resources` scenario runs inside the shared `MacOS.RuntimeTests` host,
using external image/font/raw fixtures and a local raw item also matched by the
SDK glob. On macOS with Xcode and the MAUI/macOS workloads, point the runner at
freshly built core and Essentials packages and a new evidence directory:

```bash
export RUNTIME_TEST_PACKAGES="$PWD/artifacts/packages"
python3 -B platforms/MacOS/tests/MacOS.RuntimeTests/run.py \
  --scenario bundle-resources --evidence "$PWD/artifacts/resources-run"
```

The scenario's stage driver composes the common build/launch runner: historical
target reproduction, clean package-consumer rebuild, incremental build and
`dotnet publish` without an installer. Each native run verifies the produced `.app`,
MAUI image/label handlers and raw content through registered `IFileSystem`.
Logical paths include spaces, renamed assets and equal filenames in different
folders. Shipping targets perform the bundling; the harness never copies resources.
The same host also runs item-metadata assertions for normal mapping, platform guards
and opt-out. Its package mode rejects ProjectReferences.

The existing `native-runtime` CI matrix supplies the newly packed packages and uploads
`appkit-runtime-bundle-resources-default` with strict terminal results, native captures,
bundle inventory, package references and stage binlogs. All native rows wait for the
product build; optional matrix `packages` and `workloads` inputs reuse common setup.
These checks require macOS; item-mapping checks alone on Windows are not proof of
rendering.

## MAUI DevFlow integration

The sample app supports the optional in-process MAUI DevFlow agent:

```bash
dotnet run --project platforms/MacOS/samples/MacOS.Sample/ -p:EnableMauiDevFlow=true
```

This exposes a local HTTP API and MCP server for inspecting the running app's visual tree,
capturing screenshots, automating interactions, and more. See `src/DevFlow/` and the
`maui-platform-backend` skill's `devflow-integration.md` reference for details.

## License

MIT — see [LICENSE](LICENSE).
