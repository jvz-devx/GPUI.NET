#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

dir=$(mktemp -d)
gx() { "${DOTNET:-dotnet}" run --file scripts/gx.cs -- test "$@"; }
gx --group portable --list-suites > "$dir/portable.txt"
match='counter/the label re-renders after a state change'
gx --group portable --filter "$match" --results "$dir/one-match"
for mode in run list; do
  options=()
  if [[ $mode == list ]]; then options+=(--list); fi
  code=0
  gx --group portable --filter nonexistent-filter-regression --results "$dir/no-match-$mode" "${options[@]}" || code=$?
  if [[ $code != 1 ]]; then
    echo "Expected an empty $mode selection to exit 1, got $code: $dir/no-match-$mode" >&2
    exit 1
  fi
done
python3 - "$dir" "$match" <<'PY'
import json
from pathlib import Path
import sys

root = Path(sys.argv[1])
portable = set((root / 'portable.txt').read_text().splitlines())
assert 'CounterTests' in portable, portable
for case in ('one-match', 'no-match-run', 'no-match-list'):
    directory = root / case
    summary = json.loads((directory / 'summary.json').read_text())
    positive = case == 'one-match'
    assert summary['status'] == ('pass' if positive else 'fail'), summary
    assert summary['ok'] is positive and summary['list'] is (case == 'no-match-list'), summary
    suites = summary['suites']
    assert len(suites) == len(portable) and {row['suite'] for row in suites} == portable, suites
    for row in suites:
        matched = positive and row['suite'] == 'CounterTests'
        assert (row['status'], row['exit_code']) == (('pass', 0) if matched else ('no_matches', 3)), row
        if case != 'no-match-list':
            results = json.loads((directory / (row['suite'] + '.json')).read_text())
            assert [(result['name'], result['status']) for result in results] == ([(sys.argv[2], 'pass')] if matched else []), results
PY
echo "Cross-suite filter checks passed; results: $dir"
