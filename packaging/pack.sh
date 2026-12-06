#!/usr/bin/env bash
# packaging/pack.sh — build the local GPUI.NET NuGet packages (lane N; round 2: lane N2).
#   packaging/pack.sh [--out DIR] [--version 0.1.0-local] [--no-fetch] [--without-testing] [--no-api-check]
# Output: DIR (default artifacts/packages) = a local folder feed with one .nupkg per src/ library + SHA256SUMS.
# Log + record: results/<GPX_AGENT, default N2>/pack-<stamp>/ (pack.log, warnings.txt, record.json, api-check/).
# Runs under the shared heavy-work lock (scripts/locked.sh). Nothing is published; versions are always *-local prereleases.
#
# Steps
#  1. Native shim for packing: native/Makefile into artifacts/packbuild/native (fresh), with -ffile-prefix-map so no checkout path is
#     compiled in, the shader passed by relative path, ZERO_AR_DATE=1 (no timestamps in the archive / debug map, so the same
#     sources give byte-identical libraries), and the dylib's debug map stripped (strip -S).
#  2. wgpu-native release assets for osx-arm64, win-x64 and linux-x64 via native/wgpu/fetch.sh (SHA-256 pinned; skipped with --no-fetch).
#  3. dotnet pack of every src/ library from a fresh MSBuild artifacts dir with -p:GpxPack=true (packaging/nuget/Gpx.Packaging.props).
#  4. Normalise each .nupkg: NuGet stamps zip entries with file mtimes / the current time, so the same content gives different
#     bytes. Entries are re-zipped in sorted order with a fixed timestamp (2000-01-01 00:00 UTC, no extra fields); content unchanged.
#  5. API compatibility: packaging/api-check.sh --feed DIR compares every packed assembly with its reviewed baseline in api/*.txt
#     and fails the pack on any unreviewed difference (docs/VERSIONING.md). SDK package validation (EnablePackageValidation, no
#     baseline version) already ran inside step 3; its warnings fail the pack like any other warning.
# Gpx.Testing (dev/test-only, lane T) is packed by default since lane T marked it ready (coord/issues/T-N-package.md);
# --without-testing leaves it out (--with-testing is still accepted and changes nothing).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
if [ "${GPX_IN_LOCK:-}" != "1" ]; then GPX_AGENT="${GPX_AGENT:-N2}" exec "$ROOT/scripts/locked.sh" "$0" "$@"; fi
source "$ROOT/scripts/env.sh"

OUT="$ROOT/artifacts/packages"; VERSION=""; FETCH=1; TESTING=1; APICHECK=1
while [ $# -gt 0 ]; do
  case "$1" in
    --out) OUT="$2"; shift ;;
    --version) VERSION="$2"; shift ;;
    --no-fetch) FETCH=0 ;;
    --with-testing) TESTING=1 ;;   # default since round 2 (kept for old command lines)
    --without-testing) TESTING=0 ;;
    --no-api-check) APICHECK=0 ;;  # recorded in record.json; a pack without the API check is not a release candidate
    *) echo "pack.sh: unknown option $1" >&2; exit 2 ;;
  esac; shift
done
case "$VERSION" in ""|*-local*) ;; *) echo "pack.sh: version must be a -local prerelease (got $VERSION)" >&2; exit 2 ;; esac

free_kb=$(df -Pk "$ROOT" | awk 'NR==2 {print $4}')
if [ "$free_kb" -lt $((30 * 1024 * 1024)) ]; then echo "pack.sh: refusing, only $((free_kb / 1024 / 1024)) GiB free (need >= 30 GiB)" >&2; exit 3; fi

STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
LANE="${GPX_AGENT:-N2}"
RES="$ROOT/results/$LANE/pack-$STAMP"; mkdir -p "$RES"
LOG="$RES/pack.log"; : > "$LOG"
CLEANUP="$ROOT/results/$LANE/cleanup.log"
PB="$ROOT/artifacts/packbuild"
note() { echo "[pack] $*" | tee -a "$LOG" >&2; }
t0=$(date +%s)

# Remove only output this script created before (logged).
for d in "$PB/native" "$PB/msbuild"; do
  if [ -e "$d" ]; then echo "$(date -u +%FT%TZ) pack.sh rm -rf $d (regenerated pack build output)" >> "$CLEANUP"; rm -rf "$d"; fi
done
mkdir -p "$OUT" "$PB"
old=$(find "$OUT" -maxdepth 1 -name 'Gpx*.nupkg' | wc -l | tr -d ' ')
if [ "$old" != 0 ]; then
  echo "$(date -u +%FT%TZ) pack.sh removed $old old Gpx*.nupkg + SHA256SUMS from $OUT (regenerated)" >> "$CLEANUP"
  find "$OUT" -maxdepth 1 -name 'Gpx*.nupkg' -delete; rm -f "$OUT/SHA256SUMS"
fi

# 1. Native shim (osx-arm64) for the Gpx.Platform.Mac package.
note "native shim -> $PB/native"
( unset SDKROOT CC CXX LD LDFLAGS CFLAGS CPPFLAGS NIX_CFLAGS_COMPILE NIX_LDFLAGS || true
  export PATH="/usr/bin:/bin:/usr/sbin:/sbin" ZERO_AR_DATE=1
  /usr/bin/make -s -C "$ROOT/native" -j4 OUT="$PB/native" SHADERS=shaders/gpx.metal \
    CC="xcrun clang -ffile-prefix-map=$ROOT/=/_/gpx/" ) >> "$LOG" 2>&1 || { note "native build FAILED (see $LOG)"; exit 1; }
/usr/bin/strip -S "$PB/native/libgpx_native.dylib"
for f in libgpx_native.a libgpx_native.dylib; do [ -s "$PB/native/$f" ] || { note "missing $PB/native/$f"; exit 1; }; done
grep -i 'warning' "$LOG" | sort -u > "$RES/native-warnings.txt" || true
[ -s "$RES/native-warnings.txt" ] && note "native build tool warnings (product code, listed not failed): $(tr '\n' '|' < "$RES/native-warnings.txt")"

# 2. wgpu-native release assets.
WGPU_TAG=v29.0.1.1
WGPU="$ROOT/.tools/wgpu-native/$WGPU_TAG"
if [ "$FETCH" = 1 ]; then "$ROOT/native/wgpu/fetch.sh" osx-arm64 win-x64 linux-x64 >> "$LOG" 2>&1 || { note "wgpu fetch FAILED (see $LOG)"; exit 1; }; fi
for f in osx-arm64/lib/libwgpu_native.dylib osx-arm64/lib/libwgpu_native.a win-x64/lib/wgpu_native.dll linux-x64/lib/libwgpu_native.so; do
  [ -s "$WGPU/$f" ] || { note "missing wgpu-native asset $WGPU/$f (run without --no-fetch)"; exit 1; }
done

# 3. dotnet pack.
PROJECTS=(Gpx Gpx.Components Gpx.Kit Gpx.Platform.Headless Gpx.Platform.Mac Gpx.Renderer.Wgpu Gpx.Platform.Windows Gpx.Platform.Linux Gpx.DevTools)
if [ "$TESTING" = 1 ]; then [ -f "$ROOT/src/Gpx.Testing/Gpx.Testing.csproj" ] || { note "--with-testing: src/Gpx.Testing missing"; exit 1; }; PROJECTS+=(Gpx.Testing); fi
SLNX="$PB/Gpx.Packages.slnx"
{ echo "<Solution>"; for p in "${PROJECTS[@]}"; do echo "  <Project Path=\"../../src/$p/$p.csproj\" />"; done; echo "</Solution>"; } > "$SLNX"
props=(-c Release -p:GpxPack=true "-p:ArtifactsPath=$PB/msbuild/" "-p:GpxPackNativeDir=$PB/native/" "-p:GpxPackWgpuDir=$WGPU/" -o "$OUT" -m:"$GPX_MAXCPU" -nodeReuse:false)
[ -n "$VERSION" ] && props+=("-p:GpxPackageVersion=$VERSION")
note "dotnet pack ${PROJECTS[*]} -> $OUT"
set +e; "$DOTNET_ROOT/dotnet" pack "$SLNX" "${props[@]}" >> "$LOG" 2>&1; rc=$?; set -e
grep -E ': (warning|error) [A-Z]+[0-9]+' "$LOG" | sed -E 's/ \[[^]]*\]$//' | sort -u > "$RES/warnings.txt" || true
nwarn=$(grep -c ': warning ' "$RES/warnings.txt" || true)
nerr=$(grep -c ': error ' "$RES/warnings.txt" || true)

# 4. Normalise zip containers (deterministic bytes).
NORM="$PB/normalize"
for f in "$OUT"/Gpx*.nupkg; do
  rm -rf "$NORM"; mkdir -p "$NORM/x"
  (cd "$NORM/x" && unzip -q "$f")
  find "$NORM/x" -exec env TZ=UTC touch -h -t 200001010000 {} +
  (cd "$NORM/x" && find . -type f | sed 's|^\./||' | LC_ALL=C sort | TZ=UTC /usr/bin/zip -q -X -D -nw -9 -@ "$NORM/out.nupkg")
  mv "$NORM/out.nupkg" "$f"
done
rm -rf "$NORM"
(cd "$OUT" && shasum -a 256 Gpx*.nupkg > SHA256SUMS) || true
count=$(find "$OUT" -maxdepth 1 -name 'Gpx*.nupkg' | wc -l | tr -d ' ')

# 5. API compatibility against the reviewed baselines (api/*.txt).
api="skipped"
if [ "$APICHECK" = 1 ] && [ "$rc" = 0 ]; then
  note "api-check --feed $OUT"
  if "$HERE/api-check.sh" --feed "$OUT" --report "$RES/api-check" >> "$LOG" 2>&1; then api="ok"; else api="failed"; fi
  note "api-check: $api ($RES/api-check/report.txt)"
fi
secs=$(( $(date +%s) - t0 ))
{
  echo "{"
  echo " \"stamp\": \"$STAMP\", \"exit\": $rc, \"packages\": $count, \"expected\": ${#PROJECTS[@]}, \"warnings\": $nwarn, \"errors\": $nerr, \"seconds\": $secs, \"api_check\": \"$api\","
  echo " \"feed\": \"$OUT\", \"wgpu_tag\": \"$WGPU_TAG\","
  echo " \"sha256\": {"
  sed -E 's/^([0-9a-f]+)  (.*)$/  "\2": "\1",/' "$OUT/SHA256SUMS" | sed '$ s/,$//'
  echo " }"
  echo "}"
} > "$RES/record.json"
cp "$OUT/SHA256SUMS" "$RES/SHA256SUMS" 2>/dev/null || true
if [ "$rc" = 0 ] && [ "$count" = "${#PROJECTS[@]}" ] && [ "$nwarn" = 0 ] && [ "$api" != "failed" ]; then
  note "pack OK: $count packages, 0 warnings, $secs s -> $OUT (record: $RES/record.json)"
else
  note "pack FAILED: exit $rc, $count/${#PROJECTS[@]} packages, $nwarn warnings, $nerr errors, api-check $api (see $RES)"; exit 1
fi
