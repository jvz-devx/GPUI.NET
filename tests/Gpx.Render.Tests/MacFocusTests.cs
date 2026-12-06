using System.Diagnostics;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>Lane M: what the no-activation modes (GPX_NO_ACTIVATE / Background, used by every test and smoke run) guarantee. A process
/// the frontmost app launches is activated by the window server when its first window appears before it has checked in for events
/// (results/M/probe4..10); MacPlatform checks in before its first window in these modes (gpx_app_ensure_launched). Activation is read
/// back through NSApp (MacPlatform.DescribeFocus / ActivationCount), so nothing here activates anything.</summary>
static class MacFocusTests
{
    internal static Dictionary<string, string> Focus() =>
        MacPlatform.DescribeFocus().Split(';', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);

    /// <summary>The app is not active, has no key window and is not the frontmost app; no activation happened so far.</summary>
    internal static void AssertNeverActivated(string where)
    {
        var f = Focus();
        Assert.True(f["app_active"] == "0" && f["key"] == "-" && f["front_is_self"] == "0" && MacPlatform.ActivationCount == 0,
            where + ": the no-activation test process must never become the active app: " + MacPlatform.DescribeFocus());
    }

    const string ChildEnv = "GPX_FOCUS_LAUNCH_CHILD";

    public static void Register(TestRegistry t) => t.Group("focus", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        if (Environment.GetEnvironmentVariable(ChildEnv) == "1")
        {
            // Runs only in the child process below: the very first thing it does is open a window, before any event pump.
            t.Test("launch child: window opened before the first event pump", () =>
            {
                var w = (MacWindow)WindowTests.P.OpenWindow(new WindowOptions { Title = "focus-launch", Bounds = new Bounds(400, 240, 200, 100) });
                try
                {
                    for (int i = 0; i < 20; i++) WindowTests.P.PumpEvents(0.01);
                    Assert.True(!w.IsActive, "the first window did not become key: " + MacPlatform.DescribeFocus());
                    AssertNeverActivated("first window + 0.2 s of events");
                }
                finally { w.Dispose(); WindowTests.P.PumpEvents(0.02); }
            });
            return;
        }

        t.Test("no-activation launch: a fresh process whose first act is opening a window does not become the active app", () =>
        {
            // Same shape as running one window test alone (--filter): the window exists before the process ever pumped events. The
            // regression only shows when the frontmost app launched this process tree (an agent or terminal in front); elsewhere it
            // passes either way.
            var exe = Environment.ProcessPath ?? throw new AssertionException("no process path");
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add("--filter"); psi.ArgumentList.Add("focus/launch child");
            psi.Environment[ChildEnv] = "1";
            psi.Environment["GPX_NO_ACTIVATE"] = "1"; psi.Environment["GPX_BACKGROUND"] = "1";
            using var p = Process.Start(psi) ?? throw new AssertionException("child did not start");
            var so = p.StandardOutput.ReadToEndAsync(); var se = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(60_000)) { p.Kill(); throw new AssertionException("child timed out"); }
            var output = so.Result + se.Result;
            Assert.True(p.ExitCode == 0 && output.Contains("1 passed, 0 failed"), $"child exit {p.ExitCode}: {output.Trim()}");
            Assert.True(!output.Contains("became active"), "no activation warning in the child: " + output.Trim());
        });

        t.Test("no-activation mode: the test app has not been activated so far", () => { _ = WindowTests.P; AssertNeverActivated("before the chrome tests"); });
    });
}
