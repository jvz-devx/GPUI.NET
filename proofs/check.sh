#!/usr/bin/env bash
# Verifies every Dafny model under proofs/ and rejects escape hatches that would make a proof vacuous.
# Usage: proofs/check.sh [file.dfy ...]   (Dafny comes from nixpkgs; nothing is installed)
set -euo pipefail
cd "$(dirname "$0")"
files=("$@"); [ ${#files[@]} -gt 0 ] || mapfile -t files < <(find . -name '*.dfy' | sort)
if grep -nE '\bassume\b|\{:axiom\b|\{:verify +false\}|\{:extern\b' "${files[@]}"; then
  echo "proofs/check.sh: escape hatch found (assume, {:axiom}, {:verify false} or {:extern}); a proof must not use them" >&2
  exit 1
fi
# No --allow-warnings: Dafny 4 reports a lemma or function without a body, and an {:extern} contract, as a warning, and a
# warning must fail the check.
exec nix shell nixpkgs#dafny --command dafny verify "${files[@]}"
