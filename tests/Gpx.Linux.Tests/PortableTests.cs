using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Input;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>OS-independent X11 translation rules (run on macOS too).</summary>
static class PortableTests
{
    public static void Register(TestRegistry t) => t.Group("portable", t =>
    {
        t.Test("keys/letters use the unshifted key name", () =>
        {
            Assert.Equal("a", X11InputMapping.KeyName(0x61, 0x61, 0x61));
            Assert.Equal("a", X11InputMapping.KeyName(0x41, 0x61, 0x61)); // shift-a: keysym A, level 0 = a
            Assert.Equal("1", X11InputMapping.KeyName(0x21, 0x31, 0x31)); // shift-1 types '!', key stays "1"
            Assert.Equal("/", X11InputMapping.KeyName(0x3f, 0x2f, 0x2f));
            Assert.Equal("é", X11InputMapping.KeyName(0xe9, 0xe9, 0xe9));
        });
        t.Test("keys/named keys", () =>
        {
            (uint Sym, string Name)[] cases = [(0xff0d, "enter"), (0xff8d, "enter"), (0xff09, "tab"), (0xfe20, "tab"), (0xff08, "backspace"),
                (0xff1b, "escape"), (0xffff, "delete"), (0xff51, "left"), (0xff52, "up"), (0xff53, "right"), (0xff54, "down"),
                (0xff50, "home"), (0xff57, "end"), (0xff55, "pageup"), (0xff56, "pagedown"), (0x20, "space"), (0xffbe, "f1"), (0xffc9, "f12"),
                (0xffb7, "7"), (0xff96, "left"), (0xffab, "+")];
            foreach (var (sym, name) in cases) Assert.Equal(name, X11InputMapping.KeyName(sym, sym, 0), $"keysym 0x{sym:x}");
        });
        t.Test("keys/modifier keysyms have no key name", () =>
        {
            foreach (uint sym in new uint[] { 0xffe1, 0xffe2, 0xffe3, 0xffe4, 0xffe9, 0xffea, 0xffeb, 0xffec })
            {
                Assert.Null(X11InputMapping.KeyName(sym, sym, 0), $"0x{sym:x}");
                Assert.NotNull(X11InputMapping.ModifierOf(sym));
            }
        });
        t.Test("modifiers/state bits and press-release updates", () =>
        {
            var m = X11InputMapping.ModifiersFromState(X11InputMapping.ControlMask | X11InputMapping.Mod4Mask | X11InputMapping.LockMask);
            Assert.True(m.Control && m.Platform && !m.Shift && !m.Alt);
            var after = X11InputMapping.Apply(Modifiers.None, 0xffe1, true);
            Assert.True(after.Shift);
            Assert.False(X11InputMapping.Apply(after, 0xffe2, false).Shift);
            Assert.True(X11InputMapping.Apply(Modifiers.None, 0xffeb, true).Platform, "Super = platform");
        });
        t.Test("keychar/contract rules", () =>
        {
            Assert.Equal("A", KeyText.KeyChar("A", new Modifiers(Shift: true)));
            Assert.Null(KeyText.KeyChar("a", new Modifiers(Control: true)));
            Assert.Equal("@", KeyText.KeyChar("@", new Modifiers(Control: true, Alt: true)), "AltGr-style ctrl+alt still types");
            Assert.Null(KeyText.KeyChar("a", new Modifiers(Platform: true)));
            Assert.Null(KeyText.KeyChar("\r", Modifiers.None));
            Assert.Null(KeyText.KeyChar("", Modifiers.None));
        });
        t.Test("mouse/buttons wheel and pressed state", () =>
        {
            Assert.Equal(MouseButton.Left, X11InputMapping.Button(1));
            Assert.Equal(MouseButton.Middle, X11InputMapping.Button(2));
            Assert.Equal(MouseButton.Right, X11InputMapping.Button(3));
            Assert.Null(X11InputMapping.Button(4));
            Assert.Equal(new Point(0, 3), X11InputMapping.WheelLines(4)!.Value);
            Assert.Equal(new Point(0, -3), X11InputMapping.WheelLines(5)!.Value);
            Assert.Equal(new Point(3, 0), X11InputMapping.WheelLines(6)!.Value);
            Assert.Equal(MouseButton.Left, X11InputMapping.PressedButton(1u << 8));
            Assert.Null(X11InputMapping.PressedButton(0));
        });
        t.Test("mouse/click counting interval and slop", () =>
        {
            var c = new ClickCounter();
            Assert.Equal(1, X11InputMapping.RegisterClick(c, MouseButton.Left, new Point(10, 10), 1000));
            Assert.Equal(2, X11InputMapping.RegisterClick(c, MouseButton.Left, new Point(11, 10), 1200));
            Assert.Equal(3, X11InputMapping.RegisterClick(c, MouseButton.Left, new Point(11, 11), 1500));
            Assert.Equal(1, X11InputMapping.RegisterClick(c, MouseButton.Left, new Point(11, 11), 2500), "after the interval");
            Assert.Equal(1, X11InputMapping.RegisterClick(c, MouseButton.Left, new Point(40, 11), 2600), "moved beyond slop");
            Assert.Equal(1, X11InputMapping.RegisterClick(c, MouseButton.Right, new Point(40, 11), 2700), "other button");
        });
        // R12-ARCH: X11 and Windows shared one click counter; X11 must keep 400 ms and 4 logical px on each axis.
        t.Test("mouse/click counting follows the same-button interval and slop rule on random presses", () =>
            Prop.ForAll(g => Presses(g, 400), presses =>
            {
                var c = new ClickCounter();
                var actual = presses.Select(p => X11InputMapping.RegisterClick(c, p.B, new Point(p.X, p.Y), p.Ms)).ToList();
                Assert.SequenceEqual(ClickModel(presses, 400, 4, 4), actual);
            }));
        t.Test("scale/Xft.dpi and GPX_X11_SCALE_FACTOR parsing", () =>
        {
            Assert.Equal(2f, X11InputMapping.ScaleFromResources("Xft.antialias:\t1\nXft.dpi:\t192\n")!.Value);
            Assert.Equal(1.5f, X11InputMapping.ScaleFromResources("Xft.dpi: 144")!.Value);
            Assert.Null(X11InputMapping.ScaleFromResources("Xcursor.size: 24"));
            Assert.Null(X11InputMapping.ScaleFromResources(null));
            Assert.Equal(1.25f, X11InputMapping.ScaleFromEnvironment("1.25")!.Value);
            Assert.Null(X11InputMapping.ScaleFromEnvironment(""));
            var e = Assert.Throws<ArgumentException>(() => X11InputMapping.ScaleFromEnvironment("-2"));
            Assert.True(e.Message.Contains("GPX_X11_SCALE_FACTOR") && e.Message.Contains("positive"), e.Message);
        });
        t.Test("environment/Json escapes control characters, quotes and backslashes in extra keys and values so the evidence parses", () =>
        {
            const string nasty = "a\"b\\c\nd\re\tf\u0001g\u001f é 中 😀 \u2028";
            string json = LinuxEnvironment.Json([new(nasty, nasty)]);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Assert.Equal(nasty, doc.RootElement.GetProperty(nasty).GetString(), json);
            Assert.True(doc.RootElement.TryGetProperty("build_kind", out _), json);
        });
        // PublishAot=true turns IsDynamicCodeSupported off in the runtimeconfig of the JIT build too; build_kind must still say jit.
        t.Test("environment/a JIT process with IsDynamicCodeSupported switched off (PublishAot builds) reports build_kind jit", () =>
        {
            string dotnet = Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..",
                OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
            string dll = Path.Combine(AppContext.BaseDirectory, "Gpx.Linux.Tests.dll"), config = Path.ChangeExtension(dll, ".runtimeconfig.json");
            if (!File.Exists(dotnet) || !File.Exists(config))
                throw new TestSkippedException($"needs a framework-dependent JIT run with the dotnet host ({dotnet}) and {Path.GetFileName(config)}");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(config))!.AsObject();
            var options = json["runtimeOptions"]!.AsObject();
            if (options["configProperties"] is not System.Text.Json.Nodes.JsonObject properties) options["configProperties"] = properties = new();
            properties["System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported"] = false;
            string copy = Path.Combine(Path.GetTempPath(), $"gpx-build-kind-{Environment.ProcessId}.runtimeconfig.json");
            File.WriteAllText(copy, json.ToJsonString());
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(dotnet) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var arg in new[] { "exec", "--runtimeconfig", copy, dll, "--gpx-child", "execution-mode" }) psi.ArgumentList.Add(arg);
                using var p = System.Diagnostics.Process.Start(psi)!;
                var stderr = p.StandardError.ReadToEndAsync();
                string stdout = p.StandardOutput.ReadToEnd();
                Assert.True(p.WaitForExit(60_000), "child exited");
                string show = stdout.Trim() + " | " + stderr.Result.Trim();
                Assert.Equal(0, p.ExitCode, show);
                Assert.True(stdout.Contains("dynamic-code=False", StringComparison.Ordinal), "the child runs with the PublishAot switch off: " + show);
                Assert.True(stdout.Contains("build_kind=jit ", StringComparison.Ordinal), "a JIT process reports jit: " + show);
            }
            finally { File.Delete(copy); }
        });
    });
    // The click-count rule both desktop backends promise: a press counts up when it is the same button as the previous press,
    // at most intervalMs later and at most slopX/slopY away on each axis; otherwise it starts again at 1.
    static List<int> ClickModel(IEnumerable<(MouseButton B, float X, float Y, long Ms)> presses, long intervalMs, float slopX, float slopY)
    {
        var counts = new List<int>();
        (MouseButton B, float X, float Y, long Ms)? last = null;
        foreach (var p in presses)
        {
            bool same = last is { } l && l.B == p.B && p.Ms - l.Ms <= intervalMs && Math.Abs(p.X - l.X) <= slopX && Math.Abs(p.Y - l.Y) <= slopY;
            counts.Add(same ? counts[^1] + 1 : 1);
            last = p;
        }
        return counts;
    }

    // Gaps land on the interval and one either side often, so the boundary is always exercised.
    static List<(MouseButton B, float X, float Y, long Ms)> Presses(Gen g, int intervalMs)
    {
        long ms = g.Int(0, 100_000);
        float x = g.Int(-50, 50), y = g.Int(-50, 50);
        return g.List(1, 30, g =>
        {
            ms += g.Chance(0.4) ? intervalMs + g.Int(-1, 1) : g.Int(0, 2 * intervalMs); x += g.Int(-6, 6); y += g.Int(-6, 6);
            return (g.Pick(MouseButton.Left, MouseButton.Right, MouseButton.Middle), x, y, ms);
        });
    }
}
