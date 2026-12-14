#!/usr/bin/env bash
# packaging/api-check.sh — public API compatibility check of the packaged Gpx assemblies (policy: docs/VERSIONING.md).
#   packaging/api-check.sh [--feed DIR | --build] [--update] [--report DIR] [--baselines DIR] [--upgrade-from VERSION patch|minor]
# Fails on ANY difference between an assembly's public + protected surface and api/<Assembly>.txt, listing breaking or changed lines
# apart from additions. packaging/api-tool reads compiled metadata without loading it and prints sorted, fully qualified, invariant text.
# Release builds only (Debug has #if DEBUG members). --feed DIR (default artifacts/packages) checks lib/net10.0/<Id>.dll of every
# Gpx*.nupkg; --build (default with --update) checks a Release build of the managed solution; --baselines swaps api/ for tests of the
# check itself; --update rewrites api/*.txt, and that diff is the review: accept it only after reading it (git diff -- api/).
# Report: results/<GPX_AGENT|N2>/api-check-<stamp>/ (report.txt, summary.json, <Assembly>.current.txt). Exit 0 match (or --update),
# 1 a difference, a missing baseline or a baseline without an assembly, 2 usage or build error. On macOS it runs under scripts/locked.sh.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
if [ "$(uname -s)" = Darwin ]; then
  if [ "${GPX_IN_LOCK:-}" != "1" ]; then GPX_AGENT="${GPX_AGENT:-N2}" exec "$ROOT/scripts/locked.sh" "$0" "$@"; fi
  source "$ROOT/scripts/env.sh"
fi
DOTNET="${DOTNET:-dotnet}"

FEED="$ROOT/artifacts/packages"; MODE=""; UPDATE=0; REPORT=""; BASE="$ROOT/api"
PRIOR=""; UPGRADE=""
while [ $# -gt 0 ]; do
  case "$1" in
    --feed) FEED="$2"; MODE=feed; shift ;;
    --build) MODE=build ;;
    --update) UPDATE=1 ;;
    --report) REPORT="$2"; shift ;;
    --baselines) BASE="$2"; shift ;;
    --upgrade-from) PRIOR="$2"; UPGRADE="$3"; shift 2 ;;
    *) echo "api-check: unknown option $1" >&2; exit 2 ;;
  esac; shift
done
if [ -z "$MODE" ]; then MODE=feed; [ "$UPDATE" = 0 ] || MODE=build; fi
if [ -n "$PRIOR" ] && { [ "$MODE" != feed ] || [ "$UPDATE" != 0 ]; }; then
  echo "api-check: --upgrade-from requires --feed without --update" >&2
  exit 2
fi
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
LANE="${GPX_AGENT:-N2}"
REPORT="${REPORT:-$ROOT/results/$LANE/api-check-$STAMP}"
mkdir -p "$REPORT" "$BASE"
WORK="${GPX_ARTIFACTS_PATH:-$ROOT/artifacts}/apicheck"
LOG="$REPORT/api-check.log"; : > "$LOG"
note() { echo "[api-check] $*" | tee -a "$LOG" >&2; }

if [ "$MODE" = build ]; then
  BASE="$(cd "$BASE" && pwd)"
  REPORT="$(cd "$REPORT" && pwd)"
  LOG="$REPORT/api-check.log"
  args=(api-check --baselines "$BASE" --report "$REPORT")
  [ "$UPDATE" = 0 ] || args+=(--update)
  (cd "$ROOT" && "$DOTNET" run --file scripts/gx.cs -- "${args[@]}") 2>&1 | tee -a "$LOG"
  exit
fi

# 1. The tool (small console app; Release; warnings are errors in its csproj).
"$DOTNET" build "$HERE/api-tool/GpxApiTool.csproj" -c Release -nologo -v:q -nodeReuse:false -m:"${GPX_MAXCPU:-4}" \
  "-p:ArtifactsPath=$WORK/tool-msbuild/" >> "$LOG" 2>&1 || { note "tool build FAILED (see $LOG)"; exit 2; }
TOOL="$WORK/tool-msbuild/bin/GpxApiTool/release/GpxApiTool.dll"
[ -f "$TOOL" ] || { note "tool not found at $TOOL"; exit 2; }

# 2. Assemblies.
DLLS=()
rm -rf "$WORK/dlls"; mkdir -p "$WORK/dlls"
shopt -s nullglob
pkgs=("$FEED"/Gpx*.nupkg)
[ ${#pkgs[@]} -gt 0 ] || { note "no Gpx*.nupkg in $FEED (run packaging/pack.sh or use --build)"; exit 2; }
for p in "${pkgs[@]}"; do
  # A dotnet new template package (Gpx.Templates) has no assembly and no API.
  if unzip -p "$p" '*.nuspec' | grep -q '<packageType name="Template"'; then note "$(basename "$p"): template package, no API"; continue; fi
  id="$(unzip -Z1 "$p" | sed -n 's|^lib/net10\.0/\(.*\)\.dll$|\1|p' | head -n1)"
  [ -n "$id" ] || { note "$p has no lib/net10.0/*.dll"; exit 2; }
  mkdir -p "$WORK/dlls/$id"; unzip -q -o -j "$p" "lib/net10.0/$id.dll" -d "$WORK/dlls/$id"
  DLLS+=("$WORK/dlls/$id/$id.dll")
done
note "source: feed $FEED (${#DLLS[@]} packages)"

# 3. Every baseline needs an assembly (a package that disappeared is the biggest break of all).
orphans=0
for b in "$BASE"/*.txt; do
  [ -e "$b" ] || continue
  n="$(basename "$b" .txt)"; found=0
  for d in "${DLLS[@]}"; do [ "$(basename "$d" .dll)" = "$n" ] && found=1; done
  if [ "$found" = 0 ]; then note "BREAKING: baseline api/$n.txt has no assembly in this source (package removed or not packed)"; orphans=$((orphans+1)); fi
done

# 4. Compare (or update).
args=(check --baselines "$BASE" --report "$REPORT")
[ "$UPDATE" = 1 ] && args+=(--update)
set +e; "$DOTNET" "$TOOL" "${args[@]}" "${DLLS[@]}" | tee -a "$LOG"; rc=${PIPESTATUS[0]}; set -e
if [ "$orphans" != 0 ]; then grep 'BREAKING: baseline' "$LOG" >> "$REPORT/report.txt" || true; [ "$UPDATE" = 0 ] && rc=1; fi
if [ "$rc" = 0 ] && [ -n "$PRIOR" ]; then
  note "Checking $UPGRADE upgrade from restored $PRIOR libraries"
  "$DOTNET" "$TOOL" upgrade "$UPGRADE" "${NUGET_PACKAGES:?missing NuGet package cache}" "$PRIOR" "${DLLS[@]}" 2>&1 |
    tee -a "$LOG" "$REPORT/report.txt" || rc=$?
fi
echo "{\"stamp\":\"$STAMP\",\"mode\":\"$MODE\",\"update\":$([ $UPDATE = 1 ] && echo true || echo false),\"assemblies\":${#DLLS[@]},\"orphan_baselines\":$orphans,\"exit\":$rc}" > "$REPORT/run.json"
if [ "$rc" = 0 ]; then note "OK -> $REPORT"; else note "FAILED (exit $rc) -> $REPORT/report.txt"; fi
exit "$rc"
