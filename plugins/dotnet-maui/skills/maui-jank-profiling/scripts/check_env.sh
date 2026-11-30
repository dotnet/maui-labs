#!/usr/bin/env bash
# Show the runtime environment variables a .NET Android build embeds in the app
# (libxamarin-app.so), and where they come from. Run this BEFORE measuring any build:
# stale profiling settings (DOTNET_ReadyToRun=0, TieredPGO instrumentation, ...) can
# hide in a library's .aar and silently cripple every later Release build.
#
# usage: check_env.sh <app project dir> [Configuration] [TFM]
#   e.g. check_env.sh src/MyApp Release net11.0-android
#        check_env.sh --apk path/to/app-Signed.apk      (names only; values are pooled)
set -euo pipefail

SUSPICIOUS='^(MAUI_PROFILING_HELPER|DOTNET_(ReadyToRun|TieredPGO|TC_|Jit|EnableEventPipe|EventPipe|DiagnosticPorts|TieredCompilation|GCgen0)|MONO_ENV_OPTIONS)'

if [[ "${1:-}" == "--apk" ]]; then
  APK=${2:?apk path}
  TMP=$(mktemp -d); trap 'rm -rf "$TMP"' EXIT
  unzip -q -o "$APK" 'lib/arm64-v8a/libxamarin-app.so' -d "$TMP"
  echo "== variable names embedded in $APK (arm64-v8a)"
  strings -a "$TMP/lib/arm64-v8a/libxamarin-app.so" | grep -E '^(MONO_|DOTNET_|MAUI_|XA_)[A-Za-z_]+$' | sort -u |
    while read -r n; do if [[ "$n" =~ $SUSPICIOUS ]]; then echo "  !! $n"; else echo "     $n"; fi; done
  exit 0
fi

PROJ=${1:?usage: check_env.sh <app project dir> [Configuration] [TFM]}
CFG=${2:-Release}; TFM=${3:-}
if [[ -z "$TFM" ]]; then   # default: the last *-android TFM built for this configuration
  for d in "$PROJ/obj/$CFG"/*-android*; do [[ -d "$d" ]] && TFM=$(basename "$d"); done
fi
OBJ="$PROJ/obj/$CFG/$TFM"
[[ -d "$OBJ" ]] || { echo "no $OBJ — build first" >&2; exit 1; }

LL=$(find "$OBJ" -name 'environment.arm64-v8a.ll' | head -1)
[[ -n "$LL" ]] || { echo "no environment.arm64-v8a.ll under $OBJ: build the Android app in $CFG first" >&2; exit 1; }
echo "== embedded environment ($LL)"
# The .ll holds one string blob: NAME\00VALUE\00NAME\00VALUE...
grep '@app_environment_variable_contents' "$LL" 2>/dev/null |
  sed -E 's/.*c"(.*)", align.*/\1/' | sed 's/\\00/\n/g' | paste - - | while IFS=$'\t' read -r n v; do
    [[ -z "$n" ]] && continue
    if [[ "$n" =~ $SUSPICIOUS ]]; then echo "  !! $n=$v"; else echo "     $n=$v"; fi
  done

echo "== environment files feeding it"
for f in "$OBJ/__environment__.txt" $(find "$OBJ" -path '*/jl/.net/env/*.env' 2>/dev/null); do
  [[ -f "$f" ]] || continue
  src=""
  if [[ "$f" == *"/lp/"* ]]; then
    idx=$(echo "$f" | sed -E 's#.*/lp/([0-9]+)/.*#\1#')
    src=" <- library: $(sed -n "$((idx + 1))p" "$(echo "$f" | sed -E 's#(.*/lp)/.*#\1#')/map.cache" 2>/dev/null)"
  fi
  echo "  $f$src"; sed 's/^/      /' "$f"
done
echo
echo "Anything marked !! in a normal Release build is a bug: delete the offending project's"
echo "obj/ and bin/ output (often a class library built during a profiling session) and rebuild."
