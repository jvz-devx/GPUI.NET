#if GPX_DEVTOOLS
// DX10 Mac self-test (agent E): drives the inspector through the real AppKit event path (MacWindow.Simulate* -> NSEvent ->
// [NSWindow sendEvent:]), then reads back the presented frame and checks the selection outline pixels. Dev builds only.
// Output: <dir>/devtools-selftest.json + devtools-selected.png; one GPX_DEVTOOLS_SELFTEST {json} line on stderr; then quits.
using System.Text;
using Gpx;
using Gpx.DevTools;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace DevLoopApp;

static class DevToolsSelfTest
{
    static async Task Frames(Window w, int n)
    {
        for (int i = 0; i < n; i++)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            w.OnNextFrame((_, _) => tcs.TrySetResult());
            await Task.WhenAny(tcs.Task, Task.Delay(1000));
        }
    }

    public static async Task Run(App cx, Window window, MacWindow native, Inspector ins, string outDir)
    {
        var steps = new List<(string Name, bool Ok, string Detail)>();
        void Step(string n, bool ok, string d) { steps.Add((n, ok, d)); Console.Error.WriteLine($"[devtools-selftest] {(ok ? "PASS" : "FAIL")} {n}: {d}"); }
        string png = Path.Combine(outDir, "devtools-selected.png");
        try
        {
            Directory.CreateDirectory(outDir);
            await Frames(window, 3);
            Step("inactive-before-hotkey", !ins.Active && window.Inspector is null, $"active={ins.Active}");

            native.SimulateKeystrokes("cmd-alt-i");
            await Frames(window, 2);
            Step("hotkey via NSEvent activates pick mode", ins.Active && ins.PickMode, $"active={ins.Active} pick={ins.PickMode}");
            if (!ins.Active) { ins.Activate(pick: true); await Frames(window, 2); }

            var label = ins.LastFrame is null ? null : InspectorModel.FindById(ins.LastFrame.Nodes, "devloop-label");
            Step("label node in frame data", label is not null, label is null ? "missing" : label.Bounds.ToString());
            if (label is null) return;
            var inPadding = new Point(label.Bounds.Left + 4, label.Bounds.Top + 4);   // inside the label div, outside its text
            native.SimulateMouseMove(inPadding);
            await Frames(window, 2);
            Step("pointer move highlights the node", ins.Hovered?.Id?.Last.ToString() == "devloop-label", $"hovered={ins.Hovered?.ElementType}#{ins.Hovered?.Id}");
            native.SimulateClick(inPadding);
            await Frames(window, 3);
            Step("click selects and leaves pick mode", ins.Selected?.Id?.Last.ToString() == "devloop-label" && !ins.PickMode,
                $"selected={ins.Selected?.Id} pick={ins.PickMode}");

            var rows = ins.Rows(cx);
            Step("panel rows", rows.Any(r => r.Section == "layout" && r.Key == "bounds") && rows.Any(r => r.Section == "frame"),
                $"{rows.Count} rows; {rows.FirstOrDefault(r => r.Key == "bounds")?.Value}");
            await File.WriteAllTextAsync(Path.Combine(outDir, "devtools-rows.txt"), InspectorModel.Format(rows) + "\n");

            var img = native.CaptureFrame();
            if (img is null) { Step("capture", false, "CaptureFrame returned null"); return; }
            float s = img.Width / window.ViewportSize.Width;
            var b = ins.Selected!.Bounds;
            (int R, int G, int B) Px(float x, float y)
            {
                int ix = Math.Clamp((int)(x * s), 0, img.Width - 1), iy = Math.Clamp((int)(y * s), 0, img.Height - 1), o = (iy * img.Width + ix) * 4;
                return (img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2]);
            }
            static bool Magenta((int R, int G, int B) p) => p.R > 200 && p.G < 70 && p.B > 200;
            var left = Px(b.Left + 1, b.Center.Y); var top = Px(b.Center.X, b.Top + 1);
            var right = Px(b.Right - 1, b.Center.Y); var bottom = Px(b.Center.X, b.Bottom - 1); var inner = Px(b.Left + 8, b.Center.Y);
            Step("outline pixels at the node edges", Magenta(left) && Magenta(top) && Magenta(right) && Magenta(bottom),
                $"scale {s}; left {left} top {top} right {right} bottom {bottom} (expect ~#ff00ff)");
            Step("node interior not outlined", !Magenta(inner), $"inner {inner}");
            ImageFiles.WritePng(png, img);

            native.SimulateKeystrokes("escape");
            await Frames(window, 2);
            Step("escape turns the inspector off", !ins.Active && window.Inspector is null, $"active={ins.Active}");
        }
        catch (Exception e) { Step("exception", false, e.GetType().Name + ": " + e.Message); }
        finally
        {
            bool ok = steps.Count > 0 && steps.All(x => x.Ok);
            var sb = new StringBuilder();
            sb.Append("{\"ok\":").Append(ok ? "true" : "false").Append(",\"png\":\"").Append(Esc(png)).Append("\",\"steps\":[");
            for (int i = 0; i < steps.Count; i++)
                sb.Append(i > 0 ? "," : "").Append("{\"name\":\"").Append(Esc(steps[i].Name)).Append("\",\"ok\":").Append(steps[i].Ok ? "true" : "false")
                  .Append(",\"detail\":\"").Append(Esc(steps[i].Detail)).Append("\"}");
            sb.Append("]}");
            try { File.WriteAllText(Path.Combine(outDir, "devtools-selftest.json"), sb + "\n"); } catch { }
            Console.Error.WriteLine("GPX_DEVTOOLS_SELFTEST " + sb);
            cx.Quit();
        }
    }

    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ");
}
#endif
