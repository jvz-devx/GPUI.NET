using System.Collections.Concurrent;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>
/// Lane M4: open_with_system and display-change reports on the real MacPlatform (gpui_macos platform.rs @7c643f45: open_with_system
/// runs `open -- path` on the background executor; onScreenParametersChange calls on_displays_changed on a later main-queue turn).
/// Nothing is opened: the launcher is replaced and only the exact call is checked; the default launcher is exercised with inert
/// programs (/usr/bin/true, /usr/bin/false, /bin/sh -c test). No display setting is changed: the real
/// NSApplicationDidChangeScreenParametersNotification is posted inside this process only, and display changes are simulated by
/// replacing the screen list MacPlatform.Displays reads.
/// </summary>
static class MacOpenDisplaysTests
{
    static MacPlatform P => WindowTests.P;

    /// <summary>Pumps the run loop until <paramref name="done"/> or about 1 s.</summary>
    static void PumpUntil(Func<bool> done) { for (int i = 0; i < 100 && !done(); i++) P.PumpEvents(0.01); }

    public static void Register(TestRegistry t) => t.Group("open-displays-mac", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("M4/open_with_system runs '/usr/bin/open -- <path>' on a background thread and returns at once (launcher intercepted, nothing opened)", () =>
        {
            var calls = new ConcurrentQueue<(string File, string[] Args, bool Main)>();
            using var gate = new ManualResetEventSlim(false);
            var app = Gpx.Application.New(P).App;
            P.OpenWithSystemLauncher = (f, a) => { gate.Wait(5000); calls.Enqueue((f, [.. a], P.Dispatcher.IsMainThread)); return 0; };
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "m4 file 'ü\" x.txt");
                app.OpenWithSystem(path);
                var first = Assert.NotNull(P.LastOpenWithSystem, "a background launch was started");
                Assert.False(first.IsCompleted, "OpenWithSystem returned before the launcher finished (fire and forget)");
                gate.Set();
                Assert.True(first.Wait(5000) && first.IsCompletedSuccessfully, "background launch finished");

                ((IPlatformBackend)P).OpenWithSystem("-n");                 // looks like an option: stays after "--"
                Assert.True(P.LastOpenWithSystem!.Wait(5000), "second launch finished");
                ((IPlatformBackend)P).OpenWithSystem("relative/dir");       // passed verbatim, as upstream
                Assert.True(P.LastOpenWithSystem!.Wait(5000), "third launch finished");

#pragma warning disable GPX0103 // the test checks the runtime rejection
                Assert.Throws<ArgumentException>(() => app.OpenWithSystem(""));
#pragma warning restore GPX0103
                Assert.Equal(3, calls.Count, "one launch per call; the empty path never reached the platform");
                var c = calls.ToArray();
                foreach (var x in c)
                {
                    Assert.Equal("/usr/bin/open", x.File);
                    Assert.False(x.Main, "launched off the main thread");
                }
                Assert.SequenceEqual(["--", path], c[0].Args, "argv for a path with spaces and quotes");
                Assert.SequenceEqual(["--", "-n"], c[1].Args);
                Assert.SequenceEqual(["--", "relative/dir"], c[2].Args);
            }
            finally { gate.Set(); P.OpenWithSystemLauncher = MacPlatform.RunProcess; }
        });

        t.Test("M4/open_with_system logs a failed launch (non-zero exit, exception) without throwing", () =>
        {
            var err = new StringWriter();
            var oldErr = Console.Error;
            try
            {
                Console.SetError(err);
                P.OpenWithSystemLauncher = (_, _) => 3;
                ((IPlatformBackend)P).OpenWithSystem("/m4/missing");
                Assert.True(P.LastOpenWithSystem!.Wait(5000) && P.LastOpenWithSystem.IsCompletedSuccessfully, "exit 3 is not thrown");
                P.OpenWithSystemLauncher = (_, _) => throw new InvalidOperationException("m4 launcher failure");
                ((IPlatformBackend)P).OpenWithSystem("/m4/missing");
                Assert.True(P.LastOpenWithSystem!.Wait(5000) && P.LastOpenWithSystem.IsCompletedSuccessfully, "exception is not thrown");
            }
            finally { Console.SetError(oldErr); P.OpenWithSystemLauncher = MacPlatform.RunProcess; }
            var log = err.ToString();
            Assert.True(log.Contains("'/usr/bin/open -- /m4/missing' exited with 3"), log);
            Assert.True(log.Contains("could not run /usr/bin/open: m4 launcher failure"), log);
        });

        t.Test("M4/default launcher runs the program with argv verbatim and returns its exit code (inert programs only)", () =>
        {
            Assert.True(P.OpenWithSystemLauncher.Equals((Func<string, IReadOnlyList<string>, int>)MacPlatform.RunProcess),
                "the default launcher is RunProcess");
            Assert.Equal(0, MacPlatform.RunProcess("/usr/bin/true", []));
            Assert.Equal(1, MacPlatform.RunProcess("/usr/bin/false", []));
            const string odd = "a b \"d\" ; $HOME * x";
            // $1 must be "--", $2 the odd string unchanged (no splitting, globbing or $-expansion), and exactly two arguments.
            Assert.Equal(0, MacPlatform.RunProcess("/bin/sh", ["-c", "[ \"$1\" = -- ] && [ \"$2\" = 'a b \"d\" ; $HOME * x' ] && [ $# -eq 2 ]", "sh", "--", odd]),
                "argv reached the program verbatim");
        });

        t.Test("M4/displays: the screen-parameters notification calls IPlatform.OnDisplaysChange on the main thread, after the post returned", () =>
        {
            IPlatformBackend ip = P;
            bool active = true, allMain = true; int calls = 0;
            ip.OnDisplaysChange(() => { if (!active) return; calls++; allMain &= P.Dispatcher.IsMainThread; });
            try
            {
                P.PumpEvents(0.02); calls = 0;
                MacPlatform.PostScreenParametersChangedForTesting();
                Assert.Equal(0, calls, "deferred to a later main-queue turn (never inside the notification post)");
                PumpUntil(() => calls > 0);
                Assert.Equal(1, calls, "one callback per notification");
                Assert.True(allMain, "on the main thread");
                MacPlatform.PostScreenParametersChangedForTesting();
                MacPlatform.PostScreenParametersChangedForTesting();
                PumpUntil(() => calls >= 3);
                Assert.Equal(3, calls, "every notification is reported");
            }
            finally { active = false; }
        });

        t.Test("M4/displays: App.ObserveDisplays reports added, changed and removed displays through the real notification path", () =>
        {
            var real = P.Displays;
            Assert.True(real.Count >= 1, "at least one display");
            var app = Gpx.Application.New(P).App;
            var events = new List<DisplayEvent>();
            var seenInObserver = new List<int>();
            var sub = app.ObserveDisplays((e, a) => { events.Add(e); seenInObserver.Add(a.Displays.Count); });
            int delivered = 0; bool active = true;
            ((IPlatformBackend)P).OnDisplaysChange(() => { if (active) delivered++; });   // registered after the app's, so it runs after it
            void PostAndWait() { int before = delivered; MacPlatform.PostScreenParametersChangedForTesting(); PumpUntil(() => delivered > before); Assert.True(delivered > before, "notification delivered"); }
            try
            {
                PostAndWait();
                Assert.Equal(0, events.Count, "unchanged displays report nothing");

                var r0 = real[0];
                var fake = new PlatformDisplay(0xF00D0001u, false, new Bounds(r0.Bounds.Right, r0.Bounds.Top, 1280, 800),
                    new Bounds(r0.Bounds.Right, r0.Bounds.Top + 25, 1280, 775), 2, 60);
                IReadOnlyList<PlatformDisplay> changed = [r0 with { RefreshHz = r0.RefreshHz + 1 }, .. real.Skip(1), fake];
                P.DisplaysOverride = () => changed;
                PostAndWait();
                Assert.SequenceEqual([new DisplayEvent(DisplayEventKind.Changed, r0.Id, DisplayChanges.RefreshRate),
                                      new DisplayEvent(DisplayEventKind.Added, fake.Id)], events, "refresh change, then the new display");
                Assert.True(seenInObserver.All(n => n == real.Count + 1), "App.Displays already has the new list inside the observer");

                events.Clear(); seenInObserver.Clear();
                P.DisplaysOverride = () => real;
                PostAndWait();
                Assert.SequenceEqual([new DisplayEvent(DisplayEventKind.Removed, fake.Id),
                                      new DisplayEvent(DisplayEventKind.Changed, r0.Id, DisplayChanges.RefreshRate)], events, "removed first, then changed");
                Assert.True(seenInObserver.All(n => n == real.Count), "App.Displays back to the real list");

                events.Clear();
                sub.Dispose();
                P.DisplaysOverride = () => changed;
                PostAndWait();
                Assert.Equal(0, events.Count, "a disposed observer is not called");
            }
            finally { active = false; P.DisplaysOverride = null; sub.Dispose(); }
            Assert.SequenceEqual(real, P.Displays, "real displays unchanged by the test");
        });
    });
}
