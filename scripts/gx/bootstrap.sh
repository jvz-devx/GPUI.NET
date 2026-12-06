#!/usr/bin/env bash
# ./gx bootstrap [--example Counter] [--no-run] [--exit-after-first-frame] [--no-wgpu] [-- <msbuild args>]
# From a clean checkout: fetch the pinned official .NET SDK (scripts/sdk-pin.env: URL + SHA-512), verify, extract into .tools/,
# restore + build the example, open its window. Transcript + timings: results/dx/bootstrap-<stamp>/ (transcript.txt, bootstrap.json).
# Disk guard: refuses to start with < 30 GiB free. An already-downloaded tarball is used ONLY when given explicitly via
# GPX_SDK_TARBALL=<path> (it is SHA-512-verified like a download). Heavy steps (build, app launch) run under scripts/locked.sh;
# in a fresh copy, set GPX_LOCK_FILE=<main checkout>/.locks/heavy.lock to share the main project's lock.
# wgpu: unless --no-wgpu (or GPX_BOOTSTRAP_WGPU=0), runs native/wgpu/fetch.sh (agent W: pinned official wgpu-native release,
# SHA-256-checked, into .tools/wgpu-native/). With --no-wgpu the examples build Metal-only (examples/Directory.Build.targets).
# Arguments after -- go to dotnet build (e.g. -- -p:GpxWgpu=false).
# Needs: macOS arm64, Xcode (clang + Metal toolchain for the native shim), curl, network access to builds.dotnet.microsoft.com,
# api.nuget.org and (wgpu) github.com / objects.githubusercontent.com. Changes nothing outside this checkout (SDK, NuGet caches and dotnet home all live inside it).
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
source "$ROOT/scripts/sdk-pin.env"
example="Counter"; run=1; exit_after=0; wgpu="${GPX_BOOTSTRAP_WGPU:-1}"; msb=()
while [ $# -gt 0 ]; do
  case "$1" in
    --example) example="$2"; shift ;;
    --no-run) run=0 ;;
    --exit-after-first-frame) exit_after=1 ;;
    --no-wgpu) wgpu=0 ;;
    --) shift; msb=("$@"); break ;;
    *) echo "bootstrap: unknown option $1" >&2; exit 2 ;;
  esac; shift
done
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
OUT="$ROOT/results/dx/bootstrap-$STAMP"; mkdir -p "$OUT"
exec > >(tee -a "$OUT/transcript.txt") 2>&1
now() { perl -MTime::HiRes=time -e 'printf "%.3f", time'; }
uptime_ns() { perl -MTime::HiRes=clock_gettime -e 'printf "%.0f", clock_gettime(8)*1e9'; }
T0=$(now)
declare_step_start=""
step() { echo "[$(date -u +%Y-%m-%dT%H:%M:%SZ)] == $*"; }
secs() { awk -v a="$1" -v b="$2" 'BEGIN{printf "%.2f", b-a}'; }
fail() { echo "[$(date -u +%Y-%m-%dT%H:%M:%SZ)] BOOTSTRAP FAILED: $*"; write_json false "$*"; exit 1; }
wgpu_how="skipped (--no-wgpu)"; wgpu_s=null; sdk_how="" ; dl_s=null; verify_s=null; extract_s=null; build_s=null; first_ms=null; renderer=null; sha_ok=null
write_json() {
  cat > "$OUT/bootstrap.json" <<EOF
{"stamp":"$STAMP","ok":$1,"error":"${2:-}","root":"$ROOT","example":"$example","sdk_version":"$GPX_SDK_VERSION",
 "sdk_url":"$GPX_SDK_URL","sdk_sha512_expected":"$GPX_SDK_SHA512","sdk_sha512_ok":$sha_ok,"sdk_source":"$sdk_how",
 "wgpu_native":"$wgpu_how","wgpu_fetch_s":$wgpu_s,"msbuild_args":"${msb[*]+${msb[*]}}",
 "download_s":$dl_s,"verify_s":$verify_s,"extract_s":$extract_s,"restore_build_s":$build_s,
 "first_frame_ms_after_launch":$first_ms,"renderer":$renderer,"total_s":$(secs "$T0" "$(now)")}
EOF
}

step "Gpx bootstrap in $ROOT (macOS $(sw_vers -productVersion), $(uname -m))"
[ "$(uname -s)/$(uname -m)" = "Darwin/arm64" ] || fail "this lane supports macOS arm64 only (got $(uname -s)/$(uname -m))"
free_kib=$(df -Pk "$ROOT" | awk 'NR==2 {print $4}')
echo "disk free: $((free_kib / 1024 / 1024)) GiB"
[ "$free_kib" -ge $((30 * 1024 * 1024)) ] || fail "less than 30 GiB free on the volume of $ROOT; free space first (nothing was changed)"

step "toolchain"
xcode-select -p || fail "Xcode command line tools not found (install Xcode, then run: xcode-select -p)"
xcrun clang --version | head -n1 || fail "xcrun clang unavailable"
if xcrun -sdk macosx -f metal >/dev/null 2>&1 && xcrun -sdk macosx metal --version >/dev/null 2>&1; then
  echo "metal: $(xcrun -sdk macosx metal --version 2>&1 | head -n1)"
else
  fail "Metal toolchain missing (xcrun metal). Install it in Xcode > Settings > Components (Metal Toolchain), then re-run"
fi

step "SDK $GPX_SDK_VERSION ($GPX_SDK_RID)"
SDKDIR="$ROOT/.tools/dotnet-sdk-$GPX_SDK_VERSION"
REC="$ROOT/.tools/dotnet-sdk-$GPX_SDK_VERSION.verified"
if [ -x "$SDKDIR/dotnet" ] && [ "$("$SDKDIR/dotnet" --version 2>/dev/null)" = "$GPX_SDK_VERSION" ]; then
  if [ -f "$REC" ]; then sdk_how="existing .tools (verified earlier: $(head -n1 "$REC"))"; sha_ok=true
  else sdk_how="existing .tools (installed before bootstrap; version checked, tarball hash not recorded)"; fi
  echo "$sdk_how"
else
  mkdir -p "$ROOT/.cache/downloads" "$ROOT/.tools"
  if [ -n "${GPX_SDK_TARBALL:-}" ]; then
    tgz="$GPX_SDK_TARBALL"; sdk_how="explicit tarball GPX_SDK_TARBALL=$tgz"
    [ -f "$tgz" ] || fail "GPX_SDK_TARBALL=$tgz does not exist"
  else
    tgz="$ROOT/.cache/downloads/dotnet-sdk-$GPX_SDK_VERSION-$GPX_SDK_RID.tar.gz"; sdk_how="download $GPX_SDK_URL"
    t=$(now)
    echo "downloading $GPX_SDK_URL"
    curl -fL --proto '=https' --tlsv1.2 --retry 3 --retry-delay 2 -o "$tgz.part" "$GPX_SDK_URL" || { rm -f "$tgz.part"; fail "download failed"; }
    mv "$tgz.part" "$tgz"; dl_s=$(secs "$t" "$(now)")
    echo "downloaded $(stat -f %z "$tgz") bytes in $dl_s s"
  fi
  t=$(now)
  got="$(shasum -a 512 "$tgz" | awk '{print $1}')"; verify_s=$(secs "$t" "$(now)")
  echo "sha512 expected $GPX_SDK_SHA512"
  echo "sha512 actual   $got"
  if [ "$got" != "$GPX_SDK_SHA512" ]; then
    sha_ok=false
    [ -z "${GPX_SDK_TARBALL:-}" ] && rm -f "$tgz"
    fail "SHA-512 mismatch for $tgz"
  fi
  sha_ok=true; echo "sha512 OK"
  t=$(now)
  rm -rf "$SDKDIR.tmp"; mkdir -p "$SDKDIR.tmp"
  tar -xzf "$tgz" -C "$SDKDIR.tmp" || fail "extract failed"
  rm -rf "$SDKDIR"; mv "$SDKDIR.tmp" "$SDKDIR"; extract_s=$(secs "$t" "$(now)")
  printf '%s sha512=%s url=%s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$got" "$GPX_SDK_URL" > "$REC"
  echo "extracted to $SDKDIR in $extract_s s"
fi
source "$ROOT/scripts/env.sh"
"$DOTNET_ROOT/dotnet" --version || fail "dotnet does not run"

if [ "$wgpu" = 1 ]; then
  step "wgpu-native (native/wgpu/fetch.sh: pinned official release, SHA-256 checked)"
  t=$(now)
  "$ROOT/native/wgpu/fetch.sh" || fail "wgpu-native fetch failed (re-run with --no-wgpu for a Metal-only build)"
  wgpu_s=$(secs "$t" "$(now)")
  wgpu_how="$(grep -m1 '^TAG=' "$ROOT/native/wgpu/fetch.sh" | cut -d'"' -f2) osx-arm64, .verified sha256 $(cat "$ROOT"/.tools/wgpu-native/*/osx-arm64/.verified 2>/dev/null | head -n1)"
  echo "wgpu-native: $wgpu_how ($wgpu_s s)"
fi

step "restore + build examples/$example (Debug, JIT; native shim via its MSBuild target)"
proj="$ROOT/examples/$example/$example.csproj"
[ -f "$proj" ] || fail "missing $proj"
t=$(now)
"$ROOT/scripts/locked.sh" "$DOTNET_ROOT/dotnet" build "$proj" -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -v:m ${msb[@]+"${msb[@]}"} || fail "build failed (see transcript)"
build_s=$(secs "$t" "$(now)"); echo "restore+build: $build_s s"
exe="$(ls -d "$ROOT/artifacts/bin/$example"/debug*/"$example" 2>/dev/null | head -n1)"
[ -x "$exe" ] || fail "built app not found under artifacts/bin/$example"

if [ $run = 1 ]; then
  step "open the $example window ($exe)"
  log="$OUT/app-stderr.txt"
  if [ $exit_after = 1 ]; then
    # The spawn time is written once the lock is held, right before exec, so waiting for other agents' work is not counted.
    rm -f "$OUT/spawn_ns"
    GPX_TRACE_STARTUP=1 GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0 GPX_PASTEBOARD_NAME="dev.scratch.gpx.bootstrap.$$" \
      "$ROOT/scripts/locked.sh" /usr/bin/perl -MTime::HiRes=clock_gettime -e 'open(F, ">", shift) or die; printf F "%.0f", clock_gettime(8) * 1e9; close F; exec @ARGV or die' \
      "$OUT/spawn_ns" "$exe" 2> "$log" > "$OUT/app-stdout.txt" &
    apid=$!; disown $apid 2>/dev/null || true   # no "Terminated" job notice when it is killed below
    for _ in $(seq 1 3000); do grep -q 'GPX_FIRST_PRESENT' "$log" 2>/dev/null && break; kill -0 $apid 2>/dev/null || break; sleep 0.1; done
    line="$(grep -m1 'GPX_FIRST_PRESENT' "$log" || true)"
    pkill -TERM -P $apid 2>/dev/null; kill -TERM $apid 2>/dev/null; sleep 1; pkill -KILL -f "$exe" 2>/dev/null || true
    [ -n "$line" ] || fail "no first frame within 60 s (see $log)"
    t_ns="$(echo "$line" | sed -E 's/.*"uptime_ns":([0-9]+).*/\1/')"; spawn="$(cat "$OUT/spawn_ns")"
    first_ms=$(awk -v a="$spawn" -v b="$t_ns" 'BEGIN{printf "%.1f", (b-a)/1e6}')
    renderer="\"$(echo "$line" | sed -E 's/.*"renderer":"([a-z]+)".*/\1/')\""
    echo "first frame presented $first_ms ms after launch (renderer $renderer); app closed"
  else
    echo "close the window (or Cmd-Q) to finish"
    GPX_TRACE_STARTUP=1 "$ROOT/scripts/locked.sh" "$exe" 2> >(tee "$log" >&2) || true
    line="$(grep -m1 'GPX_FIRST_PRESENT' "$log" || true)"
    [ -n "$line" ] && renderer="\"$(echo "$line" | sed -E 's/.*"renderer":"([a-z]+)".*/\1/')\""
  fi
fi
write_json true ""
step "bootstrap OK in $(secs "$T0" "$(now)") s. Next: ./gx doctor, ./gx dev Counter, ./gx test (docs/DEV-LOOP.md)"
echo "record: ${OUT#$ROOT/}/bootstrap.json"
