#!/usr/bin/env python3
"""scripts/qa/summarize.py <repeat-dir>: per-suite and per-test results over iter-*/ (written by run-once.sh).

Writes <repeat-dir>/summary.json and summary.md: suite exit codes and durations, per-test pass/fail/skip counts, the flake
table (tests that failed at least once, with the distinct error messages) and the cleanup findings per iteration.
Python 3.8+, standard library only (runs on macOS /usr/bin/python3, Linux and Windows hosts)."""
import json, os, sys, glob, statistics

def main(d):
    iters = sorted(glob.glob(os.path.join(d, "iter-*")), key=lambda p: int(p.rsplit("-", 1)[1]))
    suites, tests, cleanup = {}, {}, []
    for it in iters:
        i = int(it.rsplit("-", 1)[1])
        tsv = os.path.join(it, "runs.tsv")
        if not os.path.exists(tsv):
            continue
        for line in open(tsv):
            parts = line.rstrip("\n").split("\t")
            if len(parts) < 3:
                continue
            name, rc, secs = parts[0], parts[1], int(parts[2] or 0)
            s = suites.setdefault(name, {"runs": 0, "rc": {}, "secs": [], "counts": []})
            s["runs"] += 1
            s["rc"][rc] = s["rc"].get(rc, 0) + 1
            s["secs"].append(secs)
            res = os.path.join(it, name + ".json")
            if rc != "missing" and os.path.exists(res):
                try:
                    data = json.load(open(res))
                except Exception as e:
                    data = []
                    s.setdefault("bad_json", []).append(i)
                c = {"pass": 0, "fail": 0, "skip": 0}
                for t in data:
                    st = t.get("status", "?")
                    c[st] = c.get(st, 0) + 1
                    k = (name, t.get("name", "?"))
                    r = tests.setdefault(k, {"pass": 0, "fail": 0, "skip": 0, "errors": {}, "ms": [], "fail_iters": []})
                    r[st] = r.get(st, 0) + 1
                    r["ms"].append(t.get("ms", 0))
                    if st == "fail":
                        r["fail_iters"].append(i)
                        e = (t.get("error") or "").splitlines()[0][:300]
                        r["errors"][e] = r["errors"].get(e, 0) + 1
                s["counts"].append(c)
            elif rc not in ("0", "missing"):
                s.setdefault("no_json", []).append(i)
        cf = os.path.join(it, "cleanup.txt")
        if os.path.exists(cf):
            lines = [l.strip() for l in open(cf) if l.strip()]
            cleanup.append({"iter": i, "leftovers": lines})
    flakes = []
    for (suite, name), r in sorted(tests.items()):
        runs = r["pass"] + r["fail"]
        if r["fail"]:
            flakes.append({"suite": suite, "test": name, "fail": r["fail"], "runs": runs,
                           "rate": round(r["fail"] / runs, 3) if runs else None, "fail_iters": r["fail_iters"],
                           "errors": r["errors"]})
    out = {"dir": d, "iterations": len(iters), "suites": {}, "flakes": flakes,
           "tests_total": len(tests), "cleanup": cleanup}
    for name, s in sorted(suites.items()):
        cs = s["counts"]
        out["suites"][name] = {
            "runs": s["runs"], "exit_codes": s["rc"],
            "secs_median": statistics.median(s["secs"]) if s["secs"] else None, "secs_max": max(s["secs"]) if s["secs"] else None,
            "pass_per_run": sorted({c["pass"] for c in cs}), "fail_per_run": sorted({c["fail"] for c in cs}),
            "skip_per_run": sorted({c["skip"] for c in cs}), "runs_without_results": s.get("no_json", []),
            "unparseable_results": s.get("bad_json", [])}
    json.dump(out, open(os.path.join(d, "summary.json"), "w"), indent=1)
    md = ["# Repeat summary: " + d, "", "Iterations: %d. Distinct tests seen: %d." % (len(iters), len(tests)), "",
          "| Suite | Runs | Exit codes | pass/run | fail/run | skip/run | s median (max) |", "|---|---|---|---|---|---|---|"]
    for name, s in out["suites"].items():
        md.append("| %s | %d | %s | %s | %s | %s | %s (%s) |" % (name, s["runs"],
                  ", ".join("%s x%d" % kv for kv in sorted(s["exit_codes"].items())),
                  s["pass_per_run"], s["fail_per_run"], s["skip_per_run"], s["secs_median"], s["secs_max"]))
    md += ["", "## Tests that failed at least once", ""]
    if not flakes:
        md.append("None.")
    else:
        md += ["| Suite | Test | Failed / runs | Rate | Iterations | Error(s) |", "|---|---|---|---|---|---|"]
        for f in flakes:
            errs = "; ".join("%s (x%d)" % (e.replace("|", "\\|"), c) for e, c in f["errors"].items())
            md.append("| %s | %s | %d / %d | %.0f%% | %s | %s |" % (f["suite"], f["test"].replace("|", "\\|"), f["fail"], f["runs"],
                      100 * (f["rate"] or 0), ",".join(map(str, f["fail_iters"])), errs))
    md += ["", "## Cleanup (leftover processes / temp files after each iteration)", ""]
    dirty = [c for c in cleanup if c["leftovers"]]
    md.append("%d of %d iterations clean." % (len(cleanup) - len(dirty), len(cleanup)))
    for c in dirty:
        md.append("- iter %d: %s" % (c["iter"], "; ".join(c["leftovers"][:10])))
    open(os.path.join(d, "summary.md"), "w").write("\n".join(md) + "\n")
    print("\n".join(md))

if __name__ == "__main__":
    main(sys.argv[1])
