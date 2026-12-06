#!/usr/bin/env bash
# ./gx export <dir>: copies the source checkout to <dir> for a clean start (new user / DX trial), WITHOUT regenerable or
# machine-local state: artifacts/ .tools/ .cache/ .reference/ .locks/ results/ .dx-trial/ milestones/ and any bin/ obj/ dirs.
# <dir> must not exist yet (or be empty). Then: cd <dir> && ./gx bootstrap. Light: no lock.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
dst="${1:-}"
[ -n "$dst" ] || { echo "usage: ./gx export <dir>" >&2; exit 2; }
mkdir -p "$dst"
dst="$(cd "$dst" && pwd)"
[ "$dst" != "$ROOT" ] || { echo "export: destination is the checkout itself" >&2; exit 1; }
[ -z "$(ls -A "$dst")" ] || { echo "export: $dst is not empty" >&2; exit 1; }
cd "$ROOT"
# tar keeps modes and symlinks; excludes are anchored at the top level (./name), bin/obj anywhere.
tar -cf - --exclude './artifacts' --exclude './.tools' --exclude './.cache' --exclude './.reference' --exclude './.locks' \
  --exclude './results' --exclude './.dx-trial' --exclude './milestones' --exclude '*/bin' --exclude '*/obj' --exclude '.DS_Store' . | tar -xf - -C "$dst"
n=$(find "$dst" -type f | wc -l | tr -d ' ')
echo "exported $n files ($(du -sk "$dst" | awk '{print $1}') KiB) to $dst"
echo "next: cd '$dst' && ./gx bootstrap   (share the main lock: GPX_LOCK_FILE='$ROOT/.locks/heavy.lock')"
