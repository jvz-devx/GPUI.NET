# shellcheck shell=bash
# packaging/version.sh — package version rules shared by pack.sh, verify-packages.sh and .github/workflows/release.yml. Sourced.
# bash 3.2 compatible (macOS /bin/bash). packaging/verify-consumer.cs implements the same rules in C#. Policy: docs/VERSIONING.md.
#
# A package version is SemVer 2.0 MAJOR.MINOR.PATCH[-PRERELEASE] with
#   - no leading zeros in numeric parts, no build metadata (+...): NuGet drops it from file names and the lockstep checks compare names;
#   - lower-case prerelease identifiers only (nuget.org stores ids and versions lower-case; mixed case only causes mismatches).
# Kinds:
#   local       X.Y.Z-local or X.Y.Z-local.N   local test build, never published (the default: 0.1.0-local)
#   prerelease  X.Y.Z-<label>                  public prerelease (0.1.0-preview.1, 0.1.0-rc.1, ...); needs --release to pack
#   stable      X.Y.Z                          public release; needs --release to pack
# A release (pack.sh --release, verify-packages.sh --release, verify-consumer.cs --release) refuses any version that contains "local".

_gpx_semver_id='(0|[1-9][0-9]*|[0-9]*[a-z-][0-9a-z-]*)'
GPX_SEMVER_RE="^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(-${_gpx_semver_id}(\\.${_gpx_semver_id})*)?\$"

# gpx_version_kind VERSION: prints local, prerelease or stable. Returns 1 (prints nothing) when VERSION breaks the rules above.
gpx_version_kind() {
  [[ "$1" =~ $GPX_SEMVER_RE ]] || return 1
  case "$1" in
    *-local|*-local.*) echo local ;;
    *-*) echo prerelease ;;
    *) echo stable ;;
  esac
}

# gpx_release_version_ok VERSION: true when VERSION may be released (valid, not local, no "local" anywhere).
gpx_release_version_ok() {
  local kind
  kind="$(gpx_version_kind "$1")" || return 1
  [ "$kind" != local ] || return 1
  case "$1" in *local*) return 1 ;; esac
}

# gpx_default_package_version ROOT: <Version> from ROOT/Directory.Build.props + "-local" (0.1.0-local).
gpx_default_package_version() {
  local v
  v="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$1/Directory.Build.props" | head -n1)"
  echo "${v:-0.1.0}-local"
}

# The release checkout includes all tags. Never silently validate a follow-up release against
# itself. A patch must have a predecessor in its own minor, not an arbitrary earlier minor.
gpx_previous_stable() {
  local root=$1 version=$2 major minor patch tags tag previous
  [ "$(gpx_version_kind "$version")" = stable ] || return 1
  IFS=. read -r major minor patch <<< "$version"
  if [ "$major" = 0 ] || [ "$version" = "$major.0.0" ]; then return 0; fi
  [ "$(git -C "$root" rev-parse --is-shallow-repository)" = false ] || return 1
  tags=$(git -C "$root" tag --list "v$major.*" --sort=-version:refname) || return 1
  while IFS= read -r tag; do
    previous=${tag#v}
    [ "$(gpx_version_kind "$previous")" = stable ] || continue
    [ "$previous" != "$version" ] || continue
    local prior_minor prior_patch
    IFS=. read -r _ prior_minor prior_patch <<< "$previous"
    if (( patch > 0 )); then
      (( prior_minor == minor && prior_patch < patch )) || continue
    else
      (( prior_minor < minor )) || continue
    fi
    echo "$previous"
    return 0
  done <<< "$tags"
  return 1
}
