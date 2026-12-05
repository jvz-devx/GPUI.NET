#!/usr/bin/env bash
# Builds artifacts/native/libgpx_native.{a,dylib} incrementally (agent A). Safe to call on every dotnet build.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
unset SDKROOT CC CXX LD LDFLAGS CFLAGS CPPFLAGS NIX_CFLAGS_COMPILE NIX_LDFLAGS || true
export PATH="/usr/bin:/bin:/usr/sbin:/sbin"
exec /usr/bin/make -s -C "$ROOT/native" -j4 "$@"
