#!/usr/bin/env bash
# Build the unmodified upstream revision containing gfx-rs/wgpu-native#619.
# One native build per host. A packaging host can also verify staged builds from CI.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TAG="$(tr -d '\r\n' < "$ROOT/native/wgpu/revision")"
[[ "$TAG" =~ ^[0-9a-f]{40}$ ]] || { echo "Invalid wgpu-native revision" >&2; exit 2; }
HEADERS=673658bc2bd70ec39fc55ebe6bb0173cf6d0a603
SOURCE_SHA=6f5769e474f92be3a301a7fbd4bd5ae9a5ad3775c39c47fdb002c4bd005c85c1
HEADERS_SHA=6754c6c2465c79a954f7c04c7890c9f00b7ecce8addbe01b5056e860ba3933e6
# Private build ID: ABI major and first three bytes of the commit, not an upstream release.
export WGPU_NATIVE_VERSION=29.184.62.182
DEST="$ROOT/.tools/wgpu-native/$TAG"

sha256_of() { if command -v shasum >/dev/null; then shasum -a 256 "$1" | cut -d' ' -f1; else sha256sum "$1" | cut -d' ' -f1; fi; }

extract() {
  local archive="$stage/$1.tar.gz"
  curl --proto =https --tlsv1.2 -fsSL --retry 3 "https://codeload.github.com/$2/tar.gz/$3" -o "$archive"
  [ "$(sha256_of "$archive")" = "$4" ] || { echo "SHA-256 mismatch: $2 at $3" >&2; exit 4; }
  mkdir -p "$5"
  # GNU tar treats a Windows drive letter in an archive name as a remote host.
  tar -xzf - --strip-components=1 -C "$5" < "$archive"
}

# Hash the expected files, not paths supplied by the receipt.
receipt() {
  local file digest
  echo "$TAG $rid $WGPU_NATIVE_VERSION"
  for file in include/webgpu/{webgpu,wgpu}.h "${libs[@]}"; do
    [ -s "$1/$file" ] || return 1
    digest="$(sha256_of "$1/$file")" || return 1
    echo "$digest  $file"
  done
}

# Check paths on the host that built the libraries. The packaging host may have a different home and checkout.
check_paths() {
  local file prefix
  local roots=("$ROOT" "$HOME/" "${RUNNER_TEMP:-}")
  if [[ "$host" == win-* ]]; then roots+=("$(cygpath -w "$ROOT")" "$(cygpath -w "$HOME")\\"); fi
  for file in "${libs[@]}"; do
    for prefix in "${roots[@]}"; do
      [ -n "$prefix" ] || continue
      if LC_ALL=C grep -aFq -- "$prefix" "$1/$file"; then
        echo "Build path leaked into $rid/$file" >&2; return 4
      elif [ "$?" != 1 ]; then
        echo "Could not scan $rid/$file" >&2; return 4
      fi
    done
  done
  if [[ "$host" == osx-* && "$rid" == osx-* ]]; then
    otool -D "$1/lib/libwgpu_native.dylib" | grep -Fx '@rpath/libwgpu_native.dylib' >/dev/null ||
      { echo "Unexpected wgpu-native install name for $rid" >&2; return 4; }
  fi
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

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) host=osx-arm64 ;;
  Darwin-x86_64) host=osx-x64 ;;
  Linux-x86_64) host=linux-x64 ;;
  MINGW*-x86_64|MSYS*-x86_64) host=win-x64 ;;
  MINGW*-aarch64|MSYS*-aarch64) host=win-arm64 ;;
  *) echo "Unsupported wgpu-native build host" >&2; exit 2 ;;
esac
verify=false
if [ "${1:-}" = --verify ]; then verify=true; shift; fi
if [ "$#" = 0 ]; then set -- "$host"; fi
for rid in "$@"; do
  case "$rid" in
    osx-arm64|osx-x64) libs=(lib/libwgpu_native.dylib lib/libwgpu_native.a) ;;
    linux-x64) libs=(lib/libwgpu_native.so) ;;
    win-x64|win-arm64) libs=(lib/wgpu_native.dll lib/wgpu_native.lib) ;;
    *) echo "Unknown wgpu-native RID: $rid" >&2; exit 2 ;;
  esac
  out="$DEST/$rid"
  if [ -e "$out" ]; then
    if receipt "$out" | cmp -s - "$out/.verified"; then
      check_paths "$out"
      echo "Verified wgpu-native $TAG $rid"
      continue
    fi
    echo "Incomplete or changed wgpu-native files: move $out aside and rebuild" >&2
    exit 4
  fi
  if $verify || [ "$rid" != "$host" ]; then
    echo "Missing $out. Run native/wgpu/fetch.sh on $rid and stage that directory here." >&2
    exit 2
  fi
  # The macOS launcher deliberately narrows PATH. Restore just the rustup tools for this build.
  if ! command -v cargo >/dev/null; then
    export PATH="${CARGO_HOME:-$HOME/.cargo}/bin:$PATH"
    command -v cargo >/dev/null || { echo "Building wgpu-native needs rustup and Cargo. See docs/WGPU.md." >&2; exit 2; }
  fi
  mkdir -p "$DEST"
  stage="$(mktemp -d "$DEST/build.XXXXXXXX")"
  trap 'rm -rf -- "$stage"' EXIT
  extract native gfx-rs/wgpu-native "$TAG" "$SOURCE_SHA" "$stage/src"
  extract headers webgpu-native/webgpu-headers "$HEADERS" "$HEADERS_SHA" "$stage/src/ffi/webgpu-headers"
  (
    cd "$stage/src"
    unset CARGO_TARGET_DIR
    # Keep workspace and Cargo registry paths out of panic strings in the packaged libraries.
    # Use Cargo's unit separator so paths containing spaces stay intact.
    source_dir="$PWD"
    cargo_dir="${CARGO_HOME:-$HOME/.cargo}"
    if [[ "$host" == win-* ]]; then
      source_dir="$(cygpath -w "$source_dir")"
      cargo_dir="$(cygpath -w "$cargo_dir")"
    fi
    CARGO_ENCODED_RUSTFLAGS="--remap-path-prefix=$source_dir=wgpu-native"$'\x1f'"--remap-path-prefix=$cargo_dir=cargo"
    export CARGO_ENCODED_RUSTFLAGS
    if [[ "$host" == osx-* ]]; then
      # Only set the install name for the final library, not bindgen's build scripts or proc macros.
      cargo rustc --locked --release --lib -- -C link-arg=-Wl,-install_name,@rpath/libwgpu_native.dylib
    else
      cargo build --locked --release
    fi
  )
  mkdir -p "$stage/out/lib" "$stage/out/include/webgpu"
  cp "$stage/src/ffi/"{wgpu.h,webgpu-headers/webgpu.h} "$stage/out/include/webgpu/"
  for file in "${libs[@]}"; do cp "$stage/src/target/release/${file#lib/}" "$stage/out/$file"; done
  check_paths "$stage/out"
  receipt "$stage/out" > "$stage/out/.verified"
  mv "$stage/out" "$out"
  echo "Built wgpu-native $TAG $rid"
done
