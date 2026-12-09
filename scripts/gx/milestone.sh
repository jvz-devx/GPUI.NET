#!/usr/bin/env bash
# ./gx milestone freeze <name> [--examples "Counter Workbench"] [--no-tests] | verify <name> | list
# freeze: stores milestones/<name>/ = source/ (source export, same exclusions as ./gx export), source.sha256 (manifest),
#   commands.sh (the exact build + verify commands), toolchain.txt, binaries.sha256 (hashes of the Native AOT executables and
#   .app executables built FROM THAT SNAPSHOT), evidence/ (test summary, package/publish records, smoke), milestone.json.
#   The snapshot is built in a fixed path (artifacts/milestone-build/<name>) so a later rebuild uses identical paths.
#   Nothing is written to milestones/<name> unless the build, tests and smoke pass.
# verify: checks source/ against source.sha256, rebuilds it with commands.sh in the same fixed path, compares binary hashes
#   (bit-identical or not, listed per file) and the test/smoke outcomes. Record: results/milestones/<name>-verify-<stamp>.json.
#   Exit 0 when the rebuild + tests + smoke pass; reproducibility is reported separately: "bit_identical" (whole files) and
#   "exe_content_identical" (executables equal except ld64's per-link LC_UUID and the linker signature that hashes it).
# Runs under the lock (./gx milestone). Uses this checkout's .tools/ and .cache/ (symlinked into the build dir).
set -uo pipefail
source "$(cd "$(dirname "$0")" && pwd)/common.sh"
sub="${1:-list}"; shift || true
MS="$ROOT/milestones"; mkdir -p "$MS" "$ROOT/results/milestones"

build_snapshot() { # <source dir> <name> <log> -> builds in artifacts/milestone-build/<name>, runs commands.sh
  local src="$1" name="$2" log="$3" b="$ROOT/artifacts/milestone-build/$2"
  rm -rf "$b"; mkdir -p "$b"
  ( cd "$src" && tar -cf - . ) | ( cd "$b" && tar -xf - )
  ln -s "$ROOT/.tools" "$b/.tools"; ln -s "$ROOT/.cache" "$b/.cache"
  ( cd "$b" && GPX_IN_LOCK=1 /bin/bash ./commands.sh ) > "$log" 2>&1
}

hash_binaries() { # <build dir> <examples> -> lines "sha256  relpath  bytes  normalized-sha256"
  # normalized = Mach-O with LC_UUID zeroed and the linker signature cut (scripts/gx/macho-norm-hash.pl); "-" for non-executables.
  local b="$1" ex f
  for ex in $2; do
    for f in "artifacts/gx/publish/$ex/$ex" "artifacts/gx/package/$ex.app/Contents/MacOS/$ex"; do
      [ -f "$b/$f" ] && printf '%s  %s  %s  %s\n' "$(shasum -a 256 "$b/$f" | awk '{print $1}')" "$f" "$(stat -f %z "$b/$f")" "$("$S/macho-norm-hash.pl" "$b/$f" 2>/dev/null || echo -)"
    done
  done
  [ -f "$b/artifacts/native/libgpx_native.a" ] && printf '%s  %s  %s  %s\n' "$(shasum -a 256 "$b/artifacts/native/libgpx_native.a" | awk '{print $1}')" "artifacts/native/libgpx_native.a" "$(stat -f %z "$b/artifacts/native/libgpx_native.a")" "-"
  true
}

toolchain() {
  source "$ROOT/scripts/sdk-pin.env"
  echo "dotnet_sdk=$("$D" --version 2>/dev/null) pin=$GPX_SDK_VERSION sha512=$GPX_SDK_SHA512"
  echo "xcode=$(xcodebuild -version 2>/dev/null | tr '\n' ' ')"
  echo "clang=$(xcrun clang --version 2>/dev/null | head -n1)"
  echo "metal=$(xcrun -sdk macosx metal --version 2>/dev/null | head -n1)"
  echo "macos=$(sw_vers -productVersion) ($(sw_vers -buildVersion)) $(uname -m)"
}

outcome() { # <build dir> -> "tests=<pass|fail|none> smoke=<pass|fail|none>"
  local b="$1" t s
  t="$(ls -t "$b"/results/tests/*/summary.json 2>/dev/null | head -n1)"; s="$(ls -t "$b"/results/smoke/*/smoke.json 2>/dev/null | head -n1)"
  printf 'tests=%s smoke=%s' "$( [ -z "$t" ] && echo none || (grep -q '"ok":true' "$t" && echo pass || echo fail))" \
    "$( [ -z "$s" ] && echo none || (grep -q '"ok": *true' "$s" && echo pass || echo fail))"
}

case "$sub" in
  list)
    for d in "$MS"/*/; do [ -f "$d/milestone.json" ] && echo "$(basename "$d"): $(sed -n 's/.*"frozen_utc":"\([^"]*\)".*/\1/p' "$d/milestone.json")"; done; true ;;
  freeze)
    name="${1:-}"; shift || true
    [ -n "$name" ] || die "usage: ./gx milestone freeze <name> [--examples \"Counter Workbench\"]"
    examples="${GPX_MILESTONE_EXAMPLES:-Counter Workbench}"
    tests=1
    while [ $# -gt 0 ]; do case "$1" in --examples) examples="$2"; shift ;; --no-tests) tests=0 ;; *) die "freeze: unknown option $1" ;; esac; shift; done
    [ ! -e "$MS/$name" ] || die "milestones/$name exists (frozen milestones are never overwritten)"
    stage="$MS/.staging-$name"; rm -rf "$stage"; mkdir -p "$stage/evidence"
    "$S/export.sh" "$stage/source" >&2 || die "export failed"
    smoke_ex=""; for ex in $examples; do [ "$ex" = Workbench ] && smoke_ex=Workbench; done
    {
      echo "#!/usr/bin/env bash"
      echo "# Milestone $name: exact build + verify commands (run from the snapshot root by ./gx milestone freeze|verify)."
      echo "set -euo pipefail"
      [ $tests = 1 ] && echo "./gx test"
      for ex in $examples; do echo "./gx package $ex"; done
      [ -n "$smoke_ex" ] && echo "./gx smoke $smoke_ex --no-package"
      echo "true"
    } > "$stage/source/commands.sh"
    chmod +x "$stage/source/commands.sh"
    ( cd "$stage/source" && find . -type f ! -name source.sha256 | LC_ALL=C sort | while IFS= read -r f; do shasum -a 256 "$f"; done ) > "$stage/source.sha256"
    toolchain > "$stage/toolchain.txt"
    note "building the snapshot (artifacts/milestone-build/$name): $(tr '\n' ';' < "$stage/source/commands.sh")"
    t0=$(date +%s)
    if ! build_snapshot "$stage/source" "$name" "$stage/evidence/build.log"; then
      cp "$stage/evidence/build.log" "$ROOT/results/milestones/$name-freeze-FAILED-$STAMP.log"
      rm -rf "$stage"; die "snapshot build/test/smoke failed; nothing frozen (log: results/milestones/$name-freeze-FAILED-$STAMP.log)"
    fi
    b="$ROOT/artifacts/milestone-build/$name"
    hash_binaries "$b" "$examples" > "$stage/binaries.sha256"
    cp -R "$b/results/." "$stage/evidence/" 2>/dev/null || true
    out="$(outcome "$b")"
    printf '{"name":"%s","frozen_utc":"%s","examples":"%s","outcome":"%s","build_seconds":%d,"source_files":%d,"binaries":%s}\n' \
      "$name" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$examples" "$out" $(( $(date +%s) - t0 )) "$(wc -l < "$stage/source.sha256" | tr -d ' ')" \
      "$(json_lines_array "$stage/binaries.sha256")" > "$stage/milestone.json"
    mv "$stage" "$MS/$name"
    note "frozen milestones/$name ($out); binaries:"; cat "$MS/$name/binaries.sha256" >&2 ;;
  verify)
    name="${1:-}"; [ -n "$name" ] && [ -f "$MS/$name/milestone.json" ] || die "usage: ./gx milestone verify <name> (see ./gx milestone list)"
    M="$MS/$name"; rec="$ROOT/results/milestones/$name-verify-$STAMP"; mkdir -p "$rec"
    src_ok=true; ( cd "$M/source" && shasum -a 256 -c --quiet "$M/source.sha256" ) > "$rec/source-check.txt" 2>&1 || src_ok=false
    toolchain > "$rec/toolchain.txt"
    tool_same=true; cmp -s "$M/toolchain.txt" "$rec/toolchain.txt" || tool_same=false
    examples="$(sed -n 's/.*"examples":"\([^"]*\)".*/\1/p' "$M/milestone.json")"
    note "rebuilding milestones/$name in artifacts/milestone-build/$name"
    build_ok=true; build_snapshot "$M/source" "$name" "$rec/build.log" || build_ok=false
    b="$ROOT/artifacts/milestone-build/$name"
    hash_binaries "$b" "$examples" > "$rec/binaries.sha256"
    diff <(awk '{print $2, $1, $3}' "$M/binaries.sha256" | sort) <(awk '{print $2, $1, $3}' "$rec/binaries.sha256" | sort) > "$rec/binaries.diff"
    identical=true; [ -s "$rec/binaries.diff" ] && identical=false
    # content identity of the executables (LC_UUID + linker signature excluded)
    diff <(awk '$4 != "-" {print $2, $4}' "$M/binaries.sha256" | sort) <(awk '$4 != "-" {print $2, $4}' "$rec/binaries.sha256" | sort) > "$rec/content.diff"
    content=true; [ -s "$rec/content.diff" ] && content=false
    out="$(outcome "$b")"; want="$(sed -n 's/.*"outcome":"\([^"]*\)".*/\1/p' "$M/milestone.json")"
    ok=true; { $src_ok && $build_ok && [ "$out" = "$want" ]; } || ok=false
    printf '{"name":"%s","stamp":"%s","ok":%s,"source_intact":%s,"rebuild_ok":%s,"outcome":"%s","frozen_outcome":"%s","bit_identical":%s,"exe_content_identical":%s,"toolchain_same":%s,"binaries_diff":%s}\n' \
      "$name" "$STAMP" "$ok" "$src_ok" "$build_ok" "$out" "$want" "$identical" "$content" "$tool_same" "$(json_lines_array "$rec/binaries.diff")" > "$rec.json"
    cat "$rec.json"
    $ok ;;
  *) die "usage: ./gx milestone freeze <name> [--examples \"...\"] | verify <name> | list" ;;
esac
