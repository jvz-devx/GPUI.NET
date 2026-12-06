#!/usr/bin/env bash
# native/wgpu/fetch.sh — download the pinned official wgpu-native release assets (agent W).
# Source: https://github.com/gfx-rs/wgpu-native/releases/tag/$TAG (official GitHub release assets only).
# Usage: native/wgpu/fetch.sh [rid ...]   rids: osx-arm64 (default on macOS arm64), win-x64, linux-x64, osx-x64, win-arm64
# Result: .tools/wgpu-native/<tag>/<rid>/{lib,include}/... ; refuses on SHA-256 mismatch; refuses with < 30 GiB free.
# No install scripts, no package managers, no cargo. Idempotent: a verified, already-extracted asset is not downloaded again.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
TAG="v29.0.1.1"
# Tag commit (refs/tags/v29.0.1.1 -> commit, from the GitHub API on 2026-12-05).
COMMIT="6aed50955d934ac36049ba8d002034841633ae02"
BASE="https://github.com/gfx-rs/wgpu-native/releases/download/$TAG"
DEST="$ROOT/.tools/wgpu-native/$TAG"

# rid -> asset name and SHA-256. The SHA-256 values are the digests GitHub publishes for these release assets
# (API field "digest"); fetch.sh recomputes them locally with shasum -a 256 and refuses on mismatch.
asset_for() {
  case "$1" in
    osx-arm64) echo "wgpu-macos-aarch64-release.zip a5797a37b1adf720bcd5dcffb291edbbd5b7b14be0a3874c28e6393a655a7a3e" ;;
    osx-x64)   echo "wgpu-macos-x86_64-release.zip 8e2f7378548ddd0e2cf21e7d864dda46e953f0af724855a33778b85ead206d41" ;;
    win-x64)   echo "wgpu-windows-x86_64-msvc-release.zip 7e67d7445c42aeb85e30f88930fd8d7d83ee769e3390aeb1ada75ebf3cf78132" ;;
    win-arm64) echo "wgpu-windows-aarch64-msvc-release.zip 4a876421a8c1e5fe72f849b3722214280fe485cb1c56f77f8b0c82414be5b29f" ;;
    linux-x64) echo "wgpu-linux-x86_64-release.zip 95a4d90c071005a98d03eab348beaa6b07e16eb00d1dcdb9f8348f75eb97ec5a" ;;
    *) echo "fetch.sh: unknown rid '$1' (known: osx-arm64 osx-x64 win-x64 win-arm64 linux-x64)" >&2; return 2 ;;
  esac
}

sha256_of() { if command -v shasum >/dev/null 2>&1; then shasum -a 256 "$1" | cut -d' ' -f1; else sha256sum "$1" | cut -d' ' -f1; fi; }

host_rid() {
  case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) echo osx-arm64 ;; Darwin-x86_64) echo osx-x64 ;;
    Linux-x86_64) echo linux-x64 ;; MINGW*|MSYS*|CYGWIN*) echo win-x64 ;;
    *) echo "fetch.sh: cannot infer rid for $(uname -s)-$(uname -m); pass one" >&2; return 2 ;;
  esac
}

# Disk guard: refuse below 30 GiB free on the project volume.
free_kb=$(df -Pk "$ROOT" | awk 'NR==2 {print $4}')
if [ "$free_kb" -lt $((30 * 1024 * 1024)) ]; then
  echo "fetch.sh: refusing, only $((free_kb / 1024 / 1024)) GiB free on the project volume (need >= 30 GiB)" >&2; exit 3
fi

rids=("$@"); [ ${#rids[@]} -eq 0 ] && rids=("$(host_rid)")
mkdir -p "$DEST"
for rid in "${rids[@]}"; do
  read -r name sha < <(asset_for "$rid")
  zip="$DEST/$name"
  out="$DEST/$rid"
  if [ -f "$out/.verified" ] && [ "$(cat "$out/.verified")" = "$sha" ]; then echo "fetch.sh: $rid already present ($out)"; continue; fi
  if [ ! -f "$zip" ] || [ "$(sha256_of "$zip")" != "$sha" ]; then
    echo "fetch.sh: downloading $BASE/$name"
    curl --proto =https --tlsv1.2 -fL --retry 3 -sS -o "$zip.part" "$BASE/$name"
    got="$(sha256_of "$zip.part")"
    if [ "$got" != "$sha" ]; then
      rm -f "$zip.part"
      echo "fetch.sh: SHA-256 MISMATCH for $name: expected $sha, got $got — refusing" >&2; exit 4
    fi
    mv "$zip.part" "$zip"
  fi
  echo "fetch.sh: $name sha256 $sha OK"
  rm -rf "$out.tmp"; mkdir -p "$out.tmp"
  (cd "$out.tmp" && unzip -q "$zip")
  rm -rf "$out"; mv "$out.tmp" "$out"
  echo "$sha" > "$out/.verified"
  # The checked-in headers (native/wgpu/include) must be byte-identical to the release's headers.
  for h in webgpu.h wgpu.h; do
    rel="$(find "$out" -name "$h" -type f | head -n1)"
    if [ -z "$rel" ]; then echo "fetch.sh: $h missing from $name" >&2; exit 5; fi
    # Windows assets ship the same headers with CRLF line endings, so compare ignoring trailing CR.
    if [ -f "$HERE/include/webgpu/$h" ] && ! diff -q --strip-trailing-cr "$rel" "$HERE/include/webgpu/$h" >/dev/null; then
      echo "fetch.sh: WARNING $h in $name differs from native/wgpu/include/webgpu/$h (pin drift)" >&2; exit 6
    fi
  done
  echo "fetch.sh: $rid -> $out"; find "$out" -type f ! -name .verified | sed "s|$out/|  |"
done
