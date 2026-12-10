#!/usr/bin/env bash
# ./gx perf [Example] [--no-package] [runner options]: package (unless --no-package), build the bench driver and run
# Gpx.BenchRunner perf on the packaged .app executable (real window, real backend). Runner options pass through, for example
# --workload animate --frames 1200 --renderer wgpu --phases. Evidence: results/perf/<stamp>/ (perf.json, gzipped process logs).
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
ex="Workbench"; pkg=1; extra=()
while [ $# -gt 0 ]; do
  case "$1" in
    --no-package) pkg=0 ;;
    --*) extra+=("$1"); [ $# -gt 1 ] && [[ "$2" != --* ]] && { extra+=("$2"); shift; } ;;
    *) ex="$1" ;;
  esac; shift
done
if [ $pkg = 1 ]; then "$S/package.sh" "$ex" || die "package failed"; fi
"$D" build "$ROOT/bench/Gpx.BenchRunner/Gpx.BenchRunner.csproj" -c Release -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -v:q \
  || die "bench driver build failed"
exec "$D" "$ROOT/artifacts/bin/Gpx.BenchRunner/release/Gpx.BenchRunner.dll" perf --app "$ex" \
  --sha "$(git -C "$ROOT" rev-parse --short HEAD)" "${extra[@]}"
