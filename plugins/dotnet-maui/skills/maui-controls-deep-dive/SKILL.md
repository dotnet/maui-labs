---
name: maui-controls-deep-dive
description: >-
  Apply advanced MAUI control guidance. USE FOR: `CollectionView` incremental loading, `RemainingItemsThreshold`, `EmptyView`, `AutomationId`, avoiding `ScrollView` wrappers, .NET 10 `SafeAreaEdges`, `GraphicsView`/`IDrawable`, gestures, animations. DO NOT USE FOR: general layout, full accessibility, profiling, handlers.
---

# MAUI Controls Deep Dive

Use this skill when the user is already working with MAUI controls and needs
details beyond basic layout guidance. Keep control choices aligned with current
MAUI APIs.

## Response Checklist

- For list scenarios, prefer `CollectionView` with `EmptyView`,
  `RemainingItemsThreshold`, and stable `AutomationId` hooks.
- For edge-to-edge scenarios, call out `.NET 10` `SafeAreaEdges` values.
- For `GraphicsView`, keep `IDrawable.Draw` hot-path guidance and add semantic
  alternatives (`SemanticProperties` / accessible companion UI).

## Workflow

1. Inspect the target framework and whether the UI is XAML, C# Markup, or another
   MAUI UI style.
2. Identify the control area: `CollectionView`, safe area, gestures, animations,
   or `GraphicsView`.
3. Apply the focused guidance below. Route broad accessibility audits to
   `maui-accessibility`; for GraphicsView-specific semantics, apply
   `SemanticProperties` and `AutomationId` directly (see GraphicsView section).
   Route performance profiling to `maui-performance`.
4. Validate the control on the intended device sizes and platforms.

## CollectionView

Use `CollectionView` for repeated data and let it own scrolling:

- Do not wrap it in `ScrollView`.
- Use `EmptyView`, header/footer, and surrounding `Grid` rows for non-item UI.
- Use `RemainingItemsThreshold` / `RemainingItemsThresholdReachedCommand` for
  incremental loading.
- Use `SelectionMode`, `SelectedItem`, and `SelectionChangedCommand` instead of
  tap gestures on item roots when selection is the intent.
- Keep item templates lightweight. Avoid nested layouts and expensive converters
  in large lists.
- Prefer stable `AutomationId` values on the list and critical item controls.
- For .NET 10 iOS/Mac Catalyst behavior, check current handler guidance before
  opting into or reverting CollectionView handlers.

Example state shell:

```xml
<Grid RowDefinitions="Auto,*">
    <ActivityIndicator
        AutomationId="orders-loading"
        IsRunning="{Binding IsBusy}"
        IsVisible="{Binding IsBusy}" />

    <CollectionView
        Grid.Row="1"
        AutomationId="orders-list"
        ItemsSource="{Binding Orders}"
        RemainingItemsThreshold="5"
        RemainingItemsThresholdReachedCommand="{Binding LoadMoreCommand}">
        <CollectionView.EmptyView>
            <Label
                AutomationId="orders-empty"
                Text="No orders found." />
        </CollectionView.EmptyView>
    </CollectionView>
</Grid>
```

## Safe Areas

For .NET 10+ safe-area work, use `SafeAreaEdges` instead of hard-coded iOS-only
padding. Each edge takes one `SafeAreaRegions` value:

| Value | Effect |
|---|---|
| `None` | Edge to edge: no safe-area padding |
| `Container` | Stays out of the status bar, navigation/tab bars, notch and home indicator; content still flows under the keyboard |
| `SoftInput` | Stays out of the on-screen keyboard |
| `All` | Stays out of everything: bars, notch and keyboard |
| `Default` | Platform default for the control (`ScrollView` uses UIKit automatic content insets) |

`SafeAreaEdges` takes one value for all edges (`"Container"`), two values for
horizontal and vertical edges (`"None,Container"`), or four values in the order
**left, top, right, bottom** (`"Container,Container,Container,None"`). In C#:
`new SafeAreaEdges(SafeAreaRegions.Container, SafeAreaRegions.Container, SafeAreaRegions.Container, SafeAreaRegions.None)`.

Know the defaults before changing anything. Layouts respect the safe area and
pages don't, so most pages already avoid the bars through their root layout:

| Element | Default |
|---|---|
| `ContentPage` | `None` (iOS/Mac Catalyst: the legacy `ios:Page.UseSafeArea` value when `SafeAreaEdges` isn't set) |
| `Grid`, `StackLayout`, `FlexLayout`, other `Layout`s | `Container` |
| `ContentView`, `Border` | `None` |
| `ScrollView` | `Default` (automatic content insets) |

### Lists under a floating tab bar (iOS 26+)

A `ScrollView`-rooted page scrolls its content behind the floating (Liquid
Glass) tab bar. A page whose root `Grid` holds a `CollectionView` doesn't: the
`Grid`'s default `Container` stops the list at the bottom safe area, above the
tab bar. The iOS `CollectionView` handler also sets
`ContentInsetAdjustmentBehavior = Never`, so the list never gets the automatic
bottom inset a `ScrollView` gets. To let the list run behind the tab bar, opt
only the bottom edge out:

```xml
<Grid RowDefinitions="Auto,*" SafeAreaEdges="Container,Container,Container,None">
    <SearchBar AutomationId="search" />
    <CollectionView Grid.Row="1" AutomationId="results" ItemsSource="{Binding Results}" />
</Grid>
```

Because the list gets no automatic bottom inset, the last item now ends up
**behind** the tab bar when scrolled to the end. Add the bar's height as bottom
space. In a runtime check on iOS 27, the tab bar was 83 pt tall on an iPhone 17
Pro and an iPhone SE. Both options below put the last item's bottom exactly at
the bar's top edge while content still scrolled behind the bar (the footer was
checked on the iPhone 17 Pro, the native inset on both). Treat 83 as a measured
example, not a constant:

```xml
<!-- Option 1: a footer spacer. Use a ContentView: a BoxView with
     Color="Transparent" rendered as a black band behind the bar. -->
<CollectionView.Footer>
    <ContentView HeightRequest="83" />
</CollectionView.Footer>
```

```csharp
// Option 2 (iOS): inset the native list, which also keeps the scroll indicator
// above the bar. Scope it to the lists that need it, for example with a
// CollectionView subclass, instead of every CollectionView in the app.
#if IOS
Microsoft.Maui.Controls.Handlers.Items2.CollectionViewHandler2.Mapper.AppendToMapping(
    "TabBarBottomInset", (handler, view) =>
    {
        if (view is not TabBarAwareCollectionView)
            return;
        var collectionView = handler.PlatformView as UIKit.UICollectionView
            ?? handler.PlatformView?.Subviews.OfType<UIKit.UICollectionView>().FirstOrDefault();
        if (collectionView is null)
            return;
        var inset = new UIKit.UIEdgeInsets(0, 0, 83, 0);
        collectionView.ContentInset = inset;
        collectionView.VerticalScrollIndicatorInsets = inset;
    });
#endif

public class TabBarAwareCollectionView : CollectionView { }
```

The floating tab bar is an iOS 26+ behavior. Apply the bottom opt-out and the
spacing together, only where a bottom tab bar overlaps the list. `OnPlatform`
selects all iOS versions; if the app supports iOS versions before 26, set both
in code behind `OperatingSystem.IsIOSVersionAtLeast(26)`. Measure Android,
iPad and Mac Catalyst separately.

Verify safe-area changes by measuring, not by eye. Scroll the list to the end
and compare the **last item's** window-absolute bottom with the tab bar's top
edge (the list's own frame doesn't change with a footer or inset): find
the element IDs with `maui devflow ui query --automationId <id>`, then read
`windowBounds` from `maui devflow ui element <id> --json`. (`--fields bounds`
is relative to the parent and can't be compared with window edges.)

Keep safe-area behavior declarative. Test with notches, rounded corners, desktop
title bars, and soft keyboard scenarios when the page uses edge-to-edge layout.
If the MAUI version is unknown, use `maui-current-apis` before changing APIs.

## Gestures

- Use `TapGestureRecognizer` for click/tap. Do not use removed or obsolete
  click gesture APIs.
- Use `PointerGestureRecognizer` for hover/desktop pointer affordances.
- Use `PanGestureRecognizer`, `SwipeGestureRecognizer`, and
  `PinchGestureRecognizer` only where the gesture maps to an obvious UI action.
- Do not attach competing gestures to deeply nested controls without testing
  hit-testing and scrolling interactions.
- Preserve accessibility alternatives: commands, buttons, menu items, keyboard
  accelerators, or semantic descriptions as appropriate.

## Animations

- Prefer built-in async animation helpers such as `FadeTo`, `ScaleTo`,
  `TranslateTo`, and `RotateTo` for view animations.
- Await or coordinate animations so state changes do not race.
- Cancel or ignore stale animations when view models unload or commands rerun.
- Avoid animation-only feedback for important state; expose semantic state and
  visual states too.
- Keep list item animations modest; animating many recycled cells can hurt
  scrolling performance.
- The `bool` returned by `FadeTo`, `ProgressTo` and the other `*To` animations
  means "was cancelled", not "completed" (see `maui-pitfalls`).

## GraphicsView

Use `GraphicsView` for custom drawing, charts, signatures, or lightweight
visualizations:

- Put drawing code in an `IDrawable`.
- Treat `Draw(ICanvas canvas, RectF dirtyRect)` as a hot path: avoid allocations,
  blocking I/O, async calls, and service lookups.
- Store state outside the drawable and call `Invalidate()` when state changes.
- Handle pointer/touch input at the view or page layer and translate it to
  drawing state.
- For important information in the drawing, provide accessible alternatives
  outside the canvas: wrap the `GraphicsView` alongside a `Label` or use
  `SemanticProperties.Description` on the view so screen readers announce it.
  `AutomationId` on the `GraphicsView` enables UI-test targeting.
- Use `SemanticScreenReader.Announce` for dynamic changes that must be audible.
- If drawing stutters or allocates heavily, consult `maui-performance`.

## Validation Checklist

- `CollectionView` owns its scrolling and has empty/loading behavior where data
  can be absent.
- Safe-area code matches the detected MAUI version and target platforms.
- Gestures have accessible alternatives for critical actions.
- Animations cannot leave the UI in stale state after cancellation or navigation.
- `GraphicsView` drawing is allocation-conscious and exposes important content
  outside the canvas.
