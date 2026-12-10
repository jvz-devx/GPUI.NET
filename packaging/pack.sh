#!/usr/bin/env bash
# packaging/pack.sh — build the GPUI.NET NuGet packages (lane N; round 2: lane N2; round 5: release versions).
#   packaging/pack.sh [--out DIR] [--version VERSION [--release]] [--no-fetch] [--without-testing] [--no-api-check] [--min-free-gib N]
#   packaging/pack.sh --help
# Output: DIR (default artifacts/packages) = a local folder feed with one .nupkg per src/ library + SHA256SUMS.
# Log + record: results/<GPX_AGENT, default N2>/pack-<stamp>/ (pack.log, warnings.txt, record.json, api-check/).
# Runs under the shared heavy-work lock (scripts/locked.sh). macOS only (step 1 builds the Mac shim). Nothing is published here.
#
# Versions (rules in packaging/version.sh, policy in docs/VERSIONING.md):
#   no --version                      0.1.0-local (<Version> in Directory.Build.props + -local): a local test build
#   --version 0.1.0-local.2           another local build; any X.Y.Z-local[.N]
#   --release --version 0.1.0-preview.1 | 0.1.0-rc.1 | 1.0.0
#                                     a public prerelease or stable version. --release refuses -local (or any "local") versions,
#                                     --no-api-check and --without-testing, so a release is always the full, API-checked set.
# A public version without --release, an invalid SemVer string, build metadata (+...) or upper-case labels are refused (exit 2).
# --min-free-gib N (default $GPX_MIN_FREE_GIB, else 30): disk gate on the checkout volume (CI runners have less than a workstation).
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
source "$HERE/version.sh"
ARGS=("$@")
usage() { sed -n '2,/^set -euo/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//'; }
die2() { echo "pack.sh: $*" >&2; exit 2; }

# Options are parsed and the version is validated before the lock is taken, so a bad command line fails at once.
OUT="$ROOT/artifacts/packages"; VERSION=""; RELEASE=0; FETCH=1; TESTING=1; APICHECK=1; MIN_FREE_GIB="${GPX_MIN_FREE_GIB:-30}"
while [ $# -gt 0 ]; do
  case "$1" in
    --out) [ $# -ge 2 ] || die2 "--out needs a directory"; OUT="$2"; shift ;;
    --version) [ $# -ge 2 ] || die2 "--version needs a value"; VERSION="$2"; shift ;;
    --release) RELEASE=1 ;;
    --no-fetch) FETCH=0 ;;
    --with-testing) TESTING=1 ;;   # default since round 2 (kept for old command lines)
    --without-testing) TESTING=0 ;;
    --no-api-check) APICHECK=0 ;;  # recorded in record.json; a pack without the API check is not a release candidate
    --min-free-gib) [ $# -ge 2 ] || die2 "--min-free-gib needs a number"; MIN_FREE_GIB="$2"; shift ;;
    -h|--help) usage; exit 0 ;;
    *) die2 "unknown option $1 (--help)" ;;
  esac; shift
done
case "$MIN_FREE_GIB" in ''|*[!0-9]*) die2 "--min-free-gib / GPX_MIN_FREE_GIB must be a whole number of GiB (got '$MIN_FREE_GIB')" ;; esac
if [ "$RELEASE" = 1 ]; then
  [ -n "$VERSION" ] || die2 "--release needs --version (for example --version 0.1.0-preview.1)"
  gpx_version_kind "$VERSION" >/dev/null || die2 "'$VERSION' is not a valid package version (SemVer 2.0, lower-case labels, no +build metadata; packaging/version.sh)"
  gpx_release_version_ok "$VERSION" || die2 "--release refuses local version '$VERSION'; release a version such as 0.1.0-preview.1 or 1.0.0"
  [ "$APICHECK" = 1 ] || die2 "--release refuses --no-api-check: a release must pass packaging/api-check.sh"
  [ "$TESTING" = 1 ] || die2 "--release refuses --without-testing: a release is the full package set"
else
  [ -n "$VERSION" ] || VERSION="$(gpx_default_package_version "$ROOT")"
  kind="$(gpx_version_kind "$VERSION")" || die2 "'$VERSION' is not a valid package version (SemVer 2.0, lower-case labels, no +build metadata; packaging/version.sh)"
  [ "$kind" = local ] || die2 "'$VERSION' is a public $kind version: pass --release to pack it (local builds use X.Y.Z-local[.N])"
fi

if [ "${GPX_IN_LOCK:-}" != "1" ]; then GPX_AGENT="${GPX_AGENT:-N2}" exec "$ROOT/scripts/locked.sh" "$0" ${ARGS[@]+"${ARGS[@]}"}; fi
source "$ROOT/scripts/env.sh"

free_kb=$(df -Pk "$ROOT" | awk 'NR==2 {print $4}')
if [ "$free_kb" -lt $((MIN_FREE_GIB * 1024 * 1024)) ]; then echo "pack.sh: refusing, only $((free_kb / 1024 / 1024)) GiB free (need >= $MIN_FREE_GIB GiB; --min-free-gib)" >&2; exit 3; fi

STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
LANE="${GPX_AGENT:-N2}"
RES="$ROOT/results/$LANE/pack-$STAMP"; mkdir -p "$RES"
LOG="$RES/pack.log"; : > "$LOG"
CLEANUP="$ROOT/results/$LANE/cleanup.log"
PB="$ROOT/artifacts/packbuild"
note() { echo "[pack] $*" | tee -a "$LOG" >&2; }
t0=$(date +%s)
note "version $VERSION ($([ "$RELEASE" = 1 ] && echo release || echo local build))"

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
props=(-c Release -p:GpxPack=true "-p:GpxPackageVersion=$VERSION" "-p:ArtifactsPath=$PB/msbuild/" "-p:GpxPackNativeDir=$PB/native/" "-p:GpxPackWgpuDir=$WGPU/" -o "$OUT" -m:"$GPX_MAXCPU" -nodeReuse:false)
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
# Lockstep: every package must carry exactly the requested version (file name = <id>.<version>.nupkg).
nver=0; for p in "${PROJECTS[@]}"; do [ -f "$OUT/$p.$VERSION.nupkg" ] && nver=$((nver + 1)); done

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
  echo " \"stamp\": \"$STAMP\", \"version\": \"$VERSION\", \"release\": $([ "$RELEASE" = 1 ] && echo true || echo false), \"exit\": $rc, \"packages\": $count, \"expected\": ${#PROJECTS[@]}, \"at_version\": $nver,"
  echo " \"warnings\": $nwarn, \"errors\": $nerr, \"seconds\": $secs, \"api_check\": \"$api\","
  echo " \"feed\": \"$OUT\", \"wgpu_tag\": \"$WGPU_TAG\","
  echo " \"sha256\": {"
  sed -E 's/^([0-9a-f]+)  (.*)$/  "\2": "\1",/' "$OUT/SHA256SUMS" | sed '$ s/,$//'
  echo " }"
  echo "}"
} > "$RES/record.json"
cp "$OUT/SHA256SUMS" "$RES/SHA256SUMS" 2>/dev/null || true
if [ "$rc" = 0 ] && [ "$count" = "${#PROJECTS[@]}" ] && [ "$nver" = "${#PROJECTS[@]}" ] && [ "$nwarn" = 0 ] && [ "$api" != "failed" ]; then
  note "pack OK: $count packages at $VERSION, 0 warnings, $secs s -> $OUT (record: $RES/record.json)"
else
  note "pack FAILED: exit $rc, $count/${#PROJECTS[@]} packages ($nver at $VERSION), $nwarn warnings, $nerr errors, api-check $api (see $RES)"; exit 1
fi
