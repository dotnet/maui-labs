# Microsoft.Maui.Platforms.Linux.Gtk4

A .NET MAUI backend for Linux, powered by **GTK4**. Run your .NET MAUI applications natively on Linux desktops with GTK4 rendering via [GirCore](https://github.com/gircore/gir.core) bindings.

> **Status:** Early / experimental — contributions and feedback are welcome!

https://github.com/user-attachments/assets/70f2a910-94b3-437c-945a-6b71223c5cd3

## Screenshots

<table>
<tr>
<td><img src="docs/screenshots/home.png" alt="Home" width="400"/><br/><b>Home & Sidebar Navigation</b></td>
<td><img src="docs/screenshots/controls.png" alt="Controls" width="400"/><br/><b>Interactive Controls</b></td>
</tr>
<tr>
<td><img src="docs/screenshots/collectionview.png" alt="CollectionView" width="400"/><br/><b>CollectionView (Virtualized)</b></td>
<td><img src="docs/screenshots/fontawesome.png" alt="FontAwesome Icons" width="400"/><br/><b>FontAwesome Icons</b></td>
</tr>
<tr>
<td><img src="docs/screenshots/shapes.png" alt="Shapes" width="400"/><br/><b>Shapes & Graphics</b></td>
<td><img src="docs/screenshots/layouts.png" alt="Layouts" width="400"/><br/><b>Layouts</b></td>
</tr>
<tr>
<td><img src="docs/screenshots/controltemplate.png" alt="ControlTemplate" width="400"/><br/><b>ControlTemplate & ContentPresenter</b></td>
<td><img src="docs/screenshots/pickers.png" alt="Pickers" width="400"/><br/><b>Pickers & Search</b></td>
</tr>
<tr>
<td><img src="docs/screenshots/formattedtext.png" alt="FormattedText" width="400"/><br/><b>FormattedText & Spans</b></td>
<td><img src="docs/screenshots/transforms.png" alt="Transforms" width="400"/><br/><b>Transforms & Effects</b></td>
</tr>
<tr>
<td colspan="2"><img src="docs/screenshots/graphics.png" alt="Graphics" width="400"/><br/><b>GraphicsView (Cairo)</b></td>
</tr>
</table>

## Features

### Controls and handlers

| Category | Controls |
|----------|----------|
| **Basic Controls** | Label, Button, Entry, Editor, CheckBox, Switch, Slider, Stepper, ProgressBar, ActivityIndicator, Image, ImageButton, BoxView, RadioButton |
| **Input & Selection** | Picker, DatePicker, TimePicker, SearchBar |
| **Collections** | CollectionView (virtualized `Gtk.ListView` / `Gtk.GridView`), ListView, TableView, CarouselView, SwipeView, RefreshView, IndicatorView |
| **Layouts** | StackLayout, Grid, FlexLayout, AbsoluteLayout, ScrollView, ContentView, Border, Frame |
| **Pages & Navigation** | ContentPage, NavigationPage, TabbedPage, FlyoutPage, Shell (flyout, tabs, route navigation) |
| **Shapes** | Rectangle, Ellipse, Line, Path, Polygon, Polyline — Cairo-rendered with solid or gradient fills and strokes, and dash patterns |
| **Other** | GraphicsView (Cairo), WebView and HybridWebView (WebKitGTK) |

> **Layout architecture:** StackLayout, Grid, FlexLayout, and AbsoluteLayout all share a single `LayoutHandler` — the MAUI `Layout` base class is mapped once, and all concrete layout types resolve through it.

### Platform Features

- **Permissions (.NET 11)** — Static `Permissions` checks and requests report `Granted` for ungated
  desktop capabilities and `Unknown` for permissions whose availability may be mediated by the
  desktop, device access, or a sandbox. Requests do not themselves show a portal prompt. Flatpak
  finish-args and portals can restrict access independently of these statuses. The status does not
  guarantee that hardware or an Essentials implementation exists. App-defined permissions retain
  their own implementations. MAUI 10 and direct permission-instance calls cannot be bridged.
- **Native GTK4 rendering** — Every control maps to a real GTK4 widget, styled via GTK CSS.
- **UI synchronization context** — Async UI event handlers resume on the GTK main thread after `await` (unless they explicitly opt out with `ConfigureAwait(false)`).
- **Blazor Hybrid** — Host Blazor components inside a native GTK window via WebKitGTK.
- **Gestures** — Tap, Pan, Swipe, Pinch, and Pointer gesture recognizers via GTK4 event controllers, integrated through MAUI 11's public `IGesturePlatformManagerFactory`.
- **Animations** — `TranslateTo`, `FadeTo`, `ScaleTo`, `RotateTo` via `GtkPlatformTicker` + `Gsk.Transform` at ~60fps.
- **Transforms** — TranslationX/Y, Rotation, Scale via `Gsk.Transform`; Shadow (CSS `box-shadow`), Clip, ZIndex.
- **VisualStateManager** — Normal, PointerOver, Pressed, Disabled, Focused states via GTK4 event controllers.
- **RadioButton** — Ungrouped buttons use round GTK radio indicators; MAUI keeps sibling selection mutually exclusive within each parent. Changing `GroupName` detaches the old native group before joining the new one.
- **ControlTemplate** — Full ContentPresenter and TemplatedView support via `IContentView` handler mapping.
- **IndicatorTemplate** — IndicatorView hosts MAUI's templated indicator layout, including item binding contexts, selected visual states, collection changes, and a return to native dots when the template is cleared.
- **RadioButton templates** — Explicit ControlTemplates and View content render through MAUI's PresentedContent; View content without a template uses the MAUI default template.
- **Font icons** — Embedded fonts are registered process-locally with fontconfig/Pango (no persistent user-font copy), with FontImageSource rendering via Cairo.
- **FormattedText** — Rich text via Pango markup: Span colors, fonts, sizes, bold/italic, underline/strikethrough, character spacing.
- **Label TextTransform** — Plain and formatted text support live uppercase/lowercase updates. Spans inherit the label's transform unless explicitly overridden, using MAUI's invariant text transformations without changing source text.
- **Alerts & Dialogs** — `DisplayAlert`, `DisplayActionSheet`, `DisplayPromptAsync` via native GTK4 modal windows and MAUI 11's public typed `IAlertManagerSubscription` contract. Results are delivered after the native dialog closes or is destroyed, so awaiting a dialog before opening another won't leave the new window parented to the dismissed dialog.
- **Modal Pages** — `PushModalAsync` presents pages as native GTK4 dialog windows by default, with attached properties for custom sizing, content-fit sizing, and inline (legacy) presentation via `GtkPage`.
- **Brushes & Gradients** — SolidColorBrush, LinearGradientBrush, RadialGradientBrush via CSS gradients.
- **MenuBar** — `MenuBarItem` / `MenuFlyoutItem` via `Gtk.PopoverMenuBar`, integrated into Window and NavigationPage handlers via `GtkMenuBarManager` (not a standalone handler). Item text, enabled state, and menu collections refresh on the next GTK main-loop turn; commands execute once per activation. In a `Shell`, the Shell's own `MenuBarItems` and the current page's are shown together (ordered by `Priority`) and follow navigation. `KeyboardAccelerators` on `MenuFlyoutItem` become GTK shortcuts that run the item once and show as accelerator labels in menu bar and `ContextFlyout` menus; accelerators using `Cmd` (Mac only) are ignored.
- **Tooltips & Context Menus** — `ToolTipProperties.Text` and native right-click `MenuFlyout` menus via `Gtk.PopoverMenu`, with disabled items, separators, and submenus.
- **Shell flyout** — Follows `FlyoutBehavior` for any number of items: `Locked` docks the flyout beside the content, `Flyout` adds a menu button (`FlyoutIcon`, or the theme's menu icon) to the navigation bar and shows the flyout over the content while `FlyoutIsPresented` is true, dimmed by `FlyoutBackdrop` (it takes the keyboard focus; a click outside or Escape closes it and gives the focus back; a binding on `FlyoutIsPresented` keeps working), and `Disabled` hides it. The flyout uses the theme background unless `FlyoutBackground`/`FlyoutBackgroundColor` is set. The item list follows Shell's flyout items (`FlyoutDisplayOptions`, `FlyoutItemIsVisible`, menu items; live titles; disabled items are insensitive), scrolls per `FlyoutVerticalScrollMode`, marks the current destination and lets Up/Down move the selection; `FlyoutContent`/`FlyoutContentTemplate` replace it. `FlyoutHeader`, `FlyoutFooter`, `FlyoutWidth` and a right-to-left `FlowDirection` apply.
- **Theming** — Automatic light/dark theme detection via `GtkThemeManager`. `Application.UserAppTheme` also updates the WebKitGTK color scheme in WebView and BlazorWebView, including live changes; web pages can use `prefers-color-scheme` to respond. On GTK 4.20+ the backend sets `gtk-interface-color-scheme` only for explicit app overrides and observes `Gdk.Display` setting changes to keep the system theme live; older GTK uses `gtk-application-prefer-dark-theme`. Returning to `Unspecified` restores the desktop's current GTK theme name (including non-default themes such as Yaru), and later desktop theme changes remain observable.
- **Lifecycle Events** — `ConfigureLifecycleEvents().AddGtk()` hooks for `OnWindowCreated` and `OnMauiApplicationCreated`. A `Gtk.Window.OnCloseRequest` handler added in `OnWindowCreated` can return `true` to keep the window, for example to hide it to a tray icon.
- **Desktop integration** — App icons via hicolor icon theme, `.desktop` file generation, `MauiImage`/`MauiFont`/`MauiAsset` resource processing.
- **Single instance** — Starting the app again shows the most recently used window of the running one, or creates a new one through `CreateWindow` when all were closed. `OnApplicationActivated` is raised for each start.

WebView resolves relative `UrlWebViewSource` paths and explicit relative
`HtmlWebViewSource.BaseUrl` against the published `maui-assets/` folder beside the executable.
Relative stylesheets and links work there; query strings and fragments are preserved.
Replacing HTML at the same package base URL reloads and still reports the requested
base URL after navigation. On WebKitGTK before 2.54, this uses a temporary URL
to work around a hang observed in 2.52.6; 2.54.2 loads without the workaround
(the exact first fixed version is unverified). Known limitation on older versions:
the temporary URL can add a history entry when replacing HTML, so Back may
revisit stale markup or reload the package base instead of the previous markup.
Packaged pages use a `maui-app://package/` URI so **web content** can access only
files within that folder, not assemblies and configuration beside it. Managed
code using `FileSystem` remains able to open output-root resources. A missing or empty
`HtmlWebViewSource.BaseUrl` uses opaque `about:blank`: untrusted generated HTML
cannot read package assets unless the app explicitly supplies a package base.
Missing or escaping relative paths fail rather than falling back to the process
working directory.
The scheme is display-isolated from remote web pages and streams packaged files
without buffering them in memory. Core web MIME types have built-in mappings,
independent of the host MIME database. It registers once per native WebContext;
requests resolve the current package root without holding a handler or app.
Explicit absolute `file://` URLs (and absolute
file base URLs) outside the package remain the app's responsibility and pass
through unchanged, as do absolute HTTP(S) addresses. WebKitGTK's default
`allow-file-access-from-file-urls` setting is left untouched; explicit file
pages retain access to their relative stylesheets.
`WebViewPackage*Tests` exercise this with real WebKitGTK processes on Xvfb,
including stylesheets, links, missing files, traversal, and symbolic links.
The native CI matrix isolates each browser scenario in its own testhost and
also checks repeated WebView lifetimes within one app. The independent-WebContext
test alone disables WebKit's sandbox in its test launcher before the testhost starts:
it creates raw contexts before the handler's sandbox preflight can run. Production
WebViews and the other test classes retain their usual sandbox policy.

### Window sizing

Windows default to 1024 x 768 when the app does not specify a size. Set `Window.Width`
and `Window.Height` to request another initial or runtime size, and `Window.MinimumWidth`
and `Window.MinimumHeight` to impose application-specific lower bounds. GTK's native
content minimums still apply; there is no backend-imposed 800 x 600 minimum.
Root MAUI layouts reflow using their actual GTK allocation, including space reserved
by native containers and window chrome.

`Window.Width`/`Height` report the allocated client area (excluding a native titlebar),
and `Window.SizeChanged` follows actual allocation changes, not just size requests.
Pages, including `NavigationPage` and `Shell`, report their own native allocation;
the current content page excludes navigation chrome. Their `SizeChanged` and
`OnSizeAllocated` callbacks and top-level layout frames can be used for responsive UI.
Vertical `CollectionView` templates reflow at their allocated row width.
CollectionView has a transparent native list surface: an unset background shows
the parent, and `BackgroundColor` / `Background` brushes paint behind the items.
`RemainingItemsThresholdReached` and its command support incremental loading in
linear and grid layouts, vertically and horizontally. `-1` disables loading;
`0` triggers when the last data item is visible. A positive threshold triggers
when that many data items remain after the last visible item. The event fires
once per approach to the end and is re-armed when the items change or the user
scrolls away. Headers, footers, group headers and EmptyView do not count as data.
Notifications run after GTK layout so commands can safely append items.
Only scrolling (a change to a native scroll adjustment value) evaluates the
threshold; initial layout, threshold changes and item changes alone do not load
another page. Item changes still re-arm the next scroll notification.
If replacing a scrolled source clamps its nonzero offset back into range, that
clamp counts as scrolling and can request another page even when the new items
fit the viewport. A fresh short source at the origin still does not auto-load.
Item templates retain their own backgrounds and GTK retains its selection styling.
Observable CollectionView sources update the existing native model for Add,
Remove, Replace and Move notifications, retaining the native selection model and
unaffected item views. Group collections and observable items within each group
are observed; headers, footers and EmptyView share the incremental row updates.
Reset and replacing ItemsSource may rebuild the model. Refilling immediately
after a reset does not restore the retired model's offset.
`ItemsUpdatingScrollMode.KeepItemsInView` preserves the visible item and its
position within the viewport, including when items before it are removed.
`KeepScrollOffset` preserves the pixel offset instead, and `KeepLastItemInView`
follows the end after an update. These modes work with lists and grids on either
scrolling axis. Deferred adjustments wait for committed GTK layout and are
cancelled when a caller explicitly requests a scroll or disconnects the handler.
An explicit `ScrollTo` remains pending until its target has been allocated.
Collection changes in the same frame re-resolve that target rather than
capturing the old viewport, so the app's requested position takes priority over
the update scroll mode, including changes posted from a background thread.
Replacing the native model or items widget reissues that pending request.
Hidden or non-view template targets are retired, and allocation retries are
bounded, so an unrenderable target cannot block later updates or threshold events.
The same bounded restoration applies when a collection change removes the
visible anchor and its fallback row is hidden or has no usable allocation.
Anchors use native row geometry, which remains usable when GTK temporarily
invalidates a selected template child's allocation.
The surface rule uses one shared display-level CSS provider, so rebuilding a
CollectionView does not retain retired widget style contexts.
Horizontal linear CollectionView templates are measured without a width bound
and publish that width to GTK, so cards do not overlap. Changing orientation
remeasures the templates along the new scrolling axis.
Templated group headers retain their measured extent instead of default header
sizing. In horizontal lists, EmptyView fills the usable scrolling viewport minus
the header/footer widths and native row insets, so all three fit in one viewport.
Adjustment page sizes account for non-overlay scrollbars; changes are observed
even without a window resize. Adjustment notifications only invalidate deferred
tick work, avoiding size requests inside GTK's layout pass. Row overhead is
measured from the row and its child, without deprecated style-context insets.
EmptyView also tracks orientation changes.
String Header/Footer values are measured through their bound native rows too,
so theme padding is included in the reserved scrolling extent in either orientation.
Horizontal lists in auto-height parents still use the existing 50-pixel fallback
when no `HeightRequest` is set; deriving an intrinsic height from virtualized
items is a separate sizing follow-up.
`GridItemsLayout` uses a virtualized `Gtk.GridView`: `Span` sets the number of
columns for a vertical grid or rows for a horizontal grid, including live span
changes. Selection, templates, and ScrollTo share the list's model/factory path.
When there are no data rows, the grid uses one column (or one row horizontally)
so Header, EmptyView and Footer use the full cross axis and fit together in the
usable viewport. The requested Span is restored when items return. With data,
supplementary headers and footers still occupy individual grid cells rather
than spanning all columns/rows.
`HorizontalItemSpacing` and `VerticalItemSpacing` are not mapped yet; GTK's theme
controls the native inter-cell gaps. Explicit spacing is a known limitation,
not supported layout parity.
Only grid Span changes are observed; static linear-layout singletons
do not retain handlers through a `PropertyChanged` subscription. Switching
between native grid and list widgets preserves selection. The first vertical
grid template measure uses the cell width, and native grid accessibility uses
the Grid role while linear lists retain List.

The existing native sizing host covers initial sizing, minimum sizes, nested
layouts, scrolling, NavigationPage/Shell frames and events, independent windows,
unchanged allocations, decorated client areas, handler reconnect, and collection
cards. It runs in the normal GTK CI runtime matrix. To run the same checks on Linux:

```bash
RUN_GTK_RUNTIME_TESTS=1 GDK_BACKEND=x11 GSK_RENDERER=cairo GTK_A11Y=none \
  dbus-run-session -- xvfb-run --auto-servernum \
  dotnet test platforms/Linux.Gtk4/tests/Linux.Gtk4.Tests/Linux.Gtk4.Tests.csproj \
  --configuration Release --filter FullyQualifiedName~WindowSizingTests \
  --logger "console;verbosity=detailed"
```

### Shell navigation regression checks

Shell section navigation displays the top pushed page and restores the previous
page when popped, including route navigation, `PushAsync`, and `PopToRootAsync`.
The tab strip follows the displayed page's effective `Shell.TabBarIsVisible`,
including changes and navigation; by default it is shown for multiple sections.
Managed observer tests run with the normal GTK test project. The native regression
test additionally checks the selected notebook child, its mapped state, and a
positive GTK allocation in a real window. Run it on Linux with GTK and Xvfb:

```bash
MAUI_GTK_RUNTIME_TESTS=1 GDK_BACKEND=x11 GSK_RENDERER=cairo xvfb-run -a \
  dotnet test platforms/Linux.Gtk4/tests/Linux.Gtk4.Tests/Linux.Gtk4.Tests.csproj \
  --filter FullyQualifiedName~ShellNavigationRuntimeTests \
  --logger "console;verbosity=detailed"
```

The test uses a process-specific GTK application ID so concurrent net10/net11
test hosts cannot forward activation to each other on the shared D-Bus session.
It asserts that its own application completes with exactly one activation and
does not require a DevFlow broker.

`ShellFlyoutRuntimeTests` has one fact per flyout scenario: `FlyoutBehavior` switching
with `FlyoutContent`, header and footer, replacing content, `FlyoutWidth`, the item list
(items, live titles, scrolling, background, keyboard selection, disabled items), the
default background and `FlyoutBackdrop` over the page, a `FlyoutIsPresented` binding, a view
moving between parts, `FlowDirection`, the keyboard and back input while the flyout is open, `FlyoutIcon`
and a disconnected handler. It sends real key and button presses through XTest, so it
needs the X11 backend (`GDK_BACKEND=x11`) and `libXtst`. It runs with
`RUN_GTK_RUNTIME_TESTS=1` and `--filter FullyQualifiedName~ShellFlyoutRuntimeTests`.

### Handler mapper customization

Register new keys with `AppendToMapping` on the standard `Microsoft.Maui.Handlers`
mapper for `ActivityIndicator`, `CheckBox`, `DatePicker`, `Editor`, `Entry`, `Label`,
`RadioButton`, `Slider`, `Switch`, and `TimePicker`. These registrations can run
before or after `UseMauiAppLinuxGtk4`. The callback receives the actual GTK handler;
pattern-match `PlatformView` to the native type. Use `UpdateValue(key)` to rerun a
custom mapping.

The same controls also support new standard command keys, except for `CheckBox`
(whose stock command mapper casts to MAUI's concrete `CheckBoxHandler`) and
`DatePicker` (whose stock command mapper expects an `IPicker` view). Use the
backend command mappers for native commands.

GTK still owns its existing keys. `Entry.Text` and `Slider.Value` also run the
standard mapper after the GTK update because MAUI's default implementations
are no-ops here. Register `Entry.Text` customizations after `UseMauiAppLinuxGtk4`
because MAUI Controls replaces its stock Text mapping during hosting.
`ModifyMapping` on either key adds behavior but cannot suppress or replace the
GTK update.

`Picker`, `ProgressBar`, and `Stepper` use stock property mappers that cast to
concrete MAUI handlers despite their interface-typed public mapper fields.
`Button`, `Image`, and `ImageButton` depend on stock image-loading services or
handler contracts. For these controls, and to replace an existing GTK mapping,
use the backend's own mapper.

### Handler styling

Wrapping labels measure height against the available MAUI width, including
explicit and maximum width constraints, rather than GTK's rounded natural
width. This avoids an extra measured line when character spacing makes the
natural width slightly smaller than the text. If that rounded width would wrap,
the reported width grows just enough to preserve the measured line count,
without exceeding the constraint. Height is measured again at that same width,
so Auto columns and non-Fill alignment cannot clip an unexpected extra line.
One Pango layout copy per measure avoids GTK's cached arranged height request
without changing the live rendering layout.
Native `LabelMeasureTests` cover
the sidebar-style Grid header, narrow/wide remeasurement, formatted text,
padding, rendered Auto/Start-aligned arrangement, and native line-breaking/line-limit
configurations on both target frameworks.

`SwipeView` measures and arranges its content with MAUI's content layout, including
padding and the child's desired size. Horizontal drags reveal the configured
`SwipeItem` or `SwipeItemView` actions without changing that layout. Vertical-first
drags remain available to a parent scroll view. Tapping open content dismisses the
row without activating the content. Action visibility, text, background, icon and
enabled state update live; custom action widths follow content measurement changes.
With `SwipeItems.Mode="Execute"`, releasing past the threshold invokes the first
visible action (its command and `Invoked` event) rather than just revealing it.
Disabled actions are not invoked. `Auto` and `Close` close the row after execution;
`RemainOpen` leaves the actions open. Reveal mode still requires tapping an action.
The existing target-specific threshold behavior is preserved: MAUI 10's threshold
sets the open distance, while MAUI 11's threshold sets the trigger distance.
Execution is deferred until GTK's drag callback returns, so commands can remove
the row synchronously without retiring an active native gesture controller.
Dragging an already-open Execute side snaps it like Reveal without invoking
again. Close the row before executing the same side again; crossing from an open
side to the opposite Execute side can invoke that opposite action.

`CarouselView` renders a MAUI `ItemTemplate` (including `DataTemplateSelector`)
with each item as its binding context. Template roots inherit the carousel's
resources, and the active item stays in sync with `Position` and `IndicatorView`.
Collection changes, from any thread, are reconciled by item identity on the GTK thread: items
that are still present keep their views and state, templates are realized only for new items,
removed items are released, and the visible page doesn't slide. The linked `IndicatorView`
redraws on the GTK thread too. `CurrentItem` prefers the exact collection instance, then the
nearest value-equal item. Assigning `CurrentItem` a different instance that is `Equals` to the
current one is a no-op, because MAUI raises no property change for an equal value; use `Position`
to switch between value-equal items. All items are still realized up front (no virtualization), but
only the items that reach into the viewport are shown. Like iOS and Android, `PeekAreaInsets` narrow
each item by the leading and trailing inset along the scroll axis (`Left`/`Right`, or `Top`/`Bottom`
for a vertical `LinearItemsLayout`) so the neighbouring items show in the insets, and
`LinearItemsLayout.ItemSpacing` separates items. Swipes and position changes slide to the next item,
and with `Loop` the neighbours wrap around the ends (a two-item loop shows the other item on both
sides, drawing it a second time as a picture). A right-to-left `FlowDirection` mirrors the strip and the
swipe direction. Moving keyboard focus into a neighbouring item brings that item into view, and an item
whose layout changes is arranged again without a resize.

`ContentViewHandler` now hosts its content in `GtkLayoutPanel`, so child translation,
scale, rotation, anchors, and MAUI-arranged offsets use the same native allocation
path as layout children. `LayoutHandler` also preserves transforms across arrange
passes. `ContentView.IsClippedToBounds` clips translated content to its viewport;
clearing a separate `Clip` does not disable bounds clipping. ContentView and layout
roots share an allocation-driven layout helper. For direct ScrollView content it
uses the native viewport on non-scrolling axes and measures scrolling axes without
a bound, preserving scroll extent while allowing the viewport to shrink.

**Breaking change:** custom handlers compiled against the previous
`Gtk.Box` platform-view type must be rebuilt and use `GtkLayoutPanel` child APIs
(`AddChild` / `RemoveChild`, not `Append` / `Remove`).

The native regression runs on Linux with GTK 4.12+ and an isolated display:

```bash
RUN_GTK_RUNTIME_TESTS=1 GDK_BACKEND=x11 GSK_RENDERER=cairo \
  dbus-run-session -- xvfb-run -a dotnet test \
  platforms/Linux.Gtk4/tests/Linux.Gtk4.Tests/Linux.Gtk4.Tests.csproj \
  --filter FullyQualifiedName~ContentViewTransformTests
```

The ordinary managed test run skips native tests unless explicitly enabled.
Run each native test class in a separate process to keep GTK thread ownership isolated.
`ContentViewClippingTests` checks rendered header and content pixels and writes PNG
evidence when `GTK_TEST_ARTIFACTS` is set. `ContentViewRootLayoutTests` covers
ContentView/Border nesting and all ScrollView orientations; `GtkRootLayoutDriverTests`
checks root ownership, reparenting, callback disposal, and logged layout failures.

`Border` honors explicit and minimum/maximum sizes, including contentless color
swatches, and measures wrapping content within the resolved constraints. Ellipse
stroke shapes use a CSS ellipse for both the background and outline; a zero-width
stroke leaves no outline. `BorderHandlerTests` checks native swatch allocations,
constrained content measurement, and rendered shape/stroke transitions. It also
writes PNG evidence when `GTK_TEST_ARTIFACTS` is set.

GTK CSS font sizes use logical pixels (`px`), matching MAUI's device-independent
font sizes. Handler CSS is composed per widget, selector, and mapper, so font,
color, spacing, background, and border updates preserve one another. Custom
handlers should pass a complete fragment to `UpdateCss` / `UpdateCssWithSelector`
on every update, including null or empty CSS to remove that fragment's overrides.
The optional `property` key defaults to the calling method's name; shared helpers
must supply distinct keys for independently updated properties. For overlapping
declarations of equal specificity, the most recently updated fragment wins.
The original `ApplyCss` / `ApplyCssWithSelector` signatures remain available for
compiled custom handlers and share a legacy fragment per widget and selector.

### Transform point ownership

`Graphene.Point.Alloc()` returns a point owned by a GirCore `SafeHandle`.
Do not call its native `Free()` method after passing it to `Gsk.Transform.Translate`:
the handle still owns the allocation and will free it again during finalization.
This applies to layout-position points as well as anchor points.

### Blazor static web assets

BlazorWebView serves its content from the `wwwroot` folder next to the application, including Blazor's own
`_framework/blazor.webview.js`. The BlazorWebView package's build targets copy the static web assets of the app's packages
(and, in a Razor SDK project, of the app and its referenced projects) into `wwwroot` at build and publish, for the Razor SDK
and the plain SDK alike, so the output runs from any folder or machine. The Razor SDK's own manifest lists absolute paths of
the build machine and is not relied on. Only an executable (the app head) copies: class libraries leave their assets to the referencing app's own static web assets pipeline (`_content/<library>`). Set `EnableLinuxGtk4BlazorStaticWebAssets` to `false` to opt out.

### Blazor link navigation

BlazorWebView keeps `app://localhost/` navigation inside the app and opens external
links (including `mailto:` and `tel:`) through the desktop's registered URI handler.
Handle the MAUI `BlazorWebView.UrlLoading` event to select `CancelLoad` or
`OpenInWebView` instead. As on MAUI's Apple backend, new-window links such as
`target="_blank"` open externally without raising `UrlLoading`.
If no desktop application can handle a URI, the failure is logged and the Blazor
page remains loaded. GTK uses MAUI's internal event-args factory through a cached
delegate because that factory is not public in MAUI 10 or 11.
Automatic frame loads, reloads, scripted navigations, and web-only `blob:`/`data:`
URLs retain WebKit's native behavior rather than launching desktop applications.
`UrlLoading` applies to link activations, including links clicked inside embedded
frames; `blob:`/`data:` links default to `OpenInWebView` and can still be overridden.

### Screenshot and WebKit signal ownership

Screenshot capture uses `Gtk.Snapshot.ToNode()` and disposes the snapshot on the
GTK thread. Do not use `FreeToNode()` with a GirCore-owned snapshot: it consumes
the native object while its managed handle still owns it, causing invalid
toggle-ref removal or a native crash during subsequent collection.

`GtkWebViewSignals` supplies disposable signal arguments for WebKit navigation, load and
script-message notifications. Each connected callback must dispose its arguments
before returning. GirCore 0.8.1 copies signal `GValue`s, including references to
the sender and message; leaving those copies to finalization can destroy WebKit
objects on the .NET finalizer thread. Disposing only the extracted `JSCValue`
does not release the enclosing signal argument's reference.

### Essentials

| Status | Services |
|--------|----------|
| ✅ **Done** | AppInfo, AppActions, Battery (UPower), Browser (`xdg-open`), Clipboard (`Gdk.Clipboard`), Connectivity (NetworkManager), DeviceDisplay, DeviceInfo, Email (`xdg-open mailto:`), FilePicker (`Gtk.FileDialog`), FileSystem (XDG dirs), Launcher, Map, MediaPicker selection and GStreamer photo/video capture, Preferences (JSON), Screenshot, SecretStorage (Secret Service), SemanticScreenReader (`Gtk.Accessible`), Share (XDG Portal), TextToSpeech (`speech-dispatcher`/`espeak`), VersionTracking |
| ⚠️ **Partial** | Geolocation (GeoClue `where-am-i` one-shot and foreground polling; no long-lived D-Bus subscription), WebAuthenticator (basic OAuth via system browser) |
| ❌ **Stub** (13) | Accelerometer, Barometer, Compass, Contacts, Flashlight, Geocoding, Gyroscope, HapticFeedback, Magnetometer, OrientationSensor, PhoneDialer, SMS, Vibration — sensors and phone-specific APIs not applicable to desktop Linux |

Linux SecureStorage uses libsecret's `secret-tool` client and an unlocked
freedesktop.org Secret Service provider. Values are passed over standard input,
not command-line arguments, and this backend never falls back to plaintext files.
A missing `secret-tool` throws `FeatureNotSupportedException`; locked or unavailable
providers return an explicit operation error. Install the distribution's libsecret
tools package and configure a provider such as GNOME Keyring or KWallet.
Without that provider, an explicit SecureStorage error is expected, not a
successful in-memory fallback. The sample's **Clipboard & Storage** page has a
read-only availability check that displays this error without interrupting the
clipboard or preferences demos.

Linux camera capture requires `gst-launch-1.0`, `gst-inspect-1.0`, and the
GStreamer `v4l2src`, `videoconvert`, `jpegenc`, `vp8enc`, and `webmmux`
plugins. Photo capture writes JPEG and video capture writes VP8/WebM. The native
capture window supports cancellation and graceful video Stop; partial files are
deleted after cancellation, failure, empty output, or finalization timeout.
Capture opens candidates read/write and queries V4L2 capabilities, skipping inaccessible,
metadata-only and output-only nodes. Per-device capabilities take precedence over
aggregate capabilities. Capture selects the first usable `/dev/video*` device and never uses
`autovideosrc`, because that element can silently substitute `videotestsrc`
when no camera is available. Portal-only cameras without a V4L2 device are
therefore reported as unsupported. Missing tools/plugins, absent devices,
permission failures, and pipeline failures are explicit rather than an empty or
synthetic successful result.

Media selection recognizes GTK's cancellation/dismissal error domain and code before
GirCore wraps the error, so translated messages do not affect cancellation. Other
dialog errors propagate rather than being treated as an empty selection.

Semantic announcements use the active GTK window's accessibility context, not a
separate speech process. Nonblank announcements without an active application window
throw `InvalidOperationException`; call after activation, on the application dispatcher.
Blank announcements are ignored. This explicit precondition is not a best-effort
speech fallback and does not guarantee delivery by an assistive technology.

#### Use your own ISecureStorage implementation

An app can supply its own `Microsoft.Maui.Storage.ISecureStorage` implementation.
In the Linux app's `MauiProgram.cs`, register it before configuring the backend:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Storage;

// MySecureStorage is an ISecureStorage implementation supplied by your app.
builder.Services.AddSingleton<ISecureStorage, MySecureStorage>();
builder.UseMauiAppLinuxGtk4<App>();
```

`UseMauiAppLinuxGtk4()` keeps an existing `ISecureStorage` registration.
When the app is built, it also sets `SecureStorage.Default` to that service.
Both injected `ISecureStorage` instances and calls such as
`SecureStorage.GetAsync("api_token")` then use your implementation.

Your implementation must provide `GetAsync`, `SetAsync`, `Remove`, and `RemoveAll`,
and use a suitable secure storage service. Do not store secrets in plain text or
store an encryption key beside the encrypted data.

### Implementation Parity

| Category | Coverage | Notes |
|----------|----------|-------|
| Core Infrastructure | 100% | Dispatcher, handler factory, rendering pipeline |
| Pages | 100% | ContentPage, NavigationPage, TabbedPage, FlyoutPage, Shell |
| Layouts | 100% | All layout types including FlexLayout and AbsoluteLayout |
| Basic Controls | 100% | All 14 standard controls |
| Input Controls | 100% | Picker, DatePicker, TimePicker, SearchBar |
| Collection Controls | 100% | Virtualized CollectionView with logical parenting of realized template views, ListView, TableView, CarouselView, SwipeView |
| Navigation & Routing | 100% | Push/pop, Shell routes, query parameters |
| Alerts & Dialogs | 100% | All three dialog types + native modal dialog windows |
| Gesture Recognizers | 100% | All 5 gesture types |
| Graphics & Shapes | 100% | GraphicsView + all 6 shape types |
| Font Management | 100% | Registrar, manager, FontImageSource, named sizes |
| WebView | 100% | URL, HTML, JavaScript, navigation events |
| Animations | 100% | All animation types via GtkPlatformTicker |
| VisualStateManager | 100% | All visual states + triggers + behaviors |
| ControlTemplate | 100% | ContentPresenter, TemplatedView |
| Base View Properties | 100% | Opacity, visibility, transforms, shadow, clip, automation |
| FormattedText | 100% | All Span properties via Pango markup |
| MenuBar | 100% | MenuBarItem, MenuFlyoutItem, popover menus — integrated into Window and NavigationPage handlers |
| Essentials | Partial desktop coverage | Secure storage, media selection/capture, speech, battery, accessibility and desktop integration are implemented; location uses foreground GeoClue polling, while sensors and phone APIs remain limited or unsupported. |

## Prerequisites

| Requirement | Version |
|---|---|
| .NET SDK | 11.0.100 (GA); workloads installed from `eng/workloads/dotnet11-ga.json` when required |
| GTK 4 libraries | 4.12+ (system package) |
| WebKitGTK *(Blazor only)* | 6.x (system package) |
| GStreamer *(camera capture only)* | 1.0 command-line tools plus base/good plugins |

The templates and default documentation target `net11.0`. The shipping platform,
Essentials, BlazorWebView, and test projects retain `net10.0` assets for the
intentional MAUI 10 compatibility lane. A .NET 11 SDK can build both targets.
Private/reflection compatibility shims are compiled only into the `net10.0`
assets; the `net11.0` assets use public MAUI contracts exclusively.

### Install GTK4 & WebKitGTK (Debian / Ubuntu)

```bash
sudo apt install libgtk-4-dev libwebkitgtk-6.0-dev \
  gobject-introspection libgirepository1.0-dev \
  gir1.2-gtk-4.0 gir1.2-webkit-6.0 pkg-config
```

### Install GTK4 & WebKitGTK (Fedora)

> **Note:** Fedora package names below are unverified. Please open an issue if they need correction.

```bash
sudo dnf install gtk4-devel webkitgtk6.0-devel \
  gobject-introspection-devel pkg-config
```

> On Fedora versions where these package names apply, `gtk4-devel` and `webkitgtk6.0-devel` typically include the GObject Introspection typelibs, so separate `gir1.2-*` packages are usually not needed.

## Quick Start

### Option 1: Use the template (recommended)

```bash
# Install the template
dotnet new install Microsoft.Maui.Platforms.Linux.Gtk4.Templates --prerelease

# Create a new Linux MAUI app
dotnet new maui-linux-gtk4 -n MyApp.Linux
cd MyApp.Linux
dotnet run
```

The packaged template pins its GTK4 package references to the package version produced
by the same build. `UseMauiAppLinuxGtk4()` registers Linux Essentials, including
`SemanticScreenReader`, without a separate reference or registration. The legacy
`--essentials true` option emits the redundant explicit wiring for compatibility;
`--essentials false` does not disable Essentials. Use `--blazor true` to include the BlazorWebView package and its
`AddLinuxGtk4BlazorWebView()` registration. With the `Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView`
package referenced, the standard `builder.Services.AddMauiBlazorWebView()` is enough: `UseMauiAppLinuxGtk4`
finds the package and selects its handler for `BlazorWebView`, whichever call comes first.
`AddLinuxGtk4BlazorWebView()` and `AddMauiBlazorWebView().UsePlatformHandler<BlazorWebViewHandler>()` keep working, and a
handler the app registers itself (`UsePlatformHandler<MyHandler>()`, a factory, or a mapping for `BlazorWebView`) is kept: the
GTK4 handler is only added after all registrations, when the app chose none.

### Option 2: Add to an existing project manually

Add the NuGet package:

```bash
dotnet add package Microsoft.Maui.Platforms.Linux.Gtk4 --prerelease
```

Then set up your entry point:

**Program.cs**

```csharp
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Microsoft.Maui.Hosting;

public class Program : GtkMauiApplication
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public static void Main(string[] args)
    {
        var app = new Program();
        app.Run(args);
    }
}
```

**MauiProgram.cs**

```csharp
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Hosting;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp
            .CreateBuilder()
            .UseMauiAppLinuxGtk4<App>();

        return builder.Build();
    }
}
```

The core GTK package depends on the Linux Essentials package.
`UseMauiAppLinuxGtk4()` registers the platform implementations before returning.
Existing `AddLinuxGtk4Essentials()` calls are safe to keep but are no longer required.

#### Breaking/upgrade note

Older templates generated explicit references to both GTK4 and GTK4 Essentials.
When both packages are present, they must resolve to the same version. If you keep
both references, configure your dependency updater to upgrade them together.
Otherwise, remove the explicit `Microsoft.Maui.Platforms.Linux.Gtk4.Essentials`
reference (and its central version pin if unused); the core package brings in the
matching Essentials version. No change to your explicit registration call is required.

Upgrading only GTK4 can produce NuGet error `NU1605`. Do not suppress it: the two
packages share internal contracts, and mixing versions can break package file access or
stop AppInfo from following desktop theme changes. The newer packages also report
`MAUIGTK001` for mismatched versions that get past restore.

When `Build()` returns, all registered static Essentials facades use the same
instances as dependency injection, including application overrides registered
before or after `UseMauiAppLinuxGtk4()`. Call statics after `Build()`, not while
configuring the builder. Unsupported desktop capabilities retain their existing
stub behavior. Facades are process-wide: the most recently built app sets their
instances, and callers must not use them after disposing that app.

The `net11.0` GTK package only registers services in DI. MAUI 11's built-in
Essentials DI bridge connects those services to the static facades during
`Build()`; that asset does not link or invoke MAUI's private initializer
implementation. The linked compatibility initializer remains isolated to the
`net10.0` asset because MAUI 10 has no public equivalent.

`DeviceInfo.Platform` reports `DevicePlatform.Create("GTK")`. On MAUI 11,
screenshot support implements both `IScreenshot` and `IViewScreenshot`;
whole-window failures throw instead of returning a null value, while view capture
returns null only when the supplied platform object is not a GTK widget. PNG
results are reusable. The MAUI 10 asset retains `IScreenshot`.

`FileSystem.AppDataDirectory` and `CacheDirectory` use `XDG_DATA_HOME` and
`XDG_CACHE_HOME`, falling back to `~/.local/share` and `~/.cache`, respectively,
with the application name appended. Both getters create the directory before
returning it, preserve existing contents, and propagate filesystem errors.
Paths are resolved on every access, including changes to the XDG variables.

Run the registration and filesystem regressions on Linux:
`dotnet test platforms/Linux.Gtk4/tests/Essentials.Tests/Linux.Gtk4.Essentials.Tests.csproj`.
The filesystem tests cover XDG overrides and fallback paths with unique
application identities and real file writes; only their owned directories are
removed. These tests do not require a display.
Set `ESSENTIALS_NATIVE_GTK=1` under a real display (or `xvfb-run`) to also run the
GTK application activation/display regression; otherwise that test is explicitly skipped.

## XAML Support

`Microsoft.Maui.Platforms.Linux.Gtk4` relies on MAUI's normal transitive build assets for XAML.
In Linux head projects, `*.xaml` files are still collected as `MauiXaml` and compiled by MAUI's XAML build pipeline without extra package-specific overrides.

## Resource Item Support

Linux head projects can use MAUI resource item groups for common `Resources/*` paths:

- `MauiImage` from `Resources/Images/**`
- `MauiFont` from `Resources/Fonts/**`
- `MauiAsset` from `Resources/Raw/**` (with `LogicalName` defaulting to `%(RecursiveDir)%(Filename)%(Extension)`)
- `MauiIcon` from explicit items, or default `Resources/AppIcon/appicon.{svg|png|ico}`
- `MauiSplashScreen` from explicit items, copied to `splash/` for GTK packaging

The `net11.0` asset opts into MAUI 11's Resizetizer with
`ResizetizerPlatformType=linux`, selects the neutral-TFM backend with
`MauiActiveBackend=linux`, and consumes the public `MauiProcessedImage`,
`MauiProcessedFont`, and `MauiProcessedAsset` outputs through the public
`ResizetizerAfter*ProcessingTargets` hooks. Image and font output filenames and
`MauiAsset` logical names are preserved inside `maui-assets/` next to the executable
(for both .NET 10 and 11). `FileSystem.OpenAppPackageFileAsync` and
`AppPackageFileExistsAsync` check `maui-assets/` first, then fall back to the
executable's output root for `MauiImage`, `MauiFont`, and ordinary `Content`/`None`
files. WebView's and HybridWebView's package schemes are confined to `maui-assets/`; managed code
is not restricted. Callers constructing absolute paths to raw assets from
`AppContext.BaseDirectory` must now include `maui-assets/`. `MauiIcon`
continues to emit the Linux `hicolor` icon-theme layout, and runtime sets the GTK
window default icon name from that icon. MAUI 11 does not expose a generic
processed splash output for external backends, so GTK packages the declared
`MauiSplashScreen` source as its platform launch asset.

`Platforms/Linux/**` is registered through the public
`MauiPlatformSpecificFolder`/`BackendIdentity` contract, so a Linux head can keep
platform-only source and resources in that folder without affecting other heads.
The `net10.0` asset retains the established raw-copy resource path because MAUI 10
does not publish these external-backend processed-item contracts.

GTK uses portable SDK projects and MAUI NuGet build assets, not `UseMaui=true`
or a platform workload. The `maui` workload is not supported on Linux.

`UseMauiAppLinuxGtk4` registers the standard `HybridWebView`. Set `HybridRoot` and
`DefaultFile` to load packaged `MauiAsset` content, and reference
`_framework/hybridwebview.js` for raw messaging and typed invocation. Pages load from
`app://0.0.0.1/`, the same app-local origin as MAUI on iOS and Mac Catalyst, in a
private WebKit context. Both JavaScript-to-.NET channels (raw messages and
`InvokeDotNet`) are `fetch` POSTs to that origin; the handler accepts them only
from requests with that origin (or its Referer when WebKit omits Origin). Do not
suppress the Referer on the hybrid page: same-origin WebKitGTK fetches can omit
Origin. The desktop MAUI assemblies do not expose usable `WebResourceRequested` or
native initialization event data.

The package-only consumer fixture exercises .NET 10 and .NET 11 images, fonts,
raw assets, icons, splash assets, referenced-library logical names (including
Unicode and empty files), incremental changes and removal, no-build publish,
and collision failures:

```powershell
./eng/smoke-tests/community-resource-acceptance.ps1 -Backend gtk
```

GTK is the harness default while the community backend migration is being
landed in layers. Its explicit AppKit, WPF, and backend-switch modes are reserved
for their later platform layers; GTK CI does not invoke them.

## Adding Linux to a Multi-Targeted MAUI App

Since there is no official `-linux` TFM (Target Framework Moniker) from Microsoft, MAUI projects can't conditionally include the Linux backend via `TargetFrameworks` the way they do for Android/iOS/Windows. Instead, use the **"Linux head project"** pattern:

```
MyApp/                              ← Your existing multi-targeted MAUI project
├── MyApp.csproj                       (net11.0-android;net11.0-ios;...)
├── App.cs
├── MainPage.xaml
├── ViewModels/
├── Services/
└── Platforms/
    ├── Android/
    ├── iOS/
    └── ...

MyApp.Linux/                        ← New Linux-specific project
├── MyApp.Linux.csproj                 (net11.0, references Microsoft.Maui.Platforms.Linux.Gtk4)
├── Program.cs                         (GtkMauiApplication entry point)
└── MauiProgram.cs                     (builder.UseMauiAppLinuxGtk4<App>())
```

### Setup

1. **Create the Linux head project** next to your MAUI project:

```bash
dotnet new maui-linux-gtk4 -n MyApp.Linux
```

2. **Reference your shared code** — add a project reference from `MyApp.Linux.csproj` to your MAUI project (or a shared class library):

```xml
<!-- MyApp.Linux.csproj -->
<ItemGroup>
  <ProjectReference Include="../MyApp/MyApp.csproj" />
</ItemGroup>
```

3. **Run on Linux:**

```bash
dotnet run --project MyApp.Linux
```

### Why a separate project?

The platform-specific TFMs (`net11.0-android`, `net11.0-ios`, etc.) are powered by .NET workloads that Microsoft ships. Creating a custom `net11.0-linux` TFM would require building and distributing a full .NET workload — complex infrastructure that's unnecessary for most use cases.

The separate project approach works with standard `dotnet build`/`dotnet run`, is NuGet-distributable, and keeps your existing MAUI project unchanged.

## DevFlow Integration

The GTK4 backend supports [DevFlow](../../src/DevFlow/) for AI-assisted UI inspection, automation, and debugging, including the Blazor CDP bridge. To enable it, set `EnableMauiDevFlow=true` in `Directory.Build.props` (or pass it as an MSBuild property):

```xml
<!-- Directory.Build.props -->
<PropertyGroup>
  <EnableMauiDevFlow>true</EnableMauiDevFlow>
</PropertyGroup>
```

When enabled, the sample project (`samples/Linux.Gtk4.Sample`) conditionally references the DevFlow agent and Blazor projects:

```xml
<ItemGroup Condition="'$(EnableMauiDevFlow)' == 'true'">
  <ProjectReference Include="..\..\..\..\src\DevFlow\Microsoft.Maui.DevFlow.Agent.Gtk\Microsoft.Maui.DevFlow.Agent.Gtk.csproj" />
  <ProjectReference Include="..\..\..\..\src\DevFlow\Microsoft.Maui.DevFlow.Blazor.Gtk\Microsoft.Maui.DevFlow.Blazor.Gtk.csproj" />
</ItemGroup>
```

## Building from Source

From the repository root, run the template regression checks with PowerShell 7:

```powershell
pwsh -File eng/smoke-tests/gtk-template-smoke-test.ps1 -BuildApps
```

This packs the templates with default and overridden package versions, generates
the default app and all Essentials/Blazor option combinations in isolated template
hives, and checks their references and registration. `-BuildApps` also packs the
backend packages, restores/builds the default-version apps, and checks the
`SemanticScreenReader` DI and static defaults without loading native GTK.
Omit `-BuildApps` for template-only checks. GTK window rendering and speech output
still require Linux runtime validation.

```bash
git clone https://github.com/dotnet/maui-labs.git
cd maui-labs/platforms/Linux.Gtk4
dotnet restore
dotnet build
```

### Managed regression tests

The CSS composition and font CSS tests do not require GTK native libraries or a display.
From `platforms/Linux.Gtk4`, run:

```bash
dotnet test tests/Linux.Gtk4.Tests/Linux.Gtk4.Tests.csproj
```

The Linux GTK4 CI build uses .NET 11 and runs the managed registration, public
build-contract, handler-selection, and Essentials DI-bridge tests. These checks
do not require GTK initialization and do not claim native UI coverage.

### Native regression tests in the shared test host

Native tests live alongside managed tests in `Linux.Gtk4.Tests`, use
`[GtkRuntimeFact]` and the `GTK runtime` collection, and opt in with
`RUN_GTK_RUNTIME_TESTS=1` on Linux. Normal portable test runs skip these cases;
those skips are not native validation. Run each native class in a separate
process because GTK initialization is thread-affine.

The CollectionView tests require Linux, GTK 4.12 or newer, and a display. They exercise the real
GTK list-item factory, including logical parenting, DevFlow tree discovery,
source replacement, runtime item/group-header template replacement, group headers,
and recursive handler disconnection of retired roots and nested template children.
Cleanup is checked after source replacement, template rebuild, and handler teardown,
including repeated cleanup without duplicate disconnection. Template changes do not
require an ItemsSource change. The suite also covers signal cleanup during factory
and visual-state controller replacement.

`GtkBlazorWebViewLifetimeTests` requires WebKitGTK 6.0 and covers script-message
handler cleanup on disposal.

`HybridWebViewRuntimeTests` loads a packaged page through the standard MAUI
`HybridWebView` and covers asset serving (including 404s and path escapes), raw
messages both ways, concurrent JavaScript and .NET invocation, top-level `const`
methods, exceptions and null results, rejected foreign-origin calls, and pending
calls being cancelled on disconnect. CI runs it on MAUI 11 and MAUI 10.

`GtkSignalLifetimeTests` repeatedly connects real MAUI button and layout handlers,
forces collection, emits native clicks, and verifies that click and visual-state
controller signals are disconnected before retiring their owners across 400
button and 400 layout lifecycles. The test owns the default GLib main context,
checks that worker dispatch is deferred to the GTK thread, and drains queued
native toggle-ref removals there after forced finalizers finish. GTK phases,
including callback draining and teardown, run inside bounded `NoGCRegion`s. If
the runtime refuses a region or detects a collection or budget overrun at phase
exit, the test reports the phase and budget in an assertion. This check cannot
intercept a native fault that occurs before the phase exits.

GirCore can still remove managed instance-cache entries and free boxed GValues
on the finalizer thread. The test sequences its own forced collections without
changing those release paths or repairing GirCore's cache synchronization or
`ToggleNotify` diagnostics. Real applications do not have this test's GC
boundaries and can still hit the upstream race during automatic collection.

`ContentViewRootLayoutTests` covers child-size changes without window resizing,
measure invalidation and idle layout convergence.

`StartupLayoutTests` starts the first window with a Shell root page containing a
ScrollView, stacked heading, initially hidden button row, and CollectionView.
It checks managed and native allocations when background-loaded cards arrive and
the hidden content becomes visible, without navigation or window resizing, then
expands the collection viewport to check both realized cards.

The Picker regression checks item replacement, no selection, collection
mutations, managed selection mapping, native selection notifications, the
`Title` placeholder row, and disconnect/reconnect behavior. GTK 4.16+ cannot
leave a non-empty `GtkDropDown` unselected, so while `SelectedIndex` is `-1`
the handler shows `Title` (or a blank row) at position 0 and removes it once
an item is picked.

The synchronization-context regression starts a real `GtkMauiApplication`,
invokes an async MAUI button handler from the GTK main loop, and checks thread
identity, context preservation across repeated awaits, native label updates,
and restoration of the original context after shutdown.

From the repository root on Linux, use the shared class runner (PowerShell 7,
`dbus-run-session`, and `xvfb-run` are required):

```bash
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass CollectionViewHandlerTests
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass GtkBlazorWebViewLifetimeTests
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass BlazorLinkNavigationTests
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass GtkSignalLifetimeTests
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass PickerSelectionTests
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass GtkSynchronizationContextTests
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass ContentViewRootLayoutTests
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass StartupLayoutTests
pwsh -File platforms/Linux.Gtk4/tests/run-native-tests.ps1 -TestClass GtkTransformTests
```

The runner requires a .NET 11 SDK, creates a private DBus session and display, requires nonzero executed
tests with no failures or skips in the TRX, and rejects missing/empty filtered
classes. Use a fresh `-ResultsDirectory` when repeating a run to preserve prior
evidence. Use `-TestProject` and `-TestNamespace` to select tests in another project.
For a project with a different target framework, pass `-TestFramework` explicitly
(the DevFlow GTK snapshot project targets both `net10.0` and `net11.0`, and CI runs each).
Without an override, the runner selects `net11.0`, or `net10.0` for a MAUI 10 version.
CI's `runtime` matrix runs one existing native class per process; retain
the union of native class entries when integrating other platform changes.
The runner also keeps `--blame-crash` enabled and uploads mini dumps. GirCore
0.8.1 includes [gircore/gir.core@70f5465090b0](https://github.com/gircore/gir.core/commit/70f5465090b0),
which catches exceptions in the unmanaged `InstanceCache.ToggleNotify` callback.
Its diagnostic still looks up the native instance's type, which can itself
crash or throw if the instance is no longer valid. Native tests dispose owned
GObject wrappers on the GTK thread and run target frameworks in separate test
hosts without sharing GTK global state.

JavaScript evaluation in the backend and the DevFlow GTK bridge goes through
`WebViewJavaScriptExtensions.EvaluateJavaScriptToStringAsync`/`RunJavaScriptAsync`
rather than GirCore's `WebView.EvaluateJavascriptAsync`. GirCore wraps the returned
`JSCValue` in a toggle-referenced object whose release is queued onto the main loop
when it is collected or disposed; that release could run after navigation destroyed
the JavaScript context (or after JavaScriptCore reused the pointer), crashing inside
`libjavascriptcoregtk`. The helpers convert the result and unref the native value
inside WebKit's completion callback on the GTK thread instead. Use them in
application code too.

Sample validation identified two additional concrete ownership defects:
consuming a GirCore-owned screenshot snapshot, and finalizer-thread release of
copied WebKit signal `GValue`s. Both now have native regression coverage with
forced finalization. Native snapshot and repeated evaluation/navigation tests
pass on .NET 10 and .NET 11. The complete shared integration suite also passed
against the .NET 11 GTK sample (226 tests). Both GTK integration lanes are
blocking, including SecureStorage's explicit unavailable-provider contract;
crash reports and backtraces remain uploaded on failure.

The transform regression creates a real GTK window and repeatedly scales and
rotates a button at origin, off-origin, translated, and translation-cancelled
positions. Forced finalization detects native point double frees; coordinate
assertions check that transforms still work.

The native CI job runs each test class in a separate process to keep GTK
initialization on one thread and uploads its TRX results.

### Run the sample app

```bash
# Sample app (includes native controls, Blazor Hybrid, essentials, and more)
dotnet run --project samples/Linux.Gtk4.Sample
```

For a focused DevFlow check, set `MAUI_SAMPLE_COLLECTIONVIEW=1` when launching
the sample with `-p:EnableMauiDevFlow=true`. Choose **CollectionView** in its
example picker. Realized contact labels are discoverable by text and by their
name as an automation id. Tapping **Alice Johnson** or **Bob Smith** updates the
status to `Tapped: <name>`. Unrealized rows are not logical children until GTK
realizes them.

The native CI job also builds the DevFlow-enabled sample and runs
`tests/devflow_collectionview_smoke.py` under dbus/Xvfb. It verifies the owned
process identity before mutation, checks a CollectionView background pixel through
the native list, asserts both command outcomes and checks that horizontal contact
cards do not overlap, checks allocations in vertical and horizontal grids, then uploads
the application log, query/tap JSON, tree and screenshot as
`gtk-collectionview-devflow-evidence`.

## Project Structure

```
Linux.Gtk4.slnx                                            # Platform-local solution file
├── src/
│   ├── Linux.Gtk4/                                         # Core MAUI backend
│   │   ├── Handlers/                     # GTK4 handler implementations
│   │   ├── Hosting/                      # AppHostBuilderExtensions (UseMauiAppLinuxGtk4)
│   │   └── Platform/                     # GTK application, context, layout, theming
│   ├── Linux.Gtk4.Essentials/                             # MAUI Essentials for Linux (clipboard, etc.)
│   └── Linux.Gtk4.BlazorWebView/                          # BlazorWebView support via WebKitGTK
├── samples/
│   └── Linux.Gtk4.Sample/                                 # Sample app (controls, Blazor, essentials)
├── templates/                            # dotnet new templates
└── docs/                                 # Documentation
```

## NuGet Packages

| Package | Purpose |
|---|---|
| `Microsoft.Maui.Platforms.Linux.Gtk4` | Core GTK4 backend — handlers, hosting, platform services, and the Linux Essentials dependency |
| `Microsoft.Maui.Platforms.Linux.Gtk4.Essentials` | MAUI Essentials (clipboard, preferences, device info, etc.); included by the core package |
| `Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView` | Blazor Hybrid support via WebKitGTK |
| `Microsoft.Maui.Platforms.Linux.Gtk4.Templates` | `dotnet new` project templates |

## Key Dependencies

| Package | Purpose |
|---|---|
| `GirCore.Gtk-4.0` | GObject introspection bindings for GTK4 |
| `GirCore.WebKit-6.0` | WebKitGTK bindings (Blazor support) |
| `Microsoft.Maui.Controls` | .NET MAUI framework |
| `Tmds.DBus.Protocol` | D-Bus client for Linux platform services |

## License

This project is licensed under the [MIT License](LICENSE).
