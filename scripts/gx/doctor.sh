#!/usr/bin/env bash
# ./gx doctor [--probe|--no-probe]: checks the development environment and prints one line per check (OK/WARN/FAIL).
# SDK (pin vs global.json vs installed, bootstrap SHA record), NuGet cache, Xcode/clang/Metal toolchain, GPU + Metal support
# (system_profiler), native shim build state, disk, shared lock state, and (probe) the renderer actually used by a built
# example: launches it under the lock with GPX_TRACE_STARTUP=1 (window on screen, app not activated: GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0) and reads GPX_FIRST_PRESENT.
# Probe runs by default when a built example exists and the lock is free within 60 s. Writes results/doctor/doctor-<stamp>.{txt,json}.
# Exit 1 if any check FAILs.
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
source "$ROOT/scripts/sdk-pin.env"
probe=auto
for a in "$@"; do case "$a" in --probe) probe=yes ;; --no-probe) probe=no ;; *) die "doctor: unknown option $a" ;; esac; done
OUTD="$ROOT/results/doctor"; mkdir -p "$OUTD"
TXT="$OUTD/doctor-$STAMP.txt"
checks="["; nfail=0
chk() { # status name detail
  printf '%-5s %-22s %s\n' "$1" "$2" "$3" | tee -a "$TXT"
  [ "$checks" = "[" ] || checks+=","
  checks+="{\"status\":\"$1\",\"name\":$(json_str "$2"),\"detail\":$(json_str "$3")}"
  [ "$1" = FAIL ] && nfail=$((nfail + 1)); return 0
}
: > "$TXT"
echo "Gpx doctor $STAMP  root=$ROOT" | tee -a "$TXT"
chk INFO machine "$(sysctl -n hw.model) $(sysctl -n machdep.cpu.brand_string), $(sysctl -n hw.ncpu) CPUs, $(( $(sysctl -n hw.memsize) / 1073741824 )) GiB; macOS $(sw_vers -productVersion) ($(sw_vers -buildVersion)) $(uname -m)"

# SDK
gj="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$ROOT/global.json" | head -n1)"
inst="$("$D" --version 2>/dev/null || echo none)"
if [ "$inst" = "$GPX_SDK_VERSION" ] && [ "$gj" = "$GPX_SDK_VERSION" ]; then chk OK sdk "$inst at $DOTNET_ROOT (pin $GPX_SDK_VERSION, global.json $gj)"
else chk FAIL sdk "installed=$inst pin=$GPX_SDK_VERSION global.json=$gj (run ./gx bootstrap)"; fi
rec="$ROOT/.tools/dotnet-sdk-$GPX_SDK_VERSION.verified"
if [ -f "$rec" ]; then chk OK sdk-sha512 "verified by bootstrap: $(cut -c1-60 "$rec")..."
else chk WARN sdk-sha512 "no bootstrap verification record ($rec): SDK was installed another way"; fi
rt="$("$D" --list-runtimes 2>/dev/null | awk '/Microsoft.NETCore.App/ {print $2}' | tr '\n' ' ')"
chk INFO dotnet-runtimes "${rt:-none}"
if [ -d "$NUGET_PACKAGES/runtime.osx-arm64.microsoft.dotnet.ilcompiler" ]; then
  chk OK nuget-cache "$(du -sk "$NUGET_PACKAGES" | awk '{printf "%.0f MiB", $1/1024}') at ${NUGET_PACKAGES#$ROOT/}; ILCompiler $(ls "$NUGET_PACKAGES/runtime.osx-arm64.microsoft.dotnet.ilcompiler" | tr '\n' ' ')"
else chk WARN nuget-cache "ILCompiler package not restored yet (first ./gx build or publish downloads it from nuget.org)"; fi

# Xcode / toolchain
if xp="$(xcode-select -p 2>/dev/null)"; then chk OK xcode "$xp; $(xcodebuild -version 2>/dev/null | tr '\n' ' ')"; else chk FAIL xcode "xcode-select -p failed"; fi
if cv="$(xcrun clang --version 2>/dev/null | head -n1)"; then chk OK clang "$cv"; else chk FAIL clang "xcrun clang unavailable"; fi
if mv="$(xcrun -sdk macosx metal --version 2>/dev/null | head -n1)"; then chk OK metal-toolchain "$mv"; else chk FAIL metal-toolchain "xcrun metal unavailable (Xcode > Settings > Components > Metal Toolchain)"; fi
sdkp="$(xcrun --sdk macosx --show-sdk-path 2>/dev/null)"; chk INFO macos-sdk "${sdkp:-?} ($(xcrun --sdk macosx --show-sdk-version 2>/dev/null))"

# GPU / Metal (system_profiler is read-only; Apple GPU drivers ship with the OS build)
gpu="$(system_profiler SPDisplaysDataType 2>/dev/null)"
gname="$(echo "$gpu" | awk -F': ' '/Chipset Model/ {print $2; exit}')"
gcores="$(echo "$gpu" | awk -F': ' '/Total Number of Cores/ {print $2; exit}')"
gmetal="$(echo "$gpu" | awk -F': ' '/Metal Support|Metal Family/ {print $2; exit}')"
disp="$(echo "$gpu" | awk -F': ' '/Resolution/ {print $2}' | tr '\n' ';')"
if [ -n "$gmetal" ]; then chk OK gpu "${gname:-?}, ${gcores:-?} cores, ${gmetal}; driver = macOS $(sw_vers -buildVersion); displays: ${disp:-?}"
else chk WARN gpu "${gname:-unknown GPU}: Metal support not reported by system_profiler"; fi

# Native shim (agent A: native/build.sh -> artifacts/native)
lib="$ROOT/artifacts/native/libgpx_native.a"
if [ -f "$lib" ]; then
  newer="$(find "$ROOT/native" -type f \( -name '*.m' -o -name '*.h' -o -name '*.metal' -o -name 'Makefile' \) -newer "$lib" | sed "s:^$ROOT/::" | tr '\n' ' ')"
  nsym="$(nm -gU "$lib" 2>/dev/null | grep -c ' _gpx_' || true)"
  if [ -z "$newer" ]; then chk OK native-shim "${lib#$ROOT/} $(stat -f %z "$lib") B, $nsym gpx_* symbols, built $(date -r "$lib" +%Y-%m-%dT%H:%M:%S)"
  else chk WARN native-shim "stale: sources newer than ${lib#$ROOT/}: $newer (next dotnet build rebuilds it)"; fi
else chk WARN native-shim "not built yet (artifacts/native/libgpx_native.a; built by the first ./gx build)"; fi

# wgpu-native (agent W: native/wgpu/fetch.sh -> .tools/wgpu-native/<tag>/osx-arm64/.verified)
wtag="$(grep -m1 '^TAG=' "$ROOT/native/wgpu/fetch.sh" 2>/dev/null | cut -d'"' -f2)"
wdir="$ROOT/.tools/wgpu-native/$wtag/osx-arm64"
if [ -z "$wtag" ]; then chk WARN wgpu-native "native/wgpu/fetch.sh not found"
elif [ -f "$wdir/.verified" ] && wa="$(find "$wdir" -name libwgpu_native.a -type f | head -n1)" && [ -n "$wa" ]; then
  chk OK wgpu-native "$wtag osx-arm64, sha256 $(cut -c1-16 "$wdir/.verified")…, $(stat -f %z "$wa") B static lib"
else chk WARN wgpu-native "$wtag not fetched: examples build Metal-only (GPX_RENDERER=wgpu unavailable). Fix: native/wgpu/fetch.sh osx-arm64"; fi

# Disk
free_kib=$(df -Pk "$ROOT" | awk 'NR==2 {print $4}')
if [ "$free_kib" -ge $((30 * 1024 * 1024)) ]; then chk OK disk "$((free_kib / 1048576)) GiB free; project $(du -sk "$ROOT" 2>/dev/null | awk '{printf "%.1f GiB", $1/1048576}')"
else chk FAIL disk "$((free_kib / 1048576)) GiB free (< 30 GiB: heavy work refused)"; fi

# Lock
LOCK="${GPX_LOCK_FILE:-$ROOT/.locks/heavy.lock}"
holders="$(ps -A -o pid=,etime=,command= | grep "[l]ockf .*$LOCK" | sed -E 's:/usr/bin/lockf -t [0-9]+ [^ ]+ /usr/bin/nice -n [0-9]+ ::' | cut -c1-160)"
if [ "${GPX_IN_LOCK:-}" = 1 ]; then chk INFO lock "this process already holds the lock (GPX_IN_LOCK=1)"
elif /usr/bin/lockf -s -t 0 "$LOCK" true 2>/dev/null; then chk OK lock "free ($LOCK)"
else chk INFO lock "busy: $(echo "$holders" | wc -l | tr -d ' ') lockf process(es) holding/waiting: $(echo "$holders" | head -n 3 | tr '\n' '|')"; fi

# Renderer probe
exe=""
for ex in Counter Showcase; do e="$(ls -d "$ROOT/artifacts/bin/$ex"/debug*/"$ex" 2>/dev/null | head -n1)"; [ -x "$e" ] && { exe="$e"; break; }; done
if [ "$probe" = no ]; then chk INFO renderer "probe skipped (--no-probe)"
elif [ -z "$exe" ]; then chk WARN renderer "no built example to probe (./gx build first)"
else
  plog="$OUTD/doctor-$STAMP-probe.txt"
  GPX_LOCK_TIMEOUT=60 GPX_TRACE_STARTUP=1 GPX_DIAG=1 GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0 GPX_PASTEBOARD_NAME="dev.scratch.gpx.doctor.$$" \
    "$ROOT/scripts/locked.sh" /bin/bash -c '"$1" 2>"$2" >/dev/null & p=$!; for i in $(seq 1 300); do grep -q GPX_FIRST_PRESENT "$2" && break; kill -0 $p 2>/dev/null || break; sleep 0.1; done; kill -TERM $p 2>/dev/null; sleep 1; kill -KILL $p 2>/dev/null; true' _ "$exe" "$plog"
  line="$(grep -m1 GPX_FIRST_PRESENT "$plog" 2>/dev/null)"
  diag="$(grep -m1 GPX_DIAG "$plog" 2>/dev/null | cut -c1-300)"
  if [ -n "$line" ]; then
    r="$(echo "$line" | sed -E 's/.*"renderer":"([a-z]+)".*/\1/')"
    # OK for any hardware renderer (metal or wgpu); WARN when the adapter is a software one.
    echo "$diag" | grep -q '"software":true' && st=WARN || st=OK
    chk "$st" renderer "$(basename "$exe") presented its first frame with renderer=$r ${diag:+; $diag}"
  else chk WARN renderer "probe of ${exe#$ROOT/} printed no GPX_FIRST_PRESENT within 30 s (or lock busy); see ${plog#$ROOT/}"; fi
fi
ok=true; [ $nfail = 0 ] || ok=false
printf '{"stamp":"%s","ok":%s,"root":%s,"checks":%s]}\n' "$STAMP" "$ok" "$(json_str "$ROOT")" "$checks" > "$OUTD/doctor-$STAMP.json"
echo "doctor: $([ $nfail = 0 ] && echo OK || echo "$nfail FAIL") -> results/doctor/doctor-$STAMP.{txt,json}"
[ $nfail = 0 ]
