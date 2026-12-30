#!/usr/bin/env bash
# packaging/verify-packages.sh — check the GPUI.NET packages; read-only on the feed; portable bash (macOS, Linux, Git Bash).
#   packaging/verify-packages.sh [FEED] [--managed-desktop] [--version VERSION] [--release] [--out DIR] [--forbid STRING]...
# FEED defaults to artifacts/packages; --managed-desktop expects only Gpx and the Linux and Windows platforms. Every package must carry
# the same valid version (packaging/version.sh); --version requires exactly that one, --release also refuses local versions.
# Report: DIR (default results/N/verify-packages-<stamp>)/report.txt + summary.json. Exit 0 only if every check passes.
# Per package: nuspec (id, lockstep version, MIT expression, authors, copyright, project and repository url without a commit, readme,
# description, net10.0 dependency group), lib/net10.0/<id>.dll + .xml, README.md, LICENSE.txt, THIRD_PARTY_NOTICES.md, its native
# assets, buildTransitive targets and notices (and the GPX analyzers in Gpx), and a leak scan of every file (binaries too) for this
# machine's checkout, home, temp dirs and host name. Native builds must also match the staged libraries when available.
# Gpx.Desktop must depend on the three platforms and Gpx.Renderer.Wgpu without excluding assets (their buildTransitive targets and
# natives reach the app through it). Gpx.Templates instead of lib/: packageType Template, the gpx-app files in C# and F#, each template.json
# defaulting to the package version, no bin/ or obj/, no dependencies and no API baseline.
# Set-wide: the expected package set is complete; no package depends on or bundles Gpx.Testing or Gpx.DevTools; Gpx.Testing depends on
# exactly Gpx + Gpx.Platform.Headless and names no test framework or backend in its metadata; packages depend only on each other,
# except that Gpx.FSharp depends on exactly Gpx + FSharp.Core; when api/ is present, api/<Id>.txt exists for every package.
# Build a matching and a mixed consumer offline with the .NET SDK and zip.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
source "$HERE/version.sh"
FEED="$ROOT/artifacts/packages"; OUTDIR=""; EXTRA=(); MANAGED_DESKTOP=0; WANT_VERSION=""; RELEASE=0
while [ $# -gt 0 ]; do
  case "$1" in
    --out) OUTDIR="$2"; shift ;;
    --forbid) EXTRA+=("$2"); shift ;;
    --managed-desktop) MANAGED_DESKTOP=1 ;;
    --version) [ $# -ge 2 ] || { echo "verify-packages: --version needs a value" >&2; exit 2; }; WANT_VERSION="$2"; shift ;;
    --release) RELEASE=1 ;;
    -*) echo "verify-packages: unknown option $1" >&2; exit 2 ;;
    *) FEED="$1" ;;
  esac; shift
done
# Absolute feed path: each package is unzipped from inside its own work directory.
[ -d "$FEED" ] || { echo "verify-packages: feed $FEED does not exist" >&2; exit 2; }
FEED="$(cd "$FEED" && pwd)"
if [ -n "$WANT_VERSION" ]; then
  gpx_version_kind "$WANT_VERSION" >/dev/null || { echo "verify-packages: --version '$WANT_VERSION' is not a valid package version (packaging/version.sh)" >&2; exit 2; }
  if [ "$RELEASE" = 1 ] && ! gpx_release_version_ok "$WANT_VERSION"; then echo "verify-packages: --release refuses local version '$WANT_VERSION'" >&2; exit 2; fi
fi
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
OUTDIR="${OUTDIR:-$ROOT/results/${GPX_AGENT:-N2}/verify-packages-$STAMP}"
mkdir -p "$OUTDIR"
REPORT="$OUTDIR/report.txt"; : > "$REPORT"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/gpx-verify-pkgs.XXXXXX")"
trap 'rm -rf "$WORK"' EXIT
fails=0; checks=0
ok()   { checks=$((checks+1)); echo "  ok   $*" >> "$REPORT"; }
bad()  { checks=$((checks+1)); fails=$((fails+1)); echo "  FAIL $*" >> "$REPORT"; }
info() { echo "  info $*" >> "$REPORT"; }
has()  { if [ -f "$1/$2" ]; then ok "has $2"; else bad "missing $2"; fi; }

# Strings that must never appear in a package: this checkout, the user's home, local temp roots, the host name (+ --forbid extras).
HOSTN="$(hostname 2>/dev/null | cut -d. -f1 || true)"
FORBID=("$ROOT" "$HOME/" "/private/var/folders/" "/private/tmp/")
[ -n "$HOSTN" ] && FORBID+=("$HOSTN")
LOCALHOST="$(scutil --get LocalHostName 2>/dev/null || true)"; [ -n "$LOCALHOST" ] && [ "$LOCALHOST" != "$HOSTN" ] && FORBID+=("$LOCALHOST")
FORBID+=(${EXTRA[@]+"${EXTRA[@]}"})

expect_files() {  # id -> extra files beyond lib/README
  case "$1" in
    Gpx) echo "buildTransitive/Gpx.targets analyzers/dotnet/cs/Gpx.Analyzers.dll analyzers/dotnet/cs/Gpx.Analyzers.CodeFixes.dll" ;;
    Gpx.Platform.Mac) echo "runtimes/osx-arm64/native/libgpx_native.dylib staticlib/osx-arm64/libgpx_native.a buildTransitive/Gpx.Platform.Mac.targets THIRD-PARTY-NOTICES.md" ;;
    Gpx.Renderer.Wgpu) echo "runtimes/osx-arm64/native/libwgpu_native.dylib staticlib/osx-arm64/libwgpu_native.a runtimes/win-x64/native/wgpu_native.dll runtimes/linux-x64/native/libwgpu_native.so buildTransitive/Gpx.Renderer.Wgpu.targets THIRD-PARTY-NOTICES.md licenses/wgpu-native/LICENSE.MIT licenses/wgpu-native/LICENSE.APACHE licenses/wgpu-native/CRATES-INVENTORY.md licenses/webgpu-headers/LICENSE.webgpu-headers" ;;
    *) echo "" ;;
  esac
}

# Release metadata every package must carry (packaging/nuget/Gpx.Packaging.props, root Directory.Build.props, LICENSE).
WANT_AUTHORS="jvz-devx"
WANT_COPYRIGHT="Copyright (c) 2026 jvz-devx"
WANT_PROJECT_URL="https://github.com/jvz-devx/GPUI.NET"
WANT_REPO_URL="https://github.com/jvz-devx/GPUI.NET.git"
nuspec_value() { sed -n "s:.*<$2>\(.*\)</$2>.*:\1:p" "$1" | head -n1; }

# Local builds of the pinned upstream sources.
WGPU_TAG="$(cat "$ROOT/native/wgpu/revision")"
WGPU_UP="$ROOT/.tools/wgpu-native/${WGPU_TAG:-none}"
upstream_copy() {  # id path-in-package -> the verified upstream file this entry must equal (prints nothing if there is none here)
  local r=""
  [ "$1" = Gpx.Renderer.Wgpu ] || return 0
  case "$2" in
    runtimes/*/native/*wgpu_native*) r="${2#runtimes/}" ;;
    staticlib/*/*wgpu_native*) r="${2#staticlib/}" ;;
    *) return 0 ;;
  esac
  r="${r%%/*}"
  if [ -f "$WGPU_UP/$r/.verified" ] && [ -f "$WGPU_UP/$r/lib/$(basename "$2")" ]; then echo "$WGPU_UP/$r/lib/$(basename "$2")"; fi
  return 0
}

shopt -s nullglob
seen=" "
versions=""
EXPECTED=(Gpx Gpx.Components Gpx.Kit Gpx.Platform.Headless Gpx.Platform.Mac Gpx.Renderer.Wgpu Gpx.Platform.Windows Gpx.Platform.Linux Gpx.Desktop Gpx.FSharp Gpx.DevTools Gpx.Testing Gpx.Templates)
if [ "$MANAGED_DESKTOP" = 1 ]; then EXPECTED=(Gpx Gpx.Platform.Linux Gpx.Platform.Windows); fi
pkgs=("$FEED"/Gpx*.nupkg)
[ ${#pkgs[@]} -gt 0 ] || { echo "verify-packages: no Gpx*.nupkg in $FEED" >&2; exit 1; }
echo "feed: $FEED  (${#pkgs[@]} packages)  forbidden strings: ${#FORBID[@]}" >> "$REPORT"
json_pk=""
for nupkg in "${pkgs[@]}"; do
  base="$(basename "$nupkg" .nupkg)"
  d="$WORK/$base"; mkdir -p "$d"; (cd "$d" && unzip -q "$nupkg")
  nuspec="$(ls "$d"/*.nuspec | head -n1)"
  id="$(sed -n 's:.*<id>\(.*\)</id>.*:\1:p' "$nuspec" | head -n1)"
  ver="$(sed -n 's:.*<version>\(.*\)</version>.*:\1:p' "$nuspec" | head -n1)"
  echo "" >> "$REPORT"; echo "== $id $ver ($(wc -c < "$nupkg" | tr -d ' ') bytes)" >> "$REPORT"
  pf0=$fails
  [ "$base" = "$id.$ver" ] && ok "file name matches id+version" || bad "file name $base vs $id.$ver"
  if kind="$(gpx_version_kind "$ver")"; then ok "version $ver ($kind)"; else bad "version '$ver' is not a valid package version (packaging/version.sh)"; fi
  if [ "$RELEASE" = 1 ]; then gpx_release_version_ok "$ver" && ok "releasable version (not local)" || bad "--release: version $ver is a local build"; fi
  if [ -n "$WANT_VERSION" ]; then [ "$ver" = "$WANT_VERSION" ] && ok "version is the requested $WANT_VERSION" || bad "version $ver (want --version $WANT_VERSION)"; fi
  case " $versions " in *" $ver "*) ;; *) versions="$versions $ver" ;; esac
  grep -q '<license type="expression">MIT</license>' "$nuspec" && ok "licence expression MIT" || bad "no <license type=\"expression\">MIT</license>"
  # NuGet adds the deprecated licenseUrl next to an expression for old clients; it must point at the same licence.
  lurl="$(nuspec_value "$nuspec" licenseUrl)"
  case "$lurl" in ""|https://licenses.nuget.org/MIT) ok "licenseUrl ${lurl:-absent}" ;; *) bad "licenseUrl $lurl is not https://licenses.nuget.org/MIT" ;; esac
  if grep -q '<requireLicenseAcceptance>true' "$nuspec"; then bad "requireLicenseAcceptance is true"; else ok "no licence acceptance prompt"; fi
  [ "$(nuspec_value "$nuspec" authors)" = "$WANT_AUTHORS" ] && ok "authors $WANT_AUTHORS" || bad "authors '$(nuspec_value "$nuspec" authors)' (want '$WANT_AUTHORS')"
  [ "$(nuspec_value "$nuspec" copyright)" = "$WANT_COPYRIGHT" ] && ok "copyright" || bad "copyright '$(nuspec_value "$nuspec" copyright)' (want '$WANT_COPYRIGHT')"
  [ "$(nuspec_value "$nuspec" projectUrl)" = "$WANT_PROJECT_URL" ] && ok "projectUrl $WANT_PROJECT_URL" || bad "projectUrl '$(nuspec_value "$nuspec" projectUrl)' (want '$WANT_PROJECT_URL')"
  grep -q '<readme>README.md</readme>' "$nuspec" && ok "readme README.md" || bad "no <readme>README.md</readme>"
  grep -q '<description>.\{20,\}' "$nuspec" && ok "description" || bad "description missing/short"
  repo="$(grep -o '<repository [^>]*>' "$nuspec" | head -n1 || true)"
  case "$repo" in *' url="'"$WANT_REPO_URL"'"'*) ok "repository url $WANT_REPO_URL" ;; *) bad "repository element '${repo:-none}' (want url=\"$WANT_REPO_URL\")" ;; esac
  case "$repo" in *' type="git"'*) ok "repository type git" ;; *) bad "repository element '${repo:-none}' (want type=\"git\")" ;; esac
  case "$repo" in *commit=*) bad "repository commit in nuspec (packs must not depend on the checkout's git state)" ;; *) ok "no repository commit" ;; esac
  if [ "$id" = Gpx.Templates ]; then
    # The dotnet new template package: no assembly and no dependencies; the template.json default version is this package's.
    grep -q '<packageType name="Template"' "$nuspec" && ok "packageType Template" || bad "no <packageType name=\"Template\" />"
    for t in gpx-app:cs gpx-app-fsharp:fs; do
      ext="${t#*:}"; t="content/${t%:*}"
      for f in .template.config/template.json GpxApp.slnx global.json "GpxApp/GpxApp.${ext}proj" "GpxApp/Program.$ext" "GpxApp.Tests/GpxApp.Tests.${ext}proj"; do has "$d" "$t/$f"; done
      grep -q "\"defaultValue\": \"$ver\"" "$d/$t/.template.config/template.json" 2>/dev/null && ok "$t/.template.config/template.json defaults to Gpx $ver" \
        || bad "$t/.template.config/template.json does not default gpx-version to $ver"
    done
    [ -z "$(find "$d" -path "*/bin/*" -o -path "*/obj/*" | head -n1)" ] && ok "no bin/ or obj/ in the template" || bad "template content has bin/ or obj/"
  else
    grep -q 'targetFramework="net10.0"' "$nuspec" && ok "dependency group net10.0" || bad "no net10.0 dependency group"
    has "$d" "lib/net10.0/$id.dll"; has "$d" "lib/net10.0/$id.xml"
  fi
  has "$d" "README.md"; has "$d" "LICENSE.txt"; has "$d" "THIRD_PARTY_NOTICES.md"
  if [ -f "$d/LICENSE.txt" ] && [ -f "$ROOT/LICENSE" ]; then
    cmp -s "$d/LICENSE.txt" "$ROOT/LICENSE" && ok "LICENSE.txt matches the repository LICENSE" || bad "LICENSE.txt differs from the repository LICENSE"
  fi
  grep -q '^MIT License' "$d/LICENSE.txt" 2>/dev/null && ok "LICENSE.txt is the MIT licence" || bad "LICENSE.txt does not start with 'MIT License'"
  for f in $(expect_files "$id"); do
    has "$d" "$f"
    case "$f" in
      *wgpu_native*)
        up="$(upstream_copy "$id" "$f")"
        if [ -z "$up" ]; then info "$f: no verified upstream copy under ${WGPU_UP#$ROOT/}; identity not checked"
        elif [ -f "$d/$f" ]; then
          cmp -s "$d/$f" "$up" && ok "$f is byte-identical to the pinned upstream file" || bad "$f differs from the pinned upstream ${up#$ROOT/}"
        fi ;;
    esac
  done
  deps="$( (grep -o '<dependency id="[^"]*" version="[^"]*"' "$nuspec" || true) | sed -E 's/<dependency id="([^"]*)" version="([^"]*)"/\1 \2/' | tr '\n' ',' | sed 's/,$//')"
  info "dependencies: ${deps:-none}"
  if [ "$id" != Gpx ] && [ "$id" != Gpx.Templates ]; then
    case ",$deps," in *",Gpx "*) ok "depends on Gpx" ;; *) bad "$id is missing its Gpx dependency" ;; esac
    # The GPX analyzers ship in Gpx; a consumer that reaches Gpx through this package must get them too.
    if grep -E '<dependency id="Gpx\.?[A-Za-z.]*" [^>]*exclude="[^"]*Analyzers' "$nuspec" >/dev/null; then bad "$id excludes analyzers from a Gpx dependency"
    else ok "Gpx dependencies pass analyzers through"; fi
  fi
  while read -r dep range; do
    case "$dep" in
      Gpx|Gpx.*) [ "$range" = "[$ver]" ] && ok "$dep is pinned to [$ver]" || bad "$id depends on $dep $range (want [$ver])" ;;
      "") ;;
      FSharp.Core)
        # A minimum above the .NET 10 SDK's own FSharp.Core would fail restore there (NU1605, package downgrade).
        case "$id $range" in "Gpx.FSharp 10.0."*) ok "FSharp.Core minimum $range" ;; *) bad "$id depends on FSharp.Core $range (only Gpx.FSharp may, at 10.0.x)" ;; esac ;;
      *) bad "$id depends on third-party package $dep $range" ;;
    esac
  done < <(printf '%s\n' "$deps" | tr ',' '\n')
  seen="$seen $id "
  case "$id" in
    Gpx.Platform.Linux|Gpx.Platform.Windows)
      case ",$deps" in *",Gpx.Platform.Headless "*) bad "$id depends on Gpx.Platform.Headless" ;; *) ok "no dependency on Gpx.Platform.Headless" ;; esac
      [ -z "$(find "$d" -name Gpx.Platform.Headless.dll -print -quit)" ] && ok "bundles no Gpx.Platform.Headless assembly" || bad "$id bundles Gpx.Platform.Headless.dll"
      ;;
    Gpx.FSharp)
      case ",$deps" in *",FSharp.Core "*) ok "depends on FSharp.Core" ;; *) bad "$id is missing its FSharp.Core dependency" ;; esac
      case "$deps" in *,*,*) bad "$id has more dependencies than Gpx and FSharp.Core: $deps" ;; *) ok "depends on nothing else" ;; esac
      if [ -z "$(find "$d" -name 'FSharp.Core*' -print -quit)" ]; then ok "bundles no FSharp.Core"; else bad "$id bundles FSharp.Core"; fi
      ;;
    Gpx.Desktop)
      # The platform packages' buildTransitive targets (Mac shim and wgpu-native for Native AOT) and native files must reach the app.
      for p in Gpx.Platform.Mac Gpx.Platform.Windows Gpx.Platform.Linux Gpx.Renderer.Wgpu; do
        line="$(grep -o "<dependency id=\"$p\" [^>]*>" "$nuspec" | head -n1 || true)"
        case "$line" in "") bad "Gpx.Desktop does not depend on $p" ;; *exclude=*) bad "Gpx.Desktop excludes assets of $p: $line" ;; *) ok "depends on $p with every asset" ;; esac
      done
      ;;
  esac
  # Dev/test-only isolation (N2).
  if [ "$id" = Gpx.Testing ]; then
    want="Gpx,Gpx.Platform.Headless"
    got="$(echo "$deps" | tr ',' '\n' | awk 'NF {print $1}' | LC_ALL=C sort | paste -sd, -)"
    [ "$got" = "$want" ] && ok "dev/test-only: depends on exactly $want" || bad "Gpx.Testing dependencies '$got' (want '$want')"
    refs="$(LC_ALL=C grep -a -o -E 'xunit|NUnit|nunit|MSTest|Microsoft\.VisualStudio\.TestPlatform|Gpx\.Platform\.(Mac|Windows|Linux)|Gpx\.Testing\.Mac|Gpx\.DevTools' "$d/lib/net10.0/$id.dll" 2>/dev/null | sort -u | tr '\n' ' ' || true)"
    [ -z "$refs" ] && ok "Gpx.Testing.dll metadata names no test framework, platform backend or DevTools" || bad "Gpx.Testing.dll mentions: $refs"
  else
    case ",$deps" in *",Gpx.Testing "*) bad "$id depends on Gpx.Testing (dev/test-only)" ;; *) ok "no dependency on Gpx.Testing (dev/test-only)" ;; esac
    if [ "$id" != Gpx.DevTools ]; then
      case ",$deps" in *",Gpx.DevTools "*) bad "$id depends on Gpx.DevTools (Debug-only)" ;; *) ok "no dependency on Gpx.DevTools (Debug-only)" ;; esac
    fi
  fi
  stray="$(cd "$d" && find . -type f \( -name 'Gpx.Testing*.dll' -o -name 'Gpx.DevTools*.dll' \) ! -path "./lib/net10.0/$id.dll" | sed 's|^\./||' | tr '\n' ' ')"
  [ -z "$stray" ] && ok "bundles no Gpx.Testing / Gpx.DevTools assembly" || bad "bundles dev/test-only assemblies: $stray"
  if [ -d "$ROOT/api" ] && [ "$id" != Gpx.Templates ]; then [ -f "$ROOT/api/$id.txt" ] && ok "API baseline api/$id.txt exists" || bad "no API baseline api/$id.txt (packaging/api-check.sh)"; fi
  info "files: $(cd "$d" && find . -type f ! -name '*.nuspec' ! -name '[Content_Types].xml' ! -path './_rels/*' ! -path './package/*' | sed 's|^\./||' | sort | tr '\n' ' ')"
  # Leak scan (binary-safe fixed-string grep over every file in the package).
  leak=0
  while IFS= read -r -d '' f; do
    for s in "${FORBID[@]}"; do
      if LC_ALL=C grep -a -q -F -- "$s" "$f"; then
        bad "leak: '${s}' in ${f#$d/}"; leak=1
      fi
    done
    # Any other absolute user/home path (e.g. upstream CI build paths inside third-party binaries): reported, not failed.
    other="$(LC_ALL=C grep -a -o -E '(/Users/|/home/)[A-Za-z0-9._-]+/' "$f" | sort -u | head -n 5 | tr '\n' ' ' || true)"
    [ -n "$other" ] && info "foreign absolute paths in ${f#$d/}: $other(third-party build paths, not this machine)"
  done < <(find "$d" -type f -print0)
  [ "$leak" = 0 ] && ok "leak scan: none of ${#FORBID[@]} forbidden strings in any file"
  st=$([ "$fails" = "$pf0" ] && echo pass || echo fail)
  json_pk="$json_pk{\"id\":\"$id\",\"version\":\"$ver\",\"bytes\":$(wc -c < "$nupkg" | tr -d ' '),\"status\":\"$st\"},"
done
echo "" >> "$REPORT"; echo "== package set" >> "$REPORT"
set -- $versions
[ $# = 1 ] && ok "lockstep: every package is version $1" || bad "lockstep: the feed mixes versions:$versions"
for e in "${EXPECTED[@]}"; do case "$seen" in *" $e "*) ok "package $e present" ;; *) bad "package $e missing from the feed" ;; esac; done
for s in $seen; do case " ${EXPECTED[*]} " in *" $s "*) ;; *) bad "unexpected package $s" ;; esac; done

# Exercise NuGet's direct-dependency-wins rule without rebuilding the libraries or touching the feed.
# Repack the extracted core with just its package version bumped. Suppress NU1608 in this probe so
# only our own diagnostic can pass the negative test, even when the consumer ignores NuGet warnings.
check_lockstep() (
  local version="$1" base="${1%%-*}" later root="$WORK/consumer" leaf=Gpx.Platform.Linux
  later="${base%.*}.$((${base##*.} + 1))"
  mkdir -p "$root" "$WORK/feed" || return 1
  sed "s|<version>.*</version>|<version>$later</version>|" "$WORK/Gpx.$version/Gpx.nuspec" > "$root/Gpx.nuspec" || return 1
  mv "$root/Gpx.nuspec" "$WORK/Gpx.$version/Gpx.nuspec" || return 1
  (cd "$WORK/Gpx.$version" && zip -qr "$WORK/feed/Gpx.$later.nupkg" .) || return 1
  if [ "$MANAGED_DESKTOP" = 0 ]; then leaf=Gpx.Kit; fi
  cat > "$root/Probe.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <!-- net11.0 uses the host 11.0.100 SDK's built-in targeting pack so this lockstep probe runs offline against the local feed. -->
    <TargetFramework>net11.0</TargetFramework>
    <NoWarn>NU1608</NoWarn>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="$leaf" Version="[$version]" />
    <PackageReference Include="Gpx.Desktop" Version="[$version]" Condition="'$MANAGED_DESKTOP' == '0'" />
    <PackageReference Include="Gpx" Version="[$later]" Condition="'\$(MixVersions)' == 'true'" />
  </ItemGroup>
</Project>
EOF
  export NUGET_PACKAGES="$WORK/packages"
  local sdk="${GPX_SDK_ROOT:-$ROOT/.tools/dotnet-sdk-11.0.100}/dotnet"
  [ -x "$sdk" ] || sdk=dotnet
  local build=("$sdk" build "$root/Probe.csproj" -m:2 --disable-build-servers --source "$FEED" --source "$WORK/feed")
  "${build[@]}" || return 1
  if "${build[@]}" -p:MixVersions=true 2>&1 | tee "$root/mixed.log"; then return 1; fi
  # In the full graph the Linux platform arrives only through Desktop.
  grep -F 'GPXPKG001' "$root/mixed.log" | grep -F "Gpx $later" | grep -F "$leaf $version" | grep -F "Gpx.Platform.Linux $version" >/dev/null
)
if [ "$fails" = 0 ]; then
  if check_lockstep "$1" > "$OUTDIR/lockstep.log" 2>&1; then ok "lockstep: matching graph builds, mixed graph fails with GPXPKG001"
  else bad "lockstep consumer check failed (see $OUTDIR/lockstep.log)"; fi
fi
echo "" >> "$REPORT"; echo "checks: $checks, failures: $fails" >> "$REPORT"
printf '{"stamp":"%s","feed":"%s","packages":[%s],"checks":%d,"failures":%d}\n' "$STAMP" "$FEED" "${json_pk%,}" "$checks" "$fails" > "$OUTDIR/summary.json"
cat "$REPORT"
[ "$fails" = 0 ] && echo "verify-packages: OK ($checks checks) -> $OUTDIR" || { echo "verify-packages: $fails FAILED of $checks -> $OUTDIR" >&2; exit 1; }
