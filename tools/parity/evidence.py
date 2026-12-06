#!/usr/bin/env python3
"""docs/evidence/INDEX.md reader (lane P2). Standard library only; run with python3 -I -B.

INDEX.md has two tables:
  Roots:   | Root | Path |          REPO is this checkout; other roots are absolute machine-local paths.
  Entries: | ID | Date (UTC) | Host | Kind | What | Raw path | sha256 |
    ID       <group>/<name>; the group (text before '/') is the evidence label used in docs/parity/ACCEPTANCE.md.
    Host     mac | win | x11 | wl
    Kind     gx-tests (a results/tests/<stamp> dir), tests:<Suite> (a test JSON list, or a dir of res-*.json),
             tests-aux:<Suite> (same, informational only), artifact (anything else). A tests:/tests-aux: directory holds
             res-N.json (WV1) or tNNN.json / gNNN.json (LX2 per-test / per-group) lists; a failure in any of them wins.
    Raw path `ROOT:relative/path`
    sha256   file: sha256 of the bytes; directory: "tree:" + sha256 of the lines "<sha256>  <relpath>\n" of every file below it,
             sorted by relpath (byte order). Recomputed by --check when the path exists on this machine.
Usage: evidence.py --check [--repo DIR]      verify every present entry's hash (absent = WARN, not FAIL)
       evidence.py --hash ROOT:path [...]     print the hash the index expects
"""
import hashlib
import json
import os
import re
import sys

HOSTS = ("mac", "win", "x11", "wl")


def sha_file(p):
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def sha_tree(d):
    lines = []
    for dp, dns, fns in os.walk(d):
        dns.sort()
        for fn in fns:
            p = os.path.join(dp, fn)
            if os.path.islink(p):
                continue
            rel = os.path.relpath(p, d).replace(os.sep, "/")
            lines.append((rel.encode("utf-8"), "%s  %s\n" % (sha_file(p), rel)))
    lines.sort()
    return "tree:" + hashlib.sha256("".join(l for _, l in lines).encode("utf-8")).hexdigest()


def sha_any(p):
    return sha_tree(p) if os.path.isdir(p) else sha_file(p)


def _cells(line):
    return [c.strip() for c in line.strip().strip("|").split(" | ")]


def load(repo):
    """Returns (roots, entries). entries: list of dicts with id, group, date, host, kind, what, raw, sha, path (abs or None)."""
    p = os.path.join(repo, "docs", "evidence", "INDEX.md")
    roots, entries, header, errors = {"REPO": repo}, [], None, []
    with open(p, encoding="utf-8") as f:
        md = f.read()
    for n, line in enumerate(md.split("\n"), 1):
        if not line.startswith("|"):
            header = None
            continue
        cells = _cells(line)
        if header is None:
            header = cells
            continue
        if set(line.replace("|", "").strip()) <= set("-: "):
            continue
        row = dict(zip(header, cells))
        if header[:2] == ["Root", "Path"]:
            name = row["Root"].strip("\x60")
            if name != "REPO":
                roots[name] = row["Path"].strip("\x60")
        elif header and header[0] == "ID":
            if len(cells) != len(header):
                errors.append("INDEX.md line %d: %d cells, header has %d" % (n, len(cells), len(header)))
                continue
            eid = row["ID"].strip("\x60")
            raw = row["Raw path"].strip("\x60")
            e = {"id": eid, "group": eid.split("/")[0], "date": row["Date (UTC)"], "host": row["Host"], "kind": row["Kind"],
                 "what": row["What"], "raw": raw, "sha": row["sha256"].strip("\x60"), "line": n, "path": None}
            m = re.match(r"^([A-Z]+):(.+)$", raw)
            if not m:
                errors.append("INDEX.md line %d (%s): raw path must be ROOT:path, got %r" % (n, eid, raw))
            elif m.group(1) not in roots:
                errors.append("INDEX.md line %d (%s): unknown root %s" % (n, eid, m.group(1)))
            else:
                e["path"] = os.path.normpath(os.path.join(roots[m.group(1)], m.group(2)))
            if e["host"] not in HOSTS:
                errors.append("INDEX.md line %d (%s): host must be one of %s" % (n, eid, "/".join(HOSTS)))
            if not re.match(r"^(gx-tests|tests:\w+|tests-aux:\w+|artifact)$", e["kind"]):
                errors.append("INDEX.md line %d (%s): unknown kind %r" % (n, eid, e["kind"]))
            if not re.match(r"^(tree:)?[0-9a-f]{64}$", e["sha"]):
                errors.append("INDEX.md line %d (%s): sha256 missing or malformed" % (n, eid))
            entries.append(e)
    return roots, entries, errors


def test_results(e):
    """{name: status} from a tests:<Suite> / tests-aux:<Suite> entry, or None when the path is absent."""
    p = e["path"]
    if not p or not os.path.exists(p):
        return None
    # a JSON list, or a directory of per-group / per-test lists: res-N.json (WV1), tNNN.json / gNNN.json (LX2)
    files = [p] if os.path.isfile(p) else sorted(os.path.join(p, f) for f in os.listdir(p) if re.match(r"^(res-\d+|[tg]\d+)\.json$", f))
    out = {}
    for fp in files:
        with open(fp, encoding="utf-8-sig") as f:
            for t in json.load(f, strict=False):  # strict=False: older TestKit wrote raw tabs (LX1 Kit results)
                if out.get(t["name"]) == "fail":
                    continue  # a failure in any run of the same test is kept
                out[t["name"]] = t["status"]
    return out


def gx_results(e, suites):
    p = e["path"]
    if not p or not os.path.isdir(p):
        return None
    run = {}
    for s in suites:
        fp = os.path.join(p, "Gpx.%s.Tests.json" % s)
        if os.path.exists(fp):
            with open(fp, encoding="utf-8") as f:
                run[s] = json.load(f)
    return run


def check(repo):
    roots, entries, errors = load(repo)
    warn, ok = [], 0
    seen = set()
    for e in entries:
        if e["id"] in seen:
            errors.append("duplicate evidence id %s" % e["id"])
        seen.add(e["id"])
        if not e["path"]:
            continue
        if not os.path.exists(e["path"]):
            warn.append("%s: %s not on this machine (hash not checked)" % (e["id"], e["raw"]))
            continue
        got = sha_any(e["path"])
        if got != e["sha"]:
            errors.append("%s: sha256 mismatch for %s: index %s, now %s" % (e["id"], e["raw"], e["sha"], got))
        else:
            ok += 1
    print("evidence index: %d entries, %d groups, %d hashes verified, %d absent here" % (
        len(entries), len({e["group"] for e in entries}), ok, len(warn)))
    for w in warn:
        print("WARN " + w)
    for x in errors:
        print("FAIL " + x)
    print("evidence check: %s" % ("PASS" if not errors else "FAIL (%d)" % len(errors)))
    return 1 if errors else 0


def main(argv):
    repo = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
    a = list(argv)
    if "--repo" in a:
        i = a.index("--repo")
        repo = os.path.abspath(a[i + 1])
        del a[i:i + 2]
    if a[:1] == ["--check"]:
        return check(repo)
    if a[:1] == ["--hash"]:
        roots, _, _ = load(repo)
        for spec in a[1:]:
            r, rel = spec.split(":", 1)
            print("%s  %s" % (sha_any(os.path.join(roots[r], rel)), spec))
        return 0
    sys.exit(__doc__)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
