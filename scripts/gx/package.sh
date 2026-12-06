#!/usr/bin/env bash
# ./gx package [Example] [--fast] [--no-publish] [--no-dmg] [--wgpu on|off] [--seal|--no-seal]  (variant dirs: artifacts/gx/package-wgpu|-nowgpu/)
# Native AOT publish (scripts/gx/publish.sh) -> artifacts/gx/package/<Example>.app + <Example>-<version>-osx-arm64.dmg.
# Bundle: Contents/Info.plist (packaging/Info.plist.in), Contents/PkgInfo, Contents/MacOS/<Example> (the ONLY executable).
# Signing: ad-hoc bundle seal by default (codesign --force --sign - --timestamp=none, then codesign -v --strict must pass; lead
# decision 2026-12-06 01:02). --no-seal / GPX_PACKAGE_SEAL=0 keeps the linker's ad-hoc signature. No identities, no keychain, no
# notarization, no Gatekeeper changes.
# Checks (any failure -> exit 1): plist lint, one Mach-O arm64 exe, no .dll/.dylib/libcoreclr/libclrjit in the bundle,
# only system dylib deps (otool -L), ad-hoc signature present, hdiutil verify, mounted DMG exe == bundle exe.
# Record: results/package/<Example>-<stamp>.json.
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
ex="Showcase"; fast=(); publish=1; dmg=1; wgpu=(); suffix=""; seal="${GPX_PACKAGE_SEAL:-1}"
while [ $# -gt 0 ]; do case "$1" in
  --fast) fast=(--fast) ;; --no-publish) publish=0 ;; --no-dmg) dmg=0 ;; --seal) seal=1 ;; --no-seal) seal=0 ;;
  --wgpu) wgpu=(--wgpu "$2"); case "$2" in on) suffix="-wgpu" ;; off) suffix="-nowgpu" ;; *) die "package: --wgpu on|off" ;; esac; shift ;;
  -*) die "package: unknown option $1" ;;
  *) ex="$1" ;; esac; shift; done
if [ $publish = 1 ]; then "$S/publish.sh" "$ex" ${fast[@]+"${fast[@]}"} ${wgpu[@]+"${wgpu[@]}"} || die "publish failed; not packaging"; fi
exe="$GX_ART/publish/$ex$suffix/$ex"
[ -f "$exe" ] || die "missing $exe (run ./gx publish $ex ${wgpu[*]+${wgpu[*]}})"
pkg="$GX_ART/package$suffix"; app="$pkg/$ex.app"
mkdir -p "$pkg" "$ROOT/results/package"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp "$exe" "$app/Contents/MacOS/$ex"
lower="$(echo "$ex" | tr '[:upper:]' '[:lower:]' | tr -c 'a-z0-9.\n-' '-')"
bundle_id="dev.scratch.gpx.$lower"
minos="$(otool -l "$exe" | awk '/LC_BUILD_VERSION/{f=1} f && $1=="minos" {print $2; exit}')"
minos="${minos:-14.0}"
sed -e "s/@NAME@/$ex/g" -e "s/@BUNDLE_ID@/$bundle_id/g" -e "s/@VERSION@/$GPX_VERSION/g" -e "s/@BUILD@/$GPX_VERSION/g" \
    -e "s/@MINOS@/$minos/g" "$ROOT/packaging/Info.plist.in" | grep -v '^<!-- Template' > "$app/Contents/Info.plist"
printf 'APPL????' > "$app/Contents/PkgInfo"

problems=()
plutil -lint -s "$app/Contents/Info.plist" || problems+=("Info.plist lint failed")
nexe=$(find "$app/Contents/MacOS" -type f | wc -l | tr -d ' ')
[ "$nexe" = 1 ] || problems+=("Contents/MacOS has $nexe files, expected 1")
archs="$(lipo -archs "$app/Contents/MacOS/$ex" 2>/dev/null)"
[ "$archs" = arm64 ] || problems+=("archs '$archs', expected arm64")
forbidden="$(find "$app" \( -name '*.dll' -o -name '*.dylib' -o -name 'libcoreclr*' -o -name 'libclrjit*' -o -name '*.so' \) | sed "s:^$pkg/::")"
[ -z "$forbidden" ] || problems+=("runtime/managed files in bundle: $(echo $forbidden)")
otool -L "$app/Contents/MacOS/$ex" | tail -n +2 | awk '{print $1}' > "$GX_LOGS/package-$ex-$STAMP.deps"
nonsys="$(grep -vE '^(/usr/lib/|/System/Library/)' "$GX_LOGS/package-$ex-$STAMP.deps" || true)"
[ -z "$nonsys" ] || problems+=("non-system dylib deps: $(echo $nonsys)")
if [ "$seal" = 1 ]; then
  # Default (lead decision 01:02, coord/issues/E-codesign-decision.md): re-sign the BUNDLE ad-hoc ("-" = no identity, no keychain,
  # no timestamp server, no notarization) so Info.plist is sealed and `codesign -v --strict` passes (F-codesign-bundle.md).
  # Opt out with --no-seal or GPX_PACKAGE_SEAL=0 (then only the linker's ad-hoc signature, and codesign -v of the bundle fails).
  codesign --force --sign - --timestamp=none "$app" 2>&1 || problems+=("ad-hoc bundle seal failed")
fi
sig="$(codesign -dv "$app" 2>&1 | grep -E '^(CodeDirectory|Signature|Sealed Resources)' | tr '\n' ' ')"
if [ "$seal" = 1 ]; then
  if codesign -v --strict "$app" 2>&1; then bundle_valid=true
  else bundle_valid=false; problems+=("codesign -v --strict failed after sealing"); fi
else
  echo "$sig" | grep -q 'linker-signed' || problems+=("no linker ad-hoc signature: $sig")
  bundle_valid=false; codesign -v "$app" >/dev/null 2>&1 && bundle_valid=true
fi
grep -aq 'libcoreclr\|libclrjit' "$app/Contents/MacOS/$ex" && note "note: exe contains the string libcoreclr/libclrjit (string only; no such file is shipped)"

exe_bytes=$(stat -f %z "$app/Contents/MacOS/$ex")
app_bytes=$(bundle_bytes "$app")
app_alloc_kib=$(du -sk "$app" | awk '{print $1}')
dmgfile=""; dmg_bytes=0; dmg_ok=null; dmg_method=""
if [ $dmg = 1 ]; then
  dmgfile="$pkg/$ex-$GPX_VERSION-osx-arm64.dmg"
  stage="$pkg/dmg-stage-$ex"
  rm -rf "$stage" "$dmgfile"; mkdir -p "$stage"
  cp -R "$app" "$stage/"
  ln -s /Applications "$stage/Applications"
  # Direct UDZO first. On macOS 26.5 hdiutil sometimes writes a UDZO image without its trailer for some bundles ("corrupt
  # image" on verify, seen on Showcase 2026-12-06 01:09, reproducible); then build an uncompressed UDRW image and convert it.
  dmg_method="create-udzo"
  if ! { hdiutil create -volname "$ex $GPX_VERSION" -srcfolder "$stage" -fs HFS+ -format UDZO -ov -quiet -o "$dmgfile" \
         && hdiutil verify -quiet "$dmgfile"; }; then
    note "hdiutil UDZO image failed verification; retrying as UDRW + convert to UDZO"
    dmg_method="create-udrw+convert-udzo"
    rm -f "$dmgfile" "$pkg/$ex-rw.dmg"
    hdiutil create -volname "$ex $GPX_VERSION" -srcfolder "$stage" -fs HFS+ -format UDRW -ov -quiet -o "$pkg/$ex-rw.dmg" \
      && hdiutil convert "$pkg/$ex-rw.dmg" -format UDZO -ov -quiet -o "$dmgfile"
    rm -f "$pkg/$ex-rw.dmg"
  fi
  if [ -f "$dmgfile" ] && hdiutil verify -quiet "$dmgfile"; then
    mnt="$pkg/mnt-$ex-$$"; mkdir -p "$mnt"
    if hdiutil attach "$dmgfile" -nobrowse -readonly -noautoopen -quiet -mountpoint "$mnt"; then
      if cmp -s "$mnt/$ex.app/Contents/MacOS/$ex" "$app/Contents/MacOS/$ex" && [ -L "$mnt/Applications" ]; then dmg_ok=true
      else dmg_ok=false; problems+=("DMG content differs from the bundle"); fi
      hdiutil detach "$mnt" -quiet || hdiutil detach "$mnt" -force -quiet
    else dmg_ok=false; problems+=("hdiutil attach failed"); fi
    rmdir "$mnt" 2>/dev/null || true
  else dmg_ok=false; problems+=("hdiutil create/verify failed"); fi
  rm -rf "$stage"
  [ -f "$dmgfile" ] && dmg_bytes=$(stat -f %z "$dmgfile")
fi
ok=true; [ ${#problems[@]} = 0 ] || ok=false
plist="["; for p in "${problems[@]+"${problems[@]}"}"; do [ "$plist" = "[" ] || plist+=","; plist+="$(json_str "$p")"; done; plist+="]"
cat > "$ROOT/results/package/$ex$suffix-$STAMP.json" <<EOF
{"example":$(json_str "$ex"),"variant":"${suffix#-}","stamp":"$STAMP","ok":$ok,"version":"$GPX_VERSION","bundle_id":"$bundle_id","minos":"$minos",
 "app":$(json_str "${app#$ROOT/}"),"exe_bytes":$exe_bytes,"app_bytes":$app_bytes,"app_alloc_kib":$app_alloc_kib,
 "dmg":$(json_str "${dmgfile#$ROOT/}"),"dmg_bytes":$dmg_bytes,"dmg_verified":$dmg_ok,"dmg_method":$(json_str "$dmg_method"),
 "dylib_deps":$(json_lines_array "$GX_LOGS/package-$ex-$STAMP.deps"),"signature":$(json_str "$sig"),"sealed":$([ "$seal" = 1 ] && echo true || echo false),"codesign_v_bundle":$bundle_valid,"problems":$plist}
EOF
if [ "$ok" = true ]; then
  note "package OK: $app (exe $exe_bytes B, bundle $app_bytes B) $([ -n "$dmgfile" ] && echo "dmg $dmg_bytes B")"
  note "record: results/package/$ex$suffix-$STAMP.json"
else
  note "package FAILED: ${problems[*]}"; exit 1
fi
