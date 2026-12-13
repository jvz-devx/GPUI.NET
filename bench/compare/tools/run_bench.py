#!/usr/bin/env python3
"""Runner for the Gpx vs Avalonia comparison on Linux and macOS (bench/compare/SPEC.md). Windows: run_win.ps1.

Runs every (app, measurement) pair REPS times, interleaved: one repetition runs each measurement for every app before the next
measurement, and the app order flips on every repetition, so slow drift (CPU clock regime, background load) hits both frameworks.

Per run it records:
  - presents. Linux (--hook): timestamps from tools/presenthook.so (LD_PRELOAD; X11 PresentPixmap requests, Wayland
    wl_surface.attach), the same event for both frameworks. macOS (no --hook): the apps' own per-frame markers, Gpx GPX_FRAME
    present_call_ns (GPX_TRACE_FRAMES=1) and Avalonia CMP_FRAMES rendered_ns (CMP_TRACE_FRAMES=1);
  - process samples: Linux /proc every 200 ms (VmRSS, utime+stime, threads) and DRM fdinfo memory every second; macOS `ps`
    every 500 ms (RSS, CPU time);
  - Linux only: all-core mean CPU MHz and i915 GPU MHz every 100 ms;
  - the app's stderr markers (CMP_*, GPX_DIAG).
Writes one JSON per run into OUT/runs/. analyze.py turns them into tables.

usage: run_bench.py --out DIR [--hook presenthook.so] --app NAME=MODE:BINARY [--app ...] [--reps 5] [--only startup,idle-anim,...]
  MODE is x11 or wayland (environment from tools/linux-env.sh <mode>) or mac. Extra app environment: NAME=MODE:BINARY:VAR=v,VAR=v.
"""
import argparse, glob, json, os, re, subprocess, sys, threading, time

HERE = os.path.dirname(os.path.abspath(__file__))
MEASUREMENTS = ["startup", "idle-anim", "idle-static", "scroll", "type", "resize"]
SECONDS = {"idle-anim": 30, "idle-static": 30, "scroll": 60, "type": 20, "resize": 20}
LINUX = sys.platform.startswith("linux")
MACOS = sys.platform == "darwin"


def front_pid():
    """Return the PID of the frontmost macOS app via lsappinfo, or None."""
    if not MACOS:
        return None
    try:
        front = subprocess.run(["lsappinfo", "front"], capture_output=True, text=True, timeout=2).stdout.strip()
        if not front:
            return None
        out = subprocess.run(["lsappinfo", "info", "-only", "pid", "-app", front], capture_output=True, text=True, timeout=2).stdout
        m = re.search(r'"pid"=(\d+)', out)
        return int(m.group(1)) if m else None
    except (OSError, subprocess.SubprocessError, ValueError):
        return None


def mode_env(mode, cache={}):
    if mode == "mac":
        return dict(os.environ)
    if mode not in cache:
        out = subprocess.run([os.path.join(HERE, "linux-env.sh"), mode], capture_output=True, text=True, check=True).stdout
        env = dict(os.environ)
        for line in out.splitlines():
            if line.startswith("export "):
                for k, v in re.findall(r"(\w+)=('[^']*'|\S+)", line[7:]):
                    env[k] = v.strip("'")
            elif line.startswith("unset "):
                for k in line[6:].split():
                    env.pop(k, None)
        cache[mode] = env
    return dict(cache[mode])


def evict(folder):
    """Drops the app's own files from the page cache (POSIX_FADV_DONTNEED; no root needed for clean pages). Linux only."""
    for path in glob.glob(os.path.join(folder, "*")):
        if os.path.isfile(path):
            fd = os.open(path, os.O_RDONLY)
            try:
                os.posix_fadvise(fd, 0, 0, os.POSIX_FADV_DONTNEED)
            finally:
                os.close(fd)


def cached_pages(folder):
    """Resident page count of the app's files (fincore), to show the eviction worked."""
    files = [p for p in glob.glob(os.path.join(folder, "*")) if os.path.isfile(p) and not p.endswith(".dbg")]
    try:
        out = subprocess.run(["fincore", "-b", "-n", "-o", "RES"] + files, capture_output=True, text=True).stdout.split()
        return sum(int(x) for x in out)
    except (OSError, ValueError):
        return None


class Sampler(threading.Thread):
    def __init__(self, pid, check_front=False):
        super().__init__(daemon=True)
        self.pid, self.stop, self.proc, self.freq, self.drm = pid, False, [], [], []
        self.check_front = check_front and MACOS
        self.front_hits = 0
        self.front_total = 0
        self.cpus = sorted(glob.glob("/sys/devices/system/cpu/cpu[0-9]*/cpufreq/scaling_cur_freq"))
        cards = glob.glob("/sys/class/drm/card*/gt_act_freq_mhz")
        self.gpu = cards[0] if cards else None
        self.tick = os.sysconf("SC_CLK_TCK")

    def run(self):
        self.run_linux() if LINUX else self.run_ps()

    def run_ps(self):
        n = 0
        while not self.stop:
            now = time.monotonic_ns()
            out = subprocess.run(["ps", "-o", "rss=,time=", "-p", str(self.pid)], capture_output=True, text=True).stdout.split()
            if len(out) == 2:
                parts = [float(x) for x in out[1].replace("-", ":").split(":")]
                cpu_s = sum(v * 60 ** i for i, v in enumerate(reversed(parts)))
                self.proc.append([now, int(out[0]) * 1024, cpu_s, None])
            if self.check_front and n >= 4 and n % 4 == 0:
                fp = front_pid()
                if fp is not None:
                    self.front_total += 1
                    if fp == self.pid:
                        self.front_hits += 1
            n += 1
            time.sleep(0.5)

    def run_linux(self):
        n = 0
        while not self.stop:
            now = time.monotonic_ns()
            try:
                with open(f"/proc/{self.pid}/stat") as f:
                    st = f.read().rsplit(")", 1)[1].split()
                cpu_s = (int(st[11]) + int(st[12])) / self.tick
                rss = thr = None
                with open(f"/proc/{self.pid}/status") as f:
                    for line in f:
                        if line.startswith("VmRSS:"): rss = int(line.split()[1]) * 1024
                        elif line.startswith("Threads:"): thr = int(line.split()[1])
                if n % 2 == 0: self.proc.append([now, rss, cpu_s, thr])
                if n % 10 == 0: self.drm.append([now, drm_kib(self.pid)])
            except (OSError, IndexError, ValueError):
                pass
            try:
                mhz = sum(int(open(p).read()) for p in self.cpus) / len(self.cpus) / 1000
                gpu = int(open(self.gpu).read()) if self.gpu else None
                self.freq.append([now, round(mhz), gpu])
            except (OSError, ValueError, ZeroDivisionError):
                pass
            n += 1
            time.sleep(0.1)


def drm_kib(pid):
    seen, total = set(), 0
    for path in glob.glob(f"/proc/{pid}/fdinfo/*"):
        try:
            text = open(path).read()
        except OSError:
            continue
        cid = re.search(r"^drm-client-id:\s+(\d+)", text, re.M)
        if not cid or cid.group(1) in seen:
            continue
        seen.add(cid.group(1))
        for v, unit in re.findall(r"^drm-total-\S+:\s+(\d+)\s*(\w*)", text, re.M):
            total += int(v) * {"MiB": 1024, "GiB": 1048576, "KiB": 1}.get(unit, 1 / 1024)
    return round(total)


def markers(text):
    out = {}
    for tag, body in re.findall(r"^(CMP_\w+|GPX_DIAG|GPX_FIRST_PRESENT|GPX_WGPU_SURFACE|GPX_X11_FRAME_CLOCK|GPX_FRAME) (\{.*\})\s*$", text, re.M):
        try:
            parsed = json.loads(body)
        except json.JSONDecodeError:
            continue
        out.setdefault(tag, []).append(parsed)
    return out


def mac_retry_reason(rec, front_hits, front_total):
    """Return a reason to discard and redo a macOS trial (unfocused window, 30 Hz throttle, or stderr interleave)."""
    if rec["rc"] != 0:
        return f"rc={rec['rc']}"
    m = rec["markers"]
    if not m.get("CMP_FIRST_FRAME"):
        return "missing CMP_FIRST_FRAME"
    if rec["kind"].startswith("startup"):
        return None
    if not m.get("CMP_WORKLOAD_START"):
        return "missing CMP_WORKLOAD_START"
    if not m.get("CMP_DONE"):
        return "missing CMP_DONE (likely stderr interleave)"
    if front_total > 0 and front_hits < front_total:
        return f"lost focus front={front_hits}/{front_total}"
    if not rec["kind"].startswith("idle") and rec["markers"].get("CMP_FIRST_FRAME", [{}])[0].get("framework") == "gpx":
        start = m["CMP_WORKLOAD_START"][0].get("t_ns")
        done = m["CMP_DONE"][-1].get("t_ns")
        inside = [p[0] for p in rec["presents"] if start is not None and done is not None and start <= p[0] <= done]
        if len(inside) >= 2:
            fps = (len(inside) - 1) / ((inside[-1] - inside[0]) / 1e9)
            if fps < 50.0:
                return f"low gpx fps={fps:.1f} (possible 30 Hz throttle)"
    return None


def run_once(app, kind, out_dir, idx, hook, cold=False, max_retries=0):
    name, mode, binary, extra = app
    folder = os.path.dirname(binary)
    tag = f"{idx:03d}-{name}-{kind}"
    present_log = os.path.join(out_dir, "presents", tag + ".txt")
    attempts = 1 + (max_retries if mode == "mac" else 0)
    for attempt in range(1, attempts + 1):
        env = mode_env(mode)
        env.update(extra)
        env.update(GPX_DIAG="1", GPX_TRACE_STARTUP="1", CMP_SETTLE="2")
        if hook:
            os.makedirs(os.path.dirname(present_log), exist_ok=True)
            if os.path.exists(present_log): os.remove(present_log)
            env.update(LD_PRELOAD=hook, CMP_PRESENT_LOG=present_log)
        elif not kind.startswith(("startup", "idle")):
            env.update(GPX_TRACE_FRAMES="1", CMP_TRACE_FRAMES="1")
        if kind.startswith("startup"):
            env["CMP_EXIT_AFTER_FIRST_FRAME"] = "1"
        else:
            env["CMP_WORKLOAD"] = "idle" if kind.startswith("idle") else kind
            env["CMP_SECONDS"] = str(SECONDS[kind])
            env["CMP_ANIM"] = "0" if kind == "idle-static" else "1"
        pages_before = None
        if cold:
            evict(folder)
            pages_before = cached_pages(folder)
        load = list(os.getloadavg())
        t0 = time.monotonic_ns()
        p = subprocess.Popen([binary], env=env, cwd=out_dir, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, text=True)
        sampler = Sampler(p.pid, check_front=(mode == "mac" and not kind.startswith("startup")))
        sampler.start()
        try:
            _, err = p.communicate(timeout=SECONDS.get(kind, 0) + 60)
            rc = p.returncode
        except subprocess.TimeoutExpired:
            p.kill()
            _, err = p.communicate()
            rc = "timeout"
        sampler.stop = True
        sampler.join()
        m = markers(err)
        presents, source = [], "hook" if hook else "in-app"
        if hook and os.path.exists(present_log):
            for line in open(present_log):
                parts = line.split()
                if len(parts) >= 2: presents.append([int(parts[0]), parts[1]])
        elif not hook:
            frames = m.pop("GPX_FRAME", [])
            for f in frames:
                if f.get("present_call_ns"):
                    presents.append([f["present_call_ns"], "gpx_frame"])
                elif f.get("uptime_ns"):
                    presents.append([f["uptime_ns"], "gpx_metal_commit"])
            for f in m.get("CMP_FRAMES", []):
                presents += [[t, "avalonia_rendered"] for t in f.get("rendered_ns", [])]
            m.pop("CMP_FRAMES", None)
            presents.sort()
        m.pop("GPX_FRAME", None)
        rec = dict(app=name, mode=mode, kind=kind, idx=idx, cold=cold, rc=rc, spawn_ns=t0, loadavg=load, present_source=source,
                   app_pages_cached_at_launch=pages_before, markers=m, presents=presents,
                   proc=sampler.proc, freq=sampler.freq, drm=sampler.drm,
                   stderr_tail=[l for l in err.splitlines() if not l.startswith(("CMP_", "GPX_"))][-20:])
        ff = (m.get("CMP_FIRST_FRAME") or [{}])[0].get("t_ns")
        first = presents[0][0] if presents and hook else ff
        done = (m.get("CMP_DONE") or [{}])[-1]
        front_str = f" front={sampler.front_hits}/{sampler.front_total}" if sampler.front_total else ""
        summary = (f"{tag}: rc={rc} first_frame_ms={(first - t0) / 1e6 if first else -1:.1f} presents={len(presents)} "
                   f"cpu%={done.get('cpu_pct')} ws={done.get('working_set')}{front_str}")
        reason = mac_retry_reason(rec, sampler.front_hits, sampler.front_total) if mode == "mac" and max_retries > 0 else None
        if reason and attempt < attempts:
            msg = f"RETRY {attempt}/{attempts} {summary} reason={reason}"
            print(msg, flush=True)
            with open(os.path.join(out_dir, "retried.log"), "a") as rf:
                rf.write(msg + "\n")
            time.sleep(2)
            continue
        with open(os.path.join(out_dir, "runs", tag + ".json"), "w") as f:
            json.dump(rec, f)
        print(summary, flush=True)
        return rec


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--hook")
    ap.add_argument("--app", action="append", required=True, help="NAME=MODE:BINARY[:VAR=v,VAR=v]")
    ap.add_argument("--reps", type=int, default=5)
    ap.add_argument("--only", default=",".join(MEASUREMENTS))
    ap.add_argument("--max-retries", type=int, default=2 if MACOS else 0,
                    help="macOS: discard and redo a trial on lost focus, 30 Hz throttle, or stderr interleave")
    a = ap.parse_args()
    # The child runs in the output directory. Its hook and our reader must
    # resolve CMP_PRESENT_LOG to the same file even when --out is relative.
    a.out = os.path.abspath(a.out)
    apps = []
    for spec in a.app:
        name, rest = spec.split("=", 1)
        mode, rest = rest.split(":", 1)
        binary, _, extra = rest.partition(":")
        env = dict(kv.split("=", 1) for kv in extra.split(",") if kv)
        apps.append((name, mode, os.path.abspath(binary), env))
    only = a.only.split(",")
    hook = os.path.abspath(a.hook) if a.hook else None
    os.makedirs(os.path.join(a.out, "runs"), exist_ok=True)
    idx = len(glob.glob(os.path.join(a.out, "runs", "*.json")))
    for rep in range(a.reps):
        order = apps if rep % 2 == 0 else list(reversed(apps))
        for kind in only:
            for app in order:
                if kind == "startup":
                    if LINUX:
                        run_once(app, "startup-cold", a.out, idx, hook, cold=True, max_retries=a.max_retries); idx += 1
                    run_once(app, "startup-warm", a.out, idx, hook, max_retries=a.max_retries); idx += 1
                else:
                    run_once(app, kind, a.out, idx, hook, max_retries=a.max_retries); idx += 1
                time.sleep(1)


if __name__ == "__main__":
    main()
