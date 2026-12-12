#!/usr/bin/env bash
# Offline: the probe is packaged with the real library props. Only the private feed
# has a 1.0.0, so a failed negative test must cite that package, not a restore error.
set -euo pipefail
repo="$(cd "$(dirname "$0")/../.." && pwd)"
source "$repo/packaging/version.sh"
tmp="$(mktemp -d)"
trap 'rm -rf -- "$tmp"' EXIT
cd "$tmp"
mkdir -p src/Gpx.Components client feed native/wgpu
cp "$repo/packaging/upgrade-test/library/Probe.cs" src/Gpx.Components/
cp "$repo/packaging/upgrade-test/library/Gpx.Components.csproj.in" src/Gpx.Components/Gpx.Components.csproj
cp "$repo/packaging/upgrade-test/client/Program.cs" client/
cp "$repo/packaging/upgrade-test/client/Client.csproj.in" client/Client.csproj
cp "$repo"/{global.json,LICENSE,THIRD_PARTY_NOTICES.md} .
cp "$repo/native/wgpu/revision" native/wgpu/
ln -s "$repo/packaging" packaging
dotnet build "$repo/packaging/api-tool" -c Release --artifacts-path "$tmp/tool" -p:NuGetAudit=false -v:q
tool="$tmp/tool/bin/GpxApiTool/release/GpxApiTool.dll"
export NUGET_PACKAGES="$tmp/packages"
git init -q --bare tags.git
tree=$(git -C tags.git mktree </dev/null)
for tag in v0.9.9 v1.0.0 v1.0.1-rc.1 v2.0.0; do
  git -C tags.git update-ref "refs/tags/$tag" "$tree"
done
if gpx_previous_stable tags.git 1.2.1; then
  echo "A patch with no stable predecessor in its minor must stop before restore" >&2
  exit 1
fi

pack() {
  local prior
  prior=$(gpx_previous_stable tags.git "$1") || return 1
  dotnet pack src/Gpx.Components -c Release -o feed --source "$tmp/feed" -p:NuGetAudit=false \
    -p:GpxPackageVersion="$1" -p:GpxPriorStable="$prior" -p:DefineConstants="$2" --nologo -v:q
}

reject() {
  if pack "$1" "$2" > probe.log 2>&1 || ! grep -q "error CP0002:.*Probe.$3" probe.log; then
    cat probe.log >&2
    echo "Expected API incompatibility for $1 ($2)" >&2
    exit 1
  fi
}

compare() {
  dotnet "$tool" upgrade "$1" "$NUGET_PACKAGES" 1.0.0 src/Gpx.Components/bin/Release/net11.0/Gpx.Components.dll
}

pack 1.0.0 BASE
dotnet build client -c Release --source "$tmp/feed" -p:NuGetAudit=false -v:q
pack 1.0.1 FIX
compare patch
# Run the already compiled client after replacing only the referenced DLL.
cp src/Gpx.Components/bin/Release/net11.0/Gpx.Components.dll client/bin/Release/net11.0/
dotnet client/bin/Release/net11.0/Client.dll
reject 1.0.2 ADD Count
reject 1.1.0 REMOVE Read
pack 1.1.0 ADD
compare minor
pack 1.1.0 DEPRECATE
compare minor
pack 1.1.0 NULLABLE
if compare minor > probe.log 2>&1 || ! grep -Fq 'string? Label' probe.log; then
  cat probe.log >&2
  echo "Expected the metadata check to reject the weaker return guarantee" >&2
  exit 1
fi
echo "Upgrade passed: old binary runs, patch additions, minor removals and changed nullability rejected, minor additions and deprecation warnings accepted."
