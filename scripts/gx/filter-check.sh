#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

dir=$(mktemp -d)
gx() { "${DOTNET:-dotnet}" run --file scripts/gx.cs -- test "$@"; }
gx --group portable --filter 'the label re-renders' --results "$dir/one-match"
for mode in run list; do
  options=()
  if [[ $mode == list ]]; then options+=(--list); fi
  if gx --group portable --filter nonexistent-filter-regression --results "$dir/no-match-$mode" "${options[@]}"; then
    echo "Expected an empty $mode selection to fail: $dir/no-match-$mode" >&2
    exit 1
  fi
done
echo "Cross-suite filter checks passed; results: $dir"
