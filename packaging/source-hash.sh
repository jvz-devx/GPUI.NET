#!/usr/bin/env bash
# packaging/source-hash.sh — SHA-256 of the inputs of each package (lane N2), to tell a non-deterministic pack from a source change made
# between two packs by another lane in the shared tree. Prints "<name> <sha256>" per src/<Package> (all files except bin/ obj/) and one
# "shared" line for the inputs every package uses (Directory.Build.props, global.json, packaging/nuget, native/ sources).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
h() { LC_ALL=C sort | while IFS= read -r f; do printf '%s %s\n' "$(shasum -a 256 < "$f" | awk '{print $1}')" "$f"; done | shasum -a 256 | awk '{print $1}'; }
for d in src/*/; do
  n="$(basename "$d")"
  echo "$n $(find "$d" -type f ! -path '*/bin/*' ! -path '*/obj/*' ! -name '.DS_Store' | h)"
done
echo "shared $( { ls Directory.Build.props global.json; find packaging/nuget native/src native/include native/shaders native/Makefile -type f ! -name '.DS_Store'; } | h)"
