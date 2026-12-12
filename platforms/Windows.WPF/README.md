# .NET MAUI Backend for WPF

[![NuGet](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.Windows.WPF.svg?label=Microsoft.Maui.Platforms.Windows.WPF)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.Windows.WPF/)
[![NuGet](https://img.shields.io/nuget/v/Microsoft.Maui.Platforms.Windows.WPF.Essentials.svg?label=Microsoft.Maui.Platforms.Windows.WPF.Essentials)](https://www.nuget.org/packages/Microsoft.Maui.Platforms.Windows.WPF.Essentials/)

Custom .NET MAUI backend targeting WPF (Windows Presentation Foundation) — an alternative to the official WinUI backend.

The core shipping library multi-targets `net10.0-windows` and
`net11.0-windows`. The Essentials library uses the Windows 10 version 1809
TFMs so it can compile against the Windows location and Jump List
contracts.
.NET 11 is the default for templates and uses MAUI's public backend extension
points; the .NET 10 target retains isolated compatibility bridges for existing
applications. The handlers bridge MAUI's layout/rendering system to WPF controls.
**All core MAUI controls, pages, layouts, gestures, and navigation patterns are implemented.**

> **Inspiration:** This project follows the patterns established by [mauiplatforms](https://github.com/Redth/mauiplatforms) (macOS/tvOS backends) and [Maui.Gtk](https://github.com/AathifMahir/Maui.Gtk).

## Window and page titles

The native title bar belongs to `Window.Title`. Page titles are used by navigation
and Shell headers; creating, renaming, or returning to a page does not change any
window's title bar. Set or bind `Window.Title` explicitly to change it. An empty
window title stays empty rather than falling back to a page title.

## Shell inspection with DevFlow

Shell creates only the selected page through its content controller. Template pages
remain cached and attached to the MAUI tree, so DevFlow can inspect their labels and
buttons without creating inactive pages.

WPF's DevFlow agent does not currently register a Blazor/CDP bridge. Native UI
inspection is supported, but WebView DOM/CDP automation is not. To run the native
integration suite, including device, sensor, and secure-storage checks, select
each app framework in turn:

```powershell
$env:DEVFLOW_TEST_PLATFORM = 'wpf'
$env:DEVFLOW_TEST_FRAMEWORK = 'maui'
foreach ($version in @('10', '11')) {
    $env:DEVFLOW_TEST_DOTNET = $version
    dotnet test src\DevFlow\Microsoft.Maui.DevFlow.Agent.IntegrationTests --filter 'Category!=WebView'
    if ($LASTEXITCODE -ne 0) { throw "WPF .NET $version integration tests failed." }
}
```

The handler test project runs its two target frameworks sequentially because its
native UI Automation clients share the desktop. Run other interactive suites
separately as well.

To check this in the sample, open **Shell Navigation**, select **Launch Shell App**,
then use the sample agent's port:

```powershell
maui devflow --agent-port <port> ui tree --depth 20
maui devflow --agent-port <port> ui query --automationId ShellHomeTitle
maui devflow --agent-port <port> ui query --type Button
maui devflow --agent-port <port> ui tap --automationId ShellSettingsButton
```

The tree should include `ShellHomePage` beneath `ShellContent`, the title query
should find a MAUI `Label`, and tapping the button should navigate to Settings.

### Entry focus and native scrolling

`Entry.Focus()` completes MAUI's focus request with the native WPF result, including
password entries. Disabled entries reject focus, including after switching password
mode. Native focus changes update `Entry.IsFocused` and its `Focused`/`Unfocused`
events. DevFlow delta scrolling resolves the target's own
ScrollViewer, then an internal descendant (such as CollectionView's list template),
then an ancestor, on the UI dispatcher. CollectionView's vertical list uses
device-independent pixel scroll offsets, not item counts, with `CanContentScroll`
and `VirtualizingStackPanel` virtualization retained.

Run the focused native regressions on Windows:

```powershell
dotnet test platforms\Windows.WPF\tests\HandlerTests\HandlerTests.csproj -p:UseMaui=false --filter FullyQualifiedName~WpfUiActionTests
```

Native focus tests require exclusive foreground access.

### Dynamic Shell items

Changes to `Shell.Items`, `ShellItem.Items`, and `ShellSection.Items` on the UI
thread refresh the native flyout, tabs, and selected page. Collection notifications
are coalesced on the dispatcher after Shell settles its current selection. Clearing
the hierarchy clears the displayed page; replacing flyout items with a `TabBar`
does not leave flyout entries behind. Inactive page templates remain lazy.
The tab strip contains only the current item's sections and preserves its selected
section when inactive items change.
Deferred collection refreshes use the `Items` property mapper, including
customizations registered with `AppendToMapping(nameof(Shell.Items), ...)`.

Run the collection and lifecycle regressions on Windows:

```powershell
dotnet test platforms\Windows.WPF\tests\HandlerTests\HandlerTests.csproj -p:UseMaui=false --filter FullyQualifiedName~ShellItemsHandlerTests
```

The runtime regression renders add, remove, replace, and reset transitions in an
offscreen, nonactivating WPF window. Set `SHELL_ITEMS_EVIDENCE_DIRECTORY` in the
test process environment to save PNGs of those transitions.

### Shell section selection

Selecting a native tab navigates through Shell's cancellable section-selection
pipeline, with or without `Shell.ItemTemplate`. Cancelled or deferred navigation
keeps the native selection on the current section until Shell accepts the change.
Rebuilding the strip does not initiate navigation or create inactive pages.
The strip uses controller-visible sections, excluding hidden sections and sections
without visible content. Visibility changes refresh it automatically. Plain section
changes retain the native tab elements and synchronize selection without rebuilding,
preserving keyboard focus.

`ShellSection.IsEnabled` is projected onto native tabs and their UI Automation
enabled state, both initially and when it changes. Enabled-state changes update
only the matching current tab in place: they do not rebuild the strip, replay
property mappers, replace custom headers, or navigate away from a selected section.
Disabled sections remain visible; native UI Automation selection rejects them.
Section observers follow collection changes and handler rebind/disconnect.

The `ShellTabNavigationTests` handler regressions drive native UI Automation
selection in an offscreen WPF window and assert the route,
`Navigated` events, and rendered page. Set `SHELL_TAB_RESULTS` to a directory to
capture the templated and non-templated repro states as PNG and JSON.
Only the keyboard-focus cases activate their window; all other cases are
nonactivating. On a shared desktop, run the focus cases only with exclusive
foreground access. They assert actual keyboard focus, not just logical focus.
For section switching within one Shell item, select **Launch Section Switching
Repro**, or start the sample with `--shell-section-repro`. This uses two lazy
pages in one `TabBar`, without calling a handler refresh workaround. The
**GoToAsync** and **Set CurrentItem** buttons must both replace Page One with
Page Two (and back). **Refresh state** shows the route, current page, page
creation count, and `Navigated` count. Only one page should be created initially;
after visiting both pages, the creation count must remain two on repeat visits.

The focused Windows handler regression suite exercises real MAUI selection and
WPF content hosting, including selection cleanup:

```powershell
dotnet test platforms\Windows.WPF\tests\HandlerTests --filter FullyQualifiedName~ShellSectionSwitchingTests
```

## Layout measurement

The WPF layout handler dispatches measurement and arrangement through
`ICrossPlatformLayout`, including during native panel creation and virtual-view
replacement. This preserves specialized implementations such as `FlexLayout`'s
measure-mode handling. Fixed-width entries in a wrapping flex layout do not need
an explicit height or a preliminary manual measure.

Run the native layout regressions on Windows (the existing shared STA application
host is reused; these tests do not show or activate windows):

```powershell
dotnet test platforms\Windows.WPF\tests\HandlerTests\HandlerTests.csproj -p:UseMaui=false --filter FullyQualifiedName~LayoutHandlerTests
```

These tests cover first measurement, wrapping as constraints change, native child
frames, delegate dispatch during creation and replacement, and ordinary Grid/Stack
layout. The native panel preserves measurements already performed by MAUI, instead
of remeasuring each child against the whole parent's size (which can inflate flex
lines beyond their allocated frames). Children whose native measurement is still
invalid, including explicitly sized views MAUI did not measure, are measured by
the panel. Nested flex panels retain fallback measurement on constraint changes,
because the shared flex engine bypasses their native measure.
The existing minimum-height floor is retained.

## Screenshots

| Home | Controls | Layouts |
|------|----------|---------|
| ![Home](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/home.png) | ![Controls](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/controls.png) | ![Layouts](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/layouts.png) |

| Shapes | Graphics | CollectionView |
|--------|----------|----------------|
| ![Shapes](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/shapes.png) | ![Graphics](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/graphics.png) | ![CollectionView](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/collectionview.png) |

| FormattedText | Pickers | Transforms |
|---------------|---------|------------|
| ![FormattedText](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/formattedtext.png) | ![Pickers](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/pickers.png) | ![Transforms](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/transforms.png) |

| FontAwesome | ControlTemplate |
|-------------|-----------------|
| ![FontAwesome](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/fontawesome.png) | ![ControlTemplate](https://raw.githubusercontent.com/dotnet/maui-labs/main/platforms/Windows.WPF/docs/screenshots/controltemplate.png) |

## Quick Start — Setting Up a WPF MAUI App

### Option 1: Use the template (recommended)

```bash
# Install the template
dotnet new install Microsoft.Maui.Platforms.Windows.WPF.Templates --prerelease

# Create a new WPF MAUI app
dotnet new maui-wpf -n MyApp.WPF
cd MyApp.WPF
dotnet run
```

### Option 2: Add to an existing project manually

Follow the [getting-started guide](docs/getting-started.md#using-the-nuget-package-directly)
for package references and the code-only entry point. Use a `MauiWPFApplication`
host separate from your MAUI `Application`, with `UseMauiAppWPF<App>()` and
`UseWPFEssentials()`.

The packed template selects backend and Essentials packages from its own release
and explicitly references the backend's MAUI Controls version. Use full release
versions when configuring references manually: `0.1.0-preview` selects the oldest
matching preview, not the latest.

For template development, run `eng\smoke-tests\wpf-template-smoke-test.ps1` on Windows.
It packs, generates, restores, builds, and launches the template using an isolated
template hive. See [validation details](docs/getting-started.md#validating-template-changes).

The source gallery defaults to .NET 11. To run its .NET 10 compatibility path:

```powershell
dotnet run --project platforms\Windows.WPF\samples\Windows.WPF.Sample -p:WpfSampleTargetFramework=net10.0-windows10.0.17763.0
```

Run `eng\smoke-tests\wpf-assets-smoke-test.ps1 -RuntimeIdentifier win-x64`
to check resource build/publish output and native scenarios. Add
`-TargetFramework net10.0-windows10.0.17763.0` to check the compatibility path.
That path retains source images instead of .NET 11's processed bitmaps and icons;
images, fonts, raw assets, and splash sources are checked in both build and publish output.

### Legacy ControlGallery UI tests

`tests\UITests` drives the external ControlGallery, not `Windows.WPF.Sample`.
Provision and build that gallery against the WPF packages being tested, with
matching MAUI and CommunityToolkit versions for its target framework. Register
both `UseMauiAppWPF<App>()` and `UseWPFEssentials()` so desktop idiom resources
resolve correctly, and set `Window.Title` explicitly.

Point the suite at the built app to test either its .NET 10 or .NET 11 build:

```powershell
$env:MAUI_WPF_UITESTS_GALLERY_EXE = 'C:\gallery\bin\Debug\net10.0-windows10.0.17763.0\ControlGallery.exe'
$env:MAUI_WPF_UITESTS_SCREENSHOT_DIR = 'C:\test-results\wpf-net10'
dotnet test platforms\Windows.WPF\tests\UITests\UITests.csproj
```

The test runner uses .NET 11; the gallery's executable selects the app runtime.
Alternatively, set `MAUI_WPF_UITESTS_GALLERY_PROJECT` to build and run a gallery
project with its default framework. The executable override takes precedence.
Run gallery UI suites sequentially, with no other ControlGallery instance open
and an unlocked desktop for screenshot and mouse-fallback tests.

## Registered fonts

Include fonts as `MauiFont` items and register them using `ConfigureFonts`:

```csharp
builder.ConfigureFonts(fonts => fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular"));
```

The NuGet package imports font processing through its existing
`Microsoft.Maui.Platforms.Windows.WPF.targets` entry point; package consumers do
not need an additional import. A `ProjectReference` to the backend does not import
its packaged build targets into the consuming app. Source consumers must explicitly
import the version-aware resource targets, as the repository sample does:

```xml
<Import Project="..\..\src\Windows.WPF\build\Microsoft.Maui.Platforms.Windows.WPF.targets"
        Condition="'$(_MicrosoftMauiPlatformsWindowsWPFBuildTargetsImported)' != 'true'" />
```

Adjust this path relative to your app project. Keep `UseMaui` enabled. On .NET 11,
this imports the processed image, font, and raw-asset contracts; .NET 10 retains
the legacy copy targets, including the font-only child target. The import guard
prevents loading targets twice and does not depend on test-scenario opt-in.

WPF copies `MauiFont` files into `Resources\Fonts` in both build and publish output.
This output layout uses leaf filenames, so font filenames must be unique even
when their source directories differ.
An explicitly included `MauiFont` must exist: build/publish now fails on a missing
file instead of silently skipping it. Use a conditional item include for optional fonts.
Aliases resolve relative to the application directory, not the process working
directory, using the family name declared inside the font file. Embedded fonts
registered with an assembly are extracted to a content-addressed temporary directory;
no system font installation is required.

Text controls and formatted label spans resolve aliases through the WPF font manager.
Native WPF composite families, such as `Global User Interface`, remain supported
for text. Font images require a physical typeface containing the requested glyphs;
composite families produce a warning and no image rather than an unverified fallback.
Clearing a control's MAUI font family restores its native style or inherited default.
Entry also applies its font when creating a native password control. GraphicsView
text drawing and measurement share the same registered-family and style resolution.
The default public `IFontManager` and native `WPFFontManager` share one singleton.
Replacing the portable `IFontManager` preserves its `DefaultFontSize` contract;
native family resolution still uses the app's registered fonts. A supplied
`WPFFontManager` override takes precedence for native resolution as well.
`FontImageSource` uses the same resolution for Image, ImageButton, Button, Shell
flyout icons, and NavigationPage toolbar icons. A missing or invalid font logs a warning and text uses the default UI
font. An unresolved icon font or a character absent from that font logs a warning
and produces no image rather than a fallback box.
Glyph bitmaps retain the font's advance width and line box, including its internal
padding, rather than cropping to the visible ink. This keeps icon scaling and
alignment consistent with the font's metrics.
Glyph sizes must be finite, positive, and no greater than 4096 device-independent
units. At 96 DPI, the rendered bitmap, including its one-pixel padding on each side,
is limited to 4096 pixels per side and 4,194,304 pixels total (16 MiB of pixel data).
Out-of-range sizes, unsupported bounds, and expected native rendering failures log
a warning and produce no image; invalid sizes are not replaced with a default size.
Register fonts before first use. Missing-font results are cached as failures, not as
successful fallback fonts; transient extraction I/O failures can be retried.

## Packaged raw assets

Declare raw files as `MauiAsset` items with their package-relative names:

```xml
<MauiAsset Include="Resources\Raw\**\*" LogicalName="%(RecursiveDir)%(Filename)%(Extension)" />
```

For example, `Resources\Raw\Data\sample.txt` is copied to `Data\sample.txt`
under the app directory in both build and publish output. Open it with
`IFileSystem.OpenAppPackageFileAsync("Data/sample.txt")`; use
`AppPackageFileExistsAsync` with the same name. Resolve `IFileSystem` from the
services registered by `UseWPFEssentials()`.

An explicit `LogicalName` takes precedence over `Link`. Without either metadata,
the path defaults to `%(RecursiveDir)%(Filename)%(Extension)` (a single explicitly
included file uses its filename). Nested folders are preserved, so files with
the same basename in different logical folders remain distinct. Do not prefix
the runtime name with `Resources\Raw`.

Run `eng\smoke-tests\wpf-assets-smoke-test.ps1 -RuntimeIdentifier win-x64` on
Windows (choose the RID matching your selected `dotnet` host) to build and run the
existing `Windows.WPF.Sample` with `-p:WpfTestScenarios=true`, then publish it
without rebuilding and run it again. The opt-in `--test-scenario packaged-assets`
entrypoint uses the actual DI-registered WPF file system, while
`--test-scenario standard-resources` validates the processed `MauiImage`,
`MauiFont`, `MauiAsset`, `MauiIcon`, and retained `MauiSplashScreen` contract.
Neither scenario opens a window or starts DevFlow. Normal startup (no scenario
argument) still opens the gallery.
Scenario code and fixtures live under the sample's `TestScenarios` directory;
additional runtime checks should use this shared host rather than new test apps.
Launch scenarios with `dotnet Windows.WPF.Sample.dll --test-scenario <name>` to
see console diagnostics; the normal Windows executable is a GUI application.
The same asset definitions and expected contents are reused by `HandlerTests`,
while the smoke verifies the real sample build/publish output through the shipping
backend MSBuild target. `-TargetsFile` can select a historical target file for
regression reproduction; it never changes the shipped target.
The same explicit RID is used for build and no-build publish so Razor's generated
manifests are read from the directory where the build wrote them.

## Samples

Blazor Hybrid hosts need a Windows SDK-versioned target framework, such as
`net11.0-windows10.0.17763.0`, so WebView2 can load the `Microsoft.Windows.SDK.NET`
projection assembly. Copy `wwwroot` content to both build and publish output; without
`wwwroot/index.html`, the WebView can start but cannot load the Blazor host page.
The `Windows.WPF.Sample` project includes both settings.

The Blazor handler observes root-component collection add, remove, replace, move,
and reset notifications, removes retired registrations before adding replacements,
and detaches collection observers on rebind and disconnect. `StartPath` is forwarded
to the native WPF host. These bridges use the same reconciliation helper as GTK
and AppKit; Windows handler tests cover the native collection projection.

### .NET 11 resources and compatibility validation

The .NET 11 package selects `MauiActiveBackend=wpf` and
`ResizetizerPlatformType=wpf` after consumer properties have been evaluated.
Processed images and fonts are copied to `Resources/Images` and `Resources/Fonts`;
processed app icons are copied to `Resources/AppIcon`; raw assets retain their
logical names, including referenced-library assets. The backend attaches these
last-mile targets through MAUI's public Resizetizer post-processing hooks.
SVG `MauiImage` inputs are rasterized by MAUI's Resizetizer: use the processed
`.png` filename, not runtime `.svg` loading. The backend does not render a
placeholder for unsupported runtime SVG sources. MAUI does not yet expose a
processed splash item or external splash hook, so WPF retains the declared splash
source in `Resources/Splash` for build and publish.

On Windows, run `eng\smoke-tests\community-resource-acceptance.ps1 -Backend wpf`
for package-only .NET 10 and .NET 11 consumers. It checks exact bytes, nested and
Unicode logical names, zero-byte files, incremental updates, rename/removal
cleanup, successful **no-build publish**, and the expected `NETSDK1152` collision
failure. `-Backend switch` restores the same consumer across GTK/WPF and both
frameworks, then returns to GTK 11 and publishes without rebuilding.
Backend packing and consumers share one fresh, explicit NuGet cache, so an
inherited global cache cannot mask missing package build imports.

The WPF PR workflow is not restricted to PRs targeting `main`, so stacked PRs
receive Windows-native coverage. Handler and Essentials suites run separately
for both TFMs; dialog registration also covers MAUI 10.0.41, 10.0.60, 10.0.70,
10.0.110, and 11.0.10. Historical regression baselines keep their
original framework and failure-count gates. Cross-building on macOS verifies
compilation and package contents, not WPF rendering, dialogs, UI Automation,
SAPI, location, or other Windows-native execution.

See the `samples/` directory for working examples:
- **ControlGallery** — Full control gallery exercising all implemented handlers (used by UI tests)
- **Maui.Controls.Sample.Blazor** — Blazor Hybrid WebView on WPF
- **Maui.Sample** — Multi-platform sample with WPF platform folder

## Implementation Status

### Controls

| Control | WPF Native Control | Status |
|---|---|---|
| Label | TextBlock | ✅ Full (Text, FormattedText, Font, Color, Background, Alignment, Decorations, LineHeight, MaxLines, Padding, CharacterSpacing) |
| Button | Button | ✅ Full (Text, Font, TextColor, Background, CornerRadius, Padding, Clicked/Pressed/Released) |
| Entry | TextBox / PasswordBox | ✅ Full (Text, Font, Color, Placeholder, MaxLength, IsReadOnly, IsPassword, Keyboard, CursorPosition, SelectionLength) |
| Editor | TextBox (multiline) | ✅ Full (Text, Font, Color, Placeholder, MaxLength, IsReadOnly) |
| Image | Image | ✅ Full (FileImageSource, UriImageSource, StreamImageSource, FontImageSource, Aspect) |
| ImageButton | Button + Image | ✅ (Source, Aspect, Padding, BorderWidth, BorderColor) |
| CheckBox | CheckBox | ✅ (IsChecked, Foreground via SolidPaint) |
| Switch | Custom ControlTemplate | ✅ (IsToggled, OnColor, ThumbColor) |
| Slider | Slider | ✅ (Value, Min, Max, MinimumTrackColor, MaximumTrackColor) |
| ProgressBar | ProgressBar | ✅ (Progress 0-1 mapped to 0-100) |
| ActivityIndicator | Custom rotating arc | ✅ (IsRunning, Color) |
| Stepper | Custom ▲/▼ panel | ✅ (Value, Min, Max, Interval) |
| RadioButton | RadioButton | ✅ (IsChecked, Content, TextColor, GroupName) |
| Picker | ComboBox | ✅ (Items, SelectedIndex, Title, TextColor, TitleColor) |
| DatePicker | DatePicker | ✅ (Date, MinimumDate, MaximumDate, Format) |
| TimePicker | ComboBox (time items) | ✅ (Time, Format) |
| SearchBar | TextBox + Button | ✅ (Text, Placeholder, TextColor, Background, MaxLength, editable text-box semantics) |
| Border | Border | ✅ (Stroke, StrokeThickness, CornerRadius, Background, Padding, StrokeDashPattern) |
| BoxView | ShapeViewHandler | ✅ (Color, CornerRadius) |
| ScrollView | ScrollViewer | ✅ (Content, Orientation) |
| ContentView | ContentControl | ✅ (Content) |
| WebView | WebView2 | ✅ (URL, HTML, JavaScript, Navigation, UserAgent) |
| GraphicsView | Custom WpfCanvas | ✅ (ICanvas drawing via DrawingContext) |
| BlazorWebView | WebView2 | ✅ (via AspNetCore.Components.WebView.Wpf) |

### Collection Controls

| Control | Status | Notes |
|---|---|---|
| CollectionView | ✅ | WPF ListBox with DataTemplateSelector, SelectedItem, SelectionMode, EmptyView, and logical parenting of realized template views; observable flat and grouped sources update live; vertical grids respond to Span and item-spacing changes |
| ListView | ✅ | WPF ListBox with MAUI template bridge |
| CarouselView | ✅ | Horizontal ListBox with arrow navigation buttons |
| IndicatorView | ✅ | Dot indicators as Ellipses |
| TableView | ✅ | Grouped sections with TextCell, SwitchCell, EntryCell |
| SwipeView | ✅ | Context menu approximation |
| RefreshView | ✅ | Progress bar indicator |

CollectionView's native list-item accessible names prefer the template root's
`SemanticProperties.Description`. Without a description, visible template labels
and buttons supply the name in visual-tree order; a described subtree replaces
its children's text. Native container `AutomationProperties.Name` and `LabeledBy`
remain authoritative. Names are read from the current template, including after
binding updates and container reuse. Empty templates and unrealized items do not
expose the data model's `ToString()`; items without a template use their displayed
fallback text. Group headers follow the same rules as items. Changes to template
text, semantic descriptions, visibility, or descendants invalidate the native
automation peers so UIA clients receive name-change notifications.
Referenced native `LabeledBy` text/content labels are observed as well, including
changes to their own accessible names and replacement of their content.
If template creation fails, the existing displayed fallback text remains the
accessible name; this does not suppress information that is already visible.

### Pages & Navigation

| Page | Status | Notes |
|---|---|---|
| ContentPage | ✅ | Full support via PageHandler |
| NavigationPage | ✅ | Push/pop stack, back button, title bar, toolbar items, animated transitions |
| TabbedPage | ✅ | WPF TabControl with auto-generated TabItems |
| FlyoutPage | ✅ | Grid with flyout panel, GridSplitter, IsPresented two-way sync |
| Shell | ✅ | Flyout panel, tab control, URI-based routing, shell item navigation |
| Modal pages | ✅ | Animated overlay push/pop via ModalNavigationManager |

### Layouts

All layouts work via the cross-platform MAUI layout engine + `LayoutPanel`:

`VerticalStackLayout` · `HorizontalStackLayout` · `Grid` · `FlexLayout` · `AbsoluteLayout` · `StackLayout` · `ScrollView` · `ContentView` · `Border` · `Frame`

### Gestures

| Gesture | Status | Notes |
|---|---|---|
| TapGestureRecognizer | ✅ | MouseLeftButtonUp via GestureManager |
| PointerGestureRecognizer | ✅ | MouseEnter/Leave/Move |
| PanGestureRecognizer | ✅ | Mouse capture + delta tracking |
| SwipeGestureRecognizer | ✅ | Threshold-based direction detection |
| PinchGestureRecognizer | ✅ | Ctrl+MouseWheel zoom |
| DragGestureRecognizer | ✅ | WPF DragDrop.DoDragDrop |
| DropGestureRecognizer | ✅ | AllowDrop + DragOver/Drop events |
| LongPressGestureRecognizer | ✅ | DispatcherTimer 500ms hold |

### Shapes

All MAUI shapes render via WPF `System.Windows.Shapes`:

`Rectangle` · `RoundRectangle` · `Ellipse` · `Line` · `Path` · `Polygon` · `Polyline` — with Fill, Stroke, StrokeDashPattern support.

### Infrastructure

| Component | Status | Notes |
|---|---|---|
| Application | ✅ | MauiWPFApplication base class |
| Window | ✅ | Title, Size, Position, Min/Max, MenuBar, Multi-window |
| Dispatcher | ✅ | WPF Dispatcher + DispatcherProvider |
| Dialogs | ✅ | DisplayAlert, DisplayActionSheet, DisplayPromptAsync (native WPF windows with app-provided button labels) |
| Font Management | ✅ | IFontManager, IFontRegistrar, embedded font loading, FontImageSource glyph rendering |
| Dark/Light Mode | ✅ | ThemeManager detects via registry + SystemEvents, fires ThemeChanged |
| Animations | ✅ | WPFTicker at ~60fps, TranslateTo/FadeTo/ScaleTo/RotateTo all work |
| Transforms | ✅ | TranslationX/Y, Scale, Rotation → TransformGroup with RenderTransformOrigin |
| Shadow | ✅ | DropShadowEffect with radius, offset, opacity |
| Clip | ✅ | UIElement.Clip via Geometry.Parse |
| MenuBar | ✅ | WPF Menu with MenuItem hierarchy, keyboard accelerators |
| AutomationId | ✅ | AutomationProperties.AutomationId + Semantic properties |
| ToolTip | ✅ | FrameworkElement.ToolTip |
| ContextFlyout | ✅ | WPF ContextMenu with MenuItem hierarchy |
| VisualStateManager | ✅ | PointerOver, Pressed, Focused, Disabled state hooks |

### Essentials

Call `builder.UseWPFEssentials()` before `builder.Build()` on the WPF UI thread.
When `Build()` returns, every registered Essentials facade (`FileSystem.Current`,
`Preferences.Default`, `DeviceInfo.Current`, and the other supported APIs) uses the
same instance as dependency injection, including application overrides registered
before or after `UseWPFEssentials()`. Static calls are supported after `Build()`,
not while configuring the builder. Desktop capabilities are registered only when
they have a real Windows implementation. Location uses Windows Runtime APIs and
requires Windows 10 version 1809 or later. Media file selection is
implemented with `OpenFileDialog`, but camera capture is explicitly unsupported:
the legacy `Windows.Media.Capture.CameraCaptureUI` API is UWP-only, while the
supported desktop replacement requires a future Windows App SDK integration.
App actions additionally require an MSIX package identity. Physical sensors and
phone APIs remain explicit limitations.

Version tracking records a launch only when `VersionTracking.Track()` or a
tracking property is used, not merely when building the app.

The facades are process-wide: the most recently built app sets their instances.
Do not use them after disposing that app.

`FileSystem.AppDataDirectory` uses local application data and `CacheDirectory`
uses the temporary directory, each with the application name appended. Both
getters create the directory before returning it, without changing existing
contents; filesystem errors propagate to the caller.

Run the registration and filesystem regressions on Windows:
`dotnet test platforms\Windows.WPF\tests\Essentials.Tests\Windows.WPF.Essentials.Tests.csproj -p:UseMaui=false`.
The filesystem tests use unique application identities and real file writes;
they remove only their own directories, never the user storage roots.

| API | Status | Notes |
|---|---|---|
| AppInfo | ✅ | Assembly-based name, version, package; RequestedTheme |
| DeviceInfo | ✅ | OS version, DeviceIdiom.Desktop, `DevicePlatform.Create("WPF")` |
| Connectivity | ✅ | NetworkInterface.GetIsNetworkAvailable() |
| DeviceDisplay | ✅ | SystemParameters with DPI |
| FileSystem | ✅ | Environment.SpecialFolder paths |
| Preferences | ✅ | IsolatedStorage / registry-based |
| SecureStorage | ✅ | DPAPI (ProtectedData) |
| Clipboard | ✅ | WPF System.Windows.Clipboard |
| Browser | ✅ | Process.Start URL |
| Launcher | ✅ | Process.Start |
| Email | ✅ | mailto: protocol |
| Map | ✅ | Bing Maps URL |
| Screenshot | ✅ | Window/view RenderTargetBitmap capture; PNG/JPEG; independent streams |
| VersionTracking | ✅ | Preferences-backed |
| TextToSpeech | ✅ | Windows SAPI voices, locales, rate/volume/voice options, cancellation |
| Battery | ✅ | `GetSystemPowerStatus`, AC/battery source, saver state, change polling |
| MediaPicker | ⚠️ | Native image/video selection through `OpenFileDialog`; camera capture is explicitly unsupported until the Windows App SDK desktop API is integrated |
| SemanticScreenReader | ✅ | WPF UI Automation live-region announcements |
| AppActions | ⚠️ | Windows Jump List actions for MSIX-packaged apps; unpackaged apps report unsupported, and activation opens the process with `--maui-app-action <id>` |
| Geolocation | ⚠️ | Native Windows `Geolocator` one-shot and foreground listening; permission and status behavior requires packaged/unpackaged Windows validation |
| Share | ⚠️ | Stub — no native share dialog on Windows desktop |
| FilePicker | ✅ | Native WPF OpenFileDialog |
| Sensors | ⚠️ | Stubs (Accelerometer, Gyroscope, Compass, Barometer — N/A for desktop) |
| Haptics / Vibration | ⚠️ | Stubs (N/A for desktop) |

## Project Structure

```
src/
  Microsoft.Maui.Platforms.Windows.WPF/              # WPF backend library (net10 + net11)
  Microsoft.Maui.Platforms.Windows.WPF.Essentials/   # WPF Essentials library
samples/
  ControlGallery/                  # WPF Control Gallery (used by UI tests)
  Maui.Controls.Sample.Blazor/    # Blazor Hybrid sample
  Maui.Sample/                    # Multi-platform sample
tests/
  UITests/                         # 213 UI tests + WinUI comparison framework
```

## Prerequisites

### .NET 11 SDK

Install the latest .NET 11 SDK from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/11.0).

### Workloads

```bash
dotnet workload install maui-windows
dotnet workload list   # verify
```

## Building & Running

```bash
# Build libraries only (for NuGet packaging)
dotnet build build.slnf -property:Configuration=Release

# Build and run the Control Gallery sample
dotnet build samples\ControlGallery\ControlGallery.csproj
dotnet run --project samples\ControlGallery\ControlGallery.csproj

# Run UI tests (213 tests)
dotnet build tests\UITests\UITests.csproj
dotnet test tests\UITests\UITests.csproj --no-build
```

> **Note:** Build projects individually or use `build.slnf`. The full solution includes samples that may have additional dependencies.

## Testing

The handler regression suite exercises real native container callbacks and
selection, including CollectionView parenting, recycling, equal-valued items,
runtime item/group template and grouping changes, group headers and footers,
conversion failures, recursive handler disconnection, and DevFlow tree discovery. Template changes
rebuild realized roots without requiring an ItemsSource change and preserve
single/multiple selection of equal-valued grouped item occurrences. Single selection
is restored from the saved native occurrence, independently of the virtual
SelectedItem representation. Native selection exposes the underlying data through
MAUI's SelectedItem without moving selection to the first equal-valued grouped row.
Live-window cases select native rows through UI Automation and verify selection
survives template changes and footer insertion/removal without extra selection events or taps.
Retired template roots and their descendants disconnect
on clear, reuse, template replacement, conversion failure, and handler teardown:

```powershell
dotnet test tests\HandlerTests\HandlerTests.csproj -p:UseMaui=false
```

In the gallery, open **Collection View** and choose **CollectionView** in the
example picker. DevFlow can find realized contact labels by text or their name
as an automation id. Tapping **Alice Johnson** or **Bob Smith** updates the status
to `Tapped: <name>`, providing an observable check beyond a successful tap response.

The libraries and focused tests multi-target .NET 10 and .NET 11. The .NET 10
lane keeps the historical `AlertManagerSubscriptionTests` coverage for the
compatibility `DispatchProxy`; .NET 11 verifies the public typed
`IAlertManagerSubscription`.

The project includes **213 UI tests** covering all implemented controls, plus a **WinUI comparison framework** that captures side-by-side screenshots of the WPF and WinUI ControlGallery apps for visual parity validation.

```bash
# Run all UI tests
dotnet test tests\UITests\UITests.csproj --no-build

# Run comparison tests only (requires WinUI ControlGallery running)
dotnet test tests\UITests\UITests.csproj --no-build --filter "DisplayName~Compare"
```

Comparison screenshots are saved to `tests/UITests/Comparisons/`.

## Key Technical Notes

- .NET 11 uses public typed dialog subscriptions, public gesture dispatch, and
  `IGesturePlatformManagerFactory`. Reflection remains compiled only for `NET10_0`.
- The platform-agnostic `ViewHandler` has no-op `PlatformArrange` and returns `Size.Zero`. `WPFViewHandler` overrides these to bridge MAUI layout to WPF `Measure`/`Arrange`.
- WPF `System.Windows.Controls` and MAUI `Microsoft.Maui.Controls` share many type names — every handler file uses `using` aliases to disambiguate (e.g., `WButton = System.Windows.Controls.Button`).
- The `MauiWPFApplication` base class in `App.xaml` bootstraps the MAUI runtime within a WPF `Application`.
- Dialogs use MAUI 11's public `IAlertManagerSubscription`. The .NET 10 target
  retains the older `DispatchProxy` bridge solely for binary compatibility.
- `buildTransitive` targets opt WPF into Resizetizer and consume
  `MauiProcessedImage`, `MauiProcessedFont`, and `MauiProcessedAsset` through the
  public post-processing hooks. Runtime SVG loading is rejected; reference the
  processed bitmap name instead.
- Register Blazor with
  `AddMauiBlazorWebView().UsePlatformHandler<Microsoft.AspNetCore.Components.WebView.Maui.WPF.BlazorWebViewHandler>()`.

## Known Limitations

- **Essentials stubs:** FilePicker, Share, and sensor APIs are stubs — desktop doesn't have equivalent hardware.
- **Span.CharacterSpacing:** WPF has no direct CharacterSpacing API on TextBlock/Run — mapper is registered but no-op.
- **SwipeView:** Approximated via context menu rather than swipe gesture.
- **BlazorWebView:** DeveloperTools property is stubbed.

See [BACKEND_IMPLEMENTATION_CHECKLIST.md](BACKEND_IMPLEMENTATION_CHECKLIST.md) for the complete implementation status with detailed notes.

## License

MIT
