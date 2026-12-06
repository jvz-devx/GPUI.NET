#!/usr/bin/env bash
# ./gx publish [Example] [--fast]: Native AOT, Release, osx-arm64 -> artifacts/gx/publish/<Example>/<Example>.
# Gate: fails on a non-zero dotnet exit, on ANY IL2xxx/IL3xxx (trim/AOT) warning, or when the output is not a single arm64
# Mach-O executable. Default rebuilds (--no-incremental) so every analyzer/ILC warning is re-emitted; --fast is incremental
# (a warning from an up-to-date project is then not re-printed, so --fast is not a gate). Record: results/publish/<Example>-<stamp>.json.
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
ex="Showcase"; fast=0; wgpu=""
while [ $# -gt 0 ]; do case "$1" in
  --fast) fast=1 ;;
  --wgpu) wgpu="$2"; shift ;;           # on|off: link the wgpu-native static lib or not (MSBuild property, see below)
  -*) die "publish: unknown option $1" ;;
  *) ex="$1" ;; esac; shift; done
resolve_project "$ex"
# Renderer variants (coord/issues/E-wgpu-build-contract.md): default = the project's own default; --wgpu on|off passes
# -p:$GPX_WGPU_MSBUILD_PROP=true|false and publishes to artifacts/gx/publish/<Example>-wgpu|-nowgpu.
WPROP="${GPX_WGPU_MSBUILD_PROP:-GpxWgpu}"
suffix=""; vprops=()
case "$wgpu" in
  "") ;;
  on) suffix="-wgpu"; vprops=(-p:"$WPROP"=true) ;;
  off) suffix="-nowgpu"; vprops=(-p:"$WPROP"=false) ;;
  *) die "publish: --wgpu on|off" ;;
esac
out="$GX_ART/publish/$ex$suffix"
log="$GX_LOGS/publish-$ex$suffix-$STAMP.log"
rm -rf "$out"; mkdir -p "$out" "$ROOT/results/publish"
props=(-c Release -r osx-arm64 -p:PublishAot=true -p:SelfContained=true -p:TrimmerSingleWarn=false -m:"$GPX_MAXCPU" -nodeReuse:false -nologo ${vprops[@]+"${vprops[@]}"})
note "publish $ex ($([ $fast = 1 ] && echo incremental || echo full)) -> $out"
t0=$(perl -MTime::HiRes=time -e 'printf "%.3f", time')
if [ $fast = 1 ]; then
  "$D" publish "$PROJ" "${props[@]}" -o "$out" 2>&1 | tee "$log"; rc=${PIPESTATUS[0]}
else
  # dotnet publish has no --no-incremental: rebuild first (re-emits every analyzer warning, rewrites the IL so ILC reruns),
  # then publish without building (ILC runs in the publish pipeline).
  "$D" build "$PROJ" "${props[@]}" --no-incremental 2>&1 | tee "$log"; rc=${PIPESTATUS[0]}
  if [ "$rc" = 0 ]; then "$D" publish "$PROJ" "${props[@]}" --no-build -o "$out" 2>&1 | tee -a "$log"; rc=${PIPESTATUS[0]}; fi
fi
t1=$(perl -MTime::HiRes=time -e 'printf "%.3f", time')
secs=$(awk -v a="$t0" -v b="$t1" 'BEGIN{printf "%.2f", b-a}')
grep -E '(warning|error) IL[0-9]{4}' "$log" | sed -E 's/ \[[^]]*\.csproj[^]]*\]$//' | sort -u > "$log.il" || true
grep -E 'ILC: (warning|error)|AOT analysis (warning|error)' "$log" | sort -u >> "$log.il" || true
nwarn=$(grep -c . "$log.il" || true)
ilc=$(grep -c 'Generating native code' "$log" || true)
exe="$out/$ex"
problems=()
[ "$rc" = 0 ] || problems+=("dotnet publish exit $rc")
[ "$nwarn" = 0 ] || problems+=("$nwarn IL/AOT warning lines")
if [ -f "$exe" ]; then
  file -b "$exe" | grep -q 'Mach-O 64-bit executable arm64' || problems+=("$exe is not an arm64 Mach-O executable")
  exe_bytes=$(stat -f %z "$exe")
else
  problems+=("missing $exe"); exe_bytes=0
fi
others=$(cd "$out" 2>/dev/null && find . -type f ! -path "./$ex" ! -path "*.dSYM/*" ! -name "*.dbg" | sed 's:^\./::' | sort)
[ -z "$others" ] || note "publish dir also contains (not packaged): $(echo $others)"
ok=true; [ ${#problems[@]} = 0 ] || ok=false
plist="["; for p in "${problems[@]+"${problems[@]}"}"; do [ "$plist" = "[" ] || plist+=","; plist+="$(json_str "$p")"; done; plist+="]"
printf '%s\n' "$others" > "$log.others"
cat > "$ROOT/results/publish/$ex$suffix-$STAMP.json" <<EOF
{"example":$(json_str "$ex"),"variant":"${suffix#-}","msbuild_variant_props":"${vprops[*]+${vprops[*]}}","stamp":"$STAMP","ok":$ok,"mode":"$([ $fast = 1 ] && echo incremental || echo full)","exit_code":$rc,
 "seconds":$secs,"ilc_ran":$([ "$ilc" -gt 0 ] && echo true || echo false),"il_aot_warnings":$(json_lines_array "$log.il"),
 "exe":$(json_str "artifacts/gx/publish/$ex$suffix/$ex"),"exe_bytes":$exe_bytes,"other_files":$(json_lines_array "$log.others"),
 "problems":$plist,"log":$(json_str "${log#$ROOT/}")}
EOF
if [ "$ok" = true ]; then
  note "publish OK: $exe ($exe_bytes bytes, $secs s, 0 IL/AOT warnings, ILC ran: $([ "$ilc" -gt 0 ] && echo yes || echo no))"
else
  note "publish FAILED: ${problems[*]}"; [ "$nwarn" = 0 ] || cat "$log.il" >&2
  exit 1
fi
