"""Comparison results must never mix failed or CPU-rendered trials into hardware numbers."""
import unittest

from analyze import metrics, summarize
from check_idle_cpu import cpu_ms
from run_bench import markers, mac_retry_reason


def sample():
    return dict(app="candidate", idx=1, kind="scroll", rc=0, spawn_ns=0,
                present_source="hook", presents=[[i * 10_000_000, "frame"] for i in range(5)],
                proc=[], freq=[], drm=[], markers={
                    "CMP_FIRST_FRAME": [dict(framework="gpx", renderer="x11-wgpu", t_ns=1)],
                    "GPX_DIAG": [dict(renderer="wgpu", software=False, backend="vulkan")],
                    "CMP_WORKLOAD_START": [dict(t_ns=1)],
                    "CMP_DONE": [dict(t_ns=50_000_000, allocated=2000)]})


class BenchChecks(unittest.TestCase):
    def test_cpu_uses_only_hook_presents_inside_the_workload_and_external_cpu(self):
        trial = dict(sample(), kind="idle-anim", proc=[[1, 1000, 0, 1], [50_000_000, 1000, .008, 1]])
        trial["markers"]["CMP_WORKLOAD_START"][0].update(animate=True, t_ns=0)
        trial["markers"]["CMP_DONE"][0]["cpu_pct"] = 0
        trial["presents"].extend([[60_000_000, "frame"], [70_000_000, "frame"]])
        self.assertAlmostEqual(cpu_ms(trial), 1.6)
        for bad in (dict(trial, present_source="in-app"), dict(trial, proc=[]), dict(trial, rc=1)):
            with self.assertRaises(ValueError):
                cpu_ms(bad)
        in_app_d3d = dict(trial, present_source="in-app")
        in_app_d3d["markers"] = dict(trial["markers"],
                                     CMP_FIRST_FRAME=[dict(framework="gpx", renderer="win32-d3d11", t_ns=1)],
                                     GPX_DIAG=[dict(renderer="d3d11", software=False, backend="dx11")])
        self.assertAlmostEqual(cpu_ms(in_app_d3d, allow_in_app=True), 1.6)

    def test_bad_trials_are_reported_but_do_not_affect_medians(self):
        trial = sample()
        runs = [metrics(trial)]
        trial["markers"]["CMP_DONE"][0]["allocated"] = 100_000
        runs.append(metrics(dict(trial, idx=2, rc="timeout")))
        trial["markers"]["GPX_DIAG"][0]["software"] = True
        runs.append(metrics(dict(trial, idx=3)))
        trial["markers"]["GPX_DIAG"][0]["software"] = False
        trial["markers"]["CMP_FIRST_FRAME"][0]["renderer"] = "software-x11"
        runs.append(metrics(dict(trial, idx=4)))
        summary = summarize(runs)["scroll"]["candidate"]
        self.assertEqual(summary["failed_runs"], [2, 3, 4])
        self.assertEqual(summary["alloc_bytes_per_present"]["median"], 500)
        self.assertEqual(summary["alloc_bytes_per_present"]["n"], 1)
        self.assertLessEqual(summary["slot_fps"]["median"], 60)

    def test_unavailable_frame_counts_are_not_zero_fps(self):
        trial = dict(sample(), presents=[], present_source="in-app")
        m = metrics(trial)
        self.assertNotIn("fps", m)
        self.assertNotIn("presents", m)
        self.assertNotIn("alloc_bytes_per_present", m)
        trial["present_source"] = "hook"
        self.assertIn("error", metrics(trial))
        self.assertIn("error", metrics(dict(trial, kind="startup-warm")))
        idle_hook = metrics(dict(trial, kind="idle-static"))
        self.assertNotIn("error", idle_hook)
        self.assertEqual(idle_hook["presents"], 0)

    def test_hardware_d3d11_is_accepted_and_software_or_mismatched_renderers_are_not(self):
        trial = sample()
        trial["markers"]["CMP_FIRST_FRAME"] = [dict(framework="gpx", renderer="win32-d3d11", t_ns=1)]
        trial["markers"]["GPX_DIAG"] = [dict(renderer="d3d11", software=False, backend="dx11")]
        self.assertNotIn("error", metrics(trial))
        self.assertEqual("d3d11", metrics(trial)["renderer"])
        trial["markers"]["GPX_DIAG"] = [dict(renderer="d3d11", software=True, backend="dx11")]
        self.assertIn("error", metrics(trial))
        trial["markers"]["GPX_DIAG"] = [dict(renderer="wgpu", software=False, backend="dx12")]
        self.assertIn("error", metrics(trial))

    def test_hardware_metal_is_accepted_and_software_metal_is_rejected(self):
        trial = sample()
        trial["markers"]["CMP_FIRST_FRAME"] = [dict(framework="gpx", renderer="mac-metal", t_ns=1)]
        trial["markers"]["GPX_DIAG"] = [dict(renderer="metal", software=False, backend="metal")]
        self.assertNotIn("error", metrics(trial, refresh_hz=120.0))
        self.assertEqual("metal", metrics(trial, refresh_hz=120.0)["renderer"])
        trial["markers"]["GPX_DIAG"] = [dict(renderer="metal", software=True, backend="metal")]
        self.assertIn("error", metrics(trial, refresh_hz=120.0))

    def test_markers_ignores_interleaved_json_without_creating_empty_tag(self):
        text = (
            'CMP_FIRST_FRAME {"t_ns":1,"framework":"gpx","renderer":"mac-metal"}\n'
            'CMP_WORKLOAD_START {"t_ns":2,"workload":"type","seconds":20,"animate":true}\n'
            'CMP_DONE {"t_ns":3,"cpu_pct":1.0,GPX_FRAME {"n":1,"uptime_ns":2}}\n'
            'GPX_FRAME {"n":2,"uptime_ns":3}\n'
        )
        m = markers(text)
        self.assertNotIn("CMP_DONE", m)
        self.assertEqual(len(m["CMP_FIRST_FRAME"]), 1)
        self.assertEqual(len(m["GPX_FRAME"]), 1)
        rec = dict(sample(), kind="type", markers=m)
        self.assertIn("CMP_DONE", mac_retry_reason(rec, 10, 10))
        self.assertIn("focus", mac_retry_reason(dict(sample(), kind="type"), 9, 10))

    def test_incomplete_markers_and_invalid_clocks_are_rejected(self):
        trial = sample()
        self.assertIn("error", metrics(dict(trial, presents=[[5, "a"], [4, "b"]])))
        self.assertIn("error", metrics(dict(trial, presents=[[4, "a"], [4, "b"]])))
        del trial["markers"]["CMP_FIRST_FRAME"]
        self.assertIn("error", metrics(trial))


if __name__ == "__main__":
    unittest.main()
