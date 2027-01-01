#!/usr/bin/env bash
# Deterministic Android scroll workload: N swipes from (x1,y1) to (x2,y2), then the
# same number back, so the list ends roughly where it started.
#
# usage: fling.sh <x1> <y1> <x2> <y2> [count] [swipe_ms] [pause_s]
#   count     swipes in each direction (default 10)
#   swipe_ms  swipe duration; ~80-150 = fling, 400+ = slow drag (default 120)
#   pause_s   pause after each swipe so the fling settles (default 0.8)
#
# Get coordinates from a screenshot (`adb exec-out screencap -p > s.png`); screenshot
# pixels equal `adb shell input` pixels. Uses ANDROID_SERIAL when set.
#
# example (scroll down 12 times and back on a 1080x2400 screen):
#   fling.sh 540 1900 540 600 12
set -euo pipefail
[[ $# -lt 4 ]] && { sed -n 2,14p "$0"; exit 2; }
X1=$1; Y1=$2; X2=$3; Y2=$4; N=${5:-10}; MS=${6:-120}; P=${7:-0.8}
ADB=(adb); [[ -n "${ANDROID_SERIAL:-}" ]] && ADB=(adb -s "$ANDROID_SERIAL")
for _ in $(seq 1 "$N"); do "${ADB[@]}" shell input swipe "$X1" "$Y1" "$X2" "$Y2" "$MS"; sleep "$P"; done
for _ in $(seq 1 "$N"); do "${ADB[@]}" shell input swipe "$X2" "$Y2" "$X1" "$Y1" "$MS"; sleep "$P"; done
