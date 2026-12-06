# shellcheck shell=bash
# Shared helpers for scripts/gx/*.sh (agent E). Sourced; expects to run under the lock already (./gx does that).
source "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/env.sh"
ROOT="$GPX_ROOT"
D="$DOTNET_ROOT/dotnet"
S="$ROOT/scripts/gx"
GX_ART="$ROOT/artifacts/gx"
GX_LOGS="$GX_ART/logs"
mkdir -p "$GX_LOGS"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
GPX_VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props" | head -n1)"
GPX_VERSION="${GPX_VERSION:-0.0.0}"

die() { echo "gx: $*" >&2; exit 1; }
note() { echo "[gx] $*" >&2; }

# resolve_project <Name> -> sets PROJ (csproj path). Looks in examples/<Name>/ then bench/<Name>/.
resolve_project() {
  local n="$1"
  for d in "$ROOT/examples/$n" "$ROOT/bench/$n"; do
    if [ -f "$d/$n.csproj" ]; then PROJ="$d/$n.csproj"; return 0; fi
  done
  die "no project examples/$n/$n.csproj or bench/$n/$n.csproj"
}

# json_str <text> -> JSON string literal (quotes included)
json_str() {
  local s="$1"
  s="${s//\\/\\\\}"; s="${s//\"/\\\"}"; s="${s//$'\t'/\\t}"; s="${s//$'\r'/}"; s="${s//$'\n'/\\n}"
  printf '"%s"' "$s"
}

# json_lines_array <file> -> JSON array of the file's lines
json_lines_array() {
  local first=1 line
  printf '['
  while IFS= read -r line || [ -n "$line" ]; do
    [ -z "$line" ] && continue
    [ $first = 1 ] || printf ','
    first=0; json_str "$line"
  done < "$1"
  printf ']'
}

# run_timeout <seconds> <cmd...>: runs cmd, kills it (TERM, then KILL after 3 s) when it exceeds the timeout. Returns cmd's
# exit code, or 124 on timeout.
run_timeout() {
  local secs="$1"; shift
  "$@" &
  local pid=$! waited=0
  while kill -0 "$pid" 2>/dev/null; do
    if [ "$waited" -ge $((secs * 10)) ]; then
      note "timeout after ${secs}s: $* (pid $pid) - killing"
      kill -TERM "$pid" 2>/dev/null; sleep 3; kill -KILL "$pid" 2>/dev/null
      wait "$pid" 2>/dev/null; return 124
    fi
    sleep 0.1; waited=$((waited + 1))
  done
  wait "$pid"
}

# bundle_bytes <dir> -> sum of regular-file sizes (logical bytes, not allocated blocks)
bundle_bytes() { find "$1" -type f -exec stat -f %z {} + | awk '{s+=$1} END {printf "%d", s}'; }
