#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
export GPX_BACKGROUND=1 GPX_NO_ACTIVATE="${GPX_NO_ACTIVATE:-1}" GPX_PASTEBOARD_NAME="${GPX_PASTEBOARD_NAME:-dev.scratch.gpx.test.$$}"
exec "${DOTNET:-${DOTNET_ROOT:+$DOTNET_ROOT/}dotnet}" run --file scripts/gx.cs -- wrapper-test "$@"
