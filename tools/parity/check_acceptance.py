#!/usr/bin/env python3
"""Checks docs/parity/ACCEPTANCE.md (lane P, per-host rules lane P2). Run through tools/parity/check.sh.

Rules:
  * every feature row has a known status and a 1.0-blocking value (yes / no / decide);
  * Explicitly-excluded and Different-by-design rows carry a reason (acceptance cell not empty);
  * the Mac evidence run is the line "Evidence run <label>: `results/tests/<stamp>`"; Implemented-verified rows cite <label>;
  * every Implemented-verified row names at least one test id `<Suite>::<name>` (a trailing * makes it a prefix);
  * ids of suites other than Windows resolve to a t.Test("...") literal in tests/Gpx.<Suite>.Tests/**.cs; Windows ids are checked
    against the Windows host evidence (they come from a frozen snapshot) and only WARN when the current source renamed them;
  * in the Mac evidence run (when present) a cited id must match exactly one test (prefix ids: at least one), none may fail, and an id
    that is skipped there must have passed in a host evidence group the row cites;
  * Hosts cell: exactly one token per host, "mac|win|x11|wl STATE[(LABEL[; note])]", STATE one of
      V     implemented, verified on that host            (LABEL required)
      part  ran on that host and passed, criterion only partly covered there (LABEL required, or no label when the row cites no test)
      F     ran on that host, a proving test failed     (LABEL required)
      port  implemented for that host, portable tests only (headless or fakes, run on macOS), never on the host
      nr    not run on that host, no portable proof either (not claimed)
      none  not implemented for that host
      n/a   does not apply to that host
    LABEL names one or more same-host evidence groups in docs/evidence/INDEX.md. When the group has tests:<Suite> entries
    (any suite: Windows/Linux backend suites and, since lane P3, the portable suites run on that host), the cited ids of those suites
    are checked there: V/part need at least one that passed and none that failed; F needs one that failed or is missing from an entry
    (a crashed process). V is also refused (lane P3) when the row cites a portable suite (Core, DevTools, Input, Kit, Style, Testing,
    Wgpu) that the group does not cover: the row was then only partly proven on that host. Render ids (macOS AppKit/Metal) and the
    other OS's backend suite are not checked on a host. Other hosts accept artifact-only groups. Wayland claims require local, indexed test results. A host name before a test id
    limits that id to the named host. A Wayland V needs a pass for each applicable ID, including prefix matches. Join groups with +.
Usage: python3 -I tools/parity/check_acceptance.py [--repo DIR] [--acceptance FILE] [--results DIR]
"""
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import evidence  # noqa: E402

SUITES = ("Core", "DevTools", "Input", "Kit", "Linux", "Render", "Style", "Testing", "Wgpu", "Windows")
STATUSES = ("Implemented-verified", "Partial", "Missing", "Explicitly-excluded", "Different-by-design", "Platform-blocked")
BLOCKING = ("yes", "no", "decide")


def read(p):
    with open(p, "r", encoding="utf-8") as f:
        return f.read()


def strip_cs_comments(t):
    t = re.sub(r"/\*.*?\*/", " ", t, flags=re.S)
    return re.sub(r"(?m)//.*$", "", t)


def unescape_cs(s):
    return s.replace('\\"', '"').replace("\\\\", "\\")


def suite_literals(repo, suite):
    root = os.path.join(repo, "tests", "Gpx.%s.Tests" % suite)
    lits = []
    for dp, dns, fns in os.walk(root):
        dns[:] = sorted(d for d in dns if d not in ("bin", "obj"))
        for fn in sorted(fns):
            if not fn.endswith(".cs"):
                continue
            t = read(os.path.join(dp, fn))
            for m in re.finditer(r'\bTest\(\s*(\$?)"((?:[^"\\]|\\.)*)"', t):
                lit = unescape_cs(m.group(2))
                if m.group(1):
                    rx = re.escape(lit)
                    rx = re.sub(r"\\\{[^}]*\\\}", ".+", rx)
                    lits.append(("rx", re.compile(rx + "$")))
                else:
                    lits.append(("lit", lit))
            # names held in a constant and passed as t.Test(name, ...)
            for m in re.finditer(r'\bconst\s+string\s+(\w+)\s*=\s*"((?:[^"\\]|\\.)*)"\s*;', t):
                if re.search(r'\bTest\(\s*%s\b' % m.group(1), t):
                    lits.append(("lit", unescape_cs(m.group(2))))
    return lits


def resolves(test, lits, prefix):
    """test: the name below the suite (group/.../leaf). A literal L is the leaf if test == groups + '/' + L."""
    cuts = [0] + [i + 1 for i, c in enumerate(test) if c == "/"]
    for kind, lit in lits:
        for k in cuts:
            tail = test[k:]
            if kind == "lit":
                if (prefix and lit.startswith(tail)) or (not prefix and lit == tail):
                    return True
            else:
                if not prefix and lit.match(tail):
                    return True
                if prefix and tail and lit.pattern.startswith(re.escape(tail)[:20]):
                    return True
    return False


def parse_rows(md):
    rows = []
    header = None
    for n, line in enumerate(md.split("\n"), 1):
        if not line.startswith("|"):
            header = None if not line.strip() else header
            continue
        cells = [c.strip() for c in line.strip().strip("|").split(" | ")]
        if header is None:
            if "Status" in cells and "1.0-blocking" in cells:
                header = cells
            continue
        if set(line.replace("|", "").strip()) <= set("-: "):
            continue
        if len(cells) != len(header):
            rows.append((n, None, "row has %d cells, header has %d" % (len(cells), len(header))))
            continue
        rows.append((n, dict(zip(header, cells)), None))
    return rows


HOSTS = ("mac", "win", "x11", "wl")
STATES = ("V", "part", "F", "port", "nr", "none", "n/a")
HOST_SUITE = {"win": "Windows", "x11": "Linux", "wl": "Linux"}
PORTABLE = ("Core", "DevTools", "Input", "Kit", "Style", "Testing", "Wgpu")  # suites that run on every OS (headless or wgpu)
TOKEN = re.compile(r"\b(mac|win|x11|wl)\s+(V|part|F|port|nr|none|n/a)(?:\(([^)]*)\))?")


def match_names(names, name, prefix):
    return [t for t in names if (t.startswith(name) if prefix else t == name)]


def main(argv):
    here = os.path.dirname(os.path.abspath(__file__))
    repo = os.path.abspath(os.path.join(here, "..", ".."))
    acc = None
    results = None
    a = list(argv)
    while a:
        x = a.pop(0)
        if x == "--repo":
            repo = os.path.abspath(a.pop(0))
        elif x == "--acceptance":
            acc = a.pop(0)
        elif x == "--results":
            results = a.pop(0)
        else:
            sys.exit("unknown arg " + x)
    acc = acc or os.path.join(repo, "docs", "parity", "ACCEPTANCE.md")
    md = read(acc)
    label = "E1"
    m = re.search(r"Evidence run (E\w+): \x60(results/[^\x60]+)\x60", md)
    if m:
        label = m.group(1)
    if results is None:
        results = os.path.join(repo, m.group(2)) if m else None
    errors, warnings = [], []
    run = {}
    if results and os.path.isdir(results):
        for s in SUITES:
            p = os.path.join(results, "Gpx.%s.Tests.json" % s)
            if os.path.exists(p):
                run[s] = json.load(open(p, encoding="utf-8"))
    if not run:
        warnings.append("evidence run %s not present: pass/fail of cited tests not checked (source existence still checked)" % results)
    # host evidence groups from docs/evidence/INDEX.md
    _, entries, ierr = evidence.load(repo)
    errors += ierr
    groups = {}
    for e in entries:
        groups.setdefault(e["group"], []).append(e)
    host_tests = {}  # group -> list of (entry id, suite, {name: status}) for tests:<Suite> entries present here
    for g, es in groups.items():
        for e in es:
            if e["kind"].startswith("tests:"):
                r = evidence.test_results(e)
                if r is None:
                    warnings.append("host evidence %s (%s) not on this machine: its test statuses are not checked" % (e["id"], e["raw"]))
                else:
                    host_tests.setdefault(g, []).append((e["id"], e["kind"].split(":", 1)[1], r))
    lits = {s: suite_literals(repo, s) for s in SUITES}
    counts, block, ids_checked = {}, {}, 0
    host_counts = {h: {} for h in HOSTS}
    iv_host = {h: 0 for h in HOSTS}
    blocking_rows = []
    for n, row, err in parse_rows(md):
        if err:
            errors.append("line %d: %s" % (n, err))
            continue
        rid = row.get("ID")
        st = re.sub(r"[*_]", "", row["Status"]).split()[0] if row["Status"] else ""
        st = st.rstrip(",;")
        if st not in STATUSES:
            errors.append("line %d (%s): unknown status %r" % (n, rid, row["Status"]))
            continue
        b = re.sub(r"[*_]", "", row["1.0-blocking"]).split()[0].lower() if row["1.0-blocking"] else ""
        if b not in BLOCKING:
            errors.append("line %d (%s): 1.0-blocking must be yes/no/decide, got %r" % (n, rid, row["1.0-blocking"]))
        counts[st] = counts.get(st, 0) + 1
        block[(st, b)] = block.get((st, b), 0) + 1
        if st in ("Explicitly-excluded", "Different-by-design") and len(row.get("1.0 acceptance criterion", "")) < 10:
            errors.append("line %d (%s): %s needs a reason in the acceptance cell" % (n, rid, st))
        proofs = re.findall(r"(?:(mac|win|x11|wl) )?\x60((?:%s)::[^\x60]+)\x60" % "|".join(SUITES), row.get("Proving tests", ""))
        ids = [tid for _, tid in proofs]
        # --- Hosts cell
        if "Hosts" not in row:
            errors.append("line %d (%s): no Hosts column" % (n, rid))
            continue
        toks = TOKEN.findall(row["Hosts"])
        seen = [t[0] for t in toks]
        if sorted(seen) != sorted(HOSTS):
            errors.append("line %d (%s): Hosts must name mac, win, x11 and wl once each, got %r" % (n, rid, row["Hosts"]))
            continue
        tok = {h: (s, (lab or "").split(";")[0].strip()) for h, s, lab in toks}
        for h, (s, lab) in tok.items():
            host_counts[h][s] = host_counts[h].get(s, 0) + 1
        if st == "Implemented-verified":
            for h, (s, lab) in tok.items():
                if s == "V":
                    iv_host[h] += 1
        if b == "yes" and not (st in ("Implemented-verified", "Different-by-design") and all(tok[h][0] in ("V", "n/a") for h in HOSTS)):
            blocking_rows.append("%s [%s] %s" % (rid, st, " ".join("%s:%s" % (h, tok[h][0]) for h in HOSTS)))
        cited_host_pass, cited_host_seen = set(), set()
        for h, (s, lab) in tok.items():
            if s in ("V", "F") and not lab:
                errors.append("line %d (%s): %s %s needs an evidence label" % (n, rid, h, s))
                continue
            if s == "part" and not lab and ids:
                errors.append("line %d (%s): %s part without a label but the row cites tests" % (n, rid, h))
                continue
            if s not in ("V", "part", "F") or not lab:
                continue
            labels = lab.split("+")
            unknown = [g for g in labels if g not in groups]
            if unknown:
                errors.append("line %d (%s): %s has unknown evidence groups %s" % (n, rid, h, unknown))
                continue
            entries_for_host = [e for g in labels for e in groups[g]]
            wrong = [e["id"] for e in entries_for_host if e["host"] != h]
            if wrong:
                errors.append("line %d (%s): %s token cites %s, whose entries %s are not %s evidence" % (n, rid, h, lab, wrong, h))
                continue
            if h == "wl":
                absent = [e["raw"] for e in entries_for_host if not e["path"] or not os.path.exists(e["path"])]
                if absent:
                    errors.append("line %d (%s): missing Wayland raw evidence: %s" % (n, rid, absent))
                    continue
            if h == "mac" and lab == label:
                if s == "F" and run and not any(t["status"] == "fail" for i in ids for t in run.get(i.split("::")[0], [])
                                                  if t["name"] == i.split("::", 1)[1].rstrip("*")):
                    errors.append("line %d (%s): mac F(%s) but no cited id fails there" % (n, rid, lab))
                continue
            native = HOST_SUITE.get(h)
            tests = [t for g in labels for t in host_tests.get(g, [])]
            if h == "wl" and not tests:
                errors.append("line %d (%s): Wayland claim needs primary test results" % (n, rid))
                continue
            if not native or not tests:
                continue  # artifact-only group, or its files are absent here (warned above)
            covered = {sx for _, sx, _ in tests}
            applicable = [i for host, i in proofs if host in ("", h)]
            hids = [i for i in applicable if i.split("::")[0] in covered]
            if not hids:
                errors.append("line %d (%s): %s %s(%s) cites no test id of the group's suites (%s)" % (
                    n, rid, h, s, lab, ", ".join(sorted(covered))))
                continue
            uncovered = sorted({i.split("::")[0] for i in applicable if i.split("::")[0] in PORTABLE and i.split("::")[0] not in covered})
            if s == "V" and h == "wl" and native not in covered and any(i.startswith(native + "::") for i in applicable):
                uncovered.append(native)
            if s == "V" and uncovered:
                errors.append("line %d (%s): %s V(%s) but the row cites %s, which %s does not cover on that host (use part)" % (
                    n, rid, h, lab, "/".join(uncovered), lab))
            any_pass, failed, missing = False, [], []
            for i in hids:
                suite = i.split("::")[0]
                name = i.split("::", 1)[1]
                prefix = name.endswith("*")
                name = name.rstrip("*")
                found_any = False
                passed_names, seen_names = set(), set()
                for eid, esuite, res in tests:
                    if esuite != suite:
                        continue
                    hits = match_names(res.keys(), name, prefix)
                    if not hits:
                        missing.append("%s missing in %s" % (i, eid))
                        continue
                    found_any = True
                    cited_host_seen.add(i)
                    for t in hits:
                        seen_names.add(t)
                        if res[t] == "pass":
                            passed_names.add(t)
                            any_pass = True
                            cited_host_pass.add(i)
                        elif res[t] == "fail":
                            failed.append("%s fails in %s" % (t, eid))
                if h == "wl" and s == "V":
                    # Use the full candidate suite to expand prefixes even in filtered host runs.
                    # Some non-Linux runs register a single skipped "group/*" placeholder.
                    candidates = [t["name"] for t in run.get(suite, []) if not (prefix and t["name"] == name + "*" and t["status"] == "skip")]
                    expected = match_names(candidates, name, prefix)
                    unproven = (seen_names | set(expected)) - passed_names
                    if not passed_names or unproven:
                        errors.append("line %d (%s): %s V lacks a pass for %s: %s" % (n, rid, h, i, sorted(unproven)))
                if not found_any and not (suite in run and match_names([t["name"] for t in run[suite]], name, prefix)):
                    errors.append("line %d (%s): %s matches no test in any %s entry nor in the Mac evidence run" % (n, rid, i, lab))
            if s in ("V", "part"):
                if failed:
                    errors.append("line %d (%s): %s %s(%s) but: %s" % (n, rid, h, s, lab, "; ".join(failed[:4])))
                if not any_pass:
                    errors.append("line %d (%s): %s %s(%s): no cited id of the group's suites passed there" % (n, rid, h, s, lab))
            elif s == "F" and not failed and (h == "wl" or not missing):
                errors.append("line %d (%s): %s F(%s) without a qualifying failure in the cited results" % (n, rid, h, lab))
        # --- test ids
        if st == "Implemented-verified":
            if not ids:
                errors.append("line %d (%s): Implemented-verified without a Suite::test id" % (n, rid))
            if not re.search(r"\b%s\b" % re.escape(label), row.get("Evidence", "")):
                errors.append("line %d (%s): Implemented-verified must cite the evidence run %s" % (n, rid, label))
            if not any(s == "V" for s, _ in tok.values()):
                errors.append("line %d (%s): Implemented-verified but no host is V" % (n, rid))
        for tid in ids:
            ids_checked += 1
            suite, name = tid.split("::", 1)
            prefix = name.endswith("*")
            name = name.rstrip("*")
            in_run = suite in run and match_names([t["name"] for t in run[suite]], name, prefix)
            if not resolves(name, lits[suite], prefix) and not in_run:
                if tid in cited_host_seen:
                    warnings.append("line %d (%s): %s ran on its host but is not in the current tree (renamed since?)" % (n, rid, tid))
                else:
                    errors.append("line %d (%s): %s not found as a test in tests/Gpx.%s.Tests nor in the evidence run" % (n, rid, tid, suite))
            if suite in run:
                hits = [t for t in run[suite] if (t["name"].startswith(name) if prefix else t["name"] == name)]
                if not hits or (len(hits) != 1 and not prefix):
                    if not (suite in ("Windows", "Linux") and tid in cited_host_seen):
                        errors.append("line %d (%s): %s matches %d tests in the evidence run" % (n, rid, tid, len(hits)))
                    continue
                bad = [t for t in hits if t["status"] == "fail"]
                skipped = [t for t in hits if t["status"] == "skip"]
                if bad and tok["mac"][0] != "F":
                    errors.append("line %d (%s): %s is fail in the evidence run" % (n, rid, tid))
                if skipped and tid not in cited_host_seen:
                    errors.append("line %d (%s): %s is skipped in the evidence run and no cited host group shows it passing" % (n, rid, tid))
    print("acceptance rows by status: " + ", ".join("%s=%d" % (k, counts[k]) for k in STATUSES if k in counts))
    print("rows by status x 1.0-blocking: " + ", ".join("%s/%s=%d" % (k[0], k[1], v) for k, v in sorted(block.items())))
    for h in HOSTS:
        print("hosts %-3s: %s" % (h, ", ".join("%s=%d" % (s, host_counts[h].get(s, 0)) for s in STATES)))
    print("Implemented-verified rows that are V per host: " + ", ".join("%s=%d" % (h, iv_host[h]) for h in HOSTS))
    print("test ids checked: %d (evidence run: %s; host groups with results here: %s)" % (
        ids_checked, results if run else "absent", ", ".join(sorted(host_tests)) or "none"))
    print("1.0-blocking rows not yet Implemented-verified with V (or n/a) on mac, win, x11 and wl: %d" % len(blocking_rows))
    for r in blocking_rows:
        print("  BLOCKING " + r)
    for w in warnings:
        print("WARN " + w)
    for e in errors:
        print("FAIL " + e)
    print("acceptance check: %s" % ("PASS" if not errors else "FAIL (%d)" % len(errors)))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
