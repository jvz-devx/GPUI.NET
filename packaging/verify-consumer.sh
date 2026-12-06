#!/usr/bin/env bash
# packaging/verify-consumer.sh — clean-consumer check of the local Gpx NuGet packages (lane N; round 2: lane N2).
#
# Builds packaging/consumer/app as a brand-new "dotnet new console" project OUTSIDE the source tree that references only the
# packages in a local folder feed (+ nuget.org for .NET runtime packs / ILCompiler), with an isolated NuGet cache and an env -i
# style minimal environment. Then: JIT build -> self-tests -> Native AOT publish -> self-tests of the AOT binary -> checks.
# Repeats everything from scratch --runs times (default 2) and compares the runs.
#
#   packaging/verify-consumer.sh [--feed DIR] [--sdk DIR] [--work DIR] [--rid RID] [--runs N] [--version V]
#                                [--forbid PATH]... [--no-window] [--no-uitests] [--results DIR]
#
# Defaults (when run from a checkout): feed artifacts/packages, sdk .tools/dotnet-sdk-11.0.100, work <checkout>/../work,
# rid = host (osx-arm64 | linux-x64 | win-x64), forbid = the checkout path, results results/<GPX_AGENT, default N2>/consumer-<stamp>/.
# Self-tests: headless (every OS); real window with GPX_RENDERER=metal and =wgpu (macOS; background window, GPX_NO_ACTIVATE=1);
# real window, frames only (Linux/Windows). Exit 0 only when every step and check of every run passed.
# Round 2 (N2): a second consumer project, a test project made with "dotnet new console" + "dotnet add package Gpx.Testing" +
# "dotnet add reference" to the app, runs packaging/consumer/uitests (headless locator + click + assert); the app's restore graph and
# its Native AOT binary must contain no Gpx.Testing.
#
# Host status: written and run on macOS arm64. The Linux and Windows (Git Bash) branches are UNVERIFIED and superseded: on Windows and
# Linux run packaging/verify-consumer.cs (lane N3: same checks, needs only the .NET SDK; no bash/perl). "--net" as the FIRST option
# runs that .NET verifier here instead (under the same lock), passing the remaining options through.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
if [ "${GPX_IN_LOCK:-}" != "1" ] && [ "${GPX_NO_LOCK:-}" != "1" ] && [ -x "$ROOT/scripts/locked.sh" ]; then
  GPX_AGENT="${GPX_AGENT:-N2}" exec "$ROOT/scripts/locked.sh" "$0" "$@"
fi
if [ "${1:-}" = "--net" ]; then
  shift
  DN_RUN="$ROOT/.tools/dotnet-sdk-11.0.100/dotnet"; [ -x "$DN_RUN" ] || DN_RUN=dotnet
  exec "$DN_RUN" run --file "$HERE/verify-consumer.cs" -- "$@"
fi

case "$(uname -s)" in
  Darwin) OS=mac ;; Linux) OS=linux ;; MINGW*|MSYS*|CYGWIN*) OS=windows ;; *) echo "verify-consumer: unsupported host $(uname -s)" >&2; exit 2 ;;
esac
case "$OS-$(uname -m)" in
  mac-arm64) HOST_RID=osx-arm64 ;; mac-x86_64) HOST_RID=osx-x64 ;; linux-x86_64) HOST_RID=linux-x64 ;; linux-aarch64) HOST_RID=linux-arm64 ;; *) HOST_RID=win-x64 ;;
esac

FEED="$ROOT/artifacts/packages"; SDK="$ROOT/.tools/dotnet-sdk-11.0.100"; WORK="$(cd "$ROOT/.." && pwd)/work"
RID="$HOST_RID"; RUNS=2; VERSION=""; FORBID=("$ROOT"); WINDOW=1; RESULTS=""; UITESTS=1
while [ $# -gt 0 ]; do
  case "$1" in
    --feed) FEED="$2"; shift ;; --sdk) SDK="$2"; shift ;; --work) WORK="$2"; shift ;; --rid) RID="$2"; shift ;;
    --runs) RUNS="$2"; shift ;; --version) VERSION="$2"; shift ;; --forbid) FORBID+=("$2"); shift ;;
    --no-window) WINDOW=0 ;; --no-uitests) UITESTS=0 ;; --results) RESULTS="$2"; shift ;;
    *) echo "verify-consumer: unknown option $1" >&2; exit 2 ;;
  esac; shift
done
FEED="$(cd "$FEED" && pwd)"; SDK="$(cd "$SDK" && pwd)"
if [ -z "$VERSION" ]; then
  VERSION="$(cd "$FEED" && ls Gpx.0.*.nupkg 2>/dev/null | sed -E 's/^Gpx\.(.*)\.nupkg$/\1/' | head -n1)"
  [ -n "$VERSION" ] || { echo "verify-consumer: no Gpx.<version>.nupkg in $FEED" >&2; exit 2; }
fi
case "$VERSION" in *-local*) ;; *) echo "verify-consumer: refusing non -local version $VERSION" >&2; exit 2 ;; esac
EXE=""; [ "$OS" = windows ] && EXE=".exe"
SDK_VERSION="$(sed -n 's/.*"version": *"\([0-9.]*\)".*/\1/p' "$ROOT/global.json" 2>/dev/null | head -n1)"; SDK_VERSION="${SDK_VERSION:-11.0.100}"

mkdir -p "$WORK"
free_kb=$(df -Pk "$WORK" | awk 'NR==2 {print $4}')
if [ "$free_kb" -lt $((30 * 1024 * 1024)) ]; then echo "verify-consumer: refusing, only $((free_kb / 1024 / 1024)) GiB free (need >= 30 GiB)" >&2; exit 3; fi

STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
RESULTS="${RESULTS:-$ROOT/results/${GPX_AGENT:-N2}/consumer-$STAMP}"; mkdir -p "$RESULTS"
SUMMARY="$RESULTS/summary.txt"; : > "$SUMMARY"
say() { echo "[consumer] $*" | tee -a "$SUMMARY" >&2; }
say "stamp $STAMP host $OS/$HOST_RID rid $RID version $VERSION runs $RUNS feed $FEED sdk $SDK work $WORK"

PACKAGES=(Gpx.Kit Gpx.Renderer.Wgpu Gpx.Platform.Headless Gpx.Platform.Mac Gpx.Platform.Windows Gpx.Platform.Linux)

# Time limit for app runs: perl alarm (perl ships with macOS, Linux distros and Git for Windows); SIGALRM kills the app.
TO=(perl -e 'alarm shift; exec @ARGV or die "exec: $!"' 120)

run_one() {
  local i="$1" W="$WORK/consumer-$STAMP-r$1"
  local R="$RESULTS/r$i"; mkdir -p "$R"
  local L="$W/logs"; mkdir -p "$W/feed" "$W/home" "$W/tmp" "$W/nuget" "$W/nuget-http" "$L"
  local fails=0 steps=""
  step() { local name="$1" rc="$2"; steps="$steps{\"step\":\"$name\",\"exit\":$rc},"; if [ "$rc" = 0 ]; then say "r$i ok   $name"; else say "r$i FAIL $name (exit $rc)"; fails=$((fails+1)); fi; }
  check() { local name="$1" ok="$2" detail="$3"; steps="$steps{\"check\":\"$name\",\"ok\":$ok},"; if [ "$ok" = true ]; then say "r$i ok   $name: $detail"; else say "r$i FAIL $name: $detail"; fails=$((fails+1)); fi; }

  cp "$FEED"/Gpx*.nupkg "$W/feed/"
  # The SDK is used from a private copy so no output can point back into the checkout (APFS clone on macOS: no extra disk).
  local DN="$SDK"
  case "$OS" in
    mac) cp -cR "$SDK" "$W/sdk"; DN="$W/sdk" ;;
    linux) cp -a --reflink=auto "$SDK" "$W/sdk"; DN="$W/sdk" ;;
  esac
  cat > "$W/nuget.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="gpx-local" value="$W/feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="gpx-local"><package pattern="Gpx" /><package pattern="Gpx.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
EOF
  printf '{\n  "sdk": { "version": "%s", "rollForward": "disable", "allowPrerelease": false }\n}\n' "$SDK_VERSION" > "$W/global.json"

  # env -i style environment: nothing from the caller except what is listed here.
  local -a ENVV=(HOME="$W/home" TMPDIR="$W/tmp" PATH="$DN:/usr/bin:/bin:/usr/sbin:/sbin" DOTNET_ROOT="$DN" DOTNET_CLI_HOME="$W/home"
    NUGET_PACKAGES="$W/nuget" NUGET_HTTP_CACHE_PATH="$W/nuget-http" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 DOTNET_MULTILEVEL_LOOKUP=0 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=1 DOTNET_CLI_UI_LANGUAGE=en LANG=C LC_ALL=C)
  [ "$OS" = windows ] && ENVV+=(SYSTEMROOT="${SYSTEMROOT:-C:\\Windows}" WINDIR="${WINDIR:-C:\\Windows}" TEMP="$W/tmp" TMP="$W/tmp" USERPROFILE="$W/home" PATH="$DN:/usr/bin:/bin:${SYSTEMROOT:-/c/Windows}/System32")
  E() { (cd "$W" && env -i "${ENVV[@]}" "$@"); }
  local DOTNET="$DN/dotnet$EXE"

  set +e
  E "$DOTNET" --version > "$L/sdk-version.txt" 2>&1; step sdk-version $?
  check sdk-pinned "$([ "$(tr -d '\r' < "$L/sdk-version.txt" | tail -n1)" = "$SDK_VERSION" ] && echo true || echo false)" "dotnet --version = $(tail -n1 "$L/sdk-version.txt")"
  E "$DOTNET" new console -n GpxConsumer -o app > "$L/new.log" 2>&1; step "dotnet new console" $?
  for p in "${PACKAGES[@]}"; do
    E "$DOTNET" add app/GpxConsumer.csproj package "$p" --version "$VERSION" >> "$L/add-package.log" 2>&1; step "dotnet add package $p" $?
  done
  rm -f "$W/app/Program.cs"; cp "$HERE/consumer/app/"*.cs "$W/app/"
  # Consumer settings (instead of editing the template csproj); also stops MSBuild from importing any Directory.Build.* above $W/app.
  cat > "$W/app/Directory.Build.props" <<'EOF'
<Project>
  <PropertyGroup>
    <PublishAot>true</PublishAot>
    <InvariantGlobalization>true</InvariantGlobalization>
    <GpxConsumerOs Condition="'$(GpxConsumerOs)' == '' and $([MSBuild]::IsOSPlatform('OSX'))">mac</GpxConsumerOs>
    <GpxConsumerOs Condition="'$(GpxConsumerOs)' == '' and $([MSBuild]::IsOSPlatform('Windows'))">windows</GpxConsumerOs>
    <GpxConsumerOs Condition="'$(GpxConsumerOs)' == ''">linux</GpxConsumerOs>
    <DefineConstants Condition="'$(GpxConsumerOs)' == 'mac'">$(DefineConstants);GPX_MAC</DefineConstants>
    <DefineConstants Condition="'$(GpxConsumerOs)' == 'windows'">$(DefineConstants);GPX_WINDOWS</DefineConstants>
    <DefineConstants Condition="'$(GpxConsumerOs)' == 'linux'">$(DefineConstants);GPX_LINUX</DefineConstants>
  </PropertyGroup>
</Project>
EOF
  echo '<Project />' > "$W/app/Directory.Build.targets"
  cp "$W/app/GpxConsumer.csproj" "$R/GpxConsumer.csproj"

  # JIT build (RID-less, framework-dependent) + self-tests.
  E "$DOTNET" build app -c Release -m:4 -nodeReuse:false > "$L/build.log" 2>&1; step "dotnet build (JIT)" $?
  local jit="$W/app/bin/Release/net11.0/GpxConsumer$EXE"
  run_selftests() {  # $1 label, $2 exe
    E "${TO[@]}" "$2" --self-test --headless --out "$W/selftest-$1-headless.json" > "$L/run-$1-headless.log" 2>&1; step "$1 self-test headless" $?
    if [ "$WINDOW" = 1 ]; then
      if [ "$OS" = mac ]; then
        for rr in metal wgpu; do
          E GPX_NO_ACTIVATE=1 GPX_RENDERER=$rr "${TO[@]}" "$2" --self-test --out "$W/selftest-$1-window-$rr.json" > "$L/run-$1-window-$rr.log" 2>&1
          step "$1 self-test window $rr" $?
        done
      else
        E GPX_NO_ACTIVATE=1 DISPLAY="${DISPLAY:-}" WAYLAND_DISPLAY="${WAYLAND_DISPLAY:-}" XDG_RUNTIME_DIR="${XDG_RUNTIME_DIR:-}" "${TO[@]}" "$2" --self-test --out "$W/selftest-$1-window.json" > "$L/run-$1-window.log" 2>&1
        step "$1 self-test window" $?
      fi
    fi
  }
  run_selftests jit "$jit"
  for j in "$W"/selftest-jit-*.json; do [ -f "$j" ] && { grep -q '"nativeAot": "false"' "$j" && check "$(basename "$j" .json) ran on JIT" true "nativeAot=false" || check "$(basename "$j" .json) ran on JIT" false "nativeAot fact not false"; }; done

  # Compile check of the other platform branches against the packages (no run).
  if [ "$OS" = mac ]; then
    for os in windows linux; do
      E "$DOTNET" build app -c Release -m:4 -nodeReuse:false --no-restore -p:GpxConsumerOs=$os -p:IntermediateOutputPath=obj/cc-$os/ -p:OutputPath=bin/cc-$os/ > "$L/build-compilecheck-$os.log" 2>&1
      step "compile check GPX_$(echo $os | tr a-z A-Z) branch" $?
    done
  fi

  # Native AOT publish + self-tests.
  E "$DOTNET" publish app -c Release -r "$RID" -m:4 -nodeReuse:false -o "$W/publish" > "$L/publish.log" 2>&1; step "dotnet publish (Native AOT $RID)" $?
  local aot="$W/publish/GpxConsumer$EXE"
  run_selftests aot "$aot"
  for j in "$W"/selftest-aot-*.json; do [ -f "$j" ] && { grep -q '"nativeAot": "true"' "$j" && check "$(basename "$j" .json) ran Native AOT" true "nativeAot=true" || check "$(basename "$j" .json) ran Native AOT" false "nativeAot fact not true"; }; done

  # Gpx.Testing (dev/test-only) from a separate test project, the way a consumer adds UI tests: dotnet new console, dotnet add package
  # Gpx.Testing, dotnet add reference to the app; then packaging/consumer/uitests (headless: locator + click + assert). Runs after the
  # app's Native AOT publish; the app never references Gpx.Testing (checked below on its restore graph and its AOT binary).
  if [ "$UITESTS" = 1 ]; then
    E "$DOTNET" new console -n GpxConsumer.UiTests -o uitests > "$L/uitests-new.log" 2>&1; step "dotnet new console (uitests)" $?
    E "$DOTNET" add uitests/GpxConsumer.UiTests.csproj package Gpx.Testing --version "$VERSION" > "$L/uitests-add.log" 2>&1; step "dotnet add package Gpx.Testing (uitests)" $?
    E "$DOTNET" add uitests/GpxConsumer.UiTests.csproj reference app/GpxConsumer.csproj >> "$L/uitests-add.log" 2>&1; step "dotnet add reference app (uitests)" $?
    rm -f "$W/uitests/Program.cs"; cp "$HERE/consumer/uitests/"*.cs "$W/uitests/"
    printf '<Project>\n  <PropertyGroup>\n    <InvariantGlobalization>true</InvariantGlobalization>\n  </PropertyGroup>\n</Project>\n' > "$W/uitests/Directory.Build.props"
    echo '<Project />' > "$W/uitests/Directory.Build.targets"
    cp "$W/uitests/GpxConsumer.UiTests.csproj" "$R/GpxConsumer.UiTests.csproj"
    E "$DOTNET" build uitests -c Release -m:4 -nodeReuse:false > "$L/uitests-build.log" 2>&1; step "dotnet build (uitests, JIT)" $?
    E GPX_NO_ACTIVATE=1 "${TO[@]}" "$W/uitests/bin/Release/net11.0/GpxConsumer.UiTests$EXE" "$W/uitests-artifacts" > "$L/uitests-run.log" 2>&1; step "uitests run (Gpx.Testing, headless)" $?
    local ut; ut="$(grep -E '^== GpxConsumer.UiTests:' "$L/uitests-run.log" | tail -n1)"
    check "Gpx.Testing consumer tests: 3 passed, 0 failed" "$([ "$ut" = "== GpxConsumer.UiTests: 3 passed, 0 failed" ] && echo true || echo false)" "${ut:-no summary line}"
  fi
  set -e

  # Checks.
  # Every line that says "warning" in the build/publish logs is kept; coded compiler/IL/AOT/NuGet warnings must be 0. Uncoded tool
  # warnings (e.g. dsymutil about objects inside Microsoft's NativeAOT runtime archives) are listed, not failed.
  local wall wcoded wother
  wall="$(cat "$L/build.log" "$L/publish.log" "$L"/build-compilecheck-*.log "$L"/uitests-build.log 2>/dev/null | grep -i 'warning' | grep -vE '^ *[0-9]+ Warning\(s\)' | sed -E 's/ \[[^]]*\]$//' | sort -u || true)"
  wcoded="$(echo "$wall" | grep -E 'warning [A-Z]+[0-9]+' || true)"
  wother="$(echo "$wall" | grep -vE 'warning [A-Z]+[0-9]+' | grep . || true)"
  echo "$wcoded" > "$L/warnings.txt"; echo "$wother" > "$L/warnings-tool-uncoded.txt"
  local nil; nil="$(echo "$wcoded" | grep -cE 'warning (IL[0-9]{4}|IL[0-9]{3}|AOT[0-9]+)' || true)"
  check "0 coded warnings (CS/IL/AOT/NU/MSB) in build + compile checks + Native AOT publish + uitests build" "$([ -z "$wcoded" ] && echo true || echo false)" "$(echo -n "$wcoded" | grep -c . || true) coded lines, IL/AOT: $nil"
  [ -n "$wother" ] && say "r$i info uncoded tool warnings ($(echo "$wother" | grep -c .)): $(echo "$wother" | sed -E 's/^ +//' | cut -c1-160 | head -n 3 | tr '\n' '|')"
  [ -f "$aot" ] && check "aot binary exists" true "$(wc -c < "$aot" | tr -d ' ') bytes" || check "aot binary exists" false "$aot missing"
  (cd "$W/publish" 2>/dev/null && find . -maxdepth 1 ! -name . | sed 's|^\./||' | sort) > "$L/publish-files.txt" || true
  local extra; extra="$(grep -vE "^GpxConsumer$EXE$|^GpxConsumer(\.dSYM|\.dbg|\.pdb)$" "$L/publish-files.txt" || true)"
  check "publish output is the executable only" "$([ -z "$extra" ] && echo true || echo false)" "files: $(tr '\n' ' ' < "$L/publish-files.txt")"
  if [ "$OS" = mac ] && [ -f "$aot" ]; then
    otool -L "$aot" | tail -n +2 | awk '{print $1}' > "$L/otool-L.txt"
    local nonsys; nonsys="$(grep -vE '^(/usr/lib/|/System/Library/)' "$L/otool-L.txt" || true)"
    check "AOT binary links system libraries only (otool -L)" "$([ -z "$nonsys" ] && echo true || echo false)" "$(wc -l < "$L/otool-L.txt" | tr -d ' ') deps${nonsys:+, non-system: $nonsys}"
  elif [ "$OS" = linux ] && [ -f "$aot" ]; then
    ldd "$aot" > "$L/ldd.txt" 2>&1 || true; say "r$i info ldd: $(awk '{print $1}' "$L/ldd.txt" | tr '\n' ' ')"
  fi
  # No path of the source checkout anywhere in the consumer's restore/build output or binaries.
  for f in "${FORBID[@]}"; do
    local hits; hits="$(LC_ALL=C grep -r -l -a -F -- "$f" "$W/app/obj" "$W/app/bin" "$W/publish" "$W/uitests/obj" "$W/uitests/bin" 2>/dev/null || true)"
    check "no '$f' in obj/ (project.assets.json, nuget.g.*), bin/, publish/ (app + uitests)" "$([ -z "$hits" ] && echo true || echo false)" "${hits:-0 files}"
  done
  check "restore sources = the copied local feed + nuget.org only" \
    "$(grep -q "\"$W/feed\"" "$W/app/obj/project.assets.json" && ! grep -qF "\"$FEED\"" "$W/app/obj/project.assets.json" && echo true || echo false)" \
    "$(tr -d '\n ' < "$W/app/obj/project.assets.json" | grep -oE '"sources":\{[^}]*\}' | head -n1)"
  grep -oE '"Gpx[A-Za-z.]*/[^"]+"' "$W/app/obj/project.assets.json" | sort -u > "$L/resolved-gpx.txt" || true
  check "resolved Gpx packages are all $VERSION" "$( [ -s "$L/resolved-gpx.txt" ] && ! grep -v "/$VERSION\"" "$L/resolved-gpx.txt" >/dev/null && echo true || echo false)" "$(tr '\n' ' ' < "$L/resolved-gpx.txt")"
  # Dev/test-only packages must not reach the app: not in its restore graph, not in its Native AOT binary.
  local appdev; appdev="$(grep -o -E '"Gpx\.(DevTools|Testing)/[^"]*"' "$W/app/obj/project.assets.json" 2>/dev/null | sort -u | tr '\n' ' ' || true)"
  check "app restore graph (project.assets.json) has no Gpx.DevTools / Gpx.Testing" "$([ -z "$appdev" ] && echo true || echo false)" "${appdev:-none}"
  if [ "$UITESTS" = 1 ]; then
    local utres; utres="$(grep -o -E '"Gpx\.Testing/[^"]*"' "$W/uitests/obj/project.assets.json" 2>/dev/null | sort -u | tr '\n' ' ' || true)"
    check "uitests resolved Gpx.Testing $VERSION from the local feed" "$([ "$utres" = "\"Gpx.Testing/$VERSION\" " ] && grep -q "\"$W/feed\"" "$W/uitests/obj/project.assets.json" && echo true || echo false)" "${utres:-none}"
    local uttest; uttest="$(LC_ALL=C grep -a -c -E 'Gpx\.Testing' "$W/uitests/bin/Release/net11.0/GpxConsumer.UiTests.dll" 2>/dev/null || true)"
    check "positive control: the uitests assembly does reference Gpx.Testing" "$([ "${uttest:-0}" -gt 0 ] && echo true || echo false)" "${uttest:-0} matching lines"
  fi
  local dev; dev="$(LC_ALL=C grep -a -o -E 'Gpx\.(DevTools|Testing)|UiSession|LocatorAssertions|ActionabilityTimeoutException' "$aot" 2>/dev/null | sort -u | tr '\n' ' ' || true)"
  check "AOT binary contains no Gpx.DevTools / Gpx.Testing (names + UiSession/LocatorAssertions/ActionabilityTimeoutException)" "$([ -z "$dev" ] && echo true || echo false)" "${dev:-none found}"
  # Package hashes as restored (for run-to-run comparison).
  (cd "$W/nuget" && find gpx* -name '*.nupkg.sha512' | sort | while read -r s; do echo "$s $(cat "$s")"; done) > "$L/restored-sha512.txt" 2>/dev/null || true
  [ -f "$aot" ] && (shasum -a 256 "$aot" 2>/dev/null || sha256sum "$aot") | awk '{print $1}' > "$L/aot-sha256.txt" || true

  cp "$L"/*.txt "$L"/*.log "$R/" 2>/dev/null || true
  cp "$W"/selftest-*.json "$R/" 2>/dev/null || true
  [ -d "$W/uitests-artifacts" ] && (cd "$W" && find uitests-artifacts -type f | sort) > "$R/uitests-artifacts.txt" || true
  for j in "$W"/selftest-*.json; do [ -f "$j" ] && say "r$i selftest $(basename "$j" .json): ok=$(sed -n 's/.*"ok": \([a-z]*\),.*/\1/p' "$j" | head -n1) $(sed -n 's/.*"passed": \([0-9]*\).*/\1/p' "$j")/$(sed -n 's/.*"total": \([0-9]*\).*/\1/p' "$j") checks, nativeAot=$(sed -n 's/.*"nativeAot": "\(.*\)".*/\1/p' "$j") renderer=$(sed -n 's/.*"renderer": "\(.*\)".*/\1/p' "$j" | head -n1)"; done
  printf '{"run":%d,"work":"%s","failures":%d,"items":[%s]}\n' "$i" "$W" "$fails" "${steps%,}" > "$R/result.json"
  say "r$i done: $fails failure(s); work dir $W"
  return $fails
}

total=0
for i in $(seq 1 "$RUNS"); do
  if run_one "$i"; then rc=0; else rc=$?; fi
  total=$((total + rc))
done

# Reproducibility across runs (each run started from an empty NuGet cache and a fresh project).
REPRO=""; AOTSAME=""
if [ "$RUNS" -ge 2 ]; then
  for f in restored-sha512.txt resolved-gpx.txt publish-files.txt warnings.txt; do
    same=true; for i in $(seq 2 "$RUNS"); do cmp -s "$RESULTS/r1/$f" "$RESULTS/r$i/$f" || same=false; done
    say "repro: $f identical across $RUNS runs: $same"; [ "$same" = true ] || total=$((total + 1))
    REPRO="$REPRO\"$f\":$same,"
  done
  same=true; for i in $(seq 2 "$RUNS"); do cmp -s "$RESULTS/r1/aot-sha256.txt" "$RESULTS/r$i/aot-sha256.txt" || same=false; done
  say "repro (info): AOT executable byte-identical across runs: $same (not required: the work dir path differs per run)"
  AOTSAME=",\"aotIdentical\":$same"
fi
# Same verdict keys as packaging/verify-consumer.cs (N3), so "--compare" can diff the two implementations.
printf '{"stamp":"%s","host":"%s","rid":"%s","version":"%s","runs":%d,"failures":%d,"verdict":"%s","implementation":"bash","repro":{%s}%s}\n' \
  "$STAMP" "$OS/$HOST_RID" "$RID" "$VERSION" "$RUNS" "$total" "$([ "$total" = 0 ] && echo OK || echo FAIL)" "${REPRO%,}" "$AOTSAME" > "$RESULTS/summary.json"
if [ "$total" = 0 ]; then say "verify-consumer: OK ($RUNS runs) -> $RESULTS"; else say "verify-consumer: $total failure(s) -> $RESULTS"; exit 1; fi
