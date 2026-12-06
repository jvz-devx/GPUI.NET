#!/usr/bin/env bash
# ./gx clean [--dry-run] [--nuget-cache]: removes ONLY regenerable build output inside the project:
#   artifacts/ (all build/publish/package output) and stray bin/ obj/ dirs under src/ tests/ examples/ bench/ native/.
# Never touches results/, .tools/, .reference/, coord/, docs/ or anything outside the project. --nuget-cache also removes
# .cache/nuget and .cache/nuget-http (re-downloaded from nuget.org on the next restore). Runs under the lock, so no build
# is running; other agents' running apps from artifacts/ would lose their files, so don't run it while agents work.
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
dry=0; nuget=0
for a in "$@"; do case "$a" in --dry-run|-n) dry=1 ;; --nuget-cache) nuget=1 ;; *) die "clean: unknown option $a" ;; esac; done
targets=()
[ -e "$ROOT/artifacts" ] && targets+=("$ROOT/artifacts")
for top in src tests examples bench native; do
  [ -d "$ROOT/$top" ] || continue
  while IFS= read -r d; do targets+=("$d"); done < <(find "$ROOT/$top" -type d \( -name bin -o -name obj \) -prune -print)
done
if [ $nuget = 1 ]; then
  for c in "$ROOT/.cache/nuget" "$ROOT/.cache/nuget-http"; do [ -e "$c" ] && targets+=("$c"); done
fi
for t in ${targets[@]+"${targets[@]}"}; do
  case "$t" in "$ROOT"/*) ;; *) die "refusing to remove outside the project: $t" ;; esac
  case "$t" in "$ROOT/results"*|"$ROOT/.tools"*|"$ROOT/.reference"*) die "refusing to remove $t" ;; esac
  size=$(du -sk "$t" 2>/dev/null | awk '{print $1}')
  if [ $dry = 1 ]; then echo "would remove ${t#$ROOT/} ($size KiB)"; else echo "remove ${t#$ROOT/} ($size KiB)"; rm -rf "$t"; fi
done
[ ${#targets[@]} -gt 0 ] || echo "nothing to clean"
