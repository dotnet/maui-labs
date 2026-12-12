#!/usr/bin/env bash
# Cheap first look (no trace): reset frame stats + logcat, run a workload, then print
# jank percentiles, "Skipped N frames" warnings and GC-bridge Java GC counts.
#
# usage: triage.sh -p <package> [-s <serial>] -- <workload command...>
set -euo pipefail

SERIAL="${ANDROID_SERIAL:-}"; PKG=""
while getopts "p:s:" opt; do
  case $opt in p) PKG=$OPTARG ;; s) SERIAL=$OPTARG ;; *) exit 2 ;; esac
done
shift $((OPTIND - 1)); [[ "${1:-}" == "--" ]] && shift
[[ -z "$PKG" || $# -eq 0 ]] && { sed -n 2,6p "$0"; exit 2; }

ADB=(adb); [[ -n "$SERIAL" ]] && ADB=(adb -s "$SERIAL")
export ANDROID_SERIAL="$SERIAL"
PID=$("${ADB[@]}" shell pidof "$PKG") || { echo "$PKG is not running" >&2; exit 1; }

"${ADB[@]}" shell dumpsys gfxinfo "$PKG" reset >/dev/null
"${ADB[@]}" logcat -c
"$@"
LOG=$(mktemp)
"${ADB[@]}" logcat -d --pid="$PID" > "$LOG"

echo "== frame stats"
"${ADB[@]}" shell dumpsys gfxinfo "$PKG" | grep -E "Total frames|Janky frames:|percentile|Slow UI thread|deadline missed:|gpu percentile" || true
echo "== choreographer"
grep -o "Skipped [0-9]* frames" "$LOG" || echo "(no skipped-frame warnings)"
echo "== ART GCs in app process"
echo "Explicit (GC-bridge) GCs: $(grep -c 'Explicit concurrent' "$LOG" || true)"
echo "Background GCs:           $(grep -c 'Background .* GC' "$LOG" || true)"
grep -E "Explicit concurrent" "$LOG" | sed -E 's/.*(Explicit[^,]*).*(paused [^ ]+ total [0-9.]+ms).*/  \1 \2/' | head -10
rm -f "$LOG"
cat <<'EOF'

Reading it: "Slow UI thread" dominating with low GPU percentiles => main-thread work,
not rendering. Many "Explicit concurrent mark compact GC" lines => .NET GCs are
running the Java GC bridge; on CoreCLR each one can block the UI thread (trace it).
EOF
