#!/usr/bin/env bash
# packaging/api-check.sh — public API compatibility check of the packaged Gpx assemblies (lane N2).
#   packaging/api-check.sh [--feed DIR | --build] [--update] [--report DIR] [--baselines DIR]
#
# Compares the public + protected surface of every packaged assembly with its reviewed baseline in api/<Assembly>.txt and fails on
# ANY difference, listing breaking/changed lines (removed or changed types/members, new abstract members) apart from additions.
# The listing is generated from compiled metadata by packaging/api-tool (System.Reflection.Metadata; no package references, the
# inspected code is never loaded or run): fully qualified names, sorted, invariant formatting, so the same assembly always gives
# byte-identical text. Policy (what is breaking, when baselines change, the road to PackageValidationBaselineVersion): docs/VERSIONING.md.
#
# Sources (Release builds only; Debug assemblies differ: #if DEBUG members):
#   --feed DIR  (default artifacts/packages) lib/net11.0/<Id>.dll of every Gpx*.nupkg in the feed: exactly what pack.sh shipped.
#   --build     Release build of src/<Name>/<Name>.csproj listed under /Public API/ in scripts/gx/managed.slnx, into artifacts/apicheck/ (no pack needed).
# --baselines   baseline folder (default api/; another folder is for testing the check itself)
# --update      write the current surface to api/*.txt instead of failing. The api/*.txt diff IS the review: accept it only after
#               reading it (git diff -- api/).
# Report: results/<GPX_AGENT|N2>/api-check-<stamp>/ (report.txt, summary.json, <Assembly>.current.txt). Exit 0 = every assembly
# matches its baseline (or --update); 1 = a difference, a missing baseline or a baseline without an assembly; 2 = usage/build error.
# Runs under the shared heavy-work lock (scripts/locked.sh): it builds the tool and, with --build, the libraries.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
if [ "${GPX_IN_LOCK:-}" != "1" ]; then GPX_AGENT="${GPX_AGENT:-N2}" exec "$ROOT/scripts/locked.sh" "$0" "$@"; fi
source "$ROOT/scripts/env.sh"

FEED="$ROOT/artifacts/packages"; MODE=feed; UPDATE=0; REPORT=""; BASE="$ROOT/api"
while [ $# -gt 0 ]; do
  case "$1" in
    --feed) FEED="$2"; MODE=feed; shift ;;
    --build) MODE=build ;;
    --update) UPDATE=1 ;;
    --report) REPORT="$2"; shift ;;
    --baselines) BASE="$2"; shift ;;
    *) echo "api-check: unknown option $1" >&2; exit 2 ;;
  esac; shift
done
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
LANE="${GPX_AGENT:-N2}"
REPORT="${REPORT:-$ROOT/results/$LANE/api-check-$STAMP}"
mkdir -p "$REPORT" "$BASE"
WORK="${GPX_ARTIFACTS_PATH:-$ROOT/artifacts}/apicheck"
LOG="$REPORT/api-check.log"; : > "$LOG"
note() { echo "[api-check] $*" | tee -a "$LOG" >&2; }

# 1. The tool (small console app; Release; warnings are errors in its csproj).
"$DOTNET_ROOT/dotnet" build "$HERE/api-tool/GpxApiTool.csproj" -c Release -nologo -v:q -nodeReuse:false -m:"$GPX_MAXCPU" \
  "-p:ArtifactsPath=$WORK/tool-msbuild/" >> "$LOG" 2>&1 || { note "tool build FAILED (see $LOG)"; exit 2; }
TOOL="$WORK/tool-msbuild/bin/GpxApiTool/release/GpxApiTool.dll"
[ -f "$TOOL" ] || { note "tool not found at $TOOL"; exit 2; }

# 2. Assemblies.
DLLS=()
rm -rf "$WORK/dlls"; mkdir -p "$WORK/dlls"
if [ "$MODE" = feed ]; then
  shopt -s nullglob
  pkgs=("$FEED"/Gpx*.nupkg)
  [ ${#pkgs[@]} -gt 0 ] || { note "no Gpx*.nupkg in $FEED (run packaging/pack.sh or use --build)"; exit 2; }
  for p in "${pkgs[@]}"; do
    id="$(unzip -Z1 "$p" | sed -n 's|^lib/net11.0/\(.*\)\.dll$|\1|p' | head -n1)"
    [ -n "$id" ] || { note "$p has no lib/net11.0/*.dll"; exit 2; }
    mkdir -p "$WORK/dlls/$id"; unzip -q -o -j "$p" "lib/net11.0/$id.dll" -d "$WORK/dlls/$id"
    DLLS+=("$WORK/dlls/$id/$id.dll")
  done
  note "source: feed $FEED (${#DLLS[@]} packages)"
else
  projects="$(cd "$ROOT" && "$DOTNET_ROOT/dotnet" run --file scripts/gx.cs -- api-projects 2>> "$LOG")" \
    || { note "public project inventory FAILED (see $LOG)"; exit 2; }
  [ -n "$projects" ] || { note "public project inventory is empty"; exit 2; }
  projs=()
  while IFS= read -r project; do projs+=("$project"); done <<< "$projects"
  mkdir -p "$WORK"
  SLNX="$WORK/Gpx.ApiCheck.slnx"
  { echo "<Solution>"; for p in "${projs[@]}"; do echo "  <Project Path=\"$p\" />"; done; echo "</Solution>"; } > "$SLNX"
  note "source: Release build of ${#projs[@]} projects -> $WORK/msbuild"
  "$DOTNET_ROOT/dotnet" build "$SLNX" -c Release -nologo -v:q -nodeReuse:false -m:"$GPX_MAXCPU" "-p:ArtifactsPath=$WORK/msbuild/" >> "$LOG" 2>&1 \
    || { note "Release build FAILED (see $LOG)"; exit 2; }
  for p in "${projs[@]}"; do n="$(basename "$p" .csproj)"; DLLS+=("$WORK/msbuild/bin/$n/release/$n.dll"); done
fi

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
set +e; "$DOTNET_ROOT/dotnet" "$TOOL" "${args[@]}" "${DLLS[@]}" | tee -a "$LOG"; rc=${PIPESTATUS[0]}; set -e
if [ "$orphans" != 0 ]; then grep 'BREAKING: baseline' "$LOG" >> "$REPORT/report.txt" || true; [ "$UPDATE" = 0 ] && rc=1; fi
echo "{\"stamp\":\"$STAMP\",\"mode\":\"$MODE\",\"update\":$([ $UPDATE = 1 ] && echo true || echo false),\"assemblies\":${#DLLS[@]},\"orphan_baselines\":$orphans,\"exit\":$rc}" > "$REPORT/run.json"
if [ "$rc" = 0 ]; then note "OK -> $REPORT"; else note "FAILED (exit $rc) -> $REPORT/report.txt"; fi
exit "$rc"
