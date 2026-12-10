#!/usr/bin/env bash
# scripts/gx/kit-add-check.sh [--feed DIR [--version V]] [--work DIR] [--out DIR] [--keep]
# Checks that ./gx add output compiles in a standalone app that is not a friend assembly of any Gpx package.
#  1. Creates a console app (dotnet new console defaults: net11.0, Nullable, ImplicitUsings; plus the AOT and trim analyzers) in a
#     fresh directory OUTSIDE the checkout, fenced with empty Directory.Build.props/.targets so no repository build settings leak in.
#     Its assembly name (KitAddCheck) must not appear in any InternalsVisibleTo of src/; the script checks that.
#  2. Runs scripts/gx/add.sh once per component in src/Gpx.Kit/registry.json "order" (each into its own folder and namespace, so a
#     component must compile with only the files its "requires" brings), and once with every component together.
#  3. dotnet build -c Release -warnaserror: must succeed with 0 warnings and 0 errors.
# References: by default a ProjectReference to src/Gpx.Kit (fast, before packing). With --feed, a PackageReference to Gpx.Kit from that
# folder feed (version from Gpx.<version>.nupkg, or --version), restored into a private NuGet cache: what a package consumer gets.
# macOS only, like ./gx add (plutil reads the registry). Runs under the shared heavy-work lock (scripts/locked.sh).
# Output: DIR (default results/<GPX_AGENT, default dx>/kit-add-check-<stamp>/): build.log, files.txt, summary.txt.
# Exit: 0 pass, 1 check failed, 2 usage error. DOTNET overrides the dotnet executable (default: the project-local SDK from env.sh).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
source "$ROOT/packaging/version.sh"
ARGS=("$@")
die2() { echo "kit-add-check: $*" >&2; exit 2; }
fail() { echo "kit-add-check: FAILED: $*" >&2; [ -n "${OUT:-}" ] && echo "FAILED: $*" >> "$OUT/summary.txt"; exit 1; }

FEED=""; VERSION=""; WORK=""; OUT=""; KEEP=0
while [ $# -gt 0 ]; do
  case "$1" in
    --feed) [ $# -ge 2 ] || die2 "--feed needs a directory"; FEED="$2"; shift ;;
    --version) [ $# -ge 2 ] || die2 "--version needs a value"; VERSION="$2"; shift ;;
    --work) [ $# -ge 2 ] || die2 "--work needs a directory"; WORK="$2"; shift ;;
    --out) [ $# -ge 2 ] || die2 "--out needs a directory"; OUT="$2"; shift ;;
    --keep) KEEP=1 ;;
    -h|--help) sed -n '2,/^set -euo/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//'; exit 0 ;;
    *) die2 "unknown option $1 (--help)" ;;
  esac; shift
done
[ -z "$VERSION" ] || [ -n "$FEED" ] || die2 "--version needs --feed"
command -v plutil >/dev/null 2>&1 || [ -x /usr/bin/plutil ] || die2 "needs macOS plutil (./gx add reads src/Gpx.Kit/registry.json with it)"

if [ "${GPX_IN_LOCK:-}" != "1" ]; then GPX_AGENT="${GPX_AGENT:-dx}" exec "$ROOT/scripts/locked.sh" "$0" ${ARGS[@]+"${ARGS[@]}"}; fi
source "$ROOT/scripts/env.sh"
D="${DOTNET:-$DOTNET_ROOT/dotnet}"
REG="$ROOT/src/Gpx.Kit/registry.json"
reg() { plutil -extract "$1" raw -o - "$REG"; }

STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
OUT="${OUT:-$ROOT/results/${GPX_AGENT:-dx}/kit-add-check-$STAMP}"
mkdir -p "$OUT"; OUT="$(cd "$OUT" && pwd)"; : > "$OUT/summary.txt"
say() { echo "[kit-add-check] $*" | tee -a "$OUT/summary.txt" >&2; }

# Feed mode: resolve the folder feed and the Gpx.Kit version.
if [ -n "$FEED" ]; then
  [ -d "$FEED" ] || die2 "feed $FEED does not exist"
  FEED="$(cd "$FEED" && pwd)"
  if [ -z "$VERSION" ]; then
    for p in "$FEED"/Gpx.[0-9]*.nupkg; do
      if [ -f "$p" ]; then VERSION="$(basename "$p" .nupkg)"; VERSION="${VERSION#Gpx.}"; fi
    done
    [ -n "$VERSION" ] || die2 "no Gpx.<version>.nupkg in $FEED (pass --version)"
  fi
  gpx_version_kind "$VERSION" >/dev/null || die2 "'$VERSION' is not a valid package version (packaging/version.sh)"
  [ -f "$FEED/Gpx.Kit.$VERSION.nupkg" ] || die2 "no Gpx.Kit.$VERSION.nupkg in $FEED"
fi

# Work directory: fresh and outside the checkout (a Directory.Build.props above it would change the build).
if [ -z "$WORK" ]; then WORK="$(mktemp -d "${TMPDIR:-/tmp}/gpx-kit-add.XXXXXX")"; else
  case "$WORK" in /*) ;; *) WORK="$PWD/$WORK" ;; esac
  case "$WORK/" in "$ROOT"/*) die2 "--work $WORK is inside the checkout; use a directory outside $ROOT" ;; esac
  mkdir -p "$WORK"; WORK="$(cd "$WORK" && pwd)"
fi
case "$WORK/" in "$ROOT"/*) die2 "--work $WORK is inside the checkout; use a directory outside $ROOT" ;; esac
[ -z "$(ls -A "$WORK")" ] || die2 "--work $WORK is not empty"
[ "$KEEP" = 1 ] || trap 'rm -rf "$WORK"' EXIT
APP_NAME=KitAddCheck
APP="$WORK/$APP_NAME"; mkdir -p "$APP"
say "work $WORK, references $([ -n "$FEED" ] && echo "package Gpx.Kit $VERSION from $FEED" || echo "project src/Gpx.Kit")"

# 1. Not a friend: no src/ project or source grants internals to this assembly name.
friends="$( { grep -ho 'InternalsVisibleTo Include="[^"]*"' "$ROOT"/src/*/*.csproj 2>/dev/null || true;
              grep -rho 'InternalsVisibleTo("[^",)]*' "$ROOT/src" --include='*.cs' 2>/dev/null || true; } |
            sed -e 's/.*Include="\([^"]*\)".*/\1/' -e 's/.*("//' | sort -u | tr '\n' ' ')"
case " $friends " in *" $APP_NAME "*) fail "$APP_NAME is listed as an InternalsVisibleTo friend in src/" ;; esac
say "not a friend: $APP_NAME is not among the InternalsVisibleTo names in src/ ($friends)"

printf '<Project>\n  <!-- Stops MSBuild from importing a Directory.Build.props/.targets from a parent folder. -->\n</Project>\n' > "$WORK/Directory.Build.props"
cp "$WORK/Directory.Build.props" "$WORK/Directory.Build.targets"
cp "$ROOT/global.json" "$WORK/global.json"
if [ -n "$FEED" ]; then
  ref="    <PackageReference Include=\"Gpx.Kit\" Version=\"$VERSION\" />"
  cat > "$WORK/nuget.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="gpx-feed" value="$FEED" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="gpx-feed"><package pattern="Gpx" /><package pattern="Gpx.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
EOF
  # A package of the same id and version from an earlier pack must not be served from the global cache.
  export NUGET_PACKAGES="$WORK/nuget-packages"
else
  ref="    <ProjectReference Include=\"$ROOT/src/Gpx.Kit/Gpx.Kit.csproj\" />"
fi
cat > "$APP/$APP_NAME.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AssemblyName>$APP_NAME</AssemblyName>
    <RootNamespace>$APP_NAME</RootNamespace>
    <EnableAotAnalyzer>true</EnableAotAnalyzer>
    <EnableTrimAnalyzer>true</EnableTrimAnalyzer>
  </PropertyGroup>
  <ItemGroup>
$ref
  </ItemGroup>
</Project>
EOF

# 2. Copy every component on its own, then all of them together.
pascal() { printf '%s' "$1" | awk -F- '{ s = ""; for (i = 1; i <= NF; i++) s = s toupper(substr($i, 1, 1)) substr($i, 2); print s }'; }
n="$(reg order)"; i=0; ids=""
while [ "$i" -lt "$n" ]; do ids="$ids $(reg "order.$i")"; i=$((i + 1)); done
[ -n "$ids" ] || fail "registry order is empty"
namespaces=""
copy() {  # copy <namespace suffix> <component...>
  local ns="$APP_NAME.$1"; shift
  (cd "$APP" && "$ROOT/scripts/gx/add.sh" "$@" --to "$APP/Ui/${ns#$APP_NAME.}" --namespace "$ns") >> "$OUT/add.log" 2>&1 \
    || { cat "$OUT/add.log" >&2; fail "./gx add $* failed (see $OUT/add.log)"; }
  namespaces="$namespaces $ns"
}
for id in $ids; do copy "Only$(pascal "$id")" "$id"; done
copy AllComponents $ids
(cd "$APP" && find Ui -type f -name '*.cs' | LC_ALL=C sort) > "$OUT/files.txt"
say "copied $(echo $ids | wc -w | tr -d ' ') components one by one and together: $(wc -l < "$OUT/files.txt" | tr -d ' ') files ($OUT/files.txt)"
if grep -rl '^namespace Gpx\.ComponentKit;$' "$APP/Ui" >/dev/null 2>&1; then fail "a copied file still declares namespace Gpx.ComponentKit"; fi

# Program.cs names each copy's LocalKit, so every namespace is compiled and used.
{
  echo "// Generated by scripts/gx/kit-add-check.sh."
  echo "Type[] kits = ["
  for ns in $namespaces; do echo "    typeof($ns.LocalKit),"; done
  echo "];"
  echo 'Console.WriteLine(string.Join(Environment.NewLine, kits.Select(t => t.FullName)));'
} > "$APP/Program.cs"

# 3. Release build, warnings as errors.
say "dotnet build -c Release -warnaserror"
set +e
(cd "$WORK" && "$D" build "$APP/$APP_NAME.csproj" -c Release -warnaserror -nodeReuse:false -m:"${GPX_MAXCPU:-4}" -p:UseSharedCompilation=false) > "$OUT/build.log" 2>&1
rc=$?
set -e
nwarn="$(grep -cE ': warning [A-Z]+[0-9]+' "$OUT/build.log" || true)"
nerr="$(grep -cE ': error [A-Z]+[0-9]+' "$OUT/build.log" || true)"
if [ "$rc" != 0 ] || [ "$nwarn" != 0 ] || [ "$nerr" != 0 ]; then
  grep -E ': (warning|error) ' "$OUT/build.log" | sed -E 's/ \[[^]]*\]$//' | sort -u | head -n 40 >&2 || true
  fail "build exit $rc, $nwarn warnings, $nerr errors (see $OUT/build.log)"
fi
say "PASS: $APP_NAME builds in Release with -warnaserror: 0 warnings, 0 errors ($(echo $namespaces | wc -w | tr -d ' ') copy sets) -> $OUT"
