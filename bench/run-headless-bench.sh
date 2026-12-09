#!/usr/bin/env bash
# Interleaved before/after comparison of two Gpx.HeadlessBench binaries, and a helper that builds the harness against
# any checkout. Scenario list and flags of the harness itself: bench/Gpx.HeadlessBench/README.md.
#
#   bench/run-headless-bench.sh --base <binA> --head <binB> [--suite all] [--rounds 5] [options]
#   bench/run-headless-bench.sh build --tree <checkout> --out <dir> [--jit] [--aot]
#
# Compare mode starts each binary once per round with --rounds 1 --format jsonl, in the order A B B A A B B A ..., so
# both sides see the same machine state on average. It prints a Markdown table (median of the per-round p50, speedup,
# allocation change) and checks that every scenario has one checksum across all runs of both sides.
# Exit code: 0 clean, 1 a checksum mismatch, a failed scenario or a failed run, 2 bad arguments.
set -euo pipefail

usage() {
  cat <<'EOF'
Compare two builds:
  run-headless-bench.sh --base <binA> --head <binB> [options]

  --base <path>          baseline binary: a native executable, an apphost, or a .dll (run with dotnet)
  --head <path>          binary under test
  --suite <list>         all|raster|text|div|layout|scene|input|kit|img|headless, comma-separated (default all)
  --filter <text>        only scenarios whose id contains text
  --rounds <N>           process rounds per side, interleaved A B B A ... (default 5)
  --inner-rounds <N>     --rounds passed to each process (default 1)
  --warmup <N>           passed through (harness default 10)
  --iters <N>            passed through (harness default 50)
  --min-warmup-ms <N>    passed through (harness default 300 under JIT, 0 under AOT)
  --base-label <text>    column label for the baseline (default base)
  --head-label <text>    column label for the head (default head)
  --keep <dir>           keep the raw jsonl and stderr logs of every run in <dir>

Build the harness against a checkout (needs dotnet on PATH; in this repo that means Boat inside nix develop):
  run-headless-bench.sh build --tree <checkout> --out <dir> [--jit] [--aot]

  --tree <checkout>      the GPUI.NET tree whose src/ to build against (it does not need to contain the harness)
  --out <dir>            artifacts root for this build; the binary paths are printed at the end
  --jit / --aot          which builds to make (default both)
EOF
}

die() { echo "error: $*" >&2; exit 2; }

script_dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
project="$script_dir/Gpx.HeadlessBench/Gpx.HeadlessBench.csproj"

build() {
  local tree="" out="" jit=0 aot=0
  while [ $# -gt 0 ]; do
    case "$1" in
      --tree) [ $# -ge 2 ] || die "--tree needs a value"; tree=$2; shift 2 ;;
      --out) [ $# -ge 2 ] || die "--out needs a value"; out=$2; shift 2 ;;
      --jit) jit=1; shift ;;
      --aot) aot=1; shift ;;
      -h|--help) usage; exit 0 ;;
      *) die "unknown build option '$1'" ;;
    esac
  done
  [ -n "$tree" ] || die "build needs --tree <checkout>"
  [ -n "$out" ] || die "build needs --out <dir>"
  [ -f "$tree/src/Gpx/Gpx.csproj" ] || die "$tree is not a GPUI.NET checkout (no src/Gpx/Gpx.csproj)"
  [ $((jit + aot)) -gt 0 ] || { jit=1; aot=1; }
  tree=$(cd "$tree" && pwd)
  mkdir -p "$out"
  out=$(cd "$out" && pwd)
  # GpxRoot points the project references at the other tree; ArtifactsPath keeps its obj/ and bin/ apart from every other build.
  if [ "$jit" = 1 ]; then
    dotnet build "$project" -c Release -warnaserror --nologo -v quiet "-p:GpxRoot=$tree/" "-p:ArtifactsPath=$out" >&2
    echo "jit: $out/bin/Gpx.HeadlessBench/release/Gpx.HeadlessBench.dll"
  fi
  if [ "$aot" = 1 ]; then
    dotnet publish "$project" -c Release -r linux-x64 --nologo -v quiet "-p:GpxRoot=$tree/" "-p:ArtifactsPath=$out" >&2
    echo "aot: $out/publish/Gpx.HeadlessBench/release_linux-x64/Gpx.HeadlessBench"
  fi
}

if [ "${1:-}" = "build" ]; then shift; build "$@"; exit 0; fi

base="" head="" suite="all" filter="" rounds=5 inner=1 warmup="" iters="" floor="" keep=""
base_label="base" head_label="head"
need() { [ $# -ge 2 ] || die "$1 needs a value"; }
while [ $# -gt 0 ]; do
  case "$1" in
    -h|--help) usage; exit 0 ;;
    --base) need "$@"; base=$2; shift 2 ;;
    --head) need "$@"; head=$2; shift 2 ;;
    --suite) need "$@"; suite=$2; shift 2 ;;
    --filter) need "$@"; filter=$2; shift 2 ;;
    --rounds) need "$@"; rounds=$2; shift 2 ;;
    --inner-rounds) need "$@"; inner=$2; shift 2 ;;
    --warmup) need "$@"; warmup=$2; shift 2 ;;
    --iters) need "$@"; iters=$2; shift 2 ;;
    --min-warmup-ms) need "$@"; floor=$2; shift 2 ;;
    --base-label) need "$@"; base_label=$2; shift 2 ;;
    --head-label) need "$@"; head_label=$2; shift 2 ;;
    --keep) need "$@"; keep=$2; shift 2 ;;
    *) die "unknown option '$1' (see --help)" ;;
  esac
done
[ -n "$base" ] || die "--base <binary> is required (see --help)"
[ -n "$head" ] || die "--head <binary> is required (see --help)"
[ -f "$base" ] || die "base binary not found: $base"
[ -f "$head" ] || die "head binary not found: $head"
# [ -f ] reads a bare name relative to the current directory, but running it would search PATH.
case "$base" in */*) ;; *) base="./$base" ;; esac
case "$head" in */*) ;; *) head="./$head" ;; esac
case "$rounds" in ''|*[!0-9]*|0) die "--rounds needs an integer >= 1" ;; esac
case "$inner" in ''|*[!0-9]*|0) die "--inner-rounds needs an integer >= 1" ;; esac
case "$base_label$head_label" in *'|'*) die "labels cannot contain |" ;; esac

if [ -n "$keep" ]; then mkdir -p "$keep"; work=$(cd "$keep" && pwd)
else work=$(mktemp -d "${TMPDIR:-/tmp}/headless-bench.XXXXXX"); trap 'rm -rf "$work"' EXIT
fi

args=(--suite "$suite" --rounds "$inner" --format jsonl --quiet)
[ -z "$filter" ] || args+=(--filter "$filter")
[ -z "$warmup" ] || args+=(--warmup "$warmup")
[ -z "$iters" ] || args+=(--iters "$iters")
[ -z "$floor" ] || args+=(--min-warmup-ms "$floor")

run_failed=0
# run_one <side> <binary> <round>: one process; stdout is the jsonl, stderr the log.
run_one() {
  local side=$1 bin=$2 round=$3 status=0
  local out="$work/$side.$round.jsonl" log="$work/$side.$round.log"
  echo "# round $round/$rounds $side" >&2
  case "$bin" in
    *.dll) dotnet "$bin" "${args[@]}" >"$out" 2>"$log" || status=$? ;;
    *) "$bin" "${args[@]}" >"$out" 2>"$log" || status=$? ;;
  esac
  # Exit 1 is the harness reporting a failed scenario or an unstable checksum: the jsonl says which. Anything else is a crash.
  if [ "$status" -ne 0 ]; then
    run_failed=1
    echo "# $side round $round exited with $status; last lines of its log:" >&2
    tail -n 20 "$log" >&2 || true
  fi
  [ -s "$out" ] || { echo "error: $side round $round produced no results ($bin)" >&2; exit 1; }
}

for round in $(seq 1 "$rounds"); do
  if [ $((round % 2)) -eq 1 ]; then run_one base "$base" "$round"; run_one head "$head" "$round"
  else run_one head "$head" "$round"; run_one base "$base" "$round"
  fi
done

header_of() { grep -m1 '^# Gpx.HeadlessBench' "$work/$1.1.log" | sed 's/^# Gpx.HeadlessBench //; s/ scenarios=.*//' || true; }

status=0
for side in base head; do
  for round in $(seq 1 "$rounds"); do sed "s/^/$side /" "$work/$side.$round.jsonl"; done
done | awk -v rounds="$rounds" -v inner="$inner" -v suite="$suite" -v filter="$filter" \
  -v base_label="$base_label" -v head_label="$head_label" -v base_path="$base" -v head_path="$head" \
  -v base_env="$(header_of base)" -v head_env="$(header_of head)" '
function str(key,   re, s) {
  re = "\"" key "\":\"[^\"]*\""
  if (!match($0, re)) return ""
  s = substr($0, RSTART, RLENGTH)
  sub("^\"" key "\":\"", "", s); sub("\"$", "", s)
  return s
}
function num(key,   re, s) {
  re = "\"" key "\":-?[0-9.]+"
  if (!match($0, re)) return 0
  s = substr($0, RSTART, RLENGTH)
  sub("^\"" key "\":", "", s)
  return s + 0
}
function message(   i) { i = index($0, "\"message\":\""); return i ? substr($0, i + 11, length($0) - i - 12) : "" }
# Median of v[1..n], which is sorted in place.
function median(v, n,   i, j, t) {
  for (i = 2; i <= n; i++) { t = v[i]; for (j = i - 1; j >= 1 && v[j] > t; j--) v[j + 1] = v[j]; v[j + 1] = t }
  return n % 2 ? v[(n + 1) / 2] : (v[n / 2] + v[n / 2 + 1]) / 2
}
# The value of key=... in a detail string, or "" when it has none.
function token(s, key,   t) {
  if (!match(s, "(^| )" key "=[^ ]*")) return ""
  t = substr(s, RSTART, RLENGTH); sub("^ ?" key "=", "", t)
  return t
}
function ms(x) { return x >= 100 ? sprintf("%.1f", x) : x >= 1 ? sprintf("%.3f", x) : sprintf("%.4f", x) }
function bytes(x) { return sprintf("%d", x) }
function side_stats(side, id,   n, i, v, lo, hi, med) {
  n = count[side, id]
  if (n == 0) { p50[side] = 0; spread[side] = 0; alloc[side] = 0; return }
  lo = hi = time[side, id, 1]
  for (i = 1; i <= n; i++) { v[i] = time[side, id, i]; if (v[i] < lo) lo = v[i]; if (v[i] > hi) hi = v[i] }
  med = median(v, n)
  p50[side] = med; spread[side] = med > 0 ? (hi - lo) / med : 0
  for (i = 1; i <= n; i++) v[i] = mem[side, id, i]
  alloc[side] = median(v, n)
}
{
  side = $1
  id = str("scenario")
  if (id == "") next
  if (!(id in seen)) { seen[id] = 1; order[++total] = id; group[id] = str("suite") }
  runs[side, id]++
  runtime[side] = str("runtime")
  st = str("status")
  if (st != "ok") {
    if (problem[side, id] == "") problem[side, id] = st ": " message()
    next
  }
  n = ++count[side, id]
  time[side, id, n] = num("p50_ms"); mem[side, id, n] = num("alloc_bytes_per_iter")
  sum = str("checksum")
  if (!((side, id) in detail)) detail[side, id] = str("detail")
  if (!((side, id) in check)) check[side, id] = sum
  else if (check[side, id] != sum) unstable[side, id] = 1
  if (index($0, "\"checksum_stable\":false")) unstable[side, id] = 1
}
END {
  printf "## Headless bench: %s vs %s\n\n", base_label, head_label
  printf "- %s: `%s` (%s)\n", base_label, base_path, base_env
  printf "- %s: `%s` (%s)\n", head_label, head_path, head_env
  printf "- suite `%s`%s, %d interleaved rounds per side (A B B A), %d round(s) per process\n", suite, (filter == "" ? "" : " filter `" filter "`"), rounds, inner
  printf "- times are the median of the per-round p50; noise is the larger (max - min) / median of the two sides\n\n"
  printf "| scenario | %s ms | %s ms | speedup | noise | %s B/iter | %s B/iter | alloc | checksum |\n", base_label, head_label, base_label, head_label
  printf "|---|---:|---:|---:|---:|---:|---:|---:|---|\n"
  for (k = 1; k <= total; k++) {
    id = order[k]
    note = ""
    if (runs["base", id] != rounds || runs["head", id] != rounds)
      note = sprintf("MISSING (%s %d/%d runs, %s %d/%d)", base_label, runs["base", id], rounds, head_label, runs["head", id], rounds)
    else if (problem["base", id] != "" || problem["head", id] != "") {
      if (problem["base", id] ~ /^skipped/ && problem["head", id] ~ /^skipped/) { note = "skipped on both"; skipped++ }
      else note = "FAILED " (problem["base", id] != "" ? base_label " " problem["base", id] : head_label " " problem["head", id])
    }
    if (note != "") {
      gsub(/\|/, "/", note)
      if (note !~ /^skipped/) bad++
      printf "| %s | - | - | - | - | - | - | - | %s |\n", id, note
      continue
    }
    side_stats("base", id); side_stats("head", id)
    speed = p50["head"] > 0 ? p50["base"] / p50["head"] : 0
    noise = spread["base"] > spread["head"] ? spread["base"] : spread["head"]
    if (alloc["base"] == alloc["head"]) delta = "="
    else if (alloc["base"] == 0) delta = "new"
    else {
      # Small differences print in bytes: a 0.0% that hides 8 B per frame would be no use in a review.
      pct = (alloc["head"] - alloc["base"]) * 100 / alloc["base"]
      delta = (pct < 0.05 && pct > -0.05) ? sprintf("%+d B", alloc["head"] - alloc["base"]) : sprintf("%+.1f%%", pct)
    }
    if (unstable["base", id] || unstable["head", id]) {
      verdict = "UNSTABLE within " (unstable["base", id] ? base_label : head_label); bad++
    } else if (check["base", id] != check["head", id]) {
      verdict = sprintf("MISMATCH %s != %s", check["base", id], check["head", id]); wrong[++mismatched] = id
    } else verdict = "ok " check["base", id]
    printf "| %s | %s | %s | %.2fx | %.0f%% | %s | %s | %s | %s |\n", id, ms(p50["base"]), ms(p50["head"]), speed, noise * 100, bytes(alloc["base"]), bytes(alloc["head"]), delta, verdict
    compared++
    if (speed > 0) { logsum["all"] += log(speed); logn["all"]++; logsum[group[id]] += log(speed); logn[group[id]]++ }
    if (!(group[id] in grouped)) { grouped[group[id]] = 1; groups[++ngroups] = group[id] }
  }
  printf "\n"
  if (logn["all"] > 0) {
    printf "Geometric mean speedup: **%.2fx** over %d scenarios", exp(logsum["all"] / logn["all"]), logn["all"]
    if (ngroups > 1) {
      printf " ("
      for (g = 1; g <= ngroups; g++) printf "%s%s %.2fx", (g > 1 ? ", " : ""), groups[g], exp(logsum[groups[g]] / logn[groups[g]])
      printf ")"
    }
    printf ".\n"
  }
  if (mismatched + bad == 0) printf "Checksums: all %d compared scenarios match%s.\n", compared, (skipped ? sprintf(", %d skipped on both sides", skipped) : "")
  else printf "Checksums: **%d mismatched**, %d failed, missing or unstable, out of %d scenarios.\n", mismatched, bad, total
  if (mismatched > 0) {
    # Frame and scene rows carry scene= and px= in their detail, which tells a changed scene from a changed raster.
    printf "\n### Mismatched scenarios\n\n"
    for (k = 1; k <= mismatched; k++) {
      id = wrong[k]; a = detail["base", id]; b = detail["head", id]
      sa = token(a, "scene"); sb = token(b, "scene")
      what = (sa == "" || sb == "") ? "" : (sa == sb ? ": same scene, different pixels" : ": the scene differs")
      printf "- `%s`%s\n  - %s: %s\n  - %s: %s\n", id, what, base_label, a, head_label, b
    }
    printf "\nTo look at one, run both binaries with `--filter <scenario> --dump <dir>` and compare the PNGs.\n"
  }
  exit (mismatched + bad > 0) ? 1 : 0
}' || status=$?

[ "$run_failed" = 0 ] || status=1
exit "$status"
