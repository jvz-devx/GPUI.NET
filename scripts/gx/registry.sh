# shellcheck shell=bash
# Reads src/Gpx.Kit/registry.json for scripts/gx/add.sh and scripts/gx/kit-add-check.sh. Sourced; bash 3.2 compatible.
# reg_extract FILE KEY.PATH prints what `plutil -extract KEY.PATH raw` prints: a string or number as is, the element count of
# an array or object, and nothing with a non-zero exit for a missing key. macOS uses plutil; elsewhere (Linux CI, the queue
# gate) jq gives the same output, so ./gx add copies the same files on both.

# reg_reader prints the tool reg_extract uses (plutil or jq) and fails when neither is on PATH.
reg_reader() {
  if command -v plutil >/dev/null 2>&1; then echo plutil
  elif command -v jq >/dev/null 2>&1; then echo jq
  else return 1
  fi
}

reg_extract() {
  case "$(reg_reader)" in
    plutil) plutil -extract "$2" raw -o - "$1" 2>/dev/null ;;
    jq) jq -r --arg p "$2" '($p | split(".") | map(tonumber? // .)) as $k
          | (try getpath($k) catch null)
          | if . == null then error("missing key")
            elif type == "array" or type == "object" then length
            else . end' "$1" 2>/dev/null ;;
    *) return 1 ;;
  esac
}
