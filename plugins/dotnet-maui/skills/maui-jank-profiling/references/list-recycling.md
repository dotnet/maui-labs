# Virtualized list churn: patterns and fixes

These apply to CollectionView-based screens and especially to custom list
handlers built on `RecyclerView` (Android) or `UICollectionView` (iOS/Mac
Catalyst). Each pattern has the evidence that identified it and a fix that was
measured. Count before and after: the numbers to watch are rows created, items
bound, contexts cleared and native reloads.

## Instrumenting rows

A temporary row base class shows what the list really does per gesture. Put
these counters on the data template's root view:

```csharp
sealed class RowCounters
{
    public int Created, Bound, Cleared, SameItem, Measured, Arranged;
    public override string ToString() =>
        $"Created={Created} Bound={Bound} Cleared={Cleared} SameItem={SameItem} Measured={Measured} Arranged={Arranged}";
}

class InstrumentedRow : ContentView
{
    readonly RowCounters counters;
    object? lastItem;

    public InstrumentedRow(RowCounters counters) { this.counters = counters; counters.Created++; }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (BindingContext is null) counters.Cleared++;
        else if (ReferenceEquals(BindingContext, lastItem)) counters.SameItem++;
        else counters.Bound++;
        lastItem = BindingContext ?? lastItem;
    }

    protected override Size MeasureOverride(double w, double h) { counters.Measured++; return base.MeasureOverride(w, h); }
    protected override Size ArrangeOverride(Rect b) { counters.Arranged++; return base.ArrangeOverride(b); }
}
```

- Take snapshots by hand (a button, or a log line triggered from the
  workload), before and after each step, including around a jump back to the
  top.
- The adapter must return **stable item instances**. If it creates a new object
  per request, every rebind looks like a context change.
- A healthy warmed-up list: `Created` stops growing after the first
  traversal, `Bound` grows about once per row scrolled into view, and
  `Cleared` and `SameItem` stay near zero.

## Rows rebuilt instead of reused

**Evidence:** `Created` keeps growing on repeat traversals, or jumps on every
pull-to-refresh. In Perfetto, `RV CreateView` shows up after warm-up. In
simpleperf, about half of bind time is `CreateView` → `ToPlatform` → handlers.

**Causes and fixes:**

- **Pool too small per view type.** RecyclerView's default
  `RecycledViewPool` keeps 5 holders per view type. A fast fling through a list
  that's mostly one row type with 6–7 visible returns more than that. The
  extras are destroyed and rebuilt moments later. Set the per-type maximum to at
  least `visible + 2`.
- **Pool sized from the live child count.** During `notifyDataSetChanged`,
  RecyclerView detaches every row *before* handing them to the pool, so
  `ChildCount` is about 0 exactly when capacity is computed, and nearly all rows
  are evicted. Size the pool from a **high-water mark** of visible rows instead.
  Measured: rows rebuilt over 3 refreshes went 15 → 0, and the worst refresh
  frame went 248 → 50 ms.
- **Too few spare rows per template** on any platform: repeated jumps back to
  the top built 2 extra row trees each time until spares per template went from
  2 to 5.
- **A template selector that returns a new `DataTemplate` instance per call.**
  Every call becomes a new view type with its own empty pool. Cache one
  template per row kind.

Trade-off to state: a bigger pool keeps more native views alive, but it's
bounded at about a screenful per type.

## Binding churn

**Evidence:** `Bound` ≈ 2× rows scrolled into view, `Cleared` grows with
reuse, `SameItem` grows on resizes or folds, `RV OnBindView` dominates.

- **Clearing the context on reuse, then binding the next item.** Setting
  `BindingContext = null` on recycle pushes defaults through every binding and
  property-changed handler, then the next bind does it all again. Keep the old
  context while the row sits in the pool (Android `OnViewRecycled`, iOS
  `PrepareForReuse`), and set the next item directly. Clear it only when the
  row is released for good. Trade-off: a pooled row keeps a reference to its
  last item until it's rebound or released.
- **Re-binding the same item when nothing changed.** If the platform
  re-requests a row it already showed (after a size change, for example), don't
  reset its context. Keep a data generation counter that data invalidations bump,
  and reset a same-item row only when its generation differs. A real data change
  must still re-apply bindings.
- **Rows that rebuild their children on `BindingContextChanged`.** This
  multiplies every rebind. Prefer bindings that update in place, or separate
  templates through a selector, over clearing and re-adding children.
- **Native reload storms while connecting.** Each mapped property
  (adapter, header, footer, empty view, selector) invalidating data separately
  caused 11 `reloadData` calls in ~10 ms. Batch them and reload once at the end
  of `SetVirtualView`/connect. Apply any pending reload before running a batch
  update, so the native counts are current.

Measured together on iOS (3 fold/unfold cycles, ~8 visible rows):
`BindingContextChanged` went 48 → 18, contexts cleared on reuse 24 → 0, and
`reloadData` at connect 11 → 1.

## iOS: cells reshuffled after reload or resize

**Evidence:** after a reload, a size change or a fold, the number of rows
re-bound to a *different* item roughly equals the visible row count, even
though no data changed.

UIKit returns the visible cells through the reuse pool in arbitrary order.
Fix: when a dequeued cell is asked for an item that a pooled cell still shows,
swap the two cells' content, so the bind finds its item already in place. Only
take content from a donor cell that UIKit is really done with. It must meet all
of these:

- display ended;
- `IndexPathForCell` returns null;
- `Hidden` is true (UIKit hides pooled cells);
- the same reuse identifier;
- an item row, never a header, footer or empty view;
- showing exactly the requested item (reference-equal context).

A cell's position is useless for this test: `PrepareForReuse` only runs when a
cell is dequeued, so a pooled cell still looks bound. Measured: reshuffle
rebinds went 18 → 0. Add an opt-out switch: if you can flip the behavior off,
you can prove which change fixed it.

## Window insets per cell (Android, MAUI 11)

**Evidence:** simpleperf on the UI thread while scrolling showed
`OnApplyWindowInsets` (inclusive) at 44%,
`SafeAreaExtensions.ApplyAdjustedSafeAreaInsetsPx` at 31% and
`Java.Lang.Object.GetObject` at 29%. Perfetto showed `dispatchApplyInsets` in
long frames, plus many GC-bridge GCs.

On MAUI 11, layouts with a MAUI window-insets listener call
`RequestApplyInsets` when their bounds change, and a re-attached view always
does so on its next layout. MAUI exempts CollectionView's own recycler items
through an internal interface. A third-party RecyclerView list doesn't get that
exemption, so every layout in every cell triggers a whole-window insets
dispatch as rows recycle.

Fix: in the container view that wraps each cell:

- override `RequestFitSystemWindows`, so the cell's `requestApplyInsets()`
  (implemented as `requestFitSystemWindows()` up the parent chain) stops there;
- return the insets unchanged from `DispatchApplyWindowInsets`.

Apply both **unless** the cell explicitly sets `SafeAreaEdges` somewhere in
its tree (check the `SafeAreaEdges` bindable properties with `IsSet`, which
mirrors CollectionView's rule). Apps can cause the same storm themselves,
for example by re-applying resources in an insets handler. Measured together
with such an app-side fix: janky frames went 20.5% → 2.9%, p99 250 → 36 ms, and
GC-bridge GCs 28 → 12.

## Layout work on rows that aren't bound

**Evidence:** `Measured` grows for rows that are off screen or already back in
the pool.

Skip queued content-layout callbacks when the row's slot is no longer bound to
that position, but keep the dirty flag so the next bind still measures. Keep
premeasuring rows that are bound or prefetched. Measured: root measures per bind
went from about 3 to 2, with **no** measurable frame-time change on its own.
Report it as a cleanup, not a speedup.

## Adapter notifications during layout (Android crash)

**Evidence:** `IllegalStateException: Cannot call this method while
RecyclerView is computing a layout or scrolling`, thrown from
`notifyDataSetChanged` under `onBindViewHolder` or `putRecycledView`.

Something done in bind or recycle (often a header whose bound `IsVisible`
flips as its binding context comes and goes) publishes a data change
synchronously. Fix: when `RecyclerView.IsComputingLayout` is true, post the
notification to the next loop turn instead of draining it inline, keeping the
queue order. Outside a layout pass, keep running it inline.

## Verify recycling correctness

Recycling fixes fail silently: a wrong item in a row looks fine in a quick
glance. Add a temporary in-app verifier that runs every few hundred ms during
the scripted workload. For every cell the platform is displaying, find the MAUI
row inside it and check:

- the row's item is the adapter's item for that index or position;
- the position matches;
- `IsSelected` matches the selection;
- no row appears in two cells;
- the accessibility label reflects the row's item.

Run a **negative control** first (for example, expect a selection that was
never made) and confirm the verifier fails. Then run folds/rotations,
random scrolling, periodic `InvalidateData()`, and combinations of them, and
report checks vs failures.
