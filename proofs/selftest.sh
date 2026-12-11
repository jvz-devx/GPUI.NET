#!/usr/bin/env bash
# Self-test for proofs/check.sh: every selftest/bad-*.dfy must be rejected, and the control selftest/good.dfy must pass.
# Each bad file holds one way to make a lemma "verify" without a proof (see its header comment).
set -uo pipefail
cd "$(dirname "$0")"
status=0
if ./check.sh selftest/good.dfy >/dev/null 2>&1; then echo "ok   selftest/good.dfy passes"
else echo "FAIL selftest/good.dfy: check.sh rejects a real proof, so the rejections below prove nothing" >&2; status=1
fi
for f in selftest/bad-*.dfy; do
  if ./check.sh "$f" >/dev/null 2>&1; then echo "FAIL $f: check.sh accepted it" >&2; status=1
  else echo "ok   $f rejected"
  fi
done
exit $status
