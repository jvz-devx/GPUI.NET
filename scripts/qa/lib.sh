# shellcheck shell=bash
# scripts/qa/lib.sh: shared helpers for the lane-Q reliability scripts (sourced). Owner: lane Q.
# Every heavy step goes through the project lock (scripts/locked.sh) with GPX_AGENT (default Q).
QA_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
QA_ROOT="$(cd "$QA_DIR/../.." && pwd)"
export GPX_AGENT="${GPX_AGENT:-Q}"
# A snapshot made with scripts/qa/snapshot.sh shares the main checkout's lock (written into its QA-SNAPSHOT.env).
QA_LOCK="${GPX_LOCK_FILE:-$QA_ROOT/.locks/heavy.lock}"

qa_note() { echo "[qa $(date +%H:%M:%S)] $*" >&2; }
qa_die()  { echo "[qa] ERROR: $*" >&2; exit 1; }

# Disk gate: refuse below QA_MIN_FREE_GIB (default 30) free on the project volume; hard floor 15 GiB.
qa_disk_gate() {
  local min="${QA_MIN_FREE_GIB:-30}" kb
  kb=$(df -Pk "$QA_ROOT" | awk 'NR==2 {print $4}')
  [ $((kb / 1048576)) -ge 15 ] || qa_die "below the 15 GiB hard floor ($((kb / 1048576)) GiB free)"
  [ $((kb / 1048576)) -ge "$min" ] || qa_die "only $((kb / 1048576)) GiB free (< $min GiB gate)"
  echo $((kb / 1048576))
}

# Locked execution through the main checkout's lock script.
qa_locked() { GPX_LOCK_FILE="$QA_LOCK" "$QA_ROOT/scripts/locked.sh" "$@"; }

# Kill-on-timeout runner: qa_timeout <secs> <cmd...>; returns cmd's exit code or 124. Sets QA_LAST_PID.
qa_timeout() {
  local secs="$1"; shift
  "$@" &
  local pid=$! waited=0
  QA_LAST_PID=$pid
  echo "$pid" >> "${QA_PIDS_FILE:-/dev/null}"
  while kill -0 "$pid" 2>/dev/null; do
    if [ "$waited" -ge $((secs * 10)) ]; then
      kill -TERM "$pid" 2>/dev/null; sleep 3; kill -KILL "$pid" 2>/dev/null
      wait "$pid" 2>/dev/null; return 124
    fi
    sleep 0.1; waited=$((waited + 1))
  done
  wait "$pid"
}

# Host facts for every result file.
qa_host_json() {
  local load; load=$(sysctl -n vm.loadavg 2>/dev/null | tr -d '{}' | awk '{print $1}')
  printf '{"host":"%s","os":"%s","arch":"%s","load1":"%s","time_utc":"%s"}' \
    "$(hostname -s)" "$(uname -sr)" "$(uname -m)" "${load:-?}" "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
}

# Cleanup probe: lists live processes whose command line contains <path>, and TMPDIR / /tmp entries that name one of the
# PIDs in <pidfile> or contain "gpx" and are newer than <marker>. Prints one line per leftover; empty output = clean.
qa_leftovers() {
  local path="$1" pidfile="$2" marker="$3" p
  pgrep -fl -- "$path" 2>/dev/null | grep -v -E 'pgrep|qa_leftovers|run-once.sh|run-repeat.sh' | sed 's/^/process: /' || true
  for dir in "${TMPDIR:-/tmp}" /tmp; do
    [ -d "$dir" ] || continue
    if [ -s "$pidfile" ]; then
      while read -r p; do
        [ -n "$p" ] || continue
        find "$dir" -maxdepth 1 -newer "$marker" -name "*[-.]$p[-.]*" 2>/dev/null | sed 's/^/tmpfile(pid): /'
        find "$dir" -maxdepth 1 -newer "$marker" -name "*[-.]$p" 2>/dev/null | sed 's/^/tmpfile(pid): /'
      done < "$pidfile"
    fi
    find "$dir" -maxdepth 1 -newer "$marker" -iname '*gpx*' 2>/dev/null | sed 's/^/tmpfile(gpx): /'
  done | sort -u
}
