#!/usr/bin/env bash
# Verifies every Dafny model under proofs/ and rejects anything that would let a proof pass without being proved.
# Usage: proofs/check.sh [file.dfy ...]   (default: every .dfy under proofs/ except the rejected corpus in selftest/)
# Dafny comes from the dev shell, or else from the nixpkgs the flake pins; nothing is installed.
#
# Three layers, each of which fails the check:
#   1. grep: assume, expect (assumed by the verifier, checked only at run time), {:axiom}, {:extern}, {:only},
#      {:verify false} (any spacing), {:contradiction}, their @Axiom/@Extern/@Only/@Verify/@Contradiction forms, `requires false`.
#      Fuel and trigger attributes only limit what the prover unfolds, so they cannot prove something false and are allowed.
#   2. dafny audit: body-less declarations with a contract, body-less forall or loops, decreases *, and the attributes above.
#   3. dafny verify with --warn-contradictory-assumptions and without --allow-warnings: any warning fails, including a
#      body-less lemma, {:only}, and a proof that holds only because its assumptions contradict each other.
# proofs/selftest.sh runs this script on the files in proofs/selftest/ and requires each bad one to fail.
set -euo pipefail
cd "$(dirname "$0")"
files=("$@")
[ ${#files[@]} -gt 0 ] || mapfile -t files < <(find . -path ./selftest -prune -o -name '*.dfy' -print | sort)
[ ${#files[@]} -gt 0 ] || { echo "proofs/check.sh: no .dfy files" >&2; exit 1; }

if command -v dafny >/dev/null; then dafny=(dafny)
else dafny=(nix shell --inputs-from .. nixpkgs#dafny --command dafny)
fi

if grep -nE '\b(assume|expect)\b|\{:[[:space:]]*(axiom|extern|only|contradiction|verify[[:space:]]+false)\b|@(Axiom|Extern|Only|Contradiction|Verify)\b|\brequires[[:space:]]+false\b' "${files[@]}"; then
  echo "proofs/check.sh: escape hatch found (assume, expect, axiom, extern, only, verify false, contradiction or requires false)" >&2
  exit 1
fi

audit=$("${dafny[@]}" audit "${files[@]}" 2>&1) || { echo "$audit" >&2; echo "proofs/check.sh: dafny audit failed" >&2; exit 1; }
if ! grep -q 'completed with 0 findings' <<<"$audit"; then
  echo "$audit" >&2
  echo "proofs/check.sh: dafny audit reports an assumption; prove it instead" >&2
  exit 1
fi

exec "${dafny[@]}" verify --warn-contradictory-assumptions "${files[@]}"
