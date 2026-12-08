#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

exec "${DOTNET:-dotnet}" run --file scripts/gx.cs -- catalog-check
