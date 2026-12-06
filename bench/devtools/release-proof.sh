#!/bin/bash
# Run: GPX_AGENT=<you> scripts/locked.sh bench/devtools/release-proof.sh   (agent E)
# DX10 release proof: Native AOT publish of bench/Gpx.DevLoopApp without DevTools (Release default) and with -p:GpxDevTools=true.
# GPX_DEVTOOLS_ART=<dir> puts the publish output there (default artifacts/dx-e). M2-R: also counts the hot-reload hint code
# (HotReloadHints type name, GPX_HOT_RELOAD_HINT / "gained field" literals, ASCII and UTF-16LE) in each binary, with the Debug
# Gpx.dll as its positive control: Release / AOT binaries must have none.
cd "$(dirname "$0")/../.."
D=.tools/dotnet-sdk-11.0.100/dotnet
STAMP=$(date -u +%Y%m%dT%H%M%SZ); OUT="$PWD/results/dx/devtools-release-$STAMP"; mkdir -p "$OUT"
P=bench/Gpx.DevLoopApp/Gpx.DevLoopApp.csproj
# Occurrences of the hot-reload hint markers in a file, as ASCII/UTF-8 and as UTF-16LE (.NET and NativeAOT string literals).
hint_count() { /usr/bin/perl -0777 -ne 'my $n=0; for my $m ("HotReloadHints","GPX_HOT_RELOAD_HINT","gained field") { my $u=join("\0",split(//,$m))."\0"; $n += () = /\Q$m\E/g; $n += () = /\Q$u\E/g; } print $n' "$1" 2>/dev/null || echo 0; }
for v in off on; do
  extra=""; [ $v = on ] && extra="-p:GpxDevTools=true"
  base="${GPX_DEVTOOLS_ART:-$PWD/artifacts/dx-e}"
  art="$base/devtools-art-$v"; pub="$base/devtools-pub-$v"; rm -rf "$pub"
  t0=$(date +%s)
  $D publish $P -c Release -r osx-arm64 -p:PublishAot=true -p:SelfContained=true -p:ArtifactsPath="$art/" $extra -o "$pub" -m:4 -nodeReuse:false -nologo -v:m > "$OUT/publish-$v.log" 2>&1
  rc=$?; t1=$(date +%s)
  exe="$pub/Gpx.DevLoopApp"; dsym="$pub/Gpx.DevLoopApp.dSYM/Contents/Resources/DWARF/Gpx.DevLoopApp"
  ilw=$(grep -cE "warning IL[0-9]{4}" "$OUT/publish-$v.log")
  size=$(stat -f %z "$exe" 2>/dev/null || echo 0)
  s_dev=$(strings -a "$exe" 2>/dev/null | grep -c "Gpx\.DevTools\|InspectorModel\|gpx-devtools-panel")
  s_ins=$(strings -a "$exe" 2>/dev/null | grep -c "DevTools")
  if [ -f "$dsym" ]; then nm_dev=$(nm -a "$dsym" 2>/dev/null | grep -c "DevTools"); nm_all=$(nm -a "$dsym" 2>/dev/null | wc -l | tr -d ' '); else nm_dev=no-dsym; nm_all=0; fi
  nm_exe=$(nm -a "$exe" 2>/dev/null | grep -c "DevTools")
  hints=$(hint_count "$exe")
  deps=$(grep -rl "Gpx.DevTools" "$art/obj/Gpx.DevLoopApp/project.assets.json" 2>/dev/null | wc -l | tr -d ' ')
  echo "$v: rc=$rc secs=$((t1-t0)) exe=$size il_warnings=$ilw strings(Gpx.DevTools|InspectorModel|panel id)=$s_dev strings(DevTools)=$s_ins nm(dSYM DevTools)=$nm_dev of $nm_all symbols nm(exe)=$nm_exe assets_ref=$deps hot_reload_hint_markers=$hints"
  printf '{"variant":"%s","rc":%s,"publish_s":%s,"exe_bytes":%s,"il_warnings":%s,"strings_devtools_markers":%s,"strings_DevTools":%s,"nm_dsym_DevTools":"%s","nm_dsym_symbols":%s,"nm_exe_DevTools":%s,"project_assets_mentions_devtools":%s,"hot_reload_hint_markers":%s}\n' \
    $v $rc $((t1-t0)) $size $ilw $s_dev $s_ins "$nm_dev" $nm_all $nm_exe $deps $hints > "$OUT/$v.json"
done
dbg=$(ls -d artifacts/bin/Gpx/debug*/Gpx.dll 2>/dev/null | head -n1)
if [ -n "$dbg" ]; then pc=$(hint_count "$dbg"); echo "positive control (Debug JIT $dbg): hot_reload_hint_markers=$pc"; printf '{"file":"%s","hot_reload_hint_markers":%s}\n' "$dbg" "$pc" > "$OUT/hints-positive-control.json"; fi
echo "OUT=$OUT"
