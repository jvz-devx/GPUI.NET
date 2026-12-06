#!/usr/bin/env bash
# Runs a command while holding the shared heavy-work lock (builds, tests, publishes, app launches, benches).
# Every agent must route heavy work through this (or ./gx, which uses it), so only one runs at a time.
# Usage: scripts/locked.sh <command...>     Env: GPX_LOCK_TIMEOUT (seconds, default 3600)
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/env.sh"
# [E, additive] GPX_LOCK_FILE: use another checkout's lock (e.g. a fresh copy made with ./gx export shares the main project's lock).
LOCK="${GPX_LOCK_FILE:-$GPX_ROOT/.locks/heavy.lock}"
# [E, additive] Re-entrant: a command already running under the lock (GPX_IN_LOCK=1, set below) runs directly instead of
# deadlocking on a second lockf of the same file (e.g. ./gx package calling ./gx publish, the bench driver calling ./gx).
if [ "${GPX_IN_LOCK:-}" = "1" ]; then exec "$@"; fi
export GPX_IN_LOCK=1
echo "[locked] waiting for $LOCK ($(date +%T)) by ${GPX_AGENT:-?}: $*" >&2
# [E, additive] GPX_LOCK_NICE (default 10): the bench driver uses 0 so measurements run at normal priority (recorded in results).
exec /usr/bin/lockf -t "${GPX_LOCK_TIMEOUT:-3600}" "$LOCK" /usr/bin/nice -n "${GPX_LOCK_NICE:-10}" "$@"
