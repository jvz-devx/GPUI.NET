#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
exec "${DOTNET:-${DOTNET_ROOT:+$DOTNET_ROOT/}dotnet}" run --file scripts/gx.cs -- test "$@"
