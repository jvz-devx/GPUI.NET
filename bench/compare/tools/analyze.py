#!/usr/bin/env python3
"""Summarises run_bench.py and run_win.ps1 output into DIR/summary.json and DIR/summary.md.

Definitions (SPEC.md):
  startup_ms       spawn -> first present seen by the hook (first frame handed to the display server); Linux only
  marker_ms        spawn -> the app's own CMP_FIRST_FRAME marker (cross-check of the in-app signal used on Windows and macOS)
  first_frame_ms   startup_ms where the hook ran, marker_ms elsewhere
  frame intervals  gaps between consecutive presents inside [CMP_WORKLOAD_START, CMP_DONE]
  over_budget      intervals longer than 1.5 refreshes (at least one refresh missed)
  missed           sum over intervals of round(interval / refresh) - 1: refreshes that showed no new frame
  slot_fps         refresh slots (60 Hz grid from the first present) that got at least one present, per second: at most the
                   refresh rate, so presents faster than the display (two in one slot) do not count twice
  rss_mb           VmRSS (external /proc sample) at the end of the workload
  cpu_pct          process CPU time / wall time over the workload, from /proc (utime+stime), 100 = one core
Each table cell is the median over repetitions with [min-max] and the repetition count.
"""
import argparse, glob, json, os, statistics, sys

REFRESH_MS = 1000 / 60


def pct(sorted_vals, p):
    if not sorted_vals: return None
    k = (len(sorted_vals) - 1) * p
    lo = int(k)
    hi = min(lo + 1, len(sorted_vals) - 1)
    return sorted_vals[lo] + (sorted_vals[hi] - sorted_vals[lo]) * (k - lo)


def window(rec):
    m = rec["markers"]
    start = m.get("CMP_WORKLOAD_START", [{}])[0].get("t_ns")
    done = m.get("CMP_DONE", [{}])[-1].get("t_ns")
    return start, done


def metrics(rec, refresh_hz=60.0):
    refresh_ms = 1000.0 / refresh_hz
    out = dict(app=rec["app"], kind=rec["kind"], idx=rec["idx"], rc=rec["rc"])
    if rec["rc"] != 0:
        return dict(out, error=f"process exit: {rec['rc']}")
    markers = rec["markers"]
    ff = (markers.get("CMP_FIRST_FRAME") or [{}])[0]
    if "t_ns" not in ff:
        return dict(out, error="no first-frame marker")
    if ff.get("framework") == "gpx":
        diag = (markers.get("GPX_DIAG") or [{}])[-1]
        # A device may open successfully before surface creation falls back to software. Hardware wgpu, built-in
        # Direct3D 11 (Windows), or built-in Metal (macOS) must have drawn the window.
        renderer = diag.get("renderer")
        if (renderer not in ("wgpu", "d3d11", "metal") or diag.get("software") is not False
                or not ff.get("renderer", "").endswith("-" + renderer)):
            return dict(out, error="a hardware GPU renderer was not confirmed for the window")
        out.update(renderer=renderer, backend=diag.get("backend"), adapter=diag.get("adapter"), wgpu_version=diag.get("wgpu_version"))
    pres = [p[0] for p in rec["presents"]]
    hooked = rec.get("present_source", "hook" if pres else "in-app") == "hook"
    if rec["kind"].startswith("startup"):
        if hooked and not pres:
            return dict(out, error="no startup present from hook")
        out["startup_ms"] = (pres[0] - rec["spawn_ns"]) / 1e6 if pres and hooked else None
        out["marker_ms"] = (ff["t_ns"] - rec["spawn_ns"]) / 1e6
        out["first_frame_ms"] = out["startup_ms"] if hooked else out["marker_ms"]
        rss = [s[1] for s in rec["proc"] if s[1] is not None]
        out["rss_mb"] = rss[-1] / 2**20 if rss else None
        return out
    start, done = window(rec)
    if start is None or done is None or done <= start:
        return dict(out, error="invalid workload window")
    inside = [t for t in pres if start <= t <= done]
    if hooked and rec["kind"] != "idle-static" and len(inside) < 2:
        return dict(out, error="not enough workload presents from hook")
    if any(b < a for a, b in zip(inside, inside[1:])) or len(inside) >= 2 and inside[-1] == inside[0]:
        return dict(out, error="invalid presentation clock")
    iv = sorted((b - a) / 1e6 for a, b in zip(inside, inside[1:]))
    if hooked or pres:
        out["presents"] = len(inside)
    if len(inside) >= 2:
        out["fps"] = (len(inside) - 1) / ((inside[-1] - inside[0]) / 1e9)
        slot_ns = 1e9 / refresh_hz
        slots = {int((t - inside[0]) / slot_ns) for t in inside}
        out["slot_fps"] = refresh_hz * len(slots) / (max(slots) + 1)
    if iv:
        out.update(p50=pct(iv, .5), p95=pct(iv, .95), p99=pct(iv, .99), max=iv[-1],
                   over_budget=sum(1 for x in iv if x > 1.5 * refresh_ms),
                   missed=sum(max(0, round(x / refresh_ms) - 1) for x in iv))
    procs = [s for s in rec["proc"] if s[1] is not None]
    a = next((s for s in procs if s[0] >= start), None)
    b = next((s for s in reversed(procs) if s[0] <= done), None)
    if a and b and b[0] > a[0]:
        out["cpu_pct"] = 100 * (b[2] - a[2]) / ((b[0] - a[0]) / 1e9)
        out["rss_mb"] = b[1] / 2**20
    d = (rec["markers"].get("CMP_DONE") or [{}])[-1]
    out["cpu_pct_inapp"] = d.get("cpu_pct")
    if "allocated" in d:
        out["alloc_mb"] = d["allocated"] / 2**20
        if inside:
            out["alloc_bytes_per_present"] = d["allocated"] / len(inside)
    out["gc0"], out["gc2"] = d.get("gc0"), d.get("gc2")
    out["first_visible_row"], out["rows"] = d.get("first_visible_row"), d.get("rows")
    freq = [f[1] for f in rec["freq"] if start <= f[0] <= done]
    out["cpu_mhz"] = statistics.median(freq) if freq else None
    gpu = [f[2] for f in rec["freq"] if start <= f[0] <= done and f[2]]
    out["gpu_mhz"] = statistics.median(gpu) if gpu else None
    drm = [x[1] for x in rec["drm"] if x[0] <= done]
    out["gpu_mem_mb"] = drm[-1] / 1024 if drm else None
    return out


def agg(values):
    v = [x for x in values if x is not None]
    if not v: return None
    return dict(median=statistics.median(v), min=min(v), max=max(v), n=len(v))


def fmt(a, digits=1):
    if a is None: return "-"
    return f"{a['median']:.{digits}f} [{a['min']:.{digits}f}-{a['max']:.{digits}f}] n={a['n']}"


def summarize(runs):
    groups = {}
    for r in runs:
        groups.setdefault((r["kind"], r["app"]), []).append(r)
    summary = {}
    for (kind, app), rs in sorted(groups.items()):
        valid = [r for r in rs if r["rc"] == 0 and not r.get("error")]
        keys = sorted({k for r in valid for k, v in r.items() if isinstance(v, (int, float)) and k not in ("idx", "rc")})
        summary.setdefault(kind, {})[app] = {k: agg([r.get(k) for r in valid]) for k in keys}
        summary[kind][app]["failed_runs"] = [r["idx"] for r in rs if r["rc"] != 0 or r.get("error")]
    return summary


def main(d, refresh_hz=60.0):
    runs = []
    for f in sorted(glob.glob(os.path.join(d, "runs", "*.json"))):
        with open(f) as stream:
            runs.append(metrics(json.load(stream), refresh_hz=refresh_hz))
    if not runs:
        sys.exit("No runs/*.json files. Extract archived runs into a new directory first.")
    summary = summarize(runs)
    with open(os.path.join(d, "summary.json"), "w") as stream:
        json.dump(dict(runs=runs, summary=summary), stream, indent=1)
    grid_note = "" if refresh_hz == 60.0 else f" Refresh grid: {refresh_hz:g} Hz ({1000.0 / refresh_hz:.3f} ms)."
    lines = [f"# Summary of {os.path.basename(os.path.abspath(d))}", "", f"Median [min-max] n=repetitions. Definitions: bench/compare/tools/analyze.py.{grid_note}", ""]
    cols = {
        "startup": ["first_frame_ms", "startup_ms", "marker_ms", "rss_mb"],
        "idle": ["cpu_pct", "rss_mb", "presents", "alloc_bytes_per_present", "cpu_mhz"],
        "frames": ["fps", "slot_fps", "p50", "p95", "p99", "max", "over_budget", "missed", "cpu_pct", "rss_mb", "alloc_mb", "alloc_bytes_per_present", "gc0", "cpu_mhz", "first_visible_row"],
    }
    for kind in sorted(summary):
        c = cols["startup"] if kind.startswith("startup") else cols["idle"] if kind.startswith("idle") else cols["frames"]
        lines += [f"## {kind}", "", "| app | " + " | ".join(c) + " | failed |", "|---|" + "---|" * (len(c) + 1)]
        for app, s in sorted(summary[kind].items()):
            lines.append(f"| {app} | " + " | ".join(fmt(s.get(k), 0 if k in ("presents", "over_budget", "missed", "gc0", "first_visible_row", "cpu_mhz") else 1) for k in c)
                         + f" | {s['failed_runs'] or '-'} |")
        lines.append("")
    open(os.path.join(d, "summary.md"), "w").write("\n".join(lines))
    print("\n".join(lines))
    return int(any(r.get("error") for r in runs))


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("dir")
    ap.add_argument("--refresh-hz", type=float, default=60.0)
    a = ap.parse_args()
    sys.exit(main(a.dir, refresh_hz=a.refresh_hz))
