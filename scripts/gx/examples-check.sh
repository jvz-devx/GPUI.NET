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

bash scripts/gx/skill-check.sh 2>&1 | tee "$evidence/skill-check.log"

shopt -s globstar nullglob
projects=(examples/**/*.csproj)
for project in "${projects[@]}"; do
  log=${project#examples/}
  log=${log//\//-}
  "$dotnet" build "$project" "${props[@]}" -warnaserror "-m:${GPX_MAXCPU:-4}" 2>&1 | tee "$evidence/${log%.csproj}.build.log"
done

# KitGallery's strict parser rejects stray build flags. Listing its test exercises gx run without opening a window.
"$dotnet" run --file scripts/gx.cs -- run KitGallery -- --list 2>&1 | tee "$evidence/gx-run.log"
grep -Fxq 'KitGalleryLinux/self-test' "$evidence/gx-run.log"

"$dotnet" run --project examples/Gpx.Testing.Sample --no-build "${props[@]}" 2>&1 | tee "$evidence/Gpx.Testing.Sample.log"
"$dotnet" run --project examples/WorkbenchUiTests --no-build "${props[@]}" -- --results "$evidence/WorkbenchUiTests.json" 2>&1 | tee "$evidence/WorkbenchUiTests.log"
"$dotnet" run --project examples/NotesUiTests --no-build "${props[@]}" -- --results "$evidence/NotesUiTests.json" 2>&1 | tee "$evidence/NotesUiTests.log"
"$dotnet" run --project examples/InboxUiTests --no-build "${props[@]}" -- --results "$evidence/InboxUiTests.json" 2>&1 | tee "$evidence/InboxUiTests.log"
"$dotnet" run --project examples/KitGalleryWin/Headless --no-build "${props[@]}" -- --self-test 2>&1 | tee "$evidence/KitGalleryHeadless.log"

# ./gx add copies of every Kit component against Gpx, Gpx.Components and Gpx.Kit packed from this checkout, analyzers included (the
# project-reference build above does not run the Gpx analyzers on consumers): a new analyzer that rejects Kit copies fails here.
# The script's shell tools (sort, sed, awk, perl's shasum) come from /usr/bin (scripts/env.sh), and under the nix dev shell they
# crash on its LD_LIBRARY_PATH (nix glibc); dotnet needs that path for ICU. So the script runs without it and dotnet gets it back.
kit_work=$(mktemp -d "${TMPDIR:-/tmp}/gpx-kit-add.XXXXXX")
kit_tools=$(mktemp -d "${TMPDIR:-/tmp}/gpx-kit-add-tools.XXXXXX")
printf '#!/bin/sh\nLD_LIBRARY_PATH=%q exec %q "$@"\n' "${LD_LIBRARY_PATH:-}" "$(command -v "$dotnet")" > "$kit_tools/dotnet"
chmod +x "$kit_tools/dotnet"
env -u LD_LIBRARY_PATH DOTNET="$kit_tools/dotnet" scripts/gx/kit-add-check.sh --pack --work "$kit_work" --out "$evidence/kit-add-check" 2>&1 |
  tee "$evidence/kit-add-check.log"
rm -rf "$kit_tools"
