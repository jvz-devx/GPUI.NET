#!/usr/bin/env bash
# The browser runtime and dev server restore separately from the desktop gate.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet publish web/Gpx.Web -c Release -o artifacts/web
site=artifacts/web/wwwroot
for file in index.html main.js browser.js webgpu.js gpx.wgsl.txt _framework/dotnet.js; do
    test -s "$site/$file" || { echo "missing $site/$file" >&2; exit 1; }
done
if [[ ${1:-} == --browser ]]; then
    node web/smoke.cjs "$site"
fi
