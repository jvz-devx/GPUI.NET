#!/usr/bin/env bash
# scripts/dev.sh: check prerequisites, build, test, run, publish and self-test the Gpx examples on macOS (Apple silicon).
# It only calls dotnet, Xcode's command-line tools and native/wgpu/fetch.sh. It installs nothing and changes no global
# settings; build output stays in this checkout (artifacts/, out/, .tools/).
#
# Usage: scripts/dev.sh <command> [args]   (scripts/dev.sh help lists the commands)
# Env:   DOTNET  path to the dotnet executable (default: dotnet on PATH)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-dotnet}"
WGPU_TAG="$(cat "$ROOT/native/wgpu/revision")"
RID="osx-arm64"

usage() {
  cat <<'EOF'
usage: scripts/dev.sh <command> [args]

  doctor                       check macOS, Xcode (clang + Metal toolchain), the pinned .NET SDK and wgpu-native; changes nothing
  fetch-wgpu                   build the pinned wgpu-native source into .tools/ (native/wgpu/fetch.sh; SHA-256 checked)
  build                        dotnet build Gpx.slnx (Debug)
  test [Suite [runner args]]   run a catalog suite, passing through e.g. --real-window --list or --results FILE
                               without a suite: --group portable|desktop|soak, --list-suites, --results-dir DIR
                               invalid arguments exit 2; an all-skipped run exits 4
  run <Example> [-- args]      dotnet run an example (Debug, JIT), e.g. scripts/dev.sh run Workbench
  watch <Example> [watch options]
                               dotnet watch an example (Debug, JIT): saved C# edits are applied to the running app (Hot Reload)
  publish <Example> [--no-wgpu]
                               Native AOT Release build into out/<Example>/ (one executable)
  selftest <Example> [--renderer wgpu|metal] [--background]
                               run the published example's built-in self-test; evidence in out/selftest/<Example>-<renderer>/

Renderer: with wgpu-native fetched, examples render with wgpu (on Metal) by default; GPX_RENDERER=metal selects the
built-in Metal renderer. Without fetch-wgpu every build is Metal-only.
EOF
}

die() { echo "dev.sh: $*" >&2; exit 1; }
need_mac() {
  if [ "$(uname -s)" = "Linux" ]; then
    die "this command is macOS-only. On Linux, see docs/DEV-LOOP.md#linux-commands"
  fi
  [ "$(uname -s)" = "Darwin" ] && [ "$(uname -m)" = "arm64" ] || die "this command needs macOS on Apple silicon (arm64)"
}
example_dir() {
  [ -n "${1:-}" ] || die "name an example (folders under examples/, e.g. Counter, ActionsTodo, Workbench)"
  [ -f "$ROOT/examples/$1/$1.csproj" ] || die "no example named '$1' (see examples/)"
}
doctor() {
  local bad=0
  ok()   { printf '  ok    %s\n' "$*"; }
  warn() { printf '  note  %s\n' "$*"; }
  fail() { printf '  FAIL  %s\n' "$*"; bad=1; }
  echo "Gpx doctor (read-only checks)"
  if [ "$(uname -s)" != "Darwin" ] || [ "$(uname -m)" != "arm64" ]; then
    fail "needs macOS on Apple silicon (found $(uname -s) $(uname -m))"
    if [ "$(uname -s)" = "Linux" ]; then
      warn 'On Linux, run from the checkout root: dotnet run --file scripts/gx.cs -- doctor'
    fi
    echo "doctor: fix the FAIL lines above" >&2
    return 1
  fi
  local version; version="$(sw_vers -productVersion 2>/dev/null)" || version=""
  if [ -z "$version" ]; then fail "could not determine the macOS version with sw_vers"
  elif [ "${version%%.*}" -lt 14 ]; then fail "macOS 14 or newer is required (the native shim targets 14.0)"
  else ok "macOS $version on arm64"; fi
  if xcode-select -p >/dev/null 2>&1 && xcrun clang --version >/dev/null 2>&1; then ok "Xcode command-line tools: $(xcode-select -p)"
  else fail "Xcode not found: install Xcode, then run xcode-select --switch /Applications/Xcode.app"; fi
  if xcrun -sdk macosx metal --version >/dev/null 2>&1; then ok "Metal shader compiler: $(xcrun -sdk macosx metal --version 2>&1 | head -n1)"
  else fail "Metal shader compiler not available: install the Metal Toolchain component in Xcode (Settings > Components, or xcodebuild -downloadComponent MetalToolchain)"; fi
  local want; want="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$ROOT/global.json" | head -n1)"
  if ! command -v "$DOTNET" >/dev/null 2>&1; then
    fail ".NET SDK $want not found: install it from https://dotnet.microsoft.com/download/dotnet/11.0 or set DOTNET=/path/to/dotnet"
  else
    local got; got="$(cd "$ROOT" && "$DOTNET" --version 2>/dev/null || true)"
    if [ "$got" = "$want" ]; then ok ".NET SDK $got ($(command -v "$DOTNET"))"
    else fail ".NET SDK $want is pinned in global.json (rollForward disabled), but $(command -v "$DOTNET") resolved '${got:-none}': install SDK $want or set DOTNET"; fi
  fi
  local lib="$ROOT/.tools/wgpu-native/$WGPU_TAG/$RID"
  if [ -f "$lib/.verified" ] && [ -f "$lib/lib/libwgpu_native.a" ]; then ok "wgpu-native $WGPU_TAG present (SHA-256 verified by fetch.sh)"
  else warn "wgpu-native not fetched: builds are Metal-only (optional: scripts/dev.sh fetch-wgpu)"; fi
  local free_gib; free_gib=$(( $(df -Pk "$ROOT" | awk 'NR==2 {print $4}') / 1024 / 1024 ))
  local min_gib="${GPX_MIN_FREE_GIB:-30}"; case "$min_gib" in ''|*[!0-9]*) min_gib=30 ;; esac; min_gib=$((10#$min_gib)); [ "$min_gib" -lt 10 ] && min_gib=10
  if [ "$free_gib" -lt "$min_gib" ]; then warn "${free_gib} GiB free: native/wgpu/fetch.sh refuses to run below ${min_gib} GiB free (GPX_MIN_FREE_GIB, default 30, minimum 10)"; else ok "${free_gib} GiB free"; fi
  [ "$bad" -eq 0 ] && echo "doctor: ready" || { echo "doctor: fix the FAIL lines above" >&2; return 1; }
}

cmd="${1:-help}"; [ $# -gt 0 ] && shift
case "$cmd" in
  help|-h|--help) usage ;;
  doctor) doctor ;;
  fetch-wgpu) need_mac; exec "$ROOT/native/wgpu/fetch.sh" "$RID" ;;
  build) need_mac; cd "$ROOT"; exec "$DOTNET" build Gpx.slnx -c Debug "$@" ;;
  test)
    export GPX_NO_ACTIVATE="${GPX_NO_ACTIVATE:-1}" GPX_PASTEBOARD_NAME="${GPX_PASTEBOARD_NAME:-gpx-dev-test-$$}"
    caller="$(pwd -P)"; cd "$ROOT"
    if [[ $# -gt 0 && "$1" != -* ]]; then
      suite_args=("$1"); shift
      while [ $# -gt 0 ]; do
        option="$1"; shift
        suite_args+=("$option")
        case "$option" in
          --filter|--only|--results|--env-json|--evidence)
            if [[ $# -gt 0 && "$1" != --* && "$1" =~ [^[:space:]] ]]; then
              value="$1"; shift
              if [[ "$option" != --filter && "$value" != /* ]]; then value="$caller/$value"; fi
              suite_args+=("$value")
            fi ;;
        esac
      done
      exec "$DOTNET" run --file scripts/gx.cs -- run-suite "${suite_args[@]}"
    fi
    # Same driver as ./gx test, but keeping the overridable defaults above; relative paths resolve from the caller.
    GPX_BACKGROUND=1 exec "$DOTNET" run --file scripts/gx.cs -- wrapper-test "$caller" "$@" ;;
  run)
    need_mac; example_dir "${1:-}"; ex="$1"; shift
    [ "${1:-}" = "--" ] && shift
    cd "$ROOT"; exec "$DOTNET" run --project "examples/$ex" -c Debug -- "$@" ;;
  watch)
    need_mac; example_dir "${1:-}"; ex="$1"; shift
    cd "$ROOT"; exec "$DOTNET" watch --project "examples/$ex" "$@" ;;
  publish)
    need_mac; example_dir "${1:-}"; ex="$1"; shift
    extra=""
    for a in "$@"; do case "$a" in --no-wgpu) extra="-p:GpxWgpu=false" ;; *) die "unknown option '$a'" ;; esac; done
    cd "$ROOT"
    "$DOTNET" publish "examples/$ex/$ex.csproj" -c Release -r "$RID" -o "out/$ex" $extra
    echo "dev.sh: published out/$ex/$ex" ;;
  selftest)
    need_mac; example_dir "${1:-}"; ex="$1"; shift
    renderer=""; background=0
    while [ $# -gt 0 ]; do
      case "$1" in
        --renderer) [ $# -ge 2 ] || die "--renderer needs wgpu or metal"; renderer="$2"; shift 2 ;;
        --background) background=1; shift ;;
        *) die "unknown option '$1'" ;;
      esac
    done
    exe="$ROOT/out/$ex/$ex"
    [ -x "$exe" ] || die "out/$ex/$ex not found: run scripts/dev.sh publish $ex first"
    outdir="$ROOT/out/selftest/$ex-${renderer:-default}"
    rm -rf "$outdir"; mkdir -p "$outdir"
    [ -n "$renderer" ] && export GPX_RENDERER="$renderer"
    [ "$background" -eq 1 ] && export GPX_NO_ACTIVATE=1
    export GPX_SELFTEST=1 GPX_SELFTEST_OUT="$outdir" GPX_PASTEBOARD_NAME="${GPX_PASTEBOARD_NAME:-gpx-dev-selftest-$$}"
    set +e; "$exe"; rc=$?; set -e
    echo "dev.sh selftest: exit $rc; evidence in out/selftest/$ex-${renderer:-default}/ (selftest.json, PNG captures)"
    exit "$rc" ;;
  *) usage >&2; exit 2 ;;
esac
