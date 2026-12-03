---
name: maui-pitfalls
description: >-
  Verified .NET MAUI behaviors that differ from what the API suggests, with causes and workarounds. USE FOR: AdaptiveTrigger in a shared Style, ContentProperty on a XAML ContentView, ClearValue vs SetDynamicResource, ResourceDictionary.ContainsKey, HandlerNotFoundException, HandlerDisconnectPolicy.Manual, ProgressTo/Animation results, DatePicker not resizing, Android LongPress, ContextFlyout on mobile, FlyoutPage IsPresented exception, TwoPaneView mode, iOS list above/behind a floating tab bar, uncompiled RelativeSource bindings, IndicatorView in dark mode, Label Html on iOS, Shell route templates, stale TabBarIsVisible, WebView2 "VirtualView cannot be null", Android CheckStatusAsync Denied, HIGH_SAMPLING_RATE_SENSORS, multi-window UserAppTheme, Apple geocoding NSErrorException. DO NOT USE FOR: app structure (maui-app-architecture), API currency (maui-current-apis), desktop behavior (maui-desktop), DevFlow tooling.
---

# MAUI Pitfalls

A lookup list of MAUI behaviors that surprise experienced developers. Each entry
names the symptom, the cause, and a workaround. Check this skill when a control
behaves differently than its API suggests, before reaching for platform code.

Entries were checked against the .NET MAUI 11.0.10 source unless marked
**Observed**. Observed means the behavior was seen at runtime on MAUI 11.0.x but
not traced to a single line of source. Behavior can change between service
releases: confirm the project's MAUI version (`maui-current-apis`) and recheck
on newer versions.

## Workflow

1. Match the symptom to a section below (search for the control or API name).
2. Confirm the project's MAUI version and target platforms.
3. Reproduce the symptom with the smallest possible page before applying the
   workaround, so you know the workaround is what fixed it.
4. Apply the workaround and leave a short code comment that names the MAUI
   behavior (and the upstream issue, if one is listed), so it can be removed
   later.
5. Verify on each affected platform. For layout problems, measure instead of
   judging by eye: read the element's window-absolute `windowBounds` from
   `maui devflow ui element <id> --json` (`--fields bounds` is parent-relative).

## Safe area and insets (iOS / Mac Catalyst)

**A list stops above the floating tab bar, while `ScrollView` pages scroll
behind it.** Layouts (`Grid`, `StackLayout`, ...) default to
`SafeAreaEdges="Container"`, which keeps them out of the bars. `ScrollView`
uses UIKit automatic insets, and pages, `ContentView` and `Border` default to
`None`. To let a `Grid`-hosted `CollectionView` run behind the iOS 26+
floating tab bar, set `SafeAreaEdges="Container,Container,Container,None"`
(left, top, right, bottom) on the `Grid`.

**Then the last item hides behind the tab bar.** The iOS `CollectionView`
handler sets `ContentInsetAdjustmentBehavior = Never`, so the list gets no
automatic bottom inset: scrolled to the end, the last item sits under the bar.
Add the tab bar's height (83 pt on iPhone, iOS 27) as a footer
(`<ContentView HeightRequest="83" />`; a `BoxView` with `Color="Transparent"`
rendered black) or as the native `ContentInset`. See `maui-controls-deep-dive`
for the defaults table and the runtime-verified recipe.

## XAML, styles and resources

**`AdaptiveTrigger` in a shared `Style` follows only one element.**
`VisualState.Clone()` reuses the same `StateTriggerBase` instances and points
them at the newest clone. When a keyed `Style` with `VisualStateGroups` and an
`AdaptiveTrigger` is applied to several live elements (for example the root of
each Shell tab), only the most recently styled element switches state on resize
(dotnet/maui#14259). Workarounds: declare the `VisualStateGroups` on each
element instead of in the style, or subscribe to `Window.SizeChanged` per
element and call `VisualStateManager.GoToState`.

**`[ContentProperty]` on a XAML `ContentView` subclass redirects its own
content.** XAML looks up `[ContentProperty]` on the type being inflated. If a
`ContentView` subclass declares `[ContentProperty(nameof(Body))]` so that
callers can write `<local:Card>child</local:Card>`, the children in the
control's *own* `.xaml` file go to `Body` too, not `Content`. The result is an
empty control or a recursion hang. Wrap the control's own root in
`<ContentView.Content>...</ContentView.Content>`.

**`ClearValue` doesn't remove a dynamic resource.** `SetDynamicResource`
registers the resource key. `ClearValue` only clears a manual value: it neither
clears the dynamic-resource value nor unsubscribes, so the resource keeps
applying (including on theme switches). To stop following the resource, call
`element.RemoveDynamicResource(property)`. The property keeps the last
resolved value, so set a replacement value afterwards if needed.

**`ResourceDictionary.ContainsKey` ignores merged dictionaries.** It checks only
the dictionary's own entries. Use `TryGetValue`, which also searches
`MergedDictionaries`.

**`{OnIdiom}` produced trim warnings on 11.0.0.** The XAML source generator in
MAUI 11.0.0 emitted the reflection-based `OnIdiomExtension` for every
`{OnIdiom}`. The warnings are collapsed by default; build with
`-p:TrimmerSingleWarn=false` to see them. MAUI 11.0.10 emits the trim-safe
`OnIdiom<T>` instead. Update rather than rewriting the XAML.

**`RelativeSource Self` and `TemplatedParent` bindings aren't compiled.** The
XAML source generator compiles `RelativeSource AncestorType=...` and
`x:Reference` bindings into typed bindings. `Self` and `TemplatedParent` fall
back to the reflection-based `Binding` (IL2026 under the trim analyzer), even
with `x:DataType`. Where trimming matters, bind in C#:

```csharp
label.SetBinding(Label.TextProperty, static (InfoCard c) => c.Title,
    source: RelativeBindingSource.TemplatedParent);
```

## Handlers and lifetime

**`HandlerNotFoundException` for a custom control.** A class that derives
directly from `View` has no handler. Derive from an existing control or from
`ContentView`, `Grid` or `GraphicsView`, or register a handler with
`ConfigureMauiHandlers`.

**`HandlerDisconnectPolicy.Manual` also blocks your own disconnect.**
`DisconnectHandlers()` skips every element whose policy is `Manual`, including
the view you call it on, so it silently does nothing. To tear the view down
later, set the policy back to `Automatic` first, or call
`view.Handler?.DisconnectHandler()` directly.

**Web views torn down while still starting (Windows). Observed.** Leaving a
page while WebView2 is still initializing can run `WebView`, `HybridWebView` or
`BlazorWebView` callbacks against a disconnected handler ("VirtualView cannot be
null here", or a crash). Keep the handler connected until the first navigation
completes, then disconnect it.

## Controls

**`DatePicker` / `TimePicker` keep their old size.** On iOS and Android,
changing `Format`, or setting a value with longer text, doesn't invalidate the
measure, so the text is truncated. After changing either, call
`((Microsoft.Maui.IView)picker).InvalidateMeasure()` (the
`VisualElement.InvalidateMeasure()` overload is protected).

**`ProgressTo` returns `true` when cancelled.** Animation `finished` callbacks
receive `true` when the animation was aborted and `false` when it ran to
completion. The `ProgressTo` docs say the opposite. Treat the result of
`ProgressTo` and the other `*To` view animations as "was cancelled".

**`Animation.Commit(..., finished, repeat)` calls `finished` after every
repeat.** When `repeat` returns `true`, `finished` still runs after each
iteration. Guard "done" logic with your own flag.

**`IndicatorView` selected dot disappears in dark mode.**
`SelectedIndicatorColor` defaults to `Colors.Black` and `IndicatorColor` to
`Colors.LightGrey`. Set both, for example with `AppThemeBinding`.

**`FlyoutPage.IsPresented` throws in split mode.** When the flyout is shown
side by side (a `Split*` behavior, or `Default` in landscape on a tablet or
desktop), setting `IsPresented = false` throws `InvalidOperationException`.
Guard it:

```csharp
var controller = (IFlyoutPageController)flyoutPage;
if (controller.CanChangeIsPresented && !controller.ShouldShowSplitMode)
    flyoutPage.IsPresented = false;
```

**`FlyoutBase.ContextFlyout` does nothing on iOS and Android.** Only Mac
Catalyst (right-click) and Windows implement it. On phones, use a
`LongPressGestureRecognizer` or a visible "more" button that opens an action
sheet.

**Android `LongPressGestureRecognizer`.** It fires at the system long-press
timeout and ignores `MinimumPressDuration`. It reports only
`GestureStatus.Completed`. The position relative to the view itself is in
physical pixels: divide by `DeviceDisplay.MainDisplayInfo.Density`.

**`TwoPaneView` stays in `SinglePane` inside a stack or `ScrollView`.** It only
computes its mode with finite width and height constraints, and its own
`WidthRequest`/`HeightRequest` don't count. Give it a sized parent (for example
a `Border` with explicit `WidthRequest` and `HeightRequest`), or make it the
page content.

**Label `TextType="Html"` on iOS. Observed.** HTML is rendered in the default
HTML font (Times, 12 pt) with black text. The label's `FontFamily`, `FontSize`
and `TextColor` are ignored, which makes it unreadable in dark mode. Put the font
and color in the markup (for example `font: -apple-system-body` and a
theme-aware `color`).

## Shell and navigation

**Route templates only resolve in absolute URIs.** With .NET 11 route templates
(`Routing.RegisterRoute("product/{sku}", ...)`), relative navigation such as
`GoToAsync("product/42")` throws. Navigate with an absolute URI
(`//main/products/product/42`). If needed, build it from
`Shell.Current.CurrentState.Location`.

**`TabBarIsVisible` changes don't reach pages already pushed. Observed.**
Changing `Shell.TabBarIsVisible` on a tab at runtime (for example on resize)
doesn't update a page that is already pushed in that tab; on Android the old
tab bar stays. Also set the value on the pages in that tab's
`Navigation.NavigationStack`. A page that sets `Shell.TabBarIsVisible="True"`
overrides the tab's value; use `ClearValue` to go back to inheriting.

**Window-size breakpoints. Observed.** `Shell` doesn't reliably raise
`SizeChanged`, and its `Width`/`Height` can stay `-1`. Drive window-level
breakpoints from `Window.SizeChanged` and `Window.Width` / `Window.Height`.

## Platform services

**Android `Permissions.CheckStatusAsync` returns `Denied` before the first
request.** For a declared runtime permission that hasn't been granted (for
example `Camera`), Android can't tell "never asked" from "denied". iOS maps its
"not determined" state to `Unknown`. Don't treat the first `Denied` as final:
call `RequestAsync`, and use `Permissions.ShouldShowRationale<T>()` to decide
on explanatory UI. (A permission missing from the manifest throws
`PermissionException` instead.)

**Android `SensorSpeed.Fastest` needs a permission on Android 12+.** Sampling
above 200 Hz requires `android.permission.HIGH_SAMPLING_RATE_SENSORS` in the
manifest; without it, starting the sensor throws `SecurityException`. Use `Game`
or `UI` unless you need the higher rate.

**`Application.UserAppTheme` restyles only one window on iOS/Mac Catalyst.** It
sets `OverrideUserInterfaceStyle` on the current view controller only. Native
controls in other open windows, and in windows opened later, keep the system
style. In multi-window apps, also set `UIWindow.OverrideUserInterfaceStyle` on
every window (for example from a `WindowHandler.Mapper` entry).

**Apple geocoding throws instead of returning nothing. Observed.**
`Geocoding.GetLocationsAsync` throws `NSErrorException` (`kCLErrorDomain`,
code 8) on iOS/Mac Catalyst when nothing matches; Android returns an empty
list. Catch it and show "no results".

## Validation Checklist

- The symptom was reproduced before the workaround was applied.
- The workaround has a comment that names the MAUI behavior or issue.
- The fix was verified on every affected platform; for layout problems, bounds
  were measured rather than judged by eye.
- Workarounds for version-specific bugs are flagged for removal on upgrade.
