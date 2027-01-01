---
name: maui-jank-profiling
description: >-
  Measure and fix janky scrolling, list recycling churn and animation hitches in
  .NET MAUI apps on Android and iOS. USE FOR: choppy CollectionView or custom
  RecyclerView/UICollectionView lists, rows rebuilt or rebound too often,
  gfxinfo/Perfetto/simpleperf/xctrace traces, "Explicit concurrent mark compact
  GC" (GC bridge) stalls on CoreCLR, "stuck in its update loop", rows jumping
  while scrolling up, comparing smoothness of two builds. DO NOT USE FOR: startup
  time, image sizing or trim/AOT warnings (use maui-performance), Windows or web.
---

# MAUI UI jank profiling

Scroll and animation complaints are easy to misdiagnose. Something can feel
smoother while frame times stay the same, and a change that removes calls can
leave frame times unchanged. This skill is a loop: build what users run,
reproduce with a script, measure without tracing, trace to find the cause,
count the churn, fix one thing, then measure again with the same workload.

Most of the patterns here came from real investigations of MAUI 10/11 lists on
Android (CoreCLR and NativeAOT) and iOS. The scripts and the numbers in the
references come from those investigations, so treat them as calibration, not
as targets.

## Inputs to collect first

- Platform, device model and OS version. Physical device or emulator/simulator.
- The exact screen and gesture: fling, slow drag, scroll up after navigating
  back, pull-to-refresh, popup open/close, fold/unfold, rotation.
- Build: configuration, target framework, runtime (Mono, CoreCLR, NativeAOT),
  ReadyToRun mode, trimming. Copy the `dotnet publish` line from CI.
- The list control (CollectionView, ListView, or a custom handler over
  RecyclerView/UICollectionView) and the row templates involved.
- Whether a debugger, DevFlow agent or profiler was attached when it felt slow.

## Rules

1. **Measure what ships.** Use Release, the shipping runtime and AOT/R2R mode,
   on a physical device with no debugger attached. Debug builds use the JIT and
   carry diagnostics, so their numbers say nothing about Release. Emulators and
   simulators are fine for counts and correctness, not for frame time.
2. **Verify the build before trusting a number.** Leftover profiling settings
   can sit inside a class library's output and silently turn off ReadyToRun in
   every later Release build. On Android, run `scripts/check_env.sh` on every
   build you measure (see [android.md](references/android.md#verify-the-build)).
3. **Timing runs and attribution runs are separate runs.** Tracing,
   breakpoints and logging change timing. Take frame-time numbers from
   untraced runs, then use traces and counters to explain them.
4. **Change one variable per build.** Keep everything else identical: version
   code, signing, data, viewport, gestures, device temperature.
5. **Fewer calls is not a win until frame time moves.** If a change cuts
   measure calls but p95 frame time and janky-frame percentage don't move,
   don't claim a speedup. Either drop the change or ship it as a cleanup.
6. **Drive the device yourself.** Script the gestures (`adb shell input
   swipe`, XCUITest, or a simulator input tool) and warm up once before
   measuring. Don't ask the user to perform gestures during a capture window.

## Workflow

### 1. Build what users run

- Mirror CI's publish properties. Don't pass single-RID
  `-p:RuntimeIdentifiers=...` or `-p:PublishAot=true` on the command line: global
  properties leak into referenced class libraries and change or break them. Set
  them conditionally in the app project instead.
- Clean the Release `obj/` and `bin/` of **every** project between variants,
  not just the app. ReadyToRun output and library environment files aren't
  reliably invalidated when properties change.
- Android: confirm the runtime you meant to ship is the one inside the APK. A
  CoreCLR APK contains `libcoreclr.so`, a Mono APK contains `libmonosgen-2.0.so`.
  Run `scripts/check_env.sh <app dir> Release <tfm>`; anything it marks `!!`
  makes the numbers meaningless.
- Keep the same version code and signing key across A/B builds, so that
  `adb install -r -d` keeps app data and sign-in.
- iOS: measure a Release build on a device. Simulator builds can use the JIT
  and run on desktop CPUs and GPUs, so they don't predict device frame times.

### 2. Reproduce deterministically

- Find where it is worst (one screen, one row type, one gesture) and script
  that. Targeted workloads beat generic scrolling.
- **Android:** `scripts/fling.sh` sends N swipes with fixed coordinates and
  durations. Get the coordinates from `adb exec-out screencap -p > s.png`
  (screenshot pixels equal `input` pixels).
- **iOS:** on a device, use an XCUITest that swipes the list. On a simulator,
  use XCUITest or a simulator input tool that sends real touches in fixed
  steps (small fixed steps make per-frame jumps easy to spot).
- `maui devflow ui scroll` and `maui devflow ui gesture` act inside the app, not
  through the platform's touch pipeline. Use them for counters and
  correctness, not for frame timing, and keep the DevFlow agent out of builds
  you time.
- Warm up once, then measure cold separately from steady state. For lists,
  include a jump back to the top and repeat it: a second traversal should
  create no new row trees.
- Small samples vary. Do at least 5 repeat windows per variant, and repeat
  any surprising result.

### 3. Triage cheaply (no trace)

- **Android:** `scripts/triage.sh -p <pkg> -- scripts/fling.sh ...` resets
  `gfxinfo` and logcat, runs the workload, then prints janky %, frame
  percentiles, "Slow UI thread" vs GPU percentiles, `Skipped N frames`, and the
  count of `Explicit concurrent mark compact GC` lines.
  - High "Slow UI thread" with low GPU percentiles means the problem is
    main-thread work, not rendering.
  - Explicit GCs in an app that never calls `System.gc()` are the .NET/Java
    GC bridge. Their count per workload is the best proxy for Java-peer churn.
    On CoreCLR, the UI thread waits for each one (20–80 ms). See
    [android.md](references/android.md#the-gc-bridge).
- **iOS:** record the Animation Hitches template with `xctrace` on a device,
  or add the `CADisplayLink` frame monitor from
  [ios.md](references/ios.md#in-app-frame-monitor) for in-app counts.

### 4. Attribute the long frames

| Platform | Tool | Gives you |
|---|---|---|
| Android | Perfetto (`scripts/trace.sh` + `scripts/analyze_trace.py`) | Per long frame: child slices, main-thread states, kernel `blocked_function`, overlapping GCs, other busy app threads, and RecyclerView `RV CreateView` vs `RV OnBindView` counts |
| Android | simpleperf on the UI thread | Inclusive % per native/AOT method. With NativeAOT, managed methods appear as native symbols |
| Android/iOS | `maui profile manual --trace-profile dotnet-sampled-thread-time --format speedscope --duration 00:00:20` | Managed stacks with time (CoreCLR/Mono) |
| iOS | `xctrace` Time Profiler / Animation Hitches | Main-thread hot paths and per-hitch attribution |
| Both | Your own trace sections (`Android.OS.Trace.BeginSection`) | Your bind/measure/pool phases named in the trace |

Read the patterns:

| Pattern | Meaning | Go to |
|---|---|---|
| Main thread `S` (sleeping) for the whole `Explicit ... GC` on another thread | CoreCLR GC-bridge stall from Java-peer churn | [fix-patterns.md](references/fix-patterns.md#peer-churn) |
| Many `RV CreateView` after warm-up, or after a refresh | Rows rebuilt instead of reused | [list-recycling.md](references/list-recycling.md#rows-rebuilt-instead-of-reused) |
| `RV OnBindView` long, binding dominates | Double binding, rebuilding children on context change, expensive converters | [list-recycling.md](references/list-recycling.md#binding-churn) |
| `dispatchApplyInsets` / `OnApplyWindowInsets` in long frames, `Java.Lang.Object.GetObject` hot | Window insets dispatched per recycled cell (MAUI 11 Android) | [list-recycling.md](references/list-recycling.md#window-insets-per-cell-android-maui-11) |
| Long `measure`/`layout` with main `Running` | Deep layouts, re-measure storms, measuring offscreen rows | [fix-patterns.md](references/fix-patterns.md#layout) |
| `.NET Tiered JIT` busy during jank | Code not covered by ReadyToRun or AOT | [fix-patterns.md](references/fix-patterns.md#jit) |
| Long `dispatchInputEvent ... UP` | Page or popup built synchronously in a tap handler | [fix-patterns.md](references/fix-patterns.md#open-and-close-cost) |
| Main `S` with `binder` / `blocked_function` | IPC or a lock wait | Inspect `blocked_function` |
| iOS: "stuck in its update loop", main thread at 100% | Self-sizing feedback loop | [ios.md](references/ios.md#self-sizing-feedback-loops) |
| iOS: visible rows jump while scrolling up | Rows above the viewport self-size without adjusting the content offset | [ios.md](references/ios.md#rows-jump-when-scrolling-up) |

### 5. Count the churn

Frame time tells you *that* it's slow; counts tell you *what* is being redone.
Add temporary counters and compare them across the same workload:

- **Rows:** trees created, bindings applied (`BindingContext` set to an item),
  `BindingContext` set to null, same-item rebinds, measures and arranges per
  row. The template snippet is in
  [list-recycling.md](references/list-recycling.md#instrumenting-rows).
- **Native list calls:** `notifyDataSetChanged` / `reloadData` count, cells
  created vs dequeued. On iOS, lldb breakpoints with auto-continue count any
  native selector without a rebuild ([ios.md](references/ios.md#counting-native-calls-with-lldb)).
- **Runtime:** GC-bridge GCs (logcat), GC count and pauses (`maui profile manual
  --trace-profile gc-verbose`), view counts in `adb shell dumpsys meminfo <pkg>`.

Snapshot the counters by hand, before and after each step. Don't update UI on
every change, because that would itself disturb the scroll.

### 6. Fix the cause, smallest change first

Prefer removing work or churn over runtime knobs. The fixes that paid off most
in lists:

- Bind once per reuse. Don't clear `BindingContext` and then set the next item.
- Skip same-item rebinds unless the data actually changed.
- Size the recycle pool from the visible-row high-water mark, not the live child
  count.
- Keep recycled cells out of window-insets dispatch.
- Batch native reloads while a handler connects.
- Give content back to the cell that already showed the item.
- Stop measuring rows that are no longer bound.

All of these are in [list-recycling.md](references/list-recycling.md). For
non-list jank (per-frame allocations, popups, JIT, layout, GC tuning) see
[fix-patterns.md](references/fix-patterns.md).

### 7. Re-measure and verify behavior

- Run the same workload on the same device, untraced, for both builds, and
  build a before/after table: janky %, p90/p95/p99, worst frame, GC-bridge
  count, rows created.
- When several fixes land together, say so. Don't attribute the combined gain
  to one of them.
- Check correctness, because recycling fixes break things silently:
  - every displayed row shows the adapter's item for its position;
  - selection state matches the selection;
  - no row is in two cells at once;
  - accessibility labels match the content.

  An in-app verifier on a timer works well. Prove it can fail with a negative
  control first (see [list-recycling.md](references/list-recycling.md#verify-recycling-correctness)).
- Exercise data changes, pull-to-refresh, headers/footers, empty state,
  rotation or fold, and font scaling. Grep logcat or the device log for
  exceptions.
- Remove every temporary probe: counters, trace sections, `profileable`
  manifest entries, environment files.

### 8. Report

State the root cause with the evidence (trace or profile numbers), what was ruled out and
how, the before/after table, trade-offs (for example, pooled rows keep a
reference to their last item), and what remains. Draft upstream issues for
framework or runtime problems with a minimal repro, and ask before filing them.

## Validation checklist

- [ ] Measured a Release build of the shipping runtime on a physical device, with no debugger attached.
- [ ] Android builds passed `check_env.sh` (no `DOTNET_ReadyToRun=0`, `DOTNET_TieredPGO`, `MAUI_PROFILING_HELPER*`).
- [ ] The workload is scripted and identical across variants, with warm-up and at least 5 repeats.
- [ ] Frame-time numbers come from untraced runs. Traces and counters only explain them.
- [ ] Each fix has a before/after table on the same device. Combined fixes are labeled as combined.
- [ ] Row correctness (item, position, selection, accessibility) was verified after recycling changes.
- [ ] All temporary instrumentation is removed from the final diff.
