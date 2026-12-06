#!/usr/bin/env bash
# tools/parity/check.sh — guards docs/parity (lane P; evidence index, per-host and doc-link checks added by lane P2). Light work only
# (python3, no build, no lock needed).
#  1. tools/parity/inventory.py runs twice into results/P/parity-check/<stamp>/run{1,2}: outputs must be byte-identical
#     (determinism) and identical to the checked-in docs/parity/*.tsv (freshness; regenerate when product names change).
#  2. tools/parity/evidence.py --check: docs/evidence/INDEX.md is well-formed and every raw file present on this machine has the
#     recorded sha256.
#  3. tools/parity/check_acceptance.py: ACCEPTANCE.md rows are well-formed, cited test ids exist and passed in the Mac evidence run,
#     and every host claim (Hosts cell) names an index group whose Windows/Linux results show the cited ids passing (or failing for F).
#  4. tools/parity/doclinks.py: 0 broken relative links in README.md, QUICKSTART.md, THIRD_PARTY_NOTICES.md and docs/**/*.md.
# Usage: tools/parity/check.sh            Env: GPX_PARITY_REF (pinned upstream checkout), GPX_PARITY_CHECK_OUT
# Exit 0 = all PASS. The upstream checkout must match docs/parity/upstream-sha256.txt (inventory.py verifies it).
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
PY="${PYTHON:-python3}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
OUT="${GPX_PARITY_CHECK_OUT:-$ROOT/results/P2/parity-check/$STAMP}"
mkdir -p "$OUT/run1" "$OUT/run2"
fail=0
cd "$ROOT"
{
  echo "parity check $STAMP"
  echo "python: $("$PY" --version 2>&1)"
  echo "upstream ref: ${GPX_PARITY_REF:-$ROOT/../.reference/zed-7c643f45}"
  echo "src digest (sha256 of sorted per-file sha256 of src/**/*.cs): $(find src -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -print0 | LC_ALL=C sort -z | xargs -0 shasum -a 256 | shasum -a 256 | cut -d' ' -f1)"
} | tee "$OUT/check.log"
for r in run1 run2; do
  if ! "$PY" -I -B tools/parity/inventory.py --out "$OUT/$r" >> "$OUT/check.log" 2>&1; then
    echo "FAIL inventory.py ($r) — see $OUT/check.log" | tee -a "$OUT/check.log"; exit 1
  fi
done
for f in upstream-inventory.tsv coverage.tsv coverage-summary.tsv; do
  if cmp -s "$OUT/run1/$f" "$OUT/run2/$f"; then echo "PASS deterministic: $f ($(shasum -a 256 "$OUT/run1/$f" | cut -c1-16)…)"; else echo "FAIL not deterministic: $f"; fail=1; fi
  if cmp -s "$OUT/run1/$f" "docs/parity/$f"; then echo "PASS fresh: docs/parity/$f"; else echo "FAIL stale: docs/parity/$f differs from a fresh run (regenerate: python3 -I tools/parity/inventory.py)"; fail=1; fi
done | tee -a "$OUT/check.log"
grep -q '^FAIL' "$OUT/check.log" && fail=1
( cd "$OUT/run1" && shasum -a 256 *.tsv ) > "$OUT/sha256-run1.txt"
( cd "$OUT/run2" && shasum -a 256 *.tsv ) > "$OUT/sha256-run2.txt"
"$PY" -I -B tools/parity/evidence.py --check --repo "$ROOT" | tee "$OUT/evidence-check.txt" | tee -a "$OUT/check.log"
[ "${PIPESTATUS[0]}" = 0 ] || fail=1
"$PY" -I -B tools/parity/check_acceptance.py --repo "$ROOT" | tee "$OUT/acceptance-check.txt" | tee -a "$OUT/check.log"
[ "${PIPESTATUS[0]}" = 0 ] || fail=1
"$PY" -I -B tools/parity/doclinks.py "$ROOT" | tee "$OUT/doclinks.txt" | tee -a "$OUT/check.log"
[ "${PIPESTATUS[0]}" = 0 ] || fail=1
echo "result: $([ $fail = 0 ] && echo PASS || echo FAIL) -> $OUT" | tee -a "$OUT/check.log"
exit $fail
