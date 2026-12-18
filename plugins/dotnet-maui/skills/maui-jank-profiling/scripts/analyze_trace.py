#!/usr/bin/env python3
"""Summarize UI-thread jank in a Perfetto trace of a .NET MAUI / .NET Android app.

Usage:
  analyze_trace.py TRACE.pftrace --package com.example.app [--top 6] [--input-ms 8] [--sections List.]
  analyze_trace.py A.pftrace B.pftrace ... --package com.example.app --compare

Reports:
  * doFrame stats (count, >8/>16 ms, worst) for the app's main thread
  * input handlers (tap/key UP) durations -- open/close cost of dialogs, pages
  * list work on the main thread: RecyclerView's "RV CreateView" / "RV OnBindView" /
    "RV Prefetch" / "RV OnLayout" slices (count, total, worst) plus any slice
    whose name starts with a --sections prefix (your Android.OS.Trace sections).
    After warm-up, "RV CreateView" should be close to zero.
  * every "Explicit ... GC" (the .NET<->Java GC-bridge Java GC) with what the
    main thread was doing meanwhile and the longest overlapping frame
  * drill-down of the longest frames: child slices, main-thread states,
    kernel blocked_function, other app threads on CPU, overlapping GC slices

Needs: pip install perfetto pandas numpy (see setup_perfetto_py.sh). The
first run downloads trace_processor_shell.
"""
import argparse
import statistics as st
import sys

from perfetto.trace_processor import TraceProcessor


def open_trace(path, package):
    tp = TraceProcessor(trace=path)
    q = lambda s: tp.query(s).as_pandas_dataframe()
    procs = q(f"select upid, pid, name from process where name like '{package}%' order by upid desc")
    if procs.empty:
        sys.exit(f"{path}: no process matching '{package}' (was --app passed to perfetto?)")
    upid, pid = int(procs.upid[0]), int(procs.pid[0])
    mu = int(q(f"select utid from thread where upid={upid} and tid={pid}").utid[0])
    return q, upid, pid, mu


RV_SLICES = ("RV CreateView", "RV OnBindView", "RV Prefetch", "RV OnLayout", "RV FullInvalidate")


def section_stats(q, mu, prefixes):
    """Count/total/worst for main-thread slices (any depth) named with one of the prefixes."""
    if not prefixes:
        return []
    where = " or ".join("s.name like '" + p.replace("'", "''") + "%'" for p in prefixes)
    df = q(f"""select s.name as name, count(*) as n, sum(s.dur)/1e6 as total, max(s.dur)/1e6 as worst
              from slice s join thread_track tt on s.track_id=tt.id
              where tt.utid={mu} and ({where}) group by s.name order by total desc""")
    return [(r['name'], int(r.n), float(r.total), float(r.worst)) for _, r in df.iterrows()]


def summarize(path, package, sections=()):
    q, upid, pid, mu = open_trace(path, package)
    top = q(f"""select s.name as name, s.ts as ts, s.dur as dur, s.dur/1e6 as ms
               from slice s join thread_track tt on s.track_id=tt.id
               where tt.utid={mu} and s.depth=0 order by s.ts""")
    frames = top[top.name.str.startswith("Choreographer#doFrame")]
    taps = top[top.name.str.startswith("dispatchInputEvent MotionEvent UP")].ms.tolist()
    keys = top[top.name.str.startswith("dispatchInputEvent KeyEvent UP")].ms.tolist()
    gcs = q(f"""select t.name as tn, t.tid as tid, s.ts as ts, s.dur as dur
               from slice s join thread_track tt on s.track_id=tt.id join thread t using(utid)
               where t.upid={upid} and s.name like 'Explicit%GC%' order by s.ts""")
    secs = section_stats(q, mu, RV_SLICES + tuple(sections))
    return dict(q=q, upid=upid, pid=pid, mu=mu, top=top, frames=frames, taps=taps, keys=keys, gcs=gcs, secs=secs)


def fmt_list(xs):
    return "[" + ", ".join(f"{x:.0f}" for x in xs) + "]"


def report(path, package, top_n, input_ms, tap_pairs=False, sections=()):
    r = summarize(path, package, sections)
    if tap_pairs:  # tap-to-open / tap-to-dismiss workloads: split alternating taps
        r["taps"], r["keys"] = r["taps"][0::2], r["taps"][1::2]
    q, upid, pid, mu, frames = r["q"], r["upid"], r["pid"], r["mu"], r["frames"]
    ms = frames.ms
    print(f"# {path}")
    print(f"frames: n={len(ms)}  >8ms={int((ms > 8).sum())}  >16ms={int((ms > 16).sum())}  "
          f"worst={ms.max() if len(ms) else 0:.1f}  top5={fmt_list(sorted(ms, reverse=True)[:5])}")
    labels = ("open taps", "dismiss taps") if tap_pairs else ("tap UP handlers", "key UP handlers")
    for label, xs in zip(labels, (r["taps"], r["keys"])):
        if xs:
            print(f"{label}: n={len(xs)} median={st.median(xs):.1f} max={max(xs):.1f} {fmt_list(xs)}")
    slow_other = r["top"][(r["top"].ms > input_ms) & ~r["top"].name.str.startswith("Choreographer#doFrame")
                          & ~r["top"].name.str.startswith("dispatchInputEvent")]
    if len(slow_other):
        print(f"other main-thread slices > {input_ms} ms:")
        for _, s in slow_other.iterrows():
            print(f"   {s.ms:6.1f}  {s['name'][:90]}")

    if r["secs"]:
        print("main-thread list/section slices (count, total ms, worst ms):")
        for name, n, total, worst in r["secs"]:
            print(f"   {n:5}  {total:8.1f}  {worst:6.1f}  {name[:70]}")
    else:
        print("no RecyclerView/section slices (not a RecyclerView screen, or trace lacks --app)")

    print(f"\nGC-bridge Java GCs (\"Explicit ... GC\"): {len(r['gcs'])}")
    for _, g in r["gcs"].iterrows():
        states = q(f"""select state, sum(min(ts+dur,{g.ts + g.dur})-max(ts,{g.ts}))/1e6 ms from thread_state
                      where utid={mu} and ts<{g.ts + g.dur} and ts+dur>{g.ts} group by state order by ms desc""")
        f = frames[(frames.ts < g.ts + g.dur) & (frames.ts + frames.dur > g.ts)]
        on_main = "ON MAIN THREAD" if g.tid == pid else f"on {g.tn}({g.tid})"
        print(f"   {g.dur / 1e6:5.1f} ms {on_main} | main: "
              + ", ".join(f"{s.state}={s.ms:.1f}" for _, s in states.iterrows())
              + (f" | overlapping frame {f.ms.max():.1f} ms" if len(f) else ""))
    print("   (main state S for the whole GC => UI thread blocked on bridge processing)")

    for _, f in frames.sort_values("ms", ascending=False).head(top_n).iterrows():
        if f.ms <= 16:
            break
        end = f.ts + f.dur
        print(f"\n== frame {f.ms:.1f} ms @ {(f.ts - frames.ts.min()) / 1e9:.2f}s")
        ch = q(f"""select s.name as name, s.dur/1e6 ms, s.depth d from slice s join thread_track tt on s.track_id=tt.id
                  where tt.utid={mu} and s.ts>={f.ts} and s.ts<{end} and s.depth between 1 and 5
                  and s.dur>2000000 order by s.ts""")
        for _, c in ch.iterrows():
            print("   " + "  " * int(c.d) + f"{c['name'][:80]}  {c.ms:.1f}")
        states = q(f"""select state, sum(min(ts+dur,{end})-max(ts,{f.ts}))/1e6 ms from thread_state
                      where utid={mu} and ts<{end} and ts+dur>{f.ts} group by state order by ms desc""")
        print("   main states: " + ", ".join(f"{s.state}={s.ms:.1f}" for _, s in states.iterrows()))
        bl = q(f"""select blocked_function bf, sum(dur)/1e6 ms from thread_state where utid={mu}
                  and ts<{end} and ts+dur>{f.ts} and state!='Running' and blocked_function is not null
                  group by bf order by ms desc limit 3""")
        if len(bl):
            print("   blocked in: " + ", ".join(f"{b.bf}={b.ms:.1f}" for _, b in bl.iterrows()))
        ot = q(f"""select t.name name, sum(min(ss.ts+ss.dur,{end})-max(ss.ts,{f.ts}))/1e6 ms
                  from sched_slice ss join thread t using(utid) where t.upid={upid} and t.tid!={pid}
                  and ss.ts<{end} and ss.ts+ss.dur>{f.ts} group by utid order by ms desc limit 5""")
        print("   other app threads on CPU: " + ", ".join(f"{o['name']}={o.ms:.1f}" for _, o in ot.iterrows()))
        gs = q(f"""select t.name tn, s.name as name, s.dur/1e6 ms from slice s join thread_track tt on s.track_id=tt.id
                  join thread t using(utid) where t.upid={upid} and s.ts<{end} and s.ts+s.dur>{f.ts}
                  and (s.name like '%GC%' or s.name like '%uspend%') and s.dur>1000000""")
        for _, g in gs.iterrows():
            print(f"   overlapping: {g.tn}: {g['name'][:60]} {g.ms:.1f} ms")


def compare(paths, package, tap_pairs=False):
    a, b = ("open med", "close med") if tap_pairs else ("tapUP med", "keyUP med")
    print(f"{'trace':40} {'frames':>6} {'>16ms':>6} {'worst':>7} {a:>9} {b:>9} {'bridgeGC':>8} {'RVcreate':>8} {'RVbind':>6}")
    for p in paths:
        r = summarize(p, package)
        counts = {name: n for name, n, _, _ in r["secs"]}
        if tap_pairs:
            r["taps"], r["keys"] = r["taps"][0::2], r["taps"][1::2]
        ms = r["frames"].ms
        med = lambda xs: f"{st.median(xs):.1f}" if xs else "-"
        print(f"{p.split('/')[-1][:40]:40} {len(ms):6} {int((ms > 16).sum()):6} {ms.max():7.1f} "
              f"{med(r['taps']):>9} {med(r['keys']):>9} {len(r['gcs']):8} "
              f"{counts.get('RV CreateView', 0):8} {counts.get('RV OnBindView', 0):6}")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("traces", nargs="+")
    ap.add_argument("--package", required=True)
    ap.add_argument("--compare", action="store_true", help="one summary row per trace")
    ap.add_argument("--top", type=int, default=6, help="long frames to drill into")
    ap.add_argument("--tap-pairs", action="store_true",
                    help="workload alternates open-tap / dismiss-tap: report them separately")
    ap.add_argument("--input-ms", type=float, default=8, help="threshold for other slow main-thread slices")
    ap.add_argument("--sections", nargs="*", default=[],
                    help="name prefixes of your own trace sections to summarize (e.g. List.)")
    a = ap.parse_args()
    if a.compare:
        compare(a.traces, a.package, a.tap_pairs)
    else:
        for t in a.traces:
            report(t, a.package, a.top, a.input_ms, a.tap_pairs, a.sections)
