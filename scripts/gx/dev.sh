#!/usr/bin/env bash
# ./gx dev [--no-hot-reload] [Example] [-- app args]: JIT dev loop with dotnet watch (hot reload; rude edits restart the app
# automatically). --no-hot-reload: classic watch mode, every watched change (C#, and native/ .m/.h/.metal through A's <Watch> items)
# rebuilds and restarts the app; use it for native work. Holds the heavy lock for the whole session: other agents' builds wait until
# you quit (Ctrl-C). See docs/DEV-LOOP.md.
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
watchopts=()
if [ "${1:-}" = "--no-hot-reload" ]; then watchopts+=(--no-hot-reload); shift; fi
ex="${1:-Workbench}"; shift || true
[ "${1:-}" = "--" ] && shift
resolve_project "$ex"
export DOTNET_WATCH_RESTART_ON_RUDE_EDIT=1 DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER=1
[ -t 0 ] || watchopts+=(--non-interactive)
note "dotnet watch ${watchopts[*]:-} $PROJ ($([ "${watchopts[0]:-}" = --no-hot-reload ] && echo "no hot reload: rebuild + restart on every change" || echo "hot reload"); Ctrl-C to stop)"
exec "$D" watch ${watchopts[@]+"${watchopts[@]}"} --project "$PROJ" run -- "$@"
