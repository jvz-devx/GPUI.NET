"""Sample-to-photon latency and displayed frame rate on Wayland, from runs made by latency.sh.

usage: latency.py <dir>      analyses every <rep>-<app>.{present,err,mhz} in <dir>, writes <dir>/runs.jsonl and <dir>/summary.md,
                             and <dir>/frames/<rep>-<app>.json.gz: per presented frame [commit, msc, presented, sample,
                             newest sample] in ns (the raw logs run to tens of MB per Avalonia run; these keep what the
                             metrics need), the CPU MHz samples and the app's markers without the sample lists.

Per run:
- present log: presenthook with CMP_PRESENT_FEEDBACK=1, one line per committed frame:
  "<commit ns> wl_presented <surface> <msc> <presented ns>" or "<commit ns> wl_discarded <surface>" (CLOCK_MONOTONIC).
- stderr log: the app's CMP_SAMPLES marker (CMP_TRACE_SAMPLES=1), the CLOCK_MONOTONIC time at which the app sampled the
  workload position, and CMP_DONE (CPU %). Avalonia also prints CMP_BATCHES: [sample, processed] per composition batch, where
  processed is when its render thread took the batch in.
- mhz log: the all-core mean CPU clock every 0.5 s.

Latency of a presented frame = its presentation time minus the sample it shows. Gpx samples once per frame, so that is the newest
sample before the commit. Avalonia samples many times per frame (RequestAnimationFrame every ~0.25 ms on Wayland), so with
CMP_BATCHES it is the sample of the newest batch processed before the commit. latency_newest_sample_ms_p50 keeps the plain
newest-sample pairing, which can only make Avalonia look faster (by 0.3 ms in the 2026-12-11 runs). displayed_fps counts the
distinct vblanks (MSC values) that showed a new frame of the window, per second; empty_vblanks counts the vblanks in between
that showed none.
"""
import bisect, collections, glob, gzip, json, os, re, statistics, sys


def q(v, f):
    v = sorted(v)
    return round(v[min(len(v) - 1, int(len(v) * f))], 1)


def analyse(present, err, mhz, export=None):
    pres, disc = [], 0
    for line in open(present):
        p = line.split()
        if len(p) >= 5 and p[1] == "wl_presented": pres.append((int(p[0]), int(p[3]), int(p[4])))
        elif len(p) >= 2 and p[1] == "wl_discarded": disc += 1
    samples, batches, out, markers = [], [], {}, []
    for line in open(err, errors="replace"):
        if not line.startswith(("CMP_SAMPLES ", "CMP_BATCHES ")): markers.append(line.rstrip("\n"))
        if line.startswith("CMP_SAMPLES "): samples = sorted(json.loads(line[12:])["sample_ns"])
        elif line.startswith("CMP_BATCHES "): batches = sorted((p, s) for s, p in json.loads(line[12:])["sample_processed_ns"])
        elif line.startswith("CMP_DONE "): out["cpu_pct"] = json.loads(line[9:]).get("cpu_pct")
    if not samples or not pres: return {"error": f"no data: samples={len(samples)} presented={len(pres)}"}
    win = sorted(p for p in pres if samples[0] <= p[0] <= samples[-1])
    processed = [p for p, _ in batches]
    lat, newest, s2c, c2p, frames = [], [], [], [], []
    for commit, msc, shown in win:
        i = bisect.bisect_right(samples, commit) - 1
        if i < 0: continue
        newest.append((shown - samples[i]) / 1e6)
        sample = samples[i]
        if batches:
            j = bisect.bisect_right(processed, commit) - 1
            if j < 0: continue
            sample = max(s for _, s in batches[max(0, j - 64):j + 1])  # the newest batch the render thread had taken in
        frames.append([commit, msc, shown, sample, samples[i]])
        lat.append((shown - sample) / 1e6)
        s2c.append((commit - sample) / 1e6)
        c2p.append((shown - commit) / 1e6)
    mscs = sorted(set(p[1] for p in win))
    span = (win[-1][2] - win[0][2]) / 1e9
    out.update({"presented": len(win), "discarded": disc, "displayed_fps": round(len(mscs) / span, 1),
                "empty_vblanks": mscs[-1] - mscs[0] + 1 - len(mscs),
                "latency_ms_p50": q(lat, .5), "latency_ms_p95": q(lat, .95), "latency_ms_p99": q(lat, .99),
                "latency_newest_sample_ms_p50": q(newest, .5), "batches": len(batches),
                "sample_to_commit_p50": q(s2c, .5), "commit_to_presented_p50": q(c2p, .5)})
    m = [int(x) for x in open(mhz) if x.strip().isdigit()] if os.path.exists(mhz) else []
    if m: out["cpu_mhz"] = sorted(m)[len(m) // 2]
    if export:
        with gzip.open(export, "wt") as f:
            json.dump({"frames": frames, "discarded": disc, "cpu_mhz": m, "markers": markers}, f)
    return out


KEYS = ["displayed_fps", "empty_vblanks", "latency_ms_p50", "latency_ms_p95", "latency_newest_sample_ms_p50", "sample_to_commit_p50",
        "commit_to_presented_p50", "cpu_pct", "cpu_mhz"]


def main():
    d = sys.argv[1]
    runs = collections.defaultdict(list)
    os.makedirs(os.path.join(d, "frames"), exist_ok=True)
    with open(os.path.join(d, "runs.jsonl"), "w") as f:
        for present in sorted(glob.glob(os.path.join(d, "*.present"))):
            base = present[:-len(".present")]
            m = re.match(r"(\d+)-(.+)$", os.path.basename(base))
            if not m: continue
            r = analyse(present, base + ".err", base + ".mhz", os.path.join(d, "frames", os.path.basename(base) + ".json.gz"))
            f.write(json.dumps({"rep": int(m[1]), "app": m[2], **r}) + "\n")
            if "error" not in r: runs[m[2]].append(r)
    lines = ["| app | n | " + " | ".join(KEYS) + " |", "|---|---|" + "---|" * len(KEYS)]
    for app, v in runs.items():
        def cell(k):
            x = [r[k] for r in v if r.get(k) is not None]
            return f"{statistics.median(x):g} [{min(x):g}-{max(x):g}]" if x else "-"
        lines.append(f"| {app} | {len(v)} | " + " | ".join(cell(k) for k in KEYS) + " |")
    text = "median [min-max] over the runs\n\n" + "\n".join(lines) + "\n"
    open(os.path.join(d, "summary.md"), "w").write(text)
    print(text)


if __name__ == "__main__":
    main()
