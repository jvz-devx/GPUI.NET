#!/usr/bin/env bash
set -euo pipefail
# ./gx test runs here. Relative --only, --results and --results-dir paths resolve from the caller's directory.
caller="$(pwd -P)"
cd "$(dirname "$0")/../.."
# Test windows open without focus and clipboard tests use a private pasteboard for this run.
# scripts/dev.sh test sets GPX_TEST_ENV_FROM_DEV_SH=1 to keep its own overridable defaults instead.
if [ "${GPX_TEST_ENV_FROM_DEV_SH:-}" != 1 ]; then
  export GPX_NO_ACTIVATE=1 GPX_PASTEBOARD_NAME="dev.scratch.gpx.test.$$"
fi
unset GPX_TEST_ENV_FROM_DEV_SH
export GPX_BACKGROUND=1
exec "${DOTNET:-${DOTNET_ROOT:+$DOTNET_ROOT/}dotnet}" run --file scripts/gx.cs -- wrapper-test "$caller" "$@"
