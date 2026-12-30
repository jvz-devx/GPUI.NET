#!/usr/bin/env bash
# packaging/pack.sh — build the GPUI.NET NuGet packages. macOS only (step 1 builds the Mac shim); runs under scripts/locked.sh; publishes nothing.
#   packaging/pack.sh [--out DIR] [--version VERSION [--release]] [--no-fetch] [--without-testing] [--no-api-check] [--min-free-gib N]
# Output: DIR (default artifacts/packages), a folder feed with one .nupkg per src/ library + SHA256SUMS.
# Log + record: results/<GPX_AGENT, default N2>/pack-<stamp>/ (pack.log, warnings.txt, record.json, api-check/).
# Versions (packaging/version.sh, docs/VERSIONING.md): no --version means 0.1.0-local (<Version> in Directory.Build.props + -local);
# --version takes any X.Y.Z-local[.N]; --release --version 0.1.0-preview.1 | 0.1.0-rc.1 | 1.0.0 packs a public version and refuses
# "local" versions, --no-api-check and --without-testing. A public version without --release, invalid SemVer, +build metadata or
# upper-case labels exit 2. --min-free-gib N (default $GPX_MIN_FREE_GIB, else 30): disk gate on the checkout volume.
# Steps
#  1. Native shim from native/Makefile into a fresh artifacts/packbuild/native: -ffile-prefix-map, shader by relative path, ZERO_AR_DATE=1
#     and strip -S, so no checkout path or timestamp is compiled in and the same sources give byte-identical libraries.
#  2. Build wgpu-native for osx-arm64 unless --no-fetch; verify all three staged native builds.
#  3. dotnet pack of every src/ library into a fresh artifacts dir with -p:GpxPack=true (packaging/nuget/Gpx.Packaging.props); SDK
#     package validation runs here and its warnings fail the pack.
#  4. Re-zip each .nupkg in sorted order with a fixed timestamp (2000-01-01 00:00 UTC, no extra fields) so equal content gives equal bytes.
#  5. packaging/api-check.sh --feed DIR fails the pack on any unreviewed difference from api/*.txt.
# Gpx.Testing (dev/test-only) is packed by default; --without-testing leaves it out (--with-testing is accepted and changes nothing).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
source "$HERE/version.sh"
ARGS=("$@")
usage() { sed -n '2,/^set -euo/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//'; }
die2() { echo "pack.sh: $*" >&2; exit 2; }

# Options are parsed and the version is validated before the lock is taken, so a bad command line fails at once.
OUT="$ROOT/artifacts/packages"; VERSION=""; RELEASE=0; FETCH=1; TESTING=1; APICHECK=1; MIN_FREE_GIB="${GPX_MIN_FREE_GIB:-30}"
BASELINE=""
while [ $# -gt 0 ]; do
  case "$1" in
    --out) [ $# -ge 2 ] || die2 "--out needs a directory"; OUT="$2"; shift ;;
    --version) [ $# -ge 2 ] || die2 "--version needs a value"; VERSION="$2"; shift ;;
    --release) RELEASE=1 ;;
    --no-fetch) FETCH=0 ;;
    --with-testing) TESTING=1 ;;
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
  if [ "$(gpx_version_kind "$VERSION")" = stable ]; then
    BASELINE=$(gpx_previous_stable "$ROOT" "$VERSION") ||
      die2 "missing previous stable release for $VERSION; use a full checkout with release tags"
  fi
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

# 2. Native builds from the same upstream revision on each host.
WGPU_TAG="$(cat "$ROOT/native/wgpu/revision")"
export GPX_MIN_FREE_GIB="$MIN_FREE_GIB"
WGPU="$ROOT/.tools/wgpu-native/$WGPU_TAG"
if [ "$FETCH" = 1 ]; then "$ROOT/native/wgpu/fetch.sh" osx-arm64 >> "$LOG" 2>&1 || { note "wgpu build FAILED (see $LOG)"; exit 1; }; fi
"$ROOT/native/wgpu/fetch.sh" --verify osx-arm64 win-x64 linux-x64 >> "$LOG" 2>&1 || { note "wgpu verification FAILED (see $LOG; stage all three builds per docs/PACKAGING.md)"; exit 1; }
for f in osx-arm64/lib/libwgpu_native.dylib osx-arm64/lib/libwgpu_native.a win-x64/lib/wgpu_native.dll linux-x64/lib/libwgpu_native.so; do
  [ -s "$WGPU/$f" ] || { note "missing wgpu-native asset $WGPU/$f (run without --no-fetch)"; exit 1; }
done

# 3. dotnet pack.
PROJECTS=(Gpx Gpx.Components Gpx.Kit Gpx.Platform.Headless Gpx.Platform.Mac Gpx.Renderer.Wgpu Gpx.Platform.Windows Gpx.Platform.Linux Gpx.Desktop Gpx.FSharp Gpx.DevTools Gpx.Templates)
if [ "$TESTING" = 1 ]; then [ -f "$ROOT/src/Gpx.Testing/Gpx.Testing.csproj" ] || { note "--with-testing: src/Gpx.Testing missing"; exit 1; }; PROJECTS+=(Gpx.Testing); fi
SLNX="$PB/Gpx.Packages.slnx"
# The analyzer projects (packed inside Gpx, IsPackable=false) are listed too: a project reference missing from the solution is built
# in its default Debug configuration, and Gpx would ship a Debug analyzer build.
{ echo "<Solution>"
  for p in "${PROJECTS[@]}" Gpx.Analyzers Gpx.Analyzers.CodeFixes; do
    ext=csproj; [ -f "$ROOT/src/$p/$p.fsproj" ] && ext=fsproj
    echo "  <Project Path=\"../../src/$p/$p.$ext\" />"
  done
  echo '  <Project Path="../../tools/Gpx.Architecture.Analyzers/Gpx.Architecture.Analyzers.csproj" />'
  echo "</Solution>"; } > "$SLNX"
props=(-c Release -p:GpxPack=true "-p:GpxPackageVersion=$VERSION" "-p:ArtifactsPath=$PB/msbuild/" "-p:GpxPackNativeDir=$PB/native/" "-p:GpxPackWgpuDir=$WGPU/" -o "$OUT" -m:"$GPX_MAXCPU" -nodeReuse:false)
if [ -n "$BASELINE" ]; then
  note "Checking against released packages $BASELINE"
  props+=("-p:GpxPriorStable=$BASELINE")
fi
note "dotnet pack ${PROJECTS[*]} -> $OUT"
set +e; "$DOTNET_ROOT/dotnet" pack "$SLNX" "${props[@]}" >> "$LOG" 2>&1; rc=$?; set -e
grep -E ': (warning|error) [A-Z]+[0-9]+|: error :' "$LOG" | sed -E 's/ \[[^]]*\]$//' | sort -u > "$RES/warnings.txt" || true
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
  check=(--feed "$OUT" --report "$RES/api-check")
  if [ -n "$BASELINE" ]; then
    upgrade="patch"
    if [ "${VERSION##*.}" = 0 ]; then upgrade="minor"; fi
    check+=(--upgrade-from "$BASELINE" "$upgrade")
  fi
  if "$HERE/api-check.sh" "${check[@]}" >> "$LOG" 2>&1; then api="ok"; else api="failed"; fi
  note "api-check: $api ($RES/api-check/report.txt)"
fi
secs=$(( $(date +%s) - t0 ))
{
  echo "{"
  echo " \"stamp\": \"$STAMP\", \"version\": \"$VERSION\", \"release\": $([ "$RELEASE" = 1 ] && echo true || echo false), \"exit\": $rc, \"packages\": $count, \"expected\": ${#PROJECTS[@]}, \"at_version\": $nver,"
  echo " \"warnings\": $nwarn, \"errors\": $nerr, \"seconds\": $secs, \"api_check\": \"$api\", \"prior_stable\": \"$BASELINE\","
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
  grep ': error ' "$RES/warnings.txt" | head -n 5 | sed 's/^/[pack]   /' | tee -a "$LOG" >&2 || true
  note "pack FAILED: exit $rc, $count/${#PROJECTS[@]} packages ($nver at $VERSION), $nwarn warnings, $nerr errors, api-check $api (see $RES)"; exit 1
fi
