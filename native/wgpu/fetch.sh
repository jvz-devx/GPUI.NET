#!/usr/bin/env bash
# native/wgpu/fetch.sh — download the pinned official wgpu-native release assets.
# Source: https://github.com/gfx-rs/wgpu-native/releases/tag/$TAG (official GitHub release assets only).
# Usage: native/wgpu/fetch.sh [rid ...]   rids: osx-arm64 (default on macOS arm64), win-x64, linux-x64, osx-x64, win-arm64
# Result: .tools/wgpu-native/<tag>/<rid>/{lib,include}/... ; refuses on SHA-256 mismatch; refuses with less than GPX_MIN_FREE_GIB
# (default 30, at least 10, as in scripts/gx.cs) GiB free on the project volume.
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

# Disk guard: refuse below GPX_MIN_FREE_GIB (default 30, minimum 10) GiB free on the project volume.
min_free_gib="${GPX_MIN_FREE_GIB:-30}"
case "$min_free_gib" in
  ''|*[!0-9]*) echo "fetch.sh: GPX_MIN_FREE_GIB must be a whole number of GiB, at least 10 (got '$min_free_gib')" >&2; exit 2 ;;
esac
min_free_gib=$((10#$min_free_gib))
if [ "$min_free_gib" -lt 10 ]; then
  echo "fetch.sh: GPX_MIN_FREE_GIB must be at least 10 (got $min_free_gib)" >&2; exit 2
fi
free_kb=$(df -Pk "$ROOT" | awk 'NR==2 {print $4}')
if [ "$free_kb" -lt $((min_free_gib * 1024 * 1024)) ]; then
  echo "fetch.sh: refusing, only $((free_kb / 1024 / 1024)) GiB free on the project volume (need >= $min_free_gib GiB; set GPX_MIN_FREE_GIB to lower it)" >&2; exit 3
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
  # The release's C headers (pinned by the zip's SHA-256) are what abi_probe.c compiles against: include/webgpu/{webgpu.h,wgpu.h}.
  for h in webgpu.h wgpu.h; do
    if [ ! -f "$out.tmp/include/webgpu/$h" ]; then echo "fetch.sh: include/webgpu/$h missing from $name" >&2; exit 5; fi
  done
  rm -rf "$out"; mv "$out.tmp" "$out"
  echo "$sha" > "$out/.verified"
  echo "fetch.sh: $rid -> $out"; find "$out" -type f ! -name .verified | sed "s|$out/|  |"
done
