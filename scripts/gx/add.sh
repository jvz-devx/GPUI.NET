#!/usr/bin/env bash
# ./gx add <component...> [--to DIR] [--namespace NS] [--force] [--dry-run] | ./gx add --list
# Copies Gpx.Kit component source into your app so you own and can restyle it (the
# shadcn model). Local only: reads src/Gpx.Kit/registry.json and src/Gpx.Kit/Components/*.cs, never the network.
# Each copy gets a provenance header (Gpx version, source path, sha256 of the source, date), its namespace rewritten to
# yours and 'using Gpx; using Gpx.ComponentKit;' added (the source relied on being inside namespace Gpx), so it keeps using Gpx.Kit's Base layer and theme (keep the Gpx.Kit reference).
# Copies call LocalKit.X (a generated LocalKit.cs: Kit's factories in your namespace) so copies build each other; Ui.X calls
# become global::Gpx.Ui.X because a folder named Ui would hide Gpx.Ui. The default folder is ./Controls: a namespace ending in .Ui
# or .Kit would hide Gpx.Ui or Kit in your own code under the parent namespace, so such a namespace is refused.
# Refuses to overwrite a component you name unless --force; a required component that an earlier add already copied (Menu.cs for
# select after command-palette) is kept as it is. Checks every target before writing any. Prints the files written.
# bash 3.2 compatible (macOS /bin/bash): no associative arrays, no mapfile. JSON is read with macOS plutil, or with jq where
# plutil is missing (Linux CI and the queue gate run scripts/gx/kit-add-check.sh); see scripts/gx/registry.sh.
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
source "$S/registry.sh"

KIT="$ROOT/src/Gpx.Kit"
REG="$KIT/registry.json"
[ -f "$REG" ] || die "add: registry not found: ${REG#$ROOT/}"
reg_reader >/dev/null || die "add: needs macOS plutil or jq to read ${REG#$ROOT/}"

reg() { reg_extract "$REG" "$1"; }

usage() {
  cat >&2 <<'EOF'
usage: ./gx add <component...> [--to DIR] [--namespace NS] [--force] [--dry-run]
       ./gx add --list
  --to DIR        where to write the files (default: ./Controls under the current directory)
  --namespace NS  C# namespace for the copies (default: the nearest .csproj name above DIR + the folders below it)
  --force         overwrite files that already exist
  --dry-run       print what would be written, write nothing
example: ./gx add button dialog --to examples/MyApp/Controls
EOF
}

list() {
  local n i id
  n=$(reg order)
  echo "Gpx.Kit components (./gx add <name>):"
  i=0
  while [ "$i" -lt "$n" ]; do
    id=$(reg "order.$i")
    printf '  %-16s %s\n' "$id" "$(reg "components.$id.title")"
    i=$((i + 1))
  done
  echo "Not copyable: toast, base (see notCopyable in src/Gpx.Kit/registry.json)."
}

to=""; ns=""; force=0; dry=0; names=""
while [ $# -gt 0 ]; do
  case "$1" in
    --list|-l) list; exit 0 ;;
    --help|-h) usage; exit 0 ;;
    --to) [ $# -ge 2 ] || die "add: --to needs a directory"; to="$2"; shift ;;
    --namespace|--ns) [ $# -ge 2 ] || die "add: --namespace needs a value"; ns="$2"; shift ;;
    --force|-f) force=1 ;;
    --dry-run|-n) dry=1 ;;
    -*) usage; die "add: unknown option $1" ;;
    *) names="$names $1" ;;
  esac
  shift
done
[ -n "$(printf '%s' "$names" | tr -d ' ')" ] || { usage; die "add: name at least one component (./gx add --list shows them)"; }

# Resolve names (lowercase, aliases), then add requires recursively; de-duplicated and ordered in $ids.
ids=""
resolve() {
  local id req n i
  id=$(printf '%s' "$1" | tr '[:upper:]' '[:lower:]')
  if ! reg "components.$id.title" >/dev/null; then
    if reg "aliases.$id" >/dev/null; then id=$(reg "aliases.$id")
    elif reg "notCopyable.$id" >/dev/null; then die "add: '$id' cannot be copied: $(reg "notCopyable.$id")"
    else die "add: unknown component '$1'. Run ./gx add --list to see the names."
    fi
  fi
  case " $ids " in *" $id "*) return 0 ;; esac
  n=$(reg "components.$id.requires"); i=0
  while [ "$i" -lt "$n" ]; do req=$(reg "components.$id.requires.$i"); resolve "$req"; i=$((i + 1)); done
  ids="$ids $id"
}
for name in $names; do resolve "$name"; done
# The components named on the command line (aliases resolved); the rest of $ids came in through "requires".
named=""
for name in $names; do
  id=$(printf "%s" "$name" | tr "[:upper:]" "[:lower:]"); reg "components.$id.title" >/dev/null || id=$(reg "aliases.$id")
  named="$named $id"
done

# Target directory and namespace.
[ -n "$to" ] || to="$PWD/Controls"
case "$to" in /*) ;; *) to="$PWD/$to" ;; esac
if [ -z "$ns" ]; then
  d="$to"; rel=""; proj=""
  while [ "$d" != "/" ] && [ -n "$d" ]; do
    if [ -d "$d" ]; then
      proj=$(find "$d" -maxdepth 1 -name '*.csproj' 2>/dev/null | head -n1)
      [ -n "$proj" ] && break
    fi
    rel="$(basename "$d")${rel:+.$rel}"
    d=$(dirname "$d")
  done
  [ -n "$proj" ] || die "add: no .csproj found above $to; pass --namespace MyApp.Controls"
  ns="$(basename "$proj" .csproj)${rel:+.$rel}"
fi
printf '%s' "$ns" | grep -Eq '^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$' || die "add: '$ns' is not a valid C# namespace; pass --namespace MyApp.Controls"
case ".$ns" in
  *.Ui|*.Kit) die "add: namespace $ns would hide Gpx.${ns##*.} in your code under ${ns%.*} (Ui.Div() would look in $ns); copy into another folder (--to Controls) or pass --namespace ${ns%.*}.Controls" ;;
esac

# Collect source files (de-duplicated) and check every target before writing any.
srcs=""; named_srcs=""
for id in $ids; do
  n=$(reg "components.$id.files"); i=0
  while [ "$i" -lt "$n" ]; do
    f=$(reg "components.$id.files.$i")
    [ -f "$KIT/$f" ] || die "add: registry lists $f for '$id' but src/Gpx.Kit/$f does not exist"
    case " $srcs " in *" $f "*) ;; *) srcs="$srcs $f" ;; esac
    case " $named " in *" $id "*) named_srcs="$named_srcs $f" ;; esac
    i=$((i + 1))
  done
done
keep=""
for f in $srcs; do
  dst="$to/$(basename "$f")"
  if [ -e "$dst" ] && [ $force = 0 ]; then
    case " $named_srcs " in *" $f "*) ;; *) keep="$keep $f"; continue ;; esac
    die "add: ${dst#$PWD/} already exists; pass --force to overwrite it (your edits there would be lost)"; fi
  [ "$(grep -c '^namespace Gpx\.ComponentKit;$' "$KIT/$f")" = 1 ] || die "add: src/Gpx.Kit/$f has no single 'namespace Gpx.ComponentKit;' line to rewrite"
done

# LocalKit.cs: Gpx.Kit's Kit factory class renamed LocalKit in your namespace. Its factories build your copies where they
# exist and Gpx.Kit's components otherwise; copied files call LocalKit.X instead of Kit.X so they use each other.
kit_dst="$to/LocalKit.cs"; write_kit=1
if [ -e "$kit_dst" ] && [ $force = 0 ]; then write_kit=0; fi

# copy_one <src-rel> <dst> <class-rename: 0|1>
copy_one() {
  local f="$1" dst="$2" rename="$3" sha tmp
  sha=$(shasum -a 256 "$KIT/$f" | awk '{print $1}')
  tmp="$dst.gx-add.$$"
  {
    echo "// Copied from Gpx.Kit $GPX_VERSION src/Gpx.Kit/$f (sha256 $sha) by ./gx add on $date_utc."
    echo "// You own this copy: edit it freely. It still uses Gpx.Kit's Base layer and theme, so keep the Gpx.Kit reference."
    echo "// Types here shadow Gpx.Kit's types of the same name inside namespace $ns; LocalKit.X builds them."
    sed -E -e "s/^namespace Gpx\.ComponentKit;\$/namespace $ns;/" \
           -e 's/(^|[^A-Za-z0-9_.])Ui\./\1global::Gpx.Ui./g' \
           -e 's/(^|[^A-Za-z0-9_.])Kit\./\1LocalKit./g' "$KIT/$f" |
      { if [ "$rename" = 1 ]; then sed -E 's/^public static class Kit$/public static class LocalKit/'; else cat; fi; } |
      awk -v aliases="$aliases" 'BEGIN{done=0; n=split(aliases, a, ";")} /^using /&&!done{print "using Gpx;"; print "using Gpx.ComponentKit;"; for (k = 1; k <= n; k++) { s = a[k]; sub(/^ +/, "", s); if (s != "") print s ";" } done=1} {print}'
  } > "$tmp"
  mv -f "$tmp" "$dst"
  echo "${dst#$PWD/}"
}

# using-aliases for Gpx.Kit types that share a name with Gpx.Components types (registry typeAliases).
aliases=""
n=$(reg typeAliases 2>/dev/null || echo 0); i=0
while [ "$i" -lt "$n" ]; do t=$(reg "typeAliases.$i"); aliases="$aliases using $t = Gpx.ComponentKit.$t;"; i=$((i + 1)); done

date_utc=$(date -u +%Y-%m-%dT%H:%M:%SZ)
if [ $dry = 1 ]; then
  for f in $srcs; do case " $keep " in *" $f "*) echo "would keep ${to#$PWD/}/$(basename "$f") (copied before)"; continue ;; esac; echo "would write ${to#$PWD/}/$(basename "$f") (from src/Gpx.Kit/$f, namespace $ns)"; done
  [ $write_kit = 1 ] && echo "would write ${kit_dst#$PWD/} (LocalKit factories, from src/Gpx.Kit/Kit.cs)"
  exit 0
fi
mkdir -p "$to"
for f in $srcs; do
  case " $keep " in *" $f "*) note "add: kept your ${to#$PWD/}/$(basename "$f") (copied before; --force replaces it)"; continue ;; esac
  copy_one "$f" "$to/$(basename "$f")" 0
done
if [ $write_kit = 1 ]; then
  [ "$(grep -c '^public static class Kit$' "$KIT/Kit.cs")" = 1 ] || die "add: src/Gpx.Kit/Kit.cs has no 'public static class Kit' line to rename"
  copy_one "Kit.cs" "$kit_dst" 1
else
  note "add: kept your ${kit_dst#$PWD/} (pass --force to regenerate it)"
fi
note "add: copied$(printf ' %s' $ids) into ${to#$PWD/} (namespace $ns)"
