#!/usr/bin/env bash
# What the Gpx analyzers cost (docs/ANALYZERS.md, "Analyzer cost"). Two measurements:
#  1. Cold builds: linux.slnf and Workbench rebuilt with --no-incremental, analyzers on and off, interleaved for ROUNDS rounds
#     (default 3). Prints wall time, the summed Csc task time, Gpx.Analyzers' time from -p:ReportAnalyzer=true and the five
#     slowest Gpx analyzers.
#  2. One edited file, as the IDE analyzes it: the "analyzer cost" test of Gpx.Analyzers.Tests with GPX_ANALYZER_COST set.
# Usage: scripts/gx/analyzer-cost.sh [out-dir]. Builds and logs go to out-dir (default ./artifacts/analyzer-cost).
set -euo pipefail
cd "$(dirname "$0")/../.."
out=${1:-"$PWD/artifacts/analyzer-cost"}
mkdir -p "$out"
out=$(cd "$out" && pwd)
dotnet=${DOTNET:-dotnet}
artifacts=${GPX_ARTIFACTS_PATH:-$PWD/artifacts}
echo "cores: $(nproc); cpu: $(grep -m1 'model name' /proc/cpuinfo | cut -d: -f2- | xargs); commit: $(git rev-parse --short HEAD 2>/dev/null || echo '?')"

parse() { # log label
  python3 - "$1" "$2" <<'PY'
import collections, re, sys
total = gen = csc_ms = 0.0
per = collections.Counter(); current = None
for line in open(sys.argv[1], errors="replace"):
    if m := re.search(r"Total analyzer execution time: ([\d.]+) seconds", line): total += float(m.group(1)); continue
    if m := re.search(r"Total generator execution time: ([\d.]+) seconds", line): gen += float(m.group(1)); continue
    if m := re.match(r"\s+(<?[\d.]+)\s+(<?\d+)\s+(\S.*?)\s*$", line):
        t = 0.0 if m.group(1).startswith("<") else float(m.group(1))
        name = m.group(3)
        if ", Version=" in name: current = name.split(",")[0]
        elif current == "Gpx.Analyzers": per[name.split(" (")[0].removeprefix("Gpx.Analyzers.")] += t
        continue
    if m := re.match(r"\s+(\d+) ms\s+Csc\s+(\d+) calls", line): csc_ms = max(csc_ms, float(m.group(1)))
gpx = sum(per.values())
print(f"  csc {csc_ms/1000:.2f} s (summed over projects); all analyzers {total:.2f} s; Gpx.Analyzers {gpx:.3f} s = {100*gpx/max(csc_ms/1000,1e-9):.2f}% of csc")
for name, t in per.most_common(5):
    print(f"  {sys.argv[2]} top {name} {t:.3f} s = {100*t/max(csc_ms/1000,1e-9):.2f}% of csc")
PY
}

for round in $(seq 1 "${ROUNDS:-3}"); do
  for mode in on off; do
    extra=(); [ "$mode" = off ] && extra=(-p:GpxAnalyzers=false)
    for target in scripts/gx/linux.slnf examples/Workbench/Workbench.csproj; do
      name=$(basename "$target"); rid=(); case "$target" in *.csproj) rid=(-r linux-x64);; esac
      log="$out/$name-$mode-$round.log"
      start=$(date +%s.%N)
      rc=0
      "$dotnet" build "$target" "${rid[@]}" "${extra[@]}" "-p:ArtifactsPath=$artifacts" --no-incremental -m:4 -p:GpxMacNative=false -p:GpxWgpu=false \
        -p:ReportAnalyzer=true -nodeReuse:false -p:UseSharedCompilation=false --nologo -noconlog "-flp:v=d;logfile=$log;PerformanceSummary" >/dev/null 2>&1 || rc=$?
      end=$(date +%s.%N)
      echo "round $round analyzers $mode $name: exit $rc, wall $(python3 -c "print(f'{$end - $start:.1f}')") s"
      parse "$log" "$mode-$name"
    done
  done
done

echo "one edited file (IDE-style):"
GPX_ANALYZER_COST="$out/ide.txt" "$dotnet" run --file scripts/gx.cs -- test --suite Gpx.Analyzers.Tests --filter "analyzer cost" --results "$out/ide" >/dev/null
cat "$out/ide.txt"
