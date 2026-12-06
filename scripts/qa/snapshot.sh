#!/usr/bin/env bash
# scripts/qa/snapshot.sh <dest-dir> [--aot] [--examples "Workbench ..."] [--extra "examples/WorkbenchUiTests ..."]
# Freezes the current working tree into <dest-dir> (./gx export: no artifacts/results/caches), links the main checkout's
# .tools (pinned SDK, wgpu-native) and NuGet cache, records provenance (HEAD, diff hash, status, tree hash) in
# <dest-dir>/QA-SNAPSHOT.txt, then builds every tests/*.Tests suite there (JIT, Debug) and, with --aot, publishes each suite
# Native AOT (Release osx-arm64) and records IL/AOT warning counts. --examples packages those apps (./gx package) in the
# snapshot. --extra builds (and with --aot publishes) more TestKit-protocol executables (project dirs relative to the root, e.g. lane T's
# examples/WorkbenchUiTests); run-once.sh runs them when QA_EXTRA_DIRS names them. Repeated runs (run-repeat.sh) then execute fixed binaries while other lanes keep editing the main tree.
# Heavy steps go through the main checkout's lock (GPX_AGENT, default Q). Refuses below 30 GiB free.
set -euo pipefail
source "$(cd "$(dirname "$0")" && pwd)/lib.sh"
dst="${1:-}"; [ -n "$dst" ] || qa_die "usage: snapshot.sh <dest-dir> [--aot] [--examples 'A B']"; shift
aot=0; examples=""; extra=""
while [ $# -gt 0 ]; do case "$1" in --aot) aot=1 ;; --examples) examples="$2"; shift ;; --extra) extra="$2"; shift ;; *) qa_die "unknown option $1" ;; esac; shift; done
qa_note "disk free: $(qa_disk_gate) GiB"
"$QA_ROOT/gx" export "$dst" >&2
dst="$(cd "$dst" && pwd)"
ln -s "$QA_ROOT/.tools" "$dst/.tools"
mkdir -p "$dst/.cache"; ln -s "$QA_ROOT/.cache/nuget" "$dst/.cache/nuget"
{
  echo "source: $QA_ROOT"
  echo "made_utc: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
  if git -C "$QA_ROOT" rev-parse HEAD >/dev/null 2>&1; then
    echo "head: $(git -C "$QA_ROOT" rev-parse HEAD)"
    echo "diff_sha256: $(git -C "$QA_ROOT" diff HEAD | shasum -a 256 | cut -d' ' -f1)"
  fi
  echo "tree_sha256: $(cd "$dst" && find . -type f ! -path './.cache/*' ! -name QA-SNAPSHOT.txt -print0 | LC_ALL=C sort -z | xargs -0 shasum -a 256 | shasum -a 256 | cut -d' ' -f1)"
  echo "status:"; git -C "$QA_ROOT" status --porcelain 2>/dev/null | sed 's/^/  /'
} > "$dst/QA-SNAPSHOT.txt"
printf 'GPX_LOCK_FILE=%s\n' "$QA_LOCK" > "$dst/QA-SNAPSHOT.env"
source "$dst/scripts/env.sh"   # this snapshot's GPX_ROOT / DOTNET_ROOT (via the .tools link)
D="$DOTNET_ROOT/dotnet"; LOGS="$dst/qa-build-logs"; mkdir -p "$LOGS"
rc=0
extra_dirs=(); for e in $extra; do extra_dirs+=("$dst/$e"); done
for t in "$dst"/tests/*.Tests "$dst"/tests/Gpx.Reliability ${extra_dirs[@]+"${extra_dirs[@]}"}; do
  n=$(basename "$t"); [ -f "$t/$n.csproj" ] || continue
  qa_note "build $n (JIT)"
  if qa_locked "$D" build "$t/$n.csproj" -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -v:q > "$LOGS/$n.build.log" 2>&1; then echo "build $n ok"
  else echo "build $n FAILED (see $LOGS/$n.build.log)"; rc=1; fi
  if [ $aot = 1 ]; then
    qa_note "publish $n (Native AOT)"
    if qa_locked "$D" publish "$t/$n.csproj" -c Release -r osx-arm64 -p:PublishAot=true -m:"$GPX_MAXCPU" -nodeReuse:false -nologo -v:normal -clp:NoSummary > "$LOGS/$n.publish.log" 2>&1; then
      il=$(grep -E ': warning (IL[0-9]{4}|AOT[0-9]+)' "$LOGS/$n.publish.log" | sed -E 's/ \[[^]]*\]$//' | sort -u | grep -c . || true)
      ilc=$(grep -cE 'Generating native code' "$LOGS/$n.publish.log" || true)
      echo "publish $n ok il_warnings=$il ilc_ran=$ilc"
    else echo "publish $n FAILED (see $LOGS/$n.publish.log)"; rc=1; fi
  fi
done
for ex in $examples; do
  qa_note "package $ex"
  if GPX_LOCK_FILE="$QA_LOCK" "$dst/gx" package "$ex" > "$LOGS/package-$ex.log" 2>&1; then echo "package $ex ok"; else echo "package $ex FAILED (see $LOGS/package-$ex.log)"; rc=1; fi
done
qa_note "snapshot ready: $dst (disk free $(df -Pk "$dst" | awk 'NR==2 {print int($4/1048576)}') GiB)"
exit $rc
