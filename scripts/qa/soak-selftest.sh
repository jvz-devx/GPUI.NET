#!/usr/bin/env bash
# scripts/qa/soak-selftest.sh <snapshot-dir> <App> <N> [renderer]
# Repeats the packaged <App>'s in-app self-test N times (bench driver "smoke": GPX_SELFTEST=1, private pasteboard, exit code,
# selftest.json, PNG checks, frontmost app unchanged) in covered-window mode (--background: GPX_BACKGROUND=1, never activated;
# Metal only, wgpu gets no drawable for a covered window). While each run is alive, samples the app's RSS (ps) and
# phys_footprint (footprint -f bytes) every 0.5 s. After each run: leftover processes of the app and new gpx temp files.
# Needs <snapshot-dir>/artifacts/gx/package/<App>.app (scripts/qa/snapshot.sh --examples <App>).
# Results: <main checkout>/results/Q/soak-<App>-<renderer>-<stamp>/ (samples.tsv, runs.tsv, run-<i>.log, smoke-<i>.json, summary.txt)
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/lib.sh"
src="$(cd "$1" && pwd)"; app="$2"; n="$3"; rend="${4:-metal}"
OUT="$QA_ROOT/results/Q/soak-$app-$rend-$(date -u +%Y%m%dT%H%M%SZ)"; mkdir -p "$OUT"
source "$src/scripts/env.sh"; D="$DOTNET_ROOT/dotnet"
exe="$src/artifacts/gx/package/$app.app/Contents/MacOS/$app"
[ -x "$exe" ] || qa_die "no packaged $app in $src (run snapshot.sh --examples $app)"
GPX_LOCK_FILE="$QA_LOCK" "$src/scripts/locked.sh" "$D" build "$src/bench/Gpx.BenchRunner/Gpx.BenchRunner.csproj" -c Release -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -v:q > "$OUT/benchrunner-build.log" 2>&1 \
  || qa_die "bench driver build failed ($OUT/benchrunner-build.log)"
R="$src/artifacts/bin/Gpx.BenchRunner/release/Gpx.BenchRunner.dll"
printf 'run\tt_ms\tpid\trss_kib\tfootprint_bytes\n' > "$OUT/samples.tsv"
printf 'run\trc\tseconds\tsamples\tpeak_footprint_mib\tlast_footprint_mib\tleftovers\n' > "$OUT/runs.tsv"
qa_host_json > "$OUT/host.json"
for i in $(seq 1 "$n"); do
  qa_disk_gate >/dev/null
  marker="$OUT/.m$i"; : > "$marker"; sleep 1
  t0=$(perl -MTime::HiRes=time -e 'printf "%.0f", time*1000')
  # The snapshot's own locked.sh (its env.sh sets GPX_ROOT = the snapshot, which the bench driver uses to find the .app and to
  # write results/smoke/); the lock file is still the main checkout's.
  ( cd "$src" && GPX_SMOKE_TIMEOUT=150 GPX_LOCK_FILE="$QA_LOCK" "$src/scripts/locked.sh" "$D" "$R" smoke --app "$app" --no-package --renderer "$rend" --background ) > "$OUT/run-$i.log" 2>&1 &
  spid=$!; ns=0
  while kill -0 $spid 2>/dev/null; do
    apid=$(pgrep -f "^$exe" | head -n1)
    if [ -n "$apid" ]; then
      rss=$(ps -o rss= -p "$apid" 2>/dev/null | tr -d ' ')
      fp=$(footprint -p "$apid" -f bytes --noCategories 2>/dev/null | grep -oE 'phys_footprint: [0-9]+' | head -n1 | awk '{print $2}')
      [ -n "$rss" ] && { printf '%s\t%s\t%s\t%s\t%s\n' "$i" "$(( $(perl -MTime::HiRes=time -e 'printf "%.0f", time*1000') - t0 ))" "$apid" "$rss" "${fp:-}" >> "$OUT/samples.tsv"; ns=$((ns + 1)); }
    fi
    sleep 0.5
  done
  wait $spid; rc=$?
  secs=$(( ( $(perl -MTime::HiRes=time -e 'printf "%.0f", time*1000') - t0 ) / 1000 ))
  sleep 1
  left=$( { pgrep -fl "^$exe" 2>/dev/null | sed 's/^/process: /'; find "${TMPDIR:-/tmp}" /tmp -maxdepth 1 -newer "$marker" -iname '*gpx*' 2>/dev/null | sed 's/^/tmp: /'; } | tr '\n' ';')
  sj=$(ls -td "$src"/results/smoke/*/ 2>/dev/null | head -n1); [ -n "$sj" ] && cp "$sj/smoke.json" "$OUT/smoke-$i.json" 2>/dev/null
  stats=$(awk -F'\t' -v r="$i" '$1==r && $5!="" {if ($5>m) m=$5; l=$5} END {printf "%.2f\t%.2f", m/1048576, l/1048576}' "$OUT/samples.tsv")
  printf '%s\t%s\t%s\t%s\t%s\t%s\n' "$i" "$rc" "$secs" "$ns" "$stats" "${left:-none}" >> "$OUT/runs.tsv"
  qa_note "run $i/$n rc=$rc $secs s samples=$ns footprint peak/last(MiB)=$stats leftovers=${left:-none}"
done
awk -F'\t' 'NR>1 {n++; if ($2!=0) bad++; p[n]=$5; if (n==1||$5<mn) mn=$5; if ($5>mx) mx=$5; if ($7!="none") dirty++}
  END {printf "runs %d, non-zero exits %d, peak footprint MiB min %.2f max %.2f spread %.2f, runs with leftovers %d\n", n, bad+0, mn, mx, mx-mn, dirty+0}' "$OUT/runs.tsv" | tee "$OUT/summary.txt"
echo "$OUT"
