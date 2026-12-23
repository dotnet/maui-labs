#!/usr/bin/env bash
# Capture a Perfetto system trace of an Android app while a scripted workload runs,
# then pull it locally.
#
# usage: trace.sh -p <package> -o <out.pftrace> [-s <serial>] [-t <seconds>] -- <workload command...>
#
#   The workload command runs while perfetto records (it gets ANDROID_SERIAL in its
#   environment). Keep it deterministic (adb input taps with sleeps) so traces are
#   comparable across builds. -t must be longer than the workload (default 25s).
#
# example:
#   trace.sh -p com.example.app -o /tmp/base.pftrace -t 25 -- \
#     ./fling.sh 540 1900 540 600 12
set -euo pipefail

SERIAL="${ANDROID_SERIAL:-}"
SECS=25
PKG=""; OUT=""
while getopts "p:o:s:t:" opt; do
  case $opt in
    p) PKG=$OPTARG ;; o) OUT=$OPTARG ;; s) SERIAL=$OPTARG ;; t) SECS=$OPTARG ;;
    *) exit 2 ;;
  esac
done
shift $((OPTIND - 1))
[[ "${1:-}" == "--" ]] && shift
[[ -z "$PKG" || -z "$OUT" || $# -eq 0 ]] && { sed -n 2,14p "$0"; exit 2; }

ADB=(adb); [[ -n "$SERIAL" ]] && ADB=(adb -s "$SERIAL")
export ANDROID_SERIAL="$SERIAL"
REMOTE=/data/misc/perfetto-traces/jank-$$.pftrace

"${ADB[@]}" shell pidof "$PKG" >/dev/null || { echo "$PKG is not running — launch it and warm it up first" >&2; exit 1; }

# atrace categories: sched/freq for CPU, view/gfx/input for frames and input handling,
# dalvik for ART GCs (incl. the GC-bridge "Explicit" GCs), am/wm for window/activity
# work, binder for cross-process waits. --app enables the app's own trace sections
# (Android.OS.Trace.BeginSection, RecyclerView's "RV CreateView"/"RV OnBindView").
"${ADB[@]}" shell "perfetto -o $REMOTE -t ${SECS}s -b 64mb --app $PKG sched freq view gfx input dalvik am wm binder_driver" >/dev/null 2>&1 &
PERFETTO=$!
sleep 1.5            # let tracing start before the workload
"$@"
wait $PERFETTO || true
"${ADB[@]}" pull "$REMOTE" "$OUT" >/dev/null
"${ADB[@]}" shell rm -f "$REMOTE"
echo "trace: $OUT ($(du -h "$OUT" | cut -f1))"
