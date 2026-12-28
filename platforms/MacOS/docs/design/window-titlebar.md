# Design proposal: `Window.TitleBar` on the AppKit backend

> **Status: accepted design, revision 3 (2026-12-25).** The decisions in §4 are recorded as accepted:
> @aritchie approved the design on 2026-12-24, and the repository owner took the recommendations for D1–D3
> and Q1–Q4. Implementation follows in phased PRs, stacked on `main`. Revision 2 added spike results for
> `NSTitlebarAccessoryViewController` `.top` and a fixed-height `.bottom`, the toolbar collision policy,
> the page and modal rectangles (§8), and the template adapter against the MAUI versions the backend
> pins. Backend paths are relative to `platforms/MacOS/src/` at `16875a70`. Upstream links point to
> dotnet/maui `main` at `ad1c87ea` ([`U`][u]).

## 1. Problem

`Microsoft.Maui.Controls.Window.TitleBar` ([`Window.cs:85-88`][u-window]) is ignored on AppKit.
`WindowHandler.Mapper` has no `TitleBar` entry (`MacOS/Handlers/WindowHandler.cs:120-137`), so the
TitleBar never gets a handler. DevFlow reports it at `-1 × -1`, and the .NET MAUI Gallery turns its
sample off on macOS. The AppKit head consumes the generic Controls/Core assets at the pinned versions
**10.0.110 and 11.0.10** (`platforms/MacOS/MacOS.Versions.props:3-5`). There:

* `IWindow.TitleBar` is compiled only `#if WINDOWS || MACCATALYST` ([`IWindow.cs:143-144`][u-iwindow]).
  The backend therefore reads `Controls.Window.TitleBar` and keys its mapper on `"TitleBar"`.
* `TitleBar` has no platform partial for AppKit, so `IsVisible` changes reach no root manager
  (compare [`TitleBar.Windows.cs`][u-tbwin] and [`TitleBar.iOS.cs`][u-tbios]).
* The default template reserves room for the **Windows** caption buttons on both pins (§11).

## 2. Goals and non-goals

**Goals.**
1. An app that sets `Window.TitleBar` gets a working titlebar with no app code. That covers the default
   template, `Title`, `Subtitle`, `Icon`, `LeadingContent`, `Content` and `TrailingContent`,
   `PassthroughElements`, `IsVisible` and `FlowDirection`.
2. Native traffic lights, dragging, the double-click action, full screen, RTL, VoiceOver, the
   existing `NSToolbar`, sidebar, sheets and overlay modals keep working. **Nothing may overlap a
   functional control.**
3. Windows without a TitleBar don't change at all: no shared helpers change their behaviour.
4. No new public API.

**Non-goals.** Repositioning the traffic lights; hosting `ToolbarItems` inside the TitleBar;
`TitleBarDragRectangles` (Windows-only, [`WindowHandler.cs:41`][u-whandler]); changing
`Window.Activated` semantics. Where AppKit forces a choice, this document calls it **AppKit policy**.

## 3. How the other platforms do it

| | Windows | Mac Catalyst |
|---|---|---|
| Host | `WindowRootView` content control; the content gets a top margin equal to the TitleBar height ([`WindowRootView.cs:458-520`][u-wrv]). | `WindowViewController` with a content wrapper pushed down by the measured height, `Measure(w, ∞)` ([`WindowViewController.cs:107-185`][u-wvc]). |
| System buttons | Hard-coded 150 pt template margin. `LeftInset`/`RightInset` aren't exposed. | An 80/90 pt leading margin on the **default** template only, 0 in full screen ([`TitleBar.cs:50-91`][u-tb-cat]; dotnet/maui#30378, dotnet/maui#33157). |
| Passthrough | Non-client passthrough rectangles of each element's presented content ([`WindowRootView.cs:231-262`][u-wrv-pass]). | None: "only dragging the top of the titlebar will move the window" ([`WindowViewController.cs:31-35`][u-wvc]). |
| Native title | n/a | `UITitlebar.TitleVisibility = Hidden` (`:141-151`). |
| Page title / toolbar | A separate row **below** the TitleBar. | `UINavigationBar` **below** the TitleBar. |

## 4. Decisions (accepted)

* **D1. Placement mechanism (§5): hybrid.** **Inline**, a content-hosted band, when nothing native can
  collide with it; otherwise **stacked**, a fixed-height `.bottom` titlebar accessory. `.top` is rejected
  on evidence: it covers the toolbar and caps the height.
* **D2. Toolbar collision policy (§6).**
  * **The TitleBar wins the title.** The toolbar's default centred page-title item is omitted while the
    TitleBar is visible. An explicit `TitleLayoutItem` is kept, and `NSWindow.title` keeps following the
    page title for the Window menu and VoiceOver.
  * **Plain root:** inline only when the toolbar is empty; otherwise stacked.
  * **Split roots:** always stacked in v1, so the mode never flips on a sidebar collapse or a push.
  * **Mode switches are not animated.**
  * **Measured-inline** (staying inline by measuring toolbar item frames) is a later follow-up.
* **D3. The default template's 150 pt space (§11): both.**
  * **Upstream:** a dotnet/maui PR on net11 that makes the reservation Windows-only (`#if WINDOWS`, or a
    platform inset hook), clears `PassthroughElements` on re-template, and keeps `Cleanup()` from
    removing the TitleBar's own listener.
  * **Interim backend adapter**, exactly as specified in §11: default template only; shape-checked, with
    a no-op plus a diagnostic on any mismatch; reversible; tested against 10.0.110 and 11.0.10. It is
    marked for removal once the upstream fix ships in the pinned MAUI versions.

## 5. Placement: evidence and choice

All results come from a native Swift spike on macOS 27.3. Window 900 × 500 pt. The teal band is a
stand-in for the TitleBar and contains a passthrough `NSButton`. Hits use `themeFrame.hitTest`
(Appendix).

| Option | Measured | Verdict |
|---|---|---|
| **Content band** (fullSizeContentView, transparent titlebar) | Any height. Full width, so the background reaches under the traffic lights. Passthrough → button, empty → band, lights → `_NSThemeCloseWidget`. Toolbar items keep priority, but **only with a transparent titlebar**: when opaque, every band point hits `NSToolbarView` (A2, A2′). | ✅ **Inline mode** |
| **`.top` accessory** (header: supported for linked 10.13+, requires FullSizeContentView, "the normal titlebar will not be drawn") | AppKit **reserves the traffic lights automatically**: x 78–891 with no toolbar, 88–891 with Unified, 0–813 in RTL. Passthrough and drag work. **But:** (a) it covers the `NSToolbar`, so a toolbar item's centre hits the band and Item1/Item2, the sidebar toggle and the tracking separator stop working (A10, A11); (b) height is **capped at the native band**: a 60 pt view is laid out at 32, and resizing it to 60 puts it at y −28, unhittable (A12); (c) in a split view it spans the sidebar (x 88) and can't be confined to the detail column; (d) no background behind the lights. | ❌ Breaks the toolbar and the height contract. |
| **`.bottom` accessory, `automaticallyAdjustsSize = false`, explicit height** | Exact height: 32 → 32 and 60 → 60. In revision 1, 32 → 36 came from the default automatic sizing. The safe area includes it (root safe top 64/92). **In a split window AppKit puts it over the detail column only** (x 220, w 680; RTL x 0) and keeps the full-height sidebar, toggle, separator and toolbar hits (A13). Passthrough and drag work. Full screen: `fullScreenMinHeight` keeps it visible (header, doc). | ✅ **Stacked mode**, which can't overlap. |
| `.leading`/`.trailing` accessory | Header: placed beside the lights in the titlebar row. On macOS 27+ it is placed in the titlebar area only when there's no toolbar (or Expanded/Preference). It's a row slot, not a titlebar. | ❌ |
| A toolbar item hosting the TitleBar | Height is tied to the toolbar style, and sizing and overflow fight a full-width view. | ❌ |
| A borderless window | Loses the traffic lights, full screen and the window accessibility role. | ❌ |

**Recommendation:** one internal `MacOSTitleBarHost` (a flipped `NSView` holding the TitleBar's platform
view, with hit testing in §10) that can be parented in two ways:

* **Inline.** The host sits at the top of the content column, above the page in z-order. The window
  gets `FullSizeContentView`, a transparent titlebar and a hidden title (§13). This is the expected look
  for the main case: a window with a TitleBar and no competing toolbar content, which includes the
  Gallery sample.
* **Stacked.** The host is the view of an `NSTitlebarAccessoryViewController` with `layoutAttribute =
  .bottom` and `automaticallyAdjustsSize = false`. Native chrome is untouched.
  * **Set the height *after* `addTitlebarAccessoryViewController`** (`view.frame.height = measured`), and
    again on every re-measure. A height set before insertion is overridden: 44 pt was laid out at 36 pt
    even with `automaticallyAdjustsSize = false` (A14).
  * **Keep `fullScreenMinHeight` equal to the applied height**, updating both together. When they
    differed (44 vs 36), full screen clipped 8 pt off the row (A14). This matches the header's guidance
    for a fixed-height accessory.

  This mode is a **row below** the traffic lights and toolbar. That is AppKit policy, and it is the same
  ordering as Windows and Catalyst, where the navigation row sits below the TitleBar, only reversed.

## 6. Toolbar collision policy

`MacOSToolbarManager` builds the content area as tracking separator → Back → `[flex][page title][flex]`
→ items → More (`Handlers/ToolbarHandler.cs:616-622, 697-702, 745`). The page title is a toolbar item
with its own `NSTextField` (`:1123-1146`), so hiding `NSWindow.title` does not hide it.

* **Which title wins.** While a TitleBar is visible, the TitleBar's `Title` is the visible window title:
  * the **default-layout page-title item is omitted** in both modes;
  * an app's explicit `TitleLayoutItem` is kept, because the app placed it, and counts as toolbar content;
  * `NSWindow.title` keeps following the page title (`:113-115`) for the Window menu, Mission Control
    and VoiceOver.
* **Mode rule (accepted, D2).** It is re-evaluated after every toolbar refresh and on every root change.
  * **Split roots** (Shell, FlyoutPage, native-sidebar FlyoutPage) are **always stacked** in v1. The mode
    therefore never flips on a native sidebar collapse or expand, so the window handler doesn't have to
    observe the split item's `collapsed` key or `didResizeSubviews`. The backend inserts only AppKit's
    system toggle, `NSToolbarToggleSidebarItemIdentifier` (`:494-495, 506-507`), whose frame isn't public.
    Its view-based `SidebarToggleId` (`:1054-1073`) is allowed (`:1300`) but never inserted, and the
    system toggle is not swapped, so it is unchanged for every split window.
  * **Plain root:** inline only when the toolbar is empty: no Back, search, `ToolbarItems`, More,
    explicit layout, `MacOSToolbar` items or explicit title. The backend already detaches an empty
    toolbar (`ToolbarHandler.cs:468-481`). Otherwise stacked.

  Nothing is ever placed over an item whose bounds can't be measured, and this rule needs no measurement
  at all.
* **Consequence.** On a plain root, pushing a page with a Back button, or adding `ToolbarItems`, moves the
  TitleBar from inline to stacked. The switch is **not animated** (D2). A later **measured-inline** mode for
  plain roots would reserve the union of measurable views, such as Back (`:1082-1118`), search
  (`:1401-1405`) and text items (`:1263-1278`), and stay stacked whenever an image item (`:1255-1260`),
  More (`:1035-1040`) or a system item is in the span. Inline for split roots is a separate, later option.
  It would require replacing the system toggle with the custom view-based one, which changes behaviour
  for every split window.
* Toolbar items, Back, search and the system toggle always keep their native position and hit priority.
  The policy never hides them.

## 7. Window roots and transitions

`MapContent` has two roots (`WindowHandler.cs:320-404`).

* **Plain root.** `FlippedNSView` is the `contentView` (`:289-290, 379-393`).
  * Inline: the host spans the full width at y = 0.
  * Stacked: the accessory.
* **Split root** (Shell, FlyoutPage, native-sidebar FlyoutPage; `NSSplitViewController` as
  `contentViewController`, `:330-376`).
  * Inline: over the detail column, only while the sidebar is open and the detail column has no items.
  * Stacked: the accessory, which AppKit places over the detail column (A13).
* **Split → plain.** Today the plain branch adds the page to `_contentContainer` but never re-installs
  it: `contentView` is assigned only at creation (`:290`), and `ContentViewController` keeps the split
  controller. The modal manager and `SetSplitView` also stay pointed at the split root. This is from
  reading the code and was not reproduced, but the design requires an explicit teardown:
  1. `ContentViewController = null; ContentView = _contentContainer`;
  2. `_toolbarManager.SetSplitView(null)` and a toolbar refresh, which drops the tracking separator and
     toggle;
  3. `ClearModalStack()`, then recreate `MacOSModalManager` on `_contentContainer`;
  4. re-parent the host and re-evaluate the mode.
* **Plain → split.** Keep the existing steps (`:342-376`), then re-parent the host and re-evaluate the
  mode.
* Both directions are tested with and without an open modal (§16).

## 8. Page and modal rectangles

**Today, with no TitleBar.**
* **Page frame:** `FlippedNSView.RelayoutContent` arranges the page at the **full root bounds**
  (`WindowHandler.cs:41-60`). `MapContent` does the same for the initial measure and arrange (`:379-393`).
* **Safe area:** the page's `MacOSContainerView` applies the platform safe-area insets to its own
  content. `ShouldApplySafeArea` (`Platform/MacOSContainerView.cs:99-106`) returns false when
  `IgnorePlatformSafeArea` is set, false for views that aren't `ISafeAreaView`, and otherwise
  `!IgnoreSafeArea`. So, in a full-size-content window, pages that honour the platform safe area inset
  their content below the titlebar, while the page **frame** still covers the full bounds.
* **Overlay modals:** they take the root's `SafeAreaRect` as their **available bounds**, then inset it by
  `GetOverlayInset()` = 20 pt on every edge (`Platform/MacOSModalManager.cs:381-388, 425-432, 446`).

**The reservation is an overlap, not a fixed `0…H`.** The window handler exposes the TitleBar's bottom
edge in window coordinates: the host's bottom edge when inline, the accessory's bottom edge when stacked.
Each container converts that edge into its own coordinates and reserves only the part that overlaps its
bounds: `reserve = clamp(edgeInContainer − bounds.minY, 0, bounds.height)` in flipped coordinates. The
reservation is therefore correct in every case:
* when the content view already starts below the native chrome (stacked mode keeps
  `FullSizeContentView` as configured, §13, and with `false` the reservation is 0);
* in a detail column that doesn't start at the window top;
* after resizes, a full-screen transition or a `TitleBar` height change.

**Available bounds**, per container: its bounds minus the reserved top strip.

| | Page frame | Overlay modal frame | Sheet attach |
|---|---|---|---|
| **No TitleBar visible** | **unchanged:** full container bounds | **unchanged:** `SafeAreaRect` inset by 20 pt | **unchanged:** AppKit default |
| **TitleBar visible (either mode)** | the available bounds | the root's available bounds (∩ `SafeAreaRect`) inset by 20 pt; the 20 pt inset is kept | the available bounds' top |

**How `IgnoreSafeArea` interacts with the TitleBar:**

* **No TitleBar visible:** the page frame is the full container bounds, and `IgnoreSafeArea` behaves
  exactly as today. This is Goal 3.
* **TitleBar visible:** **the TitleBar is never under page content.** The page frame starts below the
  reservation, so `IgnoreSafeArea` cannot extend a page under the TitleBar, in either mode. This matches
  Catalyst, whose content wrapper starts below the TitleBar (`WindowViewController.cs:179-184`).
* **Native insets inside the page frame:** the page frame starts at or below the native titlebar's bottom
  edge (inline: `H ≥ nativeBand`; stacked: the accessory's bottom edge). So the native top safe-area inset
  inside it is 0; in the frame-push probe (A6), descendants measured a safe top of 0. As a result,
  `IgnoreSafeArea` makes **no difference at the top edge** while a TitleBar is visible. On the other edges,
  `MacOSContainerView` still applies its insets as it does today.
* **What changes:** an `IgnoreSafeArea` page loses only the region now occupied by the TitleBar, which
  includes the native titlebar strip above a stacked accessory. Nothing changes while the TitleBar is
  hidden or removed.

Consumers. Each one recomputes when the reservation changes, and nothing changes while it is 0.

* **Plain root.** `FlippedNSView.RelayoutContent` and `MapContent`'s initial layout (`WindowHandler.cs:379-393`)
  both use the available bounds, for `SetLayoutFrame`, `Measure` and `Arrange` alike, so the
  page is never measured at one size and arranged at another.
* **Split root.** Each detail container uses its own overlap, through a small internal interface:
  * `ShellContentContainer` (`Platform/ShellContentContainer.cs:52-74`). It lays out the top-tab strip
    separately from `_content`, so **both** move below the reservation. The strip's top becomes
    `max(SafeAreaInsets.Top, reserve)`, and `_content` starts below the strip. The tabs are never left
    inside the band.
  * `FlyoutPageHandler._detailContainer` (`:20, 74`) and `NativeSidebarFlyoutPageHandler` (`:349`) frame
    their detail page at the available bounds.

  The horizontal extent is unchanged: the full width for the plain root, the detail column for the split
  root. Nothing is placed over the sidebar. `additionalSafeAreaInsets` is **not** used, because it would not
  move `IgnoreSafeArea` pages.
* **Overlay modals.** `MacOSModalManager` gets a `Func<CGRect>` for its available bounds, instead of
  reading `_contentContainer.SafeAreaRect`. With no TitleBar, the function returns that same
  `SafeAreaRect`, so behaviour doesn't change. With a TitleBar, it returns the root's available bounds intersected with its `SafeAreaRect`.
  The existing 20 pt overlay inset is kept on top of either. The modal container is the window root
  (`WindowHandler.cs:297, 366-371`). The backdrop still covers the root, and overlays are re-laid out when
  the reservation changes.
* **Sheets** (`BeginSheet`, `MacOSModalManager.cs:187`): `MacOSWindowDelegate` implements
  `window(_:willPositionSheet:using:)` ([doc][a-sheet]). It returns AppKit's proposed rectangle unchanged
  when there is no reservation, and the available bounds' top otherwise. AppKit calls it again on resize.

## 9. Traffic lights and insets (inline only)

The leading inset is the union of the `standardWindowButton` frames ([doc][a-swb]) in host
coordinates, plus 8 pt. It is read, never hard-coded:

| Native band | Traffic lights, x (pt) |
|---|---|
| No toolbar, 32 pt | 9–69 |
| `UnifiedCompact`, 40 pt | 12–72 |
| `Unified`, 52 pt | 19–79 |

The inset is recomputed on resize, toolbar or style changes, full screen, sidebar collapse and
layout-direction changes. Stacked mode needs no inset, because the row below the lights is free. The
buttons are never moved.

Custom templates get no inset, as on Windows and Catalyst. Exposing one is Q3.

## 10. Passthrough, dragging, double-click, Blazor

* **Hit testing.** `HitTest` returns the hit view when it is inside a passthrough element's platform
  view. Like Windows, it uses each `IContentView`'s `PresentedContent` (`WindowRootView.cs:583-586`), so
  the empty part of `PART_Content` still drags. Anything else returns the host, whose `mouseDown` calls
  `window.performDrag(with:)` ([doc][a-drag]). The spike shows this works in both modes and in RTL.
* **Double-click.** Handled **only inside the TitleBar host**, because AppKit doesn't apply the action
  to a content band (A8). `AppleActionOnDoubleClick` → `Minimize` → `performMiniaturize`;
  `Maximize`/`Zoom`/`Fill` → `performZoom`; `None` → nothing; the legacy `AppleMiniaturizeOnDoubleClick` is
  the fallback. The key is undocumented, and macOS 26+ writes `Fill` (iina/iina#6658), which
  `performZoom` only approximates. The BlazorWebView overlay's zoom-only behaviour
  (`BlazorWebViewHandler.cs:744-750`) is **not** changed.
* **Blazor titlebar overlay.** `BlazorWebViewHandler` adds an overlay to the theme frame covering
  `frame − contentLayoutRect`, the full band, including any accessory (`:602-650`). It would swallow
  the TitleBar's passthrough clicks.
  While a TitleBar is visible, in either mode, the overlay isn't installed, and showing one at runtime
  **removes an installed overlay**. Hiding or removing it **re-installs** the overlay with a recomputed
  height, which is otherwise captured once at install (`:627`). The handler listens to an internal
  "titlebar owned" flag on the window.

## 11. The default template's 150 pt space

The probe ran against the real NuGet assets (Appendix B):

| Asset | Default template, LTR / RTL | Mechanism |
|---|---|---|
| **10.0.110** (pinned for `net10`) | `PART_Root.Margin` 0,0,150,0 / 150,0,0,0 | `FlowDirectionGroup` VSM setters, `#if !MACCATALYST` |
| **11.0.10** (pinned for `net11`) and `main` | the same | the same ([`TitleBar.cs:711-740`][u-tb-flow]) |
| 10.0.41 (not a backend pin) | no margin, an extra `ColumnDefinition(150)` | not targeted. Revision 1's column path is dropped. |

* A local `Margin` loses to the VSM setter ([`SetterSpecificity.cs:11-16`][u-spec]).
* A handler-specificity value is lost on the next `FlowDirection` change.
* A wrapper template leaks stale `PassthroughElements` (3 → 6), because `OnApplyTemplate` never clears
  them ([`TitleBar.cs:460-489`][u-tb-apply]).

**Preferred: fix it upstream.** Draft issue: *"The TitleBar default template applies Windows
caption-button space on all non-Catalyst TFMs."* Proposed changes:
1. `#if WINDOWS` instead of `#if !MACCATALYST`;
2. an internal or bindable **platform inset hook** that the default template binds to, replacing both the
   Windows and the Catalyst constants;
3. clear `PassthroughElements` in `OnApplyTemplate`;
4. don't drop the TitleBar's own listener in `Cleanup()` (§12).

**Temporary adapter (D3), only if wanted before upstream ships:**

* **Applies when:** `ReferenceEquals(ControlTemplate, TitleBar.DefaultTemplate)`, the same test as
  Catalyst (`:469`). Custom templates are never touched.
* **Shape check:** the template root is named `PART_Root`, and its `FlowDirectionGroup` has exactly the
  states `TitleBarLeftToRight` and `TitleBarRightToLeft`. Each state has exactly one `Margin` setter, with
  `TargetName == PART_Root` and the value `(0,0,150,0)` or `(150,0,0,0)`. Anything else is a no-op with a
  diagnostic.
* **Mapping.** Inline: both per-instance setters are rewritten from the traffic-light frames (§9). MAUI's
  LTR frames are mirrored in RTL parents (`MacOSViewGeometry.cs:41-52`), so `Left` is the leading edge:
  LTR gets `(physLeft, 0, physRight, 0)` and RTL `(physRight, 0, physLeft, 0)`. Stacked: 0. Either way the
  current flow state is then re-entered, which the probe showed is required.
* **Reversible:** the original values are stashed and restored when the TitleBar is hidden, removed,
  moved to another window, or re-templated.
* **Tested** against both pinned assets in portable `MacOS.Tests` (`net10.0` at 10.0.110 and `net11.0`
  at 11.0.10). The test fails if upstream changes the shape, so the adapter can be retired.

## 12. Height, visibility and lifecycle

* **`H` is the host's reservation, not a guaranteed `TitleBar.Height`.**
  * Inline: `H = max(measured(width, ∞), nativeBand)`, with
    `nativeBand = frame.height − contentLayoutRect.height` (as in `BlazorWebViewHandler.cs:627`). The
    TitleBar is arranged to fill `H`, so the lights never overlap the page. That is AppKit policy;
    Catalyst arranges at the measured height.
  * Stacked: `H = measured`, and the accessory height follows it.
  * Re-measure on `MeasureInvalidated`, resize and column changes.
* **`IsVisible = false`.** The host hides, `H = 0`, the inline chrome overrides are dropped, the
  page-title item comes back, and the Blazor overlay is restored. This is **AppKit policy**: the generic
  asset has no `OnIsVisibleChanged` hook, so the host observes `PropertyChanged`.
* **Remove, replace, re-add, move.** Disconnect the old handlers (Catalyst,
  `WindowViewController.cs:123-136`), reverse the adapter and restore the overlay.
  Upstream `Window.TitleBarChanged` calls `TitleBar.Cleanup()` ([`Window.cs:466-480`][u-window-chg]),
  which removes the TitleBar's **own** `PropertyChanged` listener (`TitleBar.cs:392-394`). The probe
  showed a re-added instance no longer updating its flow-direction state on either pin, and it loses its
  `Window.Activated` hookup too. So the host drives the flow-direction and active visual states itself
  (`VisualStateManager.GoToState`); this goes in the upstream issue.

## 13. `MacOSWindow` options

Overrides apply only while the TitleBar is **inline**. Stacked mode leaves native chrome as configured.

| Option | Inline | Why |
|---|---|---|
| `FullSizeContentView` | forced `true` | The band sits under the titlebar. |
| `TitlebarTransparent` | forced `true` | Opaque → `NSToolbarView` takes every hit (A2′). Backend default: opaque (`MacOSWindow.cs:92-97`). |
| `TitleVisibility` | forced `Hidden` | Catalyst does the same. `NSWindow.title` stays set. |
| `TitlebarStyle` | honoured | It sets the band height and the traffic-light geometry. |
| `TitlebarSeparatorStyle` | `None` unless `IsSet` | A separator would cut through a tall TitleBar. |

The mappers (`WindowHandler.cs:570-614`) compute effective values, and leaving inline mode restores the
attached values.

## 14. Full screen

Verified with real `toggleFullScreen:` enter and exit on an unlocked Mac, in light and dark (A14):

* **Stacked:** the toolbar and the TitleBar row move into AppKit's full-screen toolbar window and stay
  visible, and the traffic lights are hidden. With `fullScreenMinHeight` equal to the applied height `H`,
  the row is fully visible; with 0 it is hidden in full screen ([doc][a-fsmh]).
* **Inline:** the content-hosted TitleBar stays at the top of the full-screen window, below the notch
  area. The traffic lights move into the hidden full-screen titlebar window, so the inset becomes 0
  (Catalyst does the same, dotnet/maui#30378). The host observes `willEnter`/`didExitFullScreen`.

**Still unverified:** revealing the auto-hidden titlebar and menu bar by moving the pointer to the top
edge. A programmatic cursor warp doesn't trigger it, and synthetic input needs Accessibility, which the
test session doesn't have. This remains a release criterion (§16).

## 15. RTL, accessibility, active state

* **RTL.** The lights follow `NSApplication.userInterfaceLayoutDirection` ([doc][a-uild]), not MAUI
  `FlowDirection`. With `-NSForceRightToLeftWritingDirection YES` they sit at x 831–891, and the toolbar
  items, `.top` and `.bottom` accessories all mirror (A7, A13). Inline insets are computed physically and
  mapped as in §11. That covers a MAUI RTL TitleBar in an LTR app and the reverse.
* **Accessibility.** TitleBar content uses the existing MAUI mappings, and the host isn't an
  accessibility element. The lights stay native, `NSWindow.title` stays meaningful, and passthrough
  controls join the key-view loop. VoiceOver is unverified (a release criterion).
* **Active state, kept local.** `Window.Activated`/`Deactivated` are raised app-wide
  (`Platform/MacOSMauiApplication.cs:75-85`), and that does **not** change. Instead the host observes its
  own `NSWindow` `didBecomeKey`/`didResignKey`, and re-applies `TitleBarTitleActive`/`Inactive` after app
  activation callbacks. Other code doesn't change behaviour.

## 16. Testing plan and release criteria

**`MacOS.RuntimeTests` scenario `window-titlebar`.** A fresh process per launch, with WindowServer
captures (which work on a locked console). The baseline is `main`, where the TitleBar has no platform
view.

1. Inline plain root: geometry, page frame = available bounds (§8), chrome flags, page-title item
   absent, light and dark pixels.
2. Stacked: the accessory height equals the measured height, both initially and after a re-measure, and
   `fullScreenMinHeight` equals it. There is no overlap with any toolbar item, and the root safe area
   includes the accessory.
3. **Collision matrix at 900, 600 and 420 pt widths, LTR and RTL:** Back, search, a text item, an icon
   item, More, the native toggle (sidebar open and collapsed) and `TrailingContent` all together. Assert:
   * the mode;
   * no TitleBar passthrough frame intersects any toolbar item view, or the lights;
   * every item centre hits its item;
   * the TitleBar title is the only visible title;
   * a split root is stacked, with the sidebar open or collapsed, and the system toggle item is unchanged.
4. Mode switching: push and pop with Back, and add and remove `ToolbarItems`. **Collapse and expand with no
   navigation and no toolbar change**, through the system toggle, View ▸ Hide Sidebar, a divider drag and
   `FlyoutIsPresented`/`IsPresented`. Run this for Shell, FlyoutPage and the native-sidebar FlyoutPage, and
   assert that the mode stays stacked and doesn't flip. On a plain root, assert that the mode follows the
   toolbar without animation.
5. Hit testing: a passthrough `LeadingContent` button, the title label and empty area (drag), the lights.
6. Template adapter: no 150 pt space, insets per mode, MAUI RTL × system RTL; custom templates untouched;
   the original setters restored after removal.
7. Lifecycle:
   * set, replace and remove;
   * **remove and re-add the same instance**, then a `FlowDirection` change and window activation;
   * **move between two windows**;
   * no leaks.
8. Roots: **split → plain and plain → split, each with and without an open overlay modal and an open
   sheet**. Assert `contentView`, the toolbar tracking separator and toggle, the modal container and host
   placement.
9. Page and modal rectangles (§8):
   * **no TitleBar:** an `IgnoreSafeArea` page and a safe-area page keep today's frames and insets;
     overlays use `SafeAreaRect`; sheets attach at AppKit's default position;
   * **inline and stacked:** both page kinds start at the available bounds' top, with a native top inset of
     0. The overlay frame equals the available bounds inset by 20 pt; the sheet attaches at the available
     bounds' top;
   * stacked with `FullSizeContentView = false`: the reservation is 0, and the frames are unchanged;
   * Shell with top tabs: the tab strip and the page both sit below the reservation;
   * the plain root's initial `MapContent` layout measures and arranges at the available bounds;
   * the **TitleBar height changes while a modal is open**;
   * after the TitleBar is hidden or removed, the no-TitleBar frames come back.
10. Blazor: installing a TitleBar removes an existing overlay; hiding or removing it restores the
    overlay; passthrough stays clickable.
11. `MacOSWindow` restore; `IsVisible`; `HeightRequest`; double-click with `Minimize`, `None` and the
    default through the argument domain (the spike showed `performZoom` works on a locked console).

**Portable `MacOS.Tests`.** The adapter's shape check, mapping and reversal on both pins.

**Release criteria on an unlocked Mac, with a manual pass and a recorded video.** Apart from real full
screen enter and exit (A14), the spike is hit-testing evidence only. It does not prove any of these, all
of which must pass before shipping:
* real mouse drags (window moves, Spaces, Stage Manager);
* real double-click with each system setting;
* keyboard focus through passthrough controls;
* VoiceOver navigation;
* revealing the auto-hidden titlebar in full screen, and full screen in the real backend in both modes.

## 17. API, size, risks

* **Public API: none.** Everything is internal.
* **Size.** About 1.8–2.0k lines, including about 900 of tests, in separate PRs:
  1. Plain root, both modes, collision rule, page and modal rectangles, sheets, Blazor overlay, lifecycle,
     double-click: about 1,100.
  2. Split roots and transitions: about 500.
  3. Optional: the measured-inline mode, and retiring the adapter once upstream ships.
* **Risks.**
  * An undocumented double-click key.
  * A visible inline → stacked jump on navigation (D2).
  * The adapter depends on upstream's template shape (mitigated by the shape check, reversal and tests).
  * The split → plain teardown touches existing code.
  * Real dragging, the real double-click gesture, the full-screen titlebar reveal and VoiceOver are
    unverified. Full screen itself is verified in the spike only (A14).
  * Handler resolution of `TitleBar` (`TemplatedView`) → `ContentViewHandler` isn't confirmed
    (`MacOS/Hosting/AppHostBuilderExtensions.cs:36-37`).

## 18. Answered questions

* **Q1:** Not animated. Split roots are always stacked in v1. A plain root is inline exactly while its
  toolbar is empty; no "sticky" mode.
* **Q2:** Yes. The default-layout page-title item is omitted while a TitleBar is visible (D2).
* **Q3:** No insets for custom templates, as on the other platforms. The upstream inset hook (D3) covers
  the default template.
* **Q4:** Yes. Inline height is `H = max(measured, nativeBand)`.

## Appendix A: native spike (macOS 27.3 (26C62), Xcode 27.2; not committed)

| # | Case | Band | Lights x | Result |
|---|---|---|---|---|
| A1 | Content band, no toolbar | 32 | 9–69 | empty → band, button → button, light → `_NSThemeCloseWidget` |
| A2 | Content band, Unified + 2 items, transparent | 52 | 19–79 | item → item; gap → band |
| A2′ | Same, opaque | 52 | 19–79 | every band point → `NSToolbarView` |
| A3 | Content band, `UnifiedCompact` | 40 | 12–72 | as A1 |
| A4 | `.bottom` (auto size) + toolbar | 52 + 36 | 19–79 | second row; root safe top 88 |
| A5 | Content band in split detail / wrapped | 52 | 19–79 | as A2; wrapped: toggle overlays band text |
| A6 | `additionalSafeAreaInsets` vs frame push | 32 | — | 48 vs 0 on descendants (frame push chosen, §8) |
| A7 | RTL, content band | 32 / 52 | 831–891 / 821–881 | mirrored; hits unchanged |
| A8 | Synthetic double-click on content band | 32 | — | reaches the view; no zoom. A direct `performZoom` zooms |
| A9 | `toggleFullScreen` (locked console) | — | — | no effect; superseded by A14 |
| A10 | `.top`, no toolbar (32 / RTL) | 32 | 9–69 / 831–891 | accessory x 78–891 / 0–813; passthrough and drag work |
| A11 | `.top` + Unified items / + split toggle | 52 | 19–79 | accessory x 88–891 **covers the toolbar**: item centre → band |
| A12 | `.top` sized 60 (at creation / after insert) | 32 | 9–69 | laid out at 32 / y −28, unhittable |
| A13 | `.bottom`, fixed 32/60; split (LTR/RTL) | 32 + 32/60; 52 + 32 | 19–79 | exact height; split: x 220 w 680 / x 0; items and toggle keep hits |
| A14 | Unlocked: real `toggleFullScreen:`, inline and stacked, light and dark | 32 / 52 + 44 | hidden in full screen | enter and exit work. Inline band stays at the top. Stacked row visible when `fullScreenMinHeight` = height, hidden at 0. A 44 pt height set before insertion lays out at 36, and the 44/36 mismatch clips 8 pt in full screen; set after insertion it is exact. Pointer-reveal, real drag and real double-click are untested (no Accessibility permission) |

## Appendix B: template probe (`net11.0` console against the real NuGet assets)

| Pin | Default LTR / RTL | Local | From handler | Setter rewrite + re-enter | Re-add same instance, then RTL |
|---|---|---|---|---|---|
| 10.0.110 | 0,0,150,0 / 150,0,0,0 | loses | lost on FlowDirection | sticks | stays 0,0,150,0 (listener lost) |
| 11.0.10 | the same | loses | lost | sticks | the same |

[u]: https://github.com/dotnet/maui/tree/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e
[u-window]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/Window/Window.cs#L85-L88
[u-window-chg]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/Window/Window.cs#L466-L480
[u-iwindow]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Core/IWindow.cs#L143-L153
[u-whandler]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Handlers/Window/WindowHandler.cs#L26-L42
[u-tbwin]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.Windows.cs
[u-tbios]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.iOS.cs
[u-tb-cat]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L50-L94
[u-tb-apply]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L460-L489
[u-tb-flow]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/TitleBar/TitleBar.cs#L711-L742
[u-spec]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Controls/src/Core/SetterSpecificity.cs#L7-L49
[u-wvc]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Platform/iOS/WindowViewController.cs#L25-L185
[u-wrv]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Platform/Windows/WindowRootView.cs#L458-L520
[u-wrv-pass]: https://github.com/dotnet/maui/blob/ad1c87ea8974a3919c3ef5d8fc1fd1c30797732e/src/Core/src/Platform/Windows/WindowRootView.cs#L231-L262
[a-sheet]: https://developer.apple.com/documentation/appkit/nswindowdelegate/window(_:willpositionsheet:using:)
[a-fsmh]: https://developer.apple.com/documentation/appkit/nstitlebaraccessoryviewcontroller/fullscreenminheight
[a-swb]: https://developer.apple.com/documentation/appkit/nswindow/standardwindowbutton(_:)
[a-drag]: https://developer.apple.com/documentation/appkit/nswindow/performdrag(with:)
[a-uild]: https://developer.apple.com/documentation/appkit/nsapplication/userinterfacelayoutdirection
