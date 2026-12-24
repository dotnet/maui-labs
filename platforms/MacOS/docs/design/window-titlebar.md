# Design proposal: `Window.TitleBar` on the AppKit backend

> **Status: design proposal. Nothing here is implemented yet.** This document asks the
> reviewers (@Redth, @aritchie) to decide the open questions at the end before
> implementation starts. Backend paths are relative to `platforms/MacOS/src/` at
> `16875a70`. Upstream links point to dotnet/maui `main` at `ad1c87ea` ([`U`][u]).

## 1. Problem

`Microsoft.Maui.Controls.Window.TitleBar` ([`Window.cs:85-88, 222-226`][u-window]) is
silently ignored on AppKit. `WindowHandler.Mapper` has no `TitleBar` entry
(`MacOS/Handlers/WindowHandler.cs:120-137`), so the `TitleBar` never gets a handler: DevFlow
reports it at `-1 × -1` and the window shows the standard titlebar. The .NET MAUI Gallery
therefore disables its TitleBar sample on macOS (`MacOSPlatformNotes.cs`, `"title-bar"`).

The AppKit head consumes the **generic `net10.0`/`net11.0` Controls and Core assets**. There:

* `IWindow.TitleBar` does not exist, because it is compiled only `#if WINDOWS || MACCATALYST`
  ([`IWindow.cs:143-144`][u-iwindow]). The backend must therefore read the
  `Controls.Window.TitleBar` property and key its mapper on the string `"TitleBar"`, as it already
  does for its `MacOSWindow` attached properties.
* `TitleBar` has no platform partial, so `IsVisible` changes are not forwarded to any root
  manager (compare [`TitleBar.Windows.cs`][u-tbwin] and [`TitleBar.iOS.cs`][u-tbios]).
* The default template reserves space for **Windows** caption buttons, because the margin is
  applied whenever `MACCATALYST` is not defined (§8).

## 2. Goals and non-goals

**Goals**
1. Any MAUI app that sets `Window.TitleBar` gets a working custom titlebar on AppKit with no
   app code: the same `TitleBar` type, the same default template, and the same `Title`,
   `Subtitle`, `Icon`, `LeadingContent`, `Content` and `TrailingContent`, plus
   `PassthroughElements`, `IsVisible`, height and `FlowDirection` semantics as Windows and
   Mac Catalyst.
2. The window stays a good Mac citizen: native traffic lights, window dragging, the system
   double-click action, full screen, right-to-left layout, VoiceOver, and the existing native
   `NSToolbar`, sidebar and sheets keep working.
3. No behaviour change for windows without a `TitleBar`. The new code path is entered only
   while a `TitleBar` is set.
4. No new public API.

**Non-goals**
* Repositioning or restyling the traffic lights (`trafficLightPosition`-style hacks). §6.
* Hosting `ToolbarItems` inside the `TitleBar`, or moving the `NSToolbar` below it.
* `IWindow.TitleBarDragRectangles` (Windows-only, [`WindowHandler.cs:41`][u-whandler]).
* Per-window titlebar materials or vibrancy beyond the `TitleBar.Background` the app sets.

## 3. How the other platforms do it

| | Windows | Mac Catalyst |
|---|---|---|
| Host | `WindowRootView` puts the platform view in `AppTitleBarContentControl`, and the content gets a top margin equal to its height ([`WindowRootView.cs:458-520`][u-wrv]). | `WindowViewController` adds the view above a content wrapper whose top constraint equals the measured height ([`WindowViewController.cs:107-185`][u-wvc]). |
| Height | Measured; ≥ 48 selects the *Tall* caption height. | `Measure(width, ∞)`, then arranged at the measured height (`:179`). |
| System buttons | Hard-coded 150 pt template margin. `AppWindowTitleBar.LeftInset`/`RightInset` are **not** exposed. | 80/90 pt leading margin applied only to the default template, and 0 in full screen ([`TitleBar.cs:50-91`][u-tb-cat], dotnet/maui#30378, dotnet/maui#33157). |
| Drag / passthrough | `InputNonClientPointerSource` passthrough rectangles of each passthrough element's *presented content*, so the empty parts of `PART_Content` still drag ([`WindowRootView.cs:231-262, 572-601`][u-wrv-pass]). | **None**: "Only dragging the top of the titlebar will move the window … inside of elements like buttons" ([`WindowViewController.cs:31-35`][u-wvc]). |
| Native title | n/a | `UITitlebar.TitleVisibility = Hidden` while a TitleBar is set (`:141-151`). |
| Safe area | `TitleBar` reports `ISafeAreaView.IgnoreSafeArea => true` ([`TitleBar.cs:358`][u-tb-safe]). | Same. |
| Active state | `Window.Activated`/`Deactivated` drive the `TitleBarTitleActive/Inactive` visual states ([`TitleBar.cs:405-416, 491-499`][u-tb-act]). | Same. |

## 4. Recommended architecture

**A content-hosted titlebar band over a transparent native titlebar.** In short:

1. **Mapping.** Add `[nameof(Window.TitleBar)] = MapTitleBar` to `WindowHandler.Mapper`.
   `MapTitleBar` reads `((Window)VirtualView).TitleBar` and, as Catalyst does, disconnects the
   previous TitleBar's handlers when it is replaced (`WindowViewController.cs:123-136`). It then
   creates or updates one internal `MacOSTitleBarHost` per window. Verify, and if needed add,
   the handler registration for `TitleBar`/`TemplatedView` → `ContentViewHandler`
   (`MacOS/Hosting/AppHostBuilderExtensions.cs:36-37` registers only `ContentView` and
   `ContentPresenter`).
2. **Host.** `MacOSTitleBarHost` is a flipped `NSView` that contains the TitleBar's platform
   view. It owns hit testing (§7), the reserved insets (§6) and its own layout. It is
   inserted above the root content in z-order, at the top of the window's content
   **column** (§5).
3. **Native chrome while a TitleBar is visible.** The host turns on `FullSizeContentView`,
   `titlebarAppearsTransparent = true` and `titleVisibility = .hidden`, which Catalyst also
   hides. It restores the `MacOSWindow` values when the TitleBar is hidden or removed (§10).
   Transparency is **load-bearing**. With the backend's default opaque titlebar
   (`MacOSWindow.cs:92-97`, `README.md:89-91`), `NSToolbarView` swallows every click in the
   band. The spike measured this in `itemsOpaque`, with every band hit going to
   `NSToolbarView`.
4. **Content below it.** Content moves down by the TitleBar's effective height `H` (§9):
   * In the plain root, the page frame is pushed to `y = H` in
     `FlippedNSView.RelayoutContent` (`WindowHandler.cs:41-60`). This matches Catalyst's
     wrapper constraint.
   * In the split root, the detail column's root view gets
     `additionalSafeAreaInsets.top = max(0, H − nativeBand)` ([doc][a-asai], macOS 11+).
     The existing safe-area consumers then move automatically: `ShellContentContainer` tabs
     (`ShellContentContainer.cs:64`), `MacOSContainerView` (`MacOSContainerView.cs:99-111`) and
     overlay modals that use `SafeAreaRect` (`MacOSModalManager.cs:382, 427`).

   The spike confirmed that both mechanisms propagate to descendants (Appendix A6).
5. **Sheets.** Modal sheets (`NSWindow.BeginSheet`, `MacOSModalManager.cs:13, 187`) attach at
   the top of the content layout rectangle, which is now inside the TitleBar.
   `MacOSWindowDelegate` implements `window(_:willPositionSheet:using:)` ([doc][a-sheet]) to
   attach them at the TitleBar's bottom edge.

### Alternatives considered

| Option | Pros | Cons | Verdict |
|---|---|---|---|
| **A. Content-hosted band (recommended)** | It is an ordinary MAUI view tree, so layout, VSM, bindings, VoiceOver and `FlowDirection` work as elsewhere. Any height. It owns the top edge like Windows and Catalyst. The spike verified hit testing for passthrough, drag, traffic lights and toolbar items. | We own dragging, double-click and insets. Requires a transparent titlebar. Toolbar items overlay the band. | ✅ |
| **B. `NSTitlebarAccessoryViewController` (`.bottom`)** | Native placement, safe area included automatically (spike: `contentSafeAreaTop` 52 → 88), and native full-screen reveal through `fullScreenMinHeight` ([doc][a-fsmh]). | It is a **second row under** the traffic lights and toolbar, not a titlebar (Appendix A4). Only `.bottom/.left/.right` are allowed ([doc][a-layout]). AppKit chose the height: 32 requested, 36 laid out. A different visual contract from Windows and Catalyst. | ❌ Possibly a later opt-in. |
| **C. One `NSToolbarItem` whose view is the TitleBar** | Native toolbar behaviour. | Item sizing and overflow fight a full-width view. Height is limited to the toolbar style. Conflicts with `ToolbarItems`. | ❌ |
| **D. Replace the native titlebar (borderless or `titled` off)** | Full control. | Loses traffic lights, resize corners, full screen, Stage Manager and the accessibility window role. | ❌ |

## 5. Both window roots

`MapContent` has two roots (`WindowHandler.cs:320-404`):

* **Plain root.** `FlippedNSView` is the `contentView` (`:289-290, :379-393`). The host spans the
  full window width at `y = 0`, and the traffic lights overlay its leading edge. This is the
  gallery sample's case and the first phase.
* **Split root.** Shell, `FlyoutPage` and the native-sidebar `FlyoutPage` set an
  `NSSplitViewController` as `contentViewController` (`:330-376`), with a full-height sidebar
  (`ShellHandler.cs:204, 217`). **Recommendation: place the host at the top of the *detail
  (content) column*.** While the sidebar is open, the traffic lights and the toggle-sidebar item
  stay in the sidebar, and the TitleBar starts at the divider. That keeps PR #1041's sidebar
  chrome and the tracking separator intact. When the sidebar collapses, the detail column spans
  the window and the host's leading inset grows to cover the traffic lights and the toggle.
  The spike's `split` case verified hit testing and pixels.
  *Alternative:* wrap the split VC in a container VC with the band full width above it
  (spike `splitWrapped`). That matches the Windows and Catalyst geometry, where the TitleBar
  spans above the flyout. It costs the full-height sidebar, makes the tracking separator
  meaningless, and puts the toggle-sidebar button **on top of** the TitleBar's leading content
  (Appendix A5). → Open question Q1.

Switching roots at runtime (`Window.Page` replaced) re-parents the host. Modal hosting is
recreated on the split path today (`:366-371`), and the host must survive that.

## 6. Traffic lights and reserved insets

* Inset source: the union of `standardWindowButton(.close/.miniaturize/.zoom)` frames
  ([doc][a-swb]), converted into host coordinates, plus a fixed 8 pt gap. While the sidebar is
  collapsed it also includes the toggle-sidebar item. The geometry changes with the toolbar
  style, so the values are **read, never hard-coded**. On macOS 27.3 the spike measured the lights
  spanning x 9–69 with no toolbar (32 pt band), 12–72 with `UnifiedCompact` (40 pt) and 19–79 with
  `Unified` (52 pt). Upstream had to update its hard-coded Catalyst value for Liquid Glass
  (dotnet/maui#33157). Reading the frames avoids that class of bug.
* Recompute when: the frame changes, the toolbar or toolbar style changes, full screen is
  entered or left, the sidebar collapses or expands, or the layout direction changes.
* Toolbar items that overlay the band are covered in §11 and Q2.
* Exposure to templates: MAUI exposes **no** inset API on any platform. Windows hard-codes
  150 pt, and Catalyst applies a margin to the default template only. Parity means:
  **the default template gets the inset (§8); custom templates are the app's responsibility**,
  as they are on Windows and Catalyst. Options to expose it without public API are in Q4.
* No repositioning: moving the buttons (`setFrameOrigin` on the standard buttons) is reset by
  AppKit on resize and full screen, and is a well-known source of flicker. Vertical centring in
  a tall TitleBar is deferred (Q5).

## 7. PassthroughElements, dragging and double-click

`MacOSTitleBarHost.HitTest` calls `base.HitTest`. If the result is, or is inside, the platform
view of a passthrough element, the host returns it so the control receives the event. Like
Windows, the host uses each `IContentView` element's `PresentedContent`
(`WindowRootView.cs:583-586`), so the empty part of `PART_Content` still drags. Otherwise it
returns itself. `mouseDown` then calls `window.performDrag(with:)` ([doc][a-drag]), which gives
window-server drags, Spaces and Stage Manager. The backend's BlazorWebView titlebar overlay
already uses the same pattern (`MacOS.BlazorWebView/BlazorWebViewHandler.cs:690-751`).

* The spike verified that a content-hosted band under a **transparent** titlebar gets the hit for
  empty band areas and for passthrough controls. The traffic lights still hit
  `_NSThemeCloseWidget`. `NSToolbar` item views keep priority, and the gaps between items fall
  through to the band (Appendix A2).
* **Double-click:** AppKit does **not** apply the titlebar double-click action to content views.
  The spike's synthetic double-click inside the band only reached the view, and the frame did
  not change. `mouseDownCanMoveWindow` alone did not zoom either. The host therefore reads the
  global `AppleActionOnDoubleClick` default: `Minimize` → `performMiniaturize`;
  `Maximize`/`Zoom`/`Fill` → `performZoom`; `None` → nothing. The legacy
  `AppleMiniaturizeOnDoubleClick` is the fallback. This key is **undocumented**. macOS 26+
  writes `Fill` (iina/iina#6658), and `performZoom` only approximates *Fill*. The existing
  Blazor overlay always zooms (`BlazorWebViewHandler.cs:744-750`), and should share this helper.
* Passthrough content keeps normal AppKit focus and keyboard behaviour. Gestures on
  non-passthrough TitleBar children drag the window, as they do on Windows.
* **BlazorWebView conflict:** its overlay is added to the theme frame above everything and
  intercepts the band (`BlazorWebViewHandler.cs:602-650`). It must not install while a TitleBar
  host owns the band. Otherwise passthrough elements become unclickable.

## 8. The default template's 150 pt margin

Measured with a probe against the real NuGet assets:

| Asset | Default template, LTR | RTL | Mechanism |
|---|---|---|---|
| Controls **11.0.10** `net11.0` (the same on `main`) | `PART_Root.Margin = 0,0,150,0` | `150,0,0,0` | `FlowDirectionGroup` VSM setters `#if !MACCATALYST` ([`TitleBar.cs:711-740`][u-tb-flow]) |
| Controls **10.0.41** `net10.0` | margin 0 | 0 | An extra fixed `ColumnDefinition(150)` `#if !MACCATALYST` |

What the probe showed:
* A local `Margin` on `PART_Root` **loses** to the VSM setter on MAUI 11, because VSM has a
  higher specificity than a manual value ([`SetterSpecificity.cs:11-16`][u-spec]).
* A handler-specificity value (`IElementController.SetValueFromRenderer`) is overwritten on the
  next `FlowDirection` change.
* Swapping in a wrapper `ControlTemplate` works visually, but flips the
  `ReferenceEquals(ControlTemplate, DefaultTemplate)` check that upstream uses. It also **leaks
  stale `PassthroughElements`**: `OnApplyTemplate` never clears the list
  ([`TitleBar.cs:460-489`][u-tb-apply]), so the count goes from 3 to 6.

**Recommendation (backend, no API):** only when
`ReferenceEquals(titleBar.ControlTemplate, TitleBar.DefaultTemplate)`, the same test Catalyst
uses (`:469`):
* **MAUI 11:** rewrite *this instance's* `FlowDirectionGroup` margin setters. The groups are
  built per template instance, so nothing global changes. Then re-enter the current flow
  state. The probe showed the rewritten value surviving later `FlowDirection` changes.
* **MAUI 10:** set the trailing 150 column's width to 0, and set the root's leading margin as
  a local value. The probe showed it sticks, because MAUI 10 has no VSM margin.

The values are physical insets mapped to logical margins. On AppKit, MAUI's LTR frames are
mirrored for RTL parents (`MacOSViewGeometry.cs:41-52`), so `Thickness.Left` is the *leading*
edge. The LTR state gets `(physLeft, 0, physRight, 0)` and the RTL state gets
`(physRight, 0, physLeft, 0)`. Custom templates are never touched.
This version-specific adaptation is a stopgap. **File upstream** (draft):
> *TitleBar default template applies Windows caption-button space on all non-Catalyst TFMs.*
> The generic `net10.0`/`net11.0` assets, used by third-party backends such as maui-labs AppKit
> and GTK, get Windows' 150 pt trailing space (a VSM margin in 11.x, a column in 10.x).
> Proposal: (1) `#if WINDOWS` instead of `#if !MACCATALYST`. (2) Let the platform supply the
> reserved leading/trailing insets to the default template, for example through an internal
> hook or a bindable `SystemInsets`, replacing the Catalyst and Windows constants. (3) Clear
> `PassthroughElements` in `OnApplyTemplate`.

## 9. Height and visibility

* **Height:** measure with `(columnWidth, ∞)`, as Catalyst does, and arrange at
  `H = max(measured, nativeBand)`. `nativeBand = window.frame.height − contentLayoutRect.height`,
  the same formula as `BlazorWebViewHandler.cs:627`. Without the `max`, a short TitleBar under a
  52 pt toolbar band would leave the traffic lights and toolbar items over the page.
  `TitleBar.Height` therefore reports ≥ 32 pt with no toolbar and ≥ 52 pt with *Unified*
  (Q5).
* Relayout on `MeasureInvalidated` (`HeightRequest`, content changes), window resize, and
  column changes such as sidebar resize or collapse.
* **`IsVisible = false`:** hide the host, set `H = 0` and restore the native chrome (§10). The
  content returns to the titlebar region, matching the documented contract
  ([`TitleBar.cs:13-14`][u-tb]). The generic asset has no `OnIsVisibleChanged` hook, so the
  host listens to the TitleBar's `PropertyChanged`.
* **Removal or replacement:** remove the view, disconnect the old handlers, restore the
  chrome, and unsubscribe. Moving a TitleBar instance between windows disconnects it from
  the first window, as Windows does (`WindowRootView.cs:483-492`).

## 10. Interaction with `MacOSWindow` options

| Property | While a TitleBar is visible | Why |
|---|---|---|
| `FullSizeContentView` | forced `true` | The band must sit under the titlebar. |
| `TitlebarTransparent` | forced `true` | Hit testing (§4.3). |
| `TitleVisibility` | forced `Hidden` | Catalyst parity. `NSWindow.title` stays set for the Window menu, Mission Control and accessibility. |
| `TitlebarStyle` | honoured | It selects the band height and traffic-light geometry. |
| `TitlebarSeparatorStyle` | `None` unless the app explicitly set it (`IsSet`) | The separator would otherwise cut through a TitleBar taller than the band. |

The mappers (`WindowHandler.cs:570-614`) compute effective values instead of writing the
attached values directly, so the overrides and restores go through one place. Document this in
`docs/guides/window.md`.

## 11. Toolbar coexistence

* **No toolbar content:** for plain pages without toolbar items, the backend already detaches
  the `NSToolbar` (`ToolbarHandler.cs:473-482`). The TitleBar owns the whole band.
* **`ToolbarItems`, back button, search:** they stay in the transparent `NSToolbar`, overlay
  the band's trailing area, and keep click priority (Appendix A2). The default-template inset
  covers only the **leading** traffic lights. Icon items have no `view`
  (`ToolbarHandler.cs:1255-1260`), so AppKit exposes no frame to compute a trailing inset.
  This overlap can collide with `TrailingContent` → Q2.
* **Toggle-sidebar item** (`ToolbarHandler.cs:406-410, 507`) and **tracking separator**
  (`WindowHandler.cs:363`): with the detail-column placement they stay over the sidebar. While
  the sidebar is collapsed, the toggle joins the leading inset. Its frame is not public either,
  so the backend's view-based toggle (`ToolbarHandler.cs:1054-1073`) may be needed for a
  measurable frame (Q2).
* The toolbar must stay attached for split roots (`ToolbarHandler.cs:470-476`). Nothing
  changes there.

## 12. Full screen

In full screen the titlebar and toolbar move into AppKit's auto-revealing overlay, and the
traffic lights are hidden in the content window. The content-hosted TitleBar stays visible at
the top. Like Catalyst (dotnet/maui#30378), the leading inset drops to 0. The host observes
`NSWindow.willEnterFullScreen/didExitFullScreen` and recomputes. The revealed toolbar slides
over the TitleBar, which is the standard AppKit behaviour. **Unverified:** the spike's
`toggleFullScreen` did nothing because the test Mac's console was locked
(`IOConsoleLocked = true`), so this section relies on documentation and must be confirmed by
the runtime test (§14).

## 13. RTL and accessibility

* **RTL.** Traffic-light placement follows the *application's* layout direction
  (`NSApplication.userInterfaceLayoutDirection`, [doc][a-uild]), not MAUI's `FlowDirection`.
  With `-NSForceRightToLeftWritingDirection YES`, the spike measured the lights mirrored to
  the right (close at x 877–891 in a 900 pt window), and toolbar items mirrored to the left.
  The host computes **physical** insets from the frames and maps them as described in §8,
  which also covers a MAUI RTL TitleBar in an LTR app and the reverse. The host's drag region
  is direction-agnostic.
* **Accessibility.** TitleBar content is ordinary MAUI views, so the existing accessibility
  mappings apply. The host itself is not an accessibility element. The traffic lights stay
  native (`AXCloseButton`, …). `NSWindow.title` stays meaningful while hidden. Passthrough
  controls join the key-view loop. **Risk:** `Window.Activated`/`Deactivated` are raised
  app-wide (`Platform/MacOSMauiApplication.cs:75-85`), so with two windows both TitleBars show
  the *active* state. Per-window key status would fix that, but changes `Window.Activated`
  semantics → Q6.

## 14. Testing plan

**`MacOS.RuntimeTests` scenario `window-titlebar`**, in the shared runner with fresh processes
and WindowServer captures. The spike proved that `screencapture -l` works even with a locked
console. The baseline is current `main`, where the TitleBar has no platform view, which fails
case 1.
1. **Plain root.** The host frame is at the top and the page starts at `H`. Check the chrome
   flags, the hidden title and `TitleBar.Height`, with light and dark pixel checks.
2. **Set, replace, remove and re-add at runtime.** The old handler is disconnected, chrome is
   restored, and no `TitleBar` or `Window` leaks (weak references after close).
3. **`IsVisible` and `HeightRequest`** toggles move the content, and the height is at least the
   native band.
4. **Hit testing** through the theme frame's `hitTest`: a passthrough `LeadingContent` button,
   the title label and empty area (host, so it drags), the traffic lights, and toolbar items.
5. **Default template.** On both TFMs, no 150 pt reserve and a leading inset equal to the
   light frames. Cover MAUI RTL, system RTL (launch argument), and the mixed cases. Custom
   templates are untouched.
6. **Double-click.** A synthetic `clickCount = 2` event zooms the window (`performZoom` works in
   a locked session, as the spike showed). Check `Minimize` and `None` through the argument
   domain (`-AppleActionOnDoubleClick Minimize`).
7. **Shell.** The detail-column placement, the full-height sidebar, the toggle and tracking
   separator present, and the inset growing when the sidebar collapses. Repeat for `FlyoutPage`,
   both native and non-native sidebars.
8. **Modals.** Sheets attach at the TitleBar's bottom, and overlay modals sit inside the shifted
   safe area.
9. **`MacOSWindow` options** are restored after removal, and an explicitly set separator style
   is honoured.
10. **Full screen.** Best effort: skip with a logged reason if the runner cannot enter full
    screen.

In addition, a **portable `MacOS.Tests`** test for the template adapter (§8), using the probe's
inline dispatcher on `net10.0` and `net11.0`. The Gallery follow-up enables its sample when the
platform is `macOS` (`TitleBarPage.xaml.cs` gates on Catalyst/WinUI) and removes the
`title-bar` note.

## 15. Public API

**None.** Everything is internal (`MacOSTitleBarHost`, mapper, delegate hooks). Q4 lists the
only candidate, which we propose to defer.

## 16. Estimated size and phasing

The total is about 1,400–1,600 lines, including about 700 of tests, so it is split into
separate PRs:
1. **Plain root.** Host, mapping, chrome overrides and restore, height and visibility,
   passthrough and drag, double-click, insets, RTL, the template adapter, sheets, Blazor overlay
   suppression, and tests 1–6, 8 and 9. About 900 lines.
2. **Split roots.** Detail-column placement (or Q1's alternative), sidebar-collapse insets,
   toggle frame, and test 7. About 400 lines.
3. **Follow-ups, if wanted.** Full-screen verification on an unlocked runner, vertical centring
   (Q5), per-window active state (Q6), and the upstream template fix once it ships.

## 17. Risks

* An undocumented double-click preference (`Fill` is approximated).
* No public frames for system or icon toolbar items, so the trailing inset is incomplete
  (Q2).
* The template adapter depends on upstream's internal `FlowDirectionGroup` and `PART_Root`
  shape. Mitigation: guard it on the group and setter shape, add a no-op fallback, the
  portable test, and the upstream issue.
* Forced transparency changes the look the backend defaults to (an opaque titlebar).
* Full screen is unverified (§12).
* Handler resolution for `TemplatedView` is not yet confirmed (§4.1).

## 18. Open questions for @Redth and @aritchie

* **Q1:** Shell/FlyoutPage. Should the TitleBar sit over the **detail column** (native: keeps
  the full-height sidebar and the toggle; recommended) or span the **full window** (Windows
  and Catalyst geometry; loses the full-height sidebar)?
* **Q2:** Toolbar overlap. Should we accept `ToolbarItems` overlaying the TitleBar's trailing
  area (recommended for phase 1), make toolbar items view-based while a TitleBar is shown so a
  trailing inset can be measured, or hide the toolbar while a TitleBar is visible?
* **Q3:** The default-template inset. Is the per-instance VSM setter rewrite acceptable as a
  stopgap, alongside the upstream issue in §8?
* **Q4:** Should insets be exposed to custom templates? Options: none, as on Windows and
  Catalyst (recommended); the backend setting `TitleBar.Padding`, which applies to every
  template and diverges from the other platforms; or public `MacOSWindow` read-only inset
  properties (new API).
* **Q5:** Should we report `H = max(measured, nativeBand)` (recommended), or the measured height
  with overlap? Should a tall TitleBar centre the traffic lights by selecting an empty
  *Unified*/*UnifiedCompact* toolbar (Electron `hiddenInset` style)?
* **Q6:** Is it OK to make `Window.Activated`/`Deactivated` follow per-window key status? Today
  they are app-wide.
* **Q7:** Should we force transparency only while a TitleBar is visible (recommended), or also
  allow an opaque native band with the TitleBar below it (alternative B as an opt-in)?

## Appendix: spike results

A throwaway native Swift spike (not committed) used `NSWindow` with
`fullSizeContentView`, a teal 32–52 pt band view containing a "Passthrough" `NSButton`, and the
hit-test policy from §7. Hits come from `themeFrame.hitTest`. Run on macOS 27.3 (26C62),
900 × 500 pt.

| # | Case | Native band | Traffic lights x (y) | Hits |
|---|---|---|---|---|
| A1 | No toolbar | 32 | 9–69 (9) | empty → band, button → button, light → `_NSThemeCloseWidget` |
| A2 | Unified, 2 items, **transparent** | 52 | 19–79 (19) | items → item; gap → band; empty → band |
| A2′ | Same, **opaque** | 52 | 19–79 | every band point → `NSToolbarView` |
| A3 | `UnifiedCompact`, empty | 40 | 12–72 (13) | as A1 |
| A4 | Accessory `.bottom` + toolbar | 52 + 36 | 19–79 | band works; safe-area top 88 (second row) |
| A5 | Split VC, band in detail column / wrapped | 52 | 19–79 | as A2; wrapped: the toggle item overlays the band text |
| A6 | `additionalSafeAreaInsets.top = 16` on the root | 32 | — | descendants' safe-area top 48; frame push instead → 0 |
| A7 | RTL (`-NSForceRightToLeftWritingDirection YES`) | 32 / 52 | 831–891 / 821–881 | mirrored; hits unchanged |
| A8 | Double-click on a band (`mouseDownCanMoveWindow`) | 32 | — | event reaches the view, no zoom; direct `performZoom` zooms |
| A9 | `toggleFullScreen` | — | — | no effect: console locked; unverified |

[u]: https://github.com/dotnet/maui/tree/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e
[u-window]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/Window/Window.cs#L85-L88
[u-iwindow]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Core/IWindow.cs#L143-L153
[u-whandler]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Handlers/Window/WindowHandler.cs#L26-L42
[u-tbwin]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.Windows.cs
[u-tbios]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.iOS.cs
[u-tb]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L8-L16
[u-tb-cat]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L50-L94
[u-tb-safe]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L356-L361
[u-tb-act]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L405-L425
[u-tb-apply]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L460-L489
[u-tb-flow]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L711-L742
[u-spec]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/SetterSpecificity.cs#L7-L49
[u-wvc]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Platform/iOS/WindowViewController.cs#L25-L185
[u-wrv]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Platform/Windows/WindowRootView.cs#L458-L520
[u-wrv-pass]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Platform/Windows/WindowRootView.cs#L231-L262
[a-asai]: https://developer.apple.com/documentation/appkit/nsview/additionalsafeareainsets
[a-sheet]: https://developer.apple.com/documentation/appkit/nswindowdelegate/window(_:willpositionsheet:using:)
[a-fsmh]: https://developer.apple.com/documentation/appkit/nstitlebaraccessoryviewcontroller/fullscreenminheight
[a-layout]: https://developer.apple.com/documentation/appkit/nstitlebaraccessoryviewcontroller/layoutattribute
[a-swb]: https://developer.apple.com/documentation/appkit/nswindow/standardwindowbutton(_:)
[a-drag]: https://developer.apple.com/documentation/appkit/nswindow/performdrag(with:)
[a-uild]: https://developer.apple.com/documentation/appkit/nsapplication/userinterfacelayoutdirection
