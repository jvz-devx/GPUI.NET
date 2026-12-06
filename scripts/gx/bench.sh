#!/usr/bin/env bash
# ./gx bench [suite] [opts]: builds the driver (bench/Gpx.BenchRunner) and the baselines it needs, then runs the suite.
# Suites: size startup idle scroll devloop baseline smoke clock all. Results: results/bench/<suite>-<stamp>.json.
# Runs under the lock (./gx bench sets GPX_LOCK_NICE=0 so measured processes are not niced by the wrapper).
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
suite="${1:-all}"; [ $# -gt 0 ] && shift
df_free_kib=$(df -Pk "$ROOT" | awk 'NR==2 {print $4}')
if [ "$df_free_kib" -lt $((30 * 1024 * 1024)) ]; then die "less than 30 GiB free ($df_free_kib KiB): not starting heavy work"; fi
"$D" build "$ROOT/bench/Gpx.BenchRunner/Gpx.BenchRunner.csproj" -c Release -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -v:q \
  || die "bench driver build failed"
case "$suite" in
  baseline|all|size)
    if [ ! -x "$GX_ART/publish/Gpx.BaselineHello/Gpx.BaselineHello" ] || [ "${GPX_BENCH_REBUILD_BASELINES:-0}" = 1 ]; then
      "$S/publish.sh" Gpx.BaselineHello || note "baseline gpx-hello publish failed (continuing)"
    fi
    "$ROOT/bench/baseline-native/build.sh" || note "baseline metal-objc build failed (continuing)" ;;
esac
export GPX_BENCH_MAX_MIN="${GPX_BENCH_MAX_MIN:-20}"   # driver watchdog: never hold the shared lock longer than this
# Benchmark windows open without activation, so the inactive-window frame cap (30 fps, lane C1) would bound every measurement.
# Turn the throttle off for measured processes unless the caller asks for it (GPX_FRAME_THROTTLE=1 measures the throttled case).
export GPX_FRAME_THROTTLE="${GPX_FRAME_THROTTLE:-0}"
exec "$D" "$ROOT/artifacts/bin/Gpx.BenchRunner/release/Gpx.BenchRunner.dll" "$suite" "$@"
