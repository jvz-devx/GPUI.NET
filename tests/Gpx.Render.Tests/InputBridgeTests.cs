using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>PARITY 2.9 (A part, C's coord/issues/C-gestures-filedrop-for-A.md) and 2.5 cursors: file drop, force-touch pressure and
/// pinch go from the NSView handlers into IPlatformWindow.OnInput; CursorStyle maps to public NSCursors. The handlers are driven
/// through test entry points that call the same code AppKit calls (no real drag or trackpad needed, nothing shown).</summary>
static class InputBridgeTests
{
    public static void Register(TestRegistry t) => t.Group("input", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("file drop: Entered carries the pasteboard's file paths, then Pending and Submit; Submit reports whether a target took the files", () =>
        {
            var w = (MacWindow)WindowTests.P.OpenWindow(new WindowOptions { Title = "drop", Bounds = new Bounds(100, 100, 160, 120) });
            try
            {
                var got = new List<PlatformInput>();
                bool accept = true;
                w.OnInput = e => { got.Add(e); return e is FileDropEvent { Phase: FileDropPhase.Submit } && accept ? DispatchEventResult.Handled : DispatchEventResult.Unhandled; };
                var dir = Path.Combine(AppContext.BaseDirectory, "drop-test-files");
                Directory.CreateDirectory(dir);
                string a = Path.Combine(dir, "plain.txt"), b = Path.Combine(dir, "with space é.txt");
                File.WriteAllText(a, "a"); File.WriteAllText(b, "b");
                var pb = (Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") ?? "dev.scratch.gpx.A.rt") + ".drop";
                Assert.False(w.SimulateFileDrop(FileDropPhase.Entered, new Point(10, 20), [a, b], pb), "Entered is not consumed");
                w.SimulateFileDrop(FileDropPhase.Pending, new Point(30, 40));
                Assert.True(w.SimulateFileDrop(FileDropPhase.Submit, new Point(31, 41)), "Submit taken by a drop target → performDragOperation: YES");
                Assert.Equal(3, got.Count);
                var en = (FileDropEvent)got[0];
                Assert.True(en.Phase == FileDropPhase.Entered && en.Position == new Point(10, 20), en.ToString());
                // Paths arrive NFC (the shim composes NSURL's decomposed form), so they equal what C# code would type.
                Assert.True(en.Paths is { } ps && ps.Paths.SequenceEqual(new[] { a, b }) && ps.Paths.All(File.Exists),
                    "paths from file URLs: " + string.Join(" | ", en.Paths?.Paths ?? []));
                Assert.True(got[1] is FileDropEvent { Phase: FileDropPhase.Pending, Paths: null } p1 && p1.Position == new Point(30, 40), got[1].ToString()!);
                Assert.True(got[2] is FileDropEvent { Phase: FileDropPhase.Submit } s && s.Position == new Point(31, 41), got[2].ToString()!);

                got.Clear(); accept = false;
                w.SimulateFileDrop(FileDropPhase.Entered, new Point(5, 5), [a], pb);
                Assert.False(w.SimulateFileDrop(FileDropPhase.Submit, new Point(5, 5)), "no target → NO");
                w.SimulateFileDrop(FileDropPhase.Entered, new Point(5, 5), [b], pb);
                w.SimulateFileDrop(FileDropPhase.Exited, default);
                Assert.True(got.Select(e => ((FileDropEvent)e).Phase).SequenceEqual(new[] { FileDropPhase.Entered, FileDropPhase.Submit, FileDropPhase.Entered, FileDropPhase.Exited }),
                    string.Join(",", got));
                Assert.True(((FileDropEvent)got[2]).Paths!.Paths.SequenceEqual(new[] { b }), "second drag replaces the paths");
            }
            finally { w.Dispose(); }
        });

        t.Test("pressure and pinch: stage, magnification, phase and modifiers reach OnInput", () =>
        {
            var w = (MacWindow)WindowTests.P.OpenWindow(new WindowOptions { Title = "gestures", Bounds = new Bounds(110, 110, 160, 120) });
            try
            {
                var got = new List<PlatformInput>();
                w.OnInput = e => { got.Add(e); return DispatchEventResult.Unhandled; };
                w.SimulatePressure(new Point(12, 34), 0.25f, 1);
                w.SimulatePressure(new Point(12, 34), 0.8f, 2, new Modifiers(Shift: true));
                w.SimulatePressure(new Point(12, 34), 0, 0);
                w.SimulateMagnify(new Point(50, 60), 0.1f, 1);        // NSEventPhaseBegan
                w.SimulateMagnify(new Point(50, 60), -0.05f, 4);      // Changed
                w.SimulateMagnify(new Point(50, 60), 0, 8, new Modifiers(Platform: true));   // Ended
                w.SimulateMagnify(new Point(50, 60), 0, 16);          // Cancelled → Ended
                Assert.Equal(7, got.Count);
                var p0 = (MousePressureEvent)got[0];
                Assert.True(p0.Stage == PressureStage.Normal && Math.Abs(p0.Pressure - 0.25f) < 1e-6 && p0.Position == new Point(12, 34), p0.ToString());
                Assert.True(got[1] is MousePressureEvent { Stage: PressureStage.Force, Modifiers.Shift: true }, got[1].ToString()!);
                Assert.True(got[2] is MousePressureEvent { Stage: PressureStage.Zero }, got[2].ToString()!);
                var m0 = (PinchEvent)got[3];
                Assert.True(m0.Phase == TouchPhase.Started && Math.Abs(m0.Delta - 0.1f) < 1e-6 && m0.Position == new Point(50, 60), m0.ToString());
                Assert.True(got[4] is PinchEvent { Phase: TouchPhase.Moved } m1 && m1.Delta < 0, got[4].ToString()!);
                Assert.True(got[5] is PinchEvent { Phase: TouchPhase.Ended, Modifiers.Platform: true }, got[5].ToString()!);
                Assert.True(got[6] is PinchEvent { Phase: TouchPhase.Ended }, got[6].ToString()!);
            }
            finally { w.Dispose(); }
        });

        t.Test("window move: windowDidMove: calls OnMoved without a resize", () =>
        {
            var w = (MacWindow)WindowTests.P.OpenWindow(new WindowOptions { Title = "move", Bounds = new Bounds(120, 120, 140, 100) });
            try
            {
                int moved = 0, resized = 0;
                w.OnMoved = () => moved++;
                w.OnResize = (_, _) => resized++;
                w.MoveTo(new Point(160, 150));
                for (int i = 0; i < 20 && moved == 0; i++) WindowTests.P.PumpEvents(0.01);
                Assert.True(moved >= 1, $"OnMoved ran {moved} times");
                Assert.Equal(0, resized);
                IPlatformWindow iw = w;
                Assert.True(iw.OnMoved is not null, "IPlatformWindow.OnMoved is stored");
            }
            finally { w.Dispose(); }
        });

        t.Test("cursor: every CursorStyle maps to a public NSCursor (diagonals: macOS 15 frame-resize cursors, else arrow)", () =>
        {
            var lines = new List<string>();
            foreach (var style in Enum.GetValues<CursorStyle>())
            {
                var d = MacPlatform.DescribeCursor(style);
                lines.Add($"{style} → {d}");
                Assert.True(d.Length > 0 && !d.Contains("unknown"), $"{style} unmapped: {d}");
                if (style == CursorStyle.Arrow) Assert.True(d.EndsWith("is-arrow"), d);
                else if (OperatingSystem.IsMacOSVersionAtLeast(15)) Assert.True(d.EndsWith("not-arrow"), $"{style} should not be the arrow on macOS 15+: {d}");
            }
            Assert.Equal(21, lines.Count);
            Assert.True(MacPlatform.DescribeCursor(CursorStyle.Crosshair).StartsWith("crosshair"), "crosshair");
            Assert.True(MacPlatform.DescribeCursor(CursorStyle.DragCopy).StartsWith("dragCopy"), "dragCopy");
            Assert.True(MacPlatform.DescribeCursor((CursorStyle)999).StartsWith("arrow (fallback"), "unknown values fall back to the arrow");
            Console.WriteLine(string.Join("\n", lines));
        });
    });
}
