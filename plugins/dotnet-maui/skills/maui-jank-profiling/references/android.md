# Android jank tooling for MAUI

Scripts referenced here live in `../scripts/`. Put venvs, APKs and traces in a
scratch directory, not in the repository.

## Verify the build

Jank depends heavily on configuration. Before measuring a build:

```bash
# Runtime actually packaged (CoreCLR vs Mono)
unzip -l bin/Release/<tfm>/<app>-Signed.apk | grep -E 'libcoreclr.so|libmonosgen-2.0.so'

# Runtime environment embedded in the app, and which file or library it came from
scripts/check_env.sh path/to/AppProject Release net11.0-android
scripts/check_env.sh --apk path/to/app-Signed.apk     # names only

# Effective settings, instead of assuming
dotnet msbuild App.csproj -p:TargetFramework=net11.0-android -p:Configuration=Release \
  -getProperty:UseMonoRuntime -getProperty:PublishReadyToRun \
  -getProperty:PublishReadyToRunComposite -getProperty:PublishAot
```

A clean Release build embeds only SDK defaults. These variables mean the
numbers you're about to collect are invalid: `DOTNET_ReadyToRun=0`,
`DOTNET_TieredPGO`, `DOTNET_TC_*`, `DOTNET_Jit*`, `MAUI_PROFILING_HELPER*`,
`DOTNET_DiagnosticPorts`. They're typically left behind by a profiling session
that built a class library with an `AndroidEnvironment` file, which the library
then packs into its `.aar`. Delete that project's `obj/` and `bin/`, then rebuild.
Consider an MSBuild target that fails Release builds embedding them.

## Frame stats and logcat

`scripts/triage.sh -p <pkg> -- <workload>` wraps:

```bash
adb shell dumpsys gfxinfo <pkg> reset
adb logcat -c
<workload>
adb shell dumpsys gfxinfo <pkg>          # Janky frames, 50/90/95/99th percentile, Slow UI thread, GPU percentiles
adb logcat -d --pid=<pid>                # "Skipped N frames", "Explicit concurrent ... GC"
```

- Reset `gfxinfo` after navigation has settled, so page transitions don't
  count against the list.
- `adb shell dumpsys gfxinfo <pkg> framestats` gives per-frame timestamps for
  the last ~120 frames if you need a distribution, not just percentiles.
- `adb shell dumpsys meminfo <pkg>`: the `Objects` section's `Views` count
  should plateau while scrolling a warmed-up list. Steady growth means rows are
  being created or leaked.
- Watch for thermal throttling on long sessions
  (`adb shell dumpsys thermalservice | grep -i status`). Compare runs only at the
  same thermal status.

## The GC bridge

Every .NET object that wraps a Java object (views, drawables, listeners, MAUI
platform views) is a *peer*. After a .NET GC, the runtime runs a bridge pass
and calls Java `Runtime.gc()` so ART can collect the Java halves. Logcat shows
these as `Explicit concurrent mark compact GC`. If the app never calls
`System.gc()` or `GC.Collect`, every one of them is the bridge.

- **Mono (.NET 10 and earlier on Android):** the bridge ran on the thread that
  triggered the .NET GC, usually the main thread: 12–19 ms on a Pixel 8 Pro.
- **CoreCLR (.NET 11+ on Android; Mono is no longer supported, `NETSDK1242`):**
  the bridge runs on a background thread, but managed code touching bridged
  peers waits for it. The UI thread sleeps (state `S`) for the whole Java GC,
  22–80 ms measured. A frame that overlaps one becomes 50–250 ms.
- In Perfetto, `analyze_trace.py` prints each `Explicit ... GC` with what the
  main thread did meanwhile. `main: S=35.3` for a 35 ms GC on another thread
  is a bridge stall.
- **Levers, best first:**
  1. Create fewer Java-backed objects per frame or interaction.
  2. Create fewer rows: reuse them (see list-recycling.md).
  3. Only as a last resort, raise the gen0 budget (`DOTNET_GCgen0size`) via an
     `AndroidEnvironment` file. That gives fewer but longer pauses, so measure
     pause length, not just count.

## Perfetto

```bash
scripts/setup_perfetto_py.sh "$SCRATCH/pv"           # venv with perfetto, pandas, numpy
scripts/trace.sh -p <pkg> -o "$SCRATCH/base.pftrace" -t 25 -- scripts/fling.sh 540 1900 540 600 12
"$SCRATCH/pv/bin/python" scripts/analyze_trace.py "$SCRATCH/base.pftrace" --package <pkg>
"$SCRATCH/pv/bin/python" scripts/analyze_trace.py a.pftrace b.pftrace --package <pkg> --compare
```

- `trace.sh` records `sched freq view gfx input dalvik am wm binder_driver`
  with `--app <pkg>`, which enables the app's own trace sections. RecyclerView
  then emits `RV CreateView`, `RV OnBindView`, `RV Prefetch`, `RV OnLayout` and
  `RV Scroll` slices. The analyzer counts them: after warm-up, `RV CreateView`
  should be near zero.
- Open the same file in the Perfetto UI (ui.perfetto.dev) to look at it by eye.
- The first analyzer run downloads `trace_processor_shell` (needs network).

### Name your own phases

Wrap the code you suspect so it shows up as slices in Perfetto (and in
`analyze_trace.py --sections`):

```csharp
#if ANDROID
readonly struct TraceSection : IDisposable
{
    public TraceSection(string name) => Android.OS.Trace.BeginSection(name); // <= 127 chars
    public void Dispose() => Android.OS.Trace.EndSection();                  // same thread
}

// in a bind path:
using (new TraceSection("List.Bind"))
{
    view.BindingContext = item;
}
#endif
```

Keep these out of the final diff unless the project wants permanent tracing.

## simpleperf (native and NativeAOT hot paths)

simpleperf samples CPU stacks, including framework Java/ART and native code.
Use it when the trace says the main thread is `Running` but the slices don't
explain what's running.

1. Make the app profileable for the measurement build only (API 29+). In
   `Platforms/Android/AndroidManifest.xml`, inside `<application>`, add
   `<profileable android:shell="true" />`. Remove it afterwards.
2. Record with the NDK's helper, then report on the main thread
   (main thread tid == pid):

   ```bash
   python "$ANDROID_NDK_HOME/simpleperf/app_profiler.py" -p <pkg> \
     -r "-g --duration 20" -o "$SCRATCH/perf.data" &
   scripts/fling.sh 540 1900 540 600 12; wait
   python "$ANDROID_NDK_HOME/simpleperf/report_html.py" -i "$SCRATCH/perf.data" -o "$SCRATCH/report.html"
   ```

3. Read inclusive percentages for the UI thread: for example,
   `OnApplyWindowInsets` 44%, `Java.Lang.Object.GetObject` 29%,
   `OnBindViewHolder` 6%.

Symbolization: with **NativeAOT**, managed methods are native symbols, so
simpleperf names them. With **CoreCLR** (JIT or ReadyToRun), managed frames
mostly appear as unresolved addresses. Use `maui profile manual` for managed
stacks instead.

## Managed stacks and GC events

The `maui` CLI handles the diagnostics port and `dotnet-dsrouter`:

```bash
# CPU sampling while you run the workload; open the .speedscope.json at speedscope.app
maui profile manual -f net11.0-android -c Release --duration 00:00:20 \
  --trace-profile dotnet-sampled-thread-time --format speedscope

# GC count, pause times and allocation ticks
maui profile manual -f net11.0-android -c Release --duration 00:00:20 --trace-profile gc-verbose
```

Profiling builds are not shipping builds. After any profiling session, delete
the Release `obj/` and `bin/` of every project and run `check_env.sh` again
before timing anything.

## Spell checking in Entry rows

On Android, each `Entry` that reattaches can create a new spell-checker
session. In a list of rows with several Entries this can show up in Java stack
samples. Measured on a Galaxy S21 (ten Entries per row), p95 went from 10 ms to
5–7 ms with spell check off. Turn it off (`IsSpellCheckEnabled="False"`)
only where spelling doesn't apply (codes, identifiers, numbers), never
globally, and confirm with the same untraced A/B.
