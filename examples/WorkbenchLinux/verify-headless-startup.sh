#!/usr/bin/env bash
set -euo pipefail
project="$(cd "$(dirname "$0")" && pwd)/WorkbenchLinux.csproj"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

for aot in false true; do
  dotnet publish "$project" -c Release -r linux-x64 -p:GpxWgpu=false -p:PublishAot="$aot" -o "$work/$aot"
  status=0
  env -u DISPLAY -u WAYLAND_DISPLAY -u WAYLAND_SOCKET -u GPX_LINUX_BACKEND -u GPX_EVIDENCE -u GPX_EVIDENCE_DIR \
    "$work/$aot/Workbench" >"$work/startup.log" 2>&1 || status=$?
  printf 'Workbench PublishAot=%s exit=%s (expected 3)\n' "$aot" "$status"
  grep -F 'No usable display' "$work/startup.log"
  [ "$status" -eq 3 ]
done
