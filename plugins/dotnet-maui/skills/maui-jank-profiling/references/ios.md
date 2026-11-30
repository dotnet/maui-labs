# iOS and Mac Catalyst jank tooling for MAUI

Time on a physical device with a Release build. Use simulators for counts,
correctness and layout loops, never for frame time.

## Instruments from the command line

```bash
xcrun xctrace list devices                                    # device UDIDs
xcrun xctrace list templates                                  # confirm template names on this Xcode

# Hitches while you run the scripted gesture (attach to the running app)
xcrun xctrace record --template 'Animation Hitches' --device <UDID> \
  --attach <AppProcessName> --time-limit 20s --output "$SCRATCH/hitches.trace"

# Main-thread hot paths
xcrun xctrace record --template 'Time Profiler' --device <UDID> \
  --attach <AppProcessName> --time-limit 20s --output "$SCRATCH/cpu.trace"

# Inspect without the UI: list the tables, then export one with --xpath
xcrun xctrace export --input "$SCRATCH/hitches.trace" --toc
```

- Open `.trace` files in Instruments to look at them by eye. The Hitches
  track reports each hitch with its duration and whether the delay was in the
  app's commit or in the render server.
- Managed code compiled ahead of time appears as native symbols. If managed
  frames are missing or show up as interpreter frames, take managed stacks with
  `maui profile manual -f <tfm>-ios -d <UDID> --trace-profile dotnet-sampled-thread-time --format speedscope`
  instead. Check `maui profile manual --help` for platform support on your CLI
  version.
- Use the `Allocations` template for native allocation growth and the
  `gc-verbose` trace profile for managed GC activity.

## In-app frame monitor

Useful when Instruments isn't practical (CI, a simulator smoke test, or
counting late frames across a scripted workload). It counts frames that took
noticeably longer than the display's frame budget:

```csharp
#if IOS || MACCATALYST
using CoreAnimation;
using Foundation;

sealed class FrameMonitor
{
    CADisplayLink? link;
    double last;
    public int Frames, Late;
    public double WorstMs;

    public void Start()
    {
        link = CADisplayLink.Create(Tick);
        link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
    }

    void Tick()
    {
        var now = link!.Timestamp;
        var budgetMs = (link.TargetTimestamp - link.Timestamp) * 1000;
        if (last > 0)
        {
            var dtMs = (now - last) * 1000;
            Frames++;
            if (dtMs > budgetMs * 1.5) Late++;
            WorstMs = Math.Max(WorstMs, dtMs);
        }
        last = now;
    }

    public void Stop() { link?.Invalidate(); link = null; }
}
#endif
```

Start it right before the workload and read the counts right after. Log them;
don't show them on screen during the scroll.

## Counting native calls with lldb

lldb can count any Objective-C selector or C function without a rebuild, for
example how often `reloadData` or `prepareForReuse` runs during a workload.
Breakpoints slow the app down a lot: use them for **counts and stacks, never
timing**.

```bash
# Simulator: find the app's pid, then attach
xcrun simctl spawn booted launchctl list | grep <bundle-id>      # first column is the pid
lldb -p <pid>
```

```text
# .NET runtimes use these signals internally; pass them through silently
(lldb) process handle SIGUSR1 SIGUSR2 SIGXCPU SIGSEGV SIGBUS -n false -p true -s false
(lldb) breakpoint set -n "-[UICollectionView reloadData]" --auto-continue true
(lldb) breakpoint set -n "-[UICollectionViewCell prepareForReuse]" --auto-continue true
(lldb) continue
# ... run the workload ...
(lldb) process interrupt
(lldb) breakpoint list          # "hit count = N" per breakpoint
```

To find *who* calls something, attach a Python callback that appends a short
backtrace to a file, and keep `--auto-continue true` so the app keeps running.
This is also how to chase runtime-level problems, for example a breakpoint on
`xamarin_set_gchandle_with_flags_safe` while folding and unfolding a device to
find views that lost their managed peer.

```python
# /tmp/bt.py   ->  (lldb) command script import /tmp/bt.py
#                   (lldb) breakpoint command add -F bt.hit 1
def hit(frame, bp_loc, *args):
    thread = frame.GetThread()
    names = [thread.GetFrameAtIndex(i).GetFunctionName() or "?" for i in range(min(12, thread.GetNumFrames()))]
    with open("/tmp/bt.log", "a") as f:
        f.write(" <- ".join(names) + "\n")
    return False   # don't stop
```

## Self-sizing feedback loops

Symptom: the app freezes or the main thread stays at 100%, and the log shows
`Collection view ... is stuck in its update loop`. UIKit's feedback-loop
debugger also logs every pass, for example:

```text
changedAttribute: "preferredSize", from: "(391.3333435058594, 74.66)",
to: "(391.3333333333333, 74.66)", layout generated value: "(391.3333435058594, 74.66)"
```

Look for an attribute that flip-flops between two nearly equal values. A
common cause: a cell's `preferredLayoutAttributesFitting` returns the measured
size on **both** axes. The measured cross-axis size is a double (for example
1174/3 = 391.333…), but the flow layout stores frames as floats
(391.3333435), so the two never agree. It only shows up at fractional widths
(split views, foldables, iPad multitasking), never on whole-point phone widths.

Fix:

- Self-size only along the scrolling axis. Return the layout's own value for
  the cross axis.
- Also override `ShouldInvalidateLayout(preferred, original)` in the layout to
  ignore cross-axis differences, and compare scroll-axis sizes with a half-pixel
  tolerance. UIKit pixel-aligns the preferred size itself, so a fix inside the
  cell alone may not be enough.

Reproduce it with a simulator or window at a fractional width.

## Rows jump when scrolling up

Symptom: scrolling **up** makes the visible rows jump down. This is worst after
`ReloadData()` while scrolled far down, or after a programmatic scroll to a
distant item.

Cause: `UICollectionViewFlowLayout` never adjusts the content offset when an
item **above** the viewport changes size. After a reload, every row above the
viewport is at the estimated size. Each one that self-sizes as it scrolls in
pushes the visible content down by the estimation error. The flow layout's own
`shouldInvalidateLayoutForPreferredLayoutAttributes:` returns NO and applies
the size internally, so `contentOffsetAdjustment` in an invalidation context is
never consulted. Don't try that route.

Fix (in the layout):

1. In `ShouldInvalidateLayout`, when a scroll-axis size changes and before
   calling base, record the first item that **starts inside** the viewport and
   its position in content coordinates. Don't use the row straddling the top
   edge: that's the one self-sizing.
2. After the collection view's `LayoutSubviews`, move the content offset by
   however far that item moved, and lay out again. Repeat a few times at most,
   because following the anchor can reveal more rows that self-size.
3. Clear the anchor on reloads and batch updates, and let any anchor restore the
   control already does take precedence.

Measure it by tracking one visible row's on-screen position per scroll step
with fixed small touch steps. It moved 479 pt in one 10 pt step before the fix
and 0 pt after it.

## Cells handed back in a different order

After `reloadData` or a size change, UIKit sends visible cells through the
reuse pool and hands them back in no particular order. Every row then gets an
item another cell was showing a moment ago, and rows that rebuild children on
`BindingContextChanged` rebuild them all. See
[list-recycling.md](list-recycling.md#ios-cells-reshuffled-after-reload-or-resize).
