#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

unset DISPLAY WAYLAND_DISPLAY WAYLAND_SOCKET DBUS_SESSION_BUS_ADDRESS AT_SPI_BUS_ADDRESS XDG_RUNTIME_DIR
evidence=${1:-"$PWD/test-evidence"}
mkdir -p "$evidence"
evidence=$(cd "$evidence" && pwd)
export GPX_TESTING_ARTIFACTS="$evidence/ui-artifacts"
export GPX_SELFTEST_OUT="$evidence/kit-gallery-headless"
dotnet=${DOTNET:-dotnet}
props=(-r linux-x64 -p:GpxMacNative=false -p:GpxWgpu=false "-p:ArtifactsPath=${GPX_ARTIFACTS_PATH:-$PWD/artifacts}")

shopt -s globstar nullglob
projects=(examples/**/*.csproj)
for project in "${projects[@]}"; do
  log=${project#examples/}
  log=${log//\//-}
  "$dotnet" build "$project" "${props[@]}" -warnaserror "-m:${GPX_MAXCPU:-4}" 2>&1 | tee "$evidence/${log%.csproj}.build.log"
done

"$dotnet" run --project examples/Gpx.Testing.Sample --no-build "${props[@]}" 2>&1 | tee "$evidence/Gpx.Testing.Sample.log"
"$dotnet" run --project examples/WorkbenchUiTests --no-build "${props[@]}" -- --results "$evidence/WorkbenchUiTests.json" 2>&1 | tee "$evidence/WorkbenchUiTests.log"
"$dotnet" run --project examples/KitGalleryWin/Headless --no-build "${props[@]}" -- --self-test 2>&1 | tee "$evidence/KitGalleryHeadless.log"
