#!/usr/bin/env bash
# ./gx disk [name]: records disk usage like results/disk-start.txt (UTC time, df of the volume, du of the project, load
# average) plus the project's footprint per top-level folder (KiB). Writes results/disk-<name>.txt (name default: timestamp).
# Light: no lock. Refuses to overwrite an existing record.
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
name="${1:-$STAMP}"
f="$ROOT/results/disk-$name.txt"
[ -e "$f" ] && die "$f exists (results/ is never overwritten)"
{
  date -u +%Y-%m-%dT%H:%M:%SZ
  df -k "$ROOT"
  du -sk "$ROOT"
  sysctl -n vm.loadavg
  echo "# per folder (KiB, du -sk)"
  ( cd "$ROOT" && du -sk -- * .[!.]* 2>/dev/null | sort -rn )
} > "$f"
cat "$f"
