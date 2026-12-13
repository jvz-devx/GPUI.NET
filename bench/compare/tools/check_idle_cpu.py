"""Local Linux idle-animation CPU budget. Reads raw or gzipped run_bench.py trials."""
import argparse
import gzip
import json
import math
from pathlib import Path
import statistics

from analyze import metrics, window


def cpu_ms(rec, allow_in_app=False):
    row = metrics(rec)
    if "error" in row:
        raise ValueError(row["error"])
    source = rec.get("present_source")
    source_ok = source == "hook" or (allow_in_app and source == "in-app" and row.get("presents", 0) >= 2)
    if (rec["kind"] != "idle-anim" or not source_ok or
            rec["markers"]["CMP_WORKLOAD_START"][0].get("animate") is not True or
            row.get("renderer") not in ("wgpu", "d3d11", "metal") or not math.isfinite(row.get("cpu_pct", 0)) or row.get("cpu_pct", 0) <= 0):
        raise ValueError("need a hardware Gpx idle animation, present hook and /proc CPU samples")
    start, done = window(rec)
    return row["cpu_pct"] / 100 * (done - start) / 1e6 / row["presents"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--app", action="append", help="app name in the runner, repeat for each to check")
    parser.add_argument("--max-ms", type=float, default=1.5)
    parser.add_argument("--allow-in-app", action="store_true", help="accept in-app GPX_FRAME presents (e.g. Windows)")
    args = parser.parse_args()
    if not math.isfinite(args.max_ms) or args.max_ms <= 0:
        parser.error("--max-ms must be positive and finite")
    apps = args.app or ["gpx-x11", "gpx-wayland"]
    trials = {name: {} for name in apps}
    for path in sorted((args.folder / "runs").glob("*-idle-anim.json*")):
        with (gzip.open if path.suffix == ".gz" else open)(path, "rt") as f:
            rec = json.load(f)
        if rec["app"] not in trials:
            continue
        runs = trials[rec["app"]]
        if rec["idx"] in runs:
            parser.error(f"{path.name}: duplicate run")
        try:
            runs[rec["idx"]] = cpu_ms(rec, allow_in_app=args.allow_in_app)
        except ValueError as error:
            parser.error(f"{path.name}: {error}")
    failed = False
    for name, runs in trials.items():
        if len(runs) < 5:
            parser.error(f"{name}: need at least five trials, found {len(runs)}")
        values = list(runs.values())
        median = statistics.median(values)
        ok = median <= args.max_ms
        failed |= not ok
        print(f"{name}: {median:.3f} [{min(values):.3f}-{max(values):.3f}] ms/present "
              f"n={len(values)}, limit {args.max_ms:g}: {'PASS' if ok else 'FAIL'}")
    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
