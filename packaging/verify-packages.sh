#!/usr/bin/env bash
# packaging/verify-packages.sh — check the local GPUI.NET packages (lane N; round 2: lane N2). Read-only on the feed; portable bash (macOS, Linux, Git Bash).
#   packaging/verify-packages.sh [FEED] [--managed-desktop] [--out DIR] [--forbid STRING]...
# FEED defaults to artifacts/packages. --managed-desktop verifies a feed with only Gpx and the Linux and Windows platforms.
# Report: DIR (default results/N/verify-packages-<stamp>)/report.txt + summary.json.
# Checks per package: nuspec (id, -local version, no licence, readme, description, no repository url/commit, net11.0 dependency group),
# lib/net11.0/<id>.dll + .xml, README.md, the native assets / buildTransitive targets / notices each package must carry, and a leak scan of
# every file (binaries included) for absolute paths of this machine: the checkout, the user's home, temp dirs, the host name.
# Round 2 (N2): the expected package set is complete; dev/test-only isolation (no package depends on or bundles Gpx.Testing or
# Gpx.DevTools; Gpx.Testing depends on exactly Gpx + Gpx.Platform.Headless and names no test framework or platform backend in its
# metadata strings); an API baseline api/<Id>.txt exists for every package (when api/ is present).
# Exit 0 only if every check passes.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
FEED="$ROOT/artifacts/packages"; OUTDIR=""; EXTRA=(); MANAGED_DESKTOP=0
while [ $# -gt 0 ]; do
  case "$1" in
    --out) OUTDIR="$2"; shift ;;
    --forbid) EXTRA+=("$2"); shift ;;
    --managed-desktop) MANAGED_DESKTOP=1 ;;
    -*) echo "verify-packages: unknown option $1" >&2; exit 2 ;;
    *) FEED="$1" ;;
  esac; shift
done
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
    Gpx.Platform.Mac) echo "runtimes/osx-arm64/native/libgpx_native.dylib staticlib/osx-arm64/libgpx_native.a buildTransitive/Gpx.Platform.Mac.targets THIRD-PARTY-NOTICES.md" ;;
    Gpx.Renderer.Wgpu) echo "runtimes/osx-arm64/native/libwgpu_native.dylib staticlib/osx-arm64/libwgpu_native.a runtimes/win-x64/native/wgpu_native.dll runtimes/linux-x64/native/libwgpu_native.so buildTransitive/Gpx.Renderer.Wgpu.targets THIRD-PARTY-NOTICES.md licenses/wgpu-native/LICENSE.MIT licenses/wgpu-native/LICENSE.APACHE licenses/wgpu-native/CRATES-INVENTORY.md licenses/webgpu-headers/LICENSE.webgpu-headers" ;;
    *) echo "" ;;
  esac
}

shopt -s nullglob
seen=" "
EXPECTED=(Gpx Gpx.Components Gpx.Kit Gpx.Platform.Headless Gpx.Platform.Mac Gpx.Renderer.Wgpu Gpx.Platform.Windows Gpx.Platform.Linux Gpx.DevTools Gpx.Testing)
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
  case "$ver" in 0.*-local*) ok "version $ver is a 0.x -local prerelease" ;; *) bad "version $ver is not 0.x-*-local" ;; esac
  if grep -qE '<license[ >]|<licenseUrl>' "$nuspec"; then bad "nuspec declares a licence (none chosen yet)"; else ok "no licence in nuspec (decision pending)"; fi
  grep -q '<readme>README.md</readme>' "$nuspec" && ok "readme README.md" || bad "no <readme>README.md</readme>"
  grep -q '<description>.\{20,\}' "$nuspec" && ok "description" || bad "description missing/short"
  if grep -qE '<repository[^>]*(url|commit)=' "$nuspec"; then bad "repository url/commit in nuspec"; else ok "no repository url/commit"; fi
  grep -q 'targetFramework="net11.0"' "$nuspec" && ok "dependency group net11.0" || bad "no net11.0 dependency group"
  has "$d" "lib/net11.0/$id.dll"; has "$d" "lib/net11.0/$id.xml"; has "$d" "README.md"
  for f in $(expect_files "$id"); do has "$d" "$f"; done
  deps="$( (grep -o '<dependency id="[^"]*" version="[^"]*"' "$nuspec" || true) | sed -E 's/<dependency id="([^"]*)" version="([^"]*)"/\1 \2/' | tr '\n' ',' | sed 's/,$//')"
  info "dependencies: ${deps:-none}"
  if [ "$id" != Gpx ]; then
    case ",$deps," in *",Gpx "*) ok "depends on Gpx" ;; *) bad "$id is missing its Gpx dependency" ;; esac
  fi
  while read -r dep range; do
    case "$dep" in
      Gpx|Gpx.*) [ "$range" = "[$ver]" ] && ok "$dep is pinned to [$ver]" || bad "$id depends on $dep $range (want [$ver])" ;;
    esac
  done < <(printf '%s\n' "$deps" | tr ',' '\n')
  seen="$seen $id "
  case "$id" in
    Gpx.Platform.Linux|Gpx.Platform.Windows)
      case ",$deps" in *",Gpx.Platform.Headless "*) bad "$id depends on Gpx.Platform.Headless" ;; *) ok "no dependency on Gpx.Platform.Headless" ;; esac
      [ -z "$(find "$d" -name Gpx.Platform.Headless.dll -print -quit)" ] && ok "bundles no Gpx.Platform.Headless assembly" || bad "$id bundles Gpx.Platform.Headless.dll"
      ;;
  esac
  # Dev/test-only isolation (N2).
  if [ "$id" = Gpx.Testing ]; then
    want="Gpx,Gpx.Platform.Headless"
    got="$(echo "$deps" | tr ',' '\n' | awk 'NF {print $1}' | LC_ALL=C sort | paste -sd, -)"
    [ "$got" = "$want" ] && ok "dev/test-only: depends on exactly $want" || bad "Gpx.Testing dependencies '$got' (want '$want')"
    refs="$(LC_ALL=C grep -a -o -E 'xunit|NUnit|nunit|MSTest|Microsoft\.VisualStudio\.TestPlatform|Gpx\.Platform\.(Mac|Windows|Linux)|Gpx\.Testing\.Mac|Gpx\.DevTools' "$d/lib/net11.0/$id.dll" 2>/dev/null | sort -u | tr '\n' ' ' || true)"
    [ -z "$refs" ] && ok "Gpx.Testing.dll metadata names no test framework, platform backend or DevTools" || bad "Gpx.Testing.dll mentions: $refs"
  else
    case ",$deps" in *",Gpx.Testing "*) bad "$id depends on Gpx.Testing (dev/test-only)" ;; *) ok "no dependency on Gpx.Testing (dev/test-only)" ;; esac
    if [ "$id" != Gpx.DevTools ]; then
      case ",$deps" in *",Gpx.DevTools "*) bad "$id depends on Gpx.DevTools (Debug-only)" ;; *) ok "no dependency on Gpx.DevTools (Debug-only)" ;; esac
    fi
  fi
  stray="$(cd "$d" && find . -type f \( -name 'Gpx.Testing*.dll' -o -name 'Gpx.DevTools*.dll' \) ! -path "./lib/net11.0/$id.dll" | sed 's|^\./||' | tr '\n' ' ')"
  [ -z "$stray" ] && ok "bundles no Gpx.Testing / Gpx.DevTools assembly" || bad "bundles dev/test-only assemblies: $stray"
  if [ -d "$ROOT/api" ]; then [ -f "$ROOT/api/$id.txt" ] && ok "API baseline api/$id.txt exists" || bad "no API baseline api/$id.txt (packaging/api-check.sh)"; fi
  info "files: $(cd "$d" && find . -type f ! -name '*.nuspec' ! -name '[Content_Types].xml' ! -path './_rels/*' ! -path './package/*' | sed 's|^\./||' | sort | tr '\n' ' ')"
  # Leak scan (binary-safe fixed-string grep over every file in the package).
  leak=0
  while IFS= read -r -d '' f; do
    for s in "${FORBID[@]}"; do
      if LC_ALL=C grep -a -q -F -- "$s" "$f"; then bad "leak: '${s}' in ${f#$d/}"; leak=1; fi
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
for e in "${EXPECTED[@]}"; do case "$seen" in *" $e "*) ok "package $e present" ;; *) bad "package $e missing from the feed" ;; esac; done
for s in $seen; do case " ${EXPECTED[*]} " in *" $s "*) ;; *) bad "unexpected package $s" ;; esac; done
echo "" >> "$REPORT"; echo "checks: $checks, failures: $fails" >> "$REPORT"
printf '{"stamp":"%s","feed":"%s","packages":[%s],"checks":%d,"failures":%d}\n' "$STAMP" "$FEED" "${json_pk%,}" "$checks" "$fails" > "$OUTDIR/summary.json"
cat "$REPORT"
[ "$fails" = 0 ] && echo "verify-packages: OK ($checks checks) -> $OUTDIR" || { echo "verify-packages: $fails FAILED of $checks -> $OUTDIR" >&2; exit 1; }
