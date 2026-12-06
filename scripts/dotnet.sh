#!/usr/bin/env bash
# The project-local dotnet with the scratch env. Not locked: use for light commands (e.g. --info, restore of one project).
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/env.sh"
exec "$DOTNET_ROOT/dotnet" "$@"
