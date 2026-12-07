#!/usr/bin/env bash
set -euo pipefail
# ./gx test runs here. Relative --only, --results and --results-dir paths resolve from the caller's directory.
caller="$(pwd -P)"
cd "$(dirname "$0")/../.."
# Test windows open without focus and clipboard tests use a private pasteboard for this run, whatever the caller set.
export GPX_NO_ACTIVATE=1 GPX_BACKGROUND=1 GPX_PASTEBOARD_NAME="dev.scratch.gpx.test.$$"
exec "${DOTNET:-${DOTNET_ROOT:+$DOTNET_ROOT/}dotnet}" run --file scripts/gx.cs -- wrapper-test "$caller" "$@"
