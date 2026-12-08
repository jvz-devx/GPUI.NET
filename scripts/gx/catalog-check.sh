#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

"${DOTNET:-dotnet}" run --file scripts/gx.cs -- catalog-check
catalog() { "${DOTNET:-dotnet}" run --file scripts/gx.cs -- test --list-suites --host "$1" --group "$2"; }
portable=$(printf '%s\n' Gpx.Core.Tests Gpx.Input.Tests Gpx.Kit.Tests Gpx.Testing.Tests Gpx.Testing.Validation Gpx.Style.Managed.Tests Gpx.DevTools.Managed.Tests CounterTests)
for host in linux windows macos; do
  diff -u <(echo "$portable") <(catalog "$host" portable)
  case "$host" in
    linux) backend=Gpx.Linux.Tests ;;
    windows) backend=Gpx.Windows.Tests ;;
    macos) backend=Gpx.Render.Tests ;;
  esac
  diff -u <(printf '%s\n' Gpx.Style.Tests Gpx.DevTools.Tests Gpx.Wgpu.Tests "$backend") <(catalog "$host" desktop)
  diff -u <(echo Gpx.Reliability) <(catalog "$host" soak)
done
echo 'Suite catalog OK on Linux, Windows and macOS'
