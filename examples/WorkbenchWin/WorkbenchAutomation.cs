// Unattended Windows self-test (--self-test / GPX_SELFTEST=1, or --diag-smoke / GPX_DIAG_SMOKE=1). Each step records checks in
// workbench-diag.json and a failing step does not stop the next: renderer (Dx12, Vulkan on a render-only GPU, or labelled fallback, frames, capture); window
// (Resize, maximize, restore); synthetic keys/text via SendMessage into the HWND (not real keyboard/IME input); the Live surface tab
// (on small work areas, e.g. a 640x480 VM, the sidebar leaves it no width, so the step hides the sidebar and maximizes if needed,
// then undoes both); and an in-process UIA client summary. Soft deadline HardTimeout - 15 s (exit 1); the watchdog is the hard one.
using System.Runtime.Versioning;
using Gpx;
using Gpx.Components;
using Gpx.Examples;
using Gpx.Platform.Windows.Testing;

namespace WorkbenchExample;

[SupportedOSPlatform("windows")]
static class WorkbenchAutomation
{
    const string Syn = "synthetic";

    public static void Start(WorkbenchDiagnostics d, App cx, WindowHandle<WorkbenchView> handle, Entity<WorkbenchState> state)
    {
        bool done = false;
        var soft = d.HardTimeout - TimeSpan.FromSeconds(15);
        // Real-time soft deadline posted back to the UI thread (this runs inside Application.Run, on that thread).
        var ui = SynchronizationContext.Current!;
        _ = Task.Delay(soft).ContinueWith(_ => ui.Post(_ =>
        {
            if (done) return;
            d.Add("run", "soft-deadline", false, $"automation did not finish within {soft.TotalSeconds:F0} s; partial results written");
            d.Finish("soft deadline"); cx.Quit();
        }, null), TaskScheduler.Default);
        cx.Spawn(async app =>
        {
            try { await Run(d, app, handle, state); }
            catch (Exception e) { d.Exception("automation", e); d.Add("run", "automation-completed", false, e.GetType().Name + ": " + e.Message); }
            finally { done = true; d.Finish("automation done"); app.Quit(); }
        });
    }

    static async Task Step(WorkbenchDiagnostics d, string name, Func<Task> body)
    {
        d.Phase("step: " + name);
        try { await body(); }
        catch (Exception e) { d.Exception("step " + name, e); d.Add(name, "step-threw", false, e.GetType().Name + ": " + e.Message); }
    }

    static async Task Run(WorkbenchDiagnostics d, App cx, WindowHandle<WorkbenchView> handle, Entity<WorkbenchState> state)
    {
        var w = handle.Window;   // public Gpx.Window; Win32 specifics come from WindowsWindowSimulation
        WorkbenchView V() => handle.Read(cx);
        WorkbenchState S() => state.Read(cx);
        Task Settle(int n = 2) => Probe.Frames(w, n);
        string Sz() { var c = NativeFacts.ClientLogicalSize(w); var p = NativeFacts.DevicePixelSize(w); return $"{c.Width}x{c.Height} logical = {p.Width}x{p.Height} device px, scale {w.ScaleFactor}, dpi {NativeFacts.Dpi(w)}, maximized {w.IsMaximized}"; }
        void Key(int vk, char? ch, Modifiers mods) => w.SimulateVirtualKey(vk, ch, mods);
        void Ctrl(int vk, char? ch) => Key(vk, ch, new Modifiers(Control: true));
        void Plain(int vk, char? ch) => Key(vk, ch, Modifiers.None);
        bool Focused(Entity<TextInput> input) => input.Read(cx).FocusHandle.IsFocused(w);

        await Settle(3);
        d.Log("automation start: " + Sz());

        await Step(d, "renderer", async () =>
        {
            for (int i = 0; i < 20 && NativeFacts.DrawCount(w) == 0; i++) await Settle(1);
            var ri = w.RendererInfo;
            // Auto picks the built-in Direct3D 11 renderer on hardware and wgpu (DX12/Vulkan) when that cannot start;
            // GPX_RENDERER=d3d11 or wgpu pins one of them.
            string choice = Renderers.EnvironmentOverride?.Trim().ToLowerInvariant() ?? "auto";
            bool onD3D11 = ri is { Renderer: "d3d11", Backend: "Dx11", IsSoftware: false };
            bool onWgpu = ri.Backend is "Dx12" or "Vulkan";
            d.Add("renderer", choice switch { "d3d11" => "backend-d3d11", "wgpu" => "backend-dx12-or-vulkan", _ => "backend-d3d11-or-dx12-or-vulkan" },
                choice switch { "d3d11" => onD3D11, "wgpu" => onWgpu, _ => onD3D11 || onWgpu },
                WorkbenchDiagnostics.Describe(ri));
            d.Add("renderer", "no-fallback", WindowsWindowSimulation.GetRendererFallbackReason(w) is null, WindowsWindowSimulation.GetRendererFallbackReason(w) ?? ri.Renderer + " renderer in use");
            d.Add("renderer", "hardware-adapter", !WorkbenchDiagnostics.SoftwareOrWarp(ri), WorkbenchDiagnostics.Describe(ri) + " (informational: a WARP/CPU adapter is labelled, not failed)", informational: true);
            long draws = NativeFacts.DrawCount(w);
            d.Add("renderer", "frames-drawn", draws > 0, $"DrawCount={draws}");
            d.Fact("renderer_backend", ri.Backend); d.Fact("renderer_adapter", ri.Adapter); d.Fact("renderer_device_type", ri.DeviceType);
            d.Fact("renderer_is_software", ri.IsSoftware); d.Fact("renderer_software_or_warp", WorkbenchDiagnostics.SoftwareOrWarp(ri));
            d.Fact("renderer_fallback_reason", WindowsWindowSimulation.GetRendererFallbackReason(w));
            Capture(d, w, "workbench-initial");
        });

        await Step(d, "window", async () =>
        {
            d.Fact("size_initial", Sz());
            d.Snapshot("window:initial");
            // Display-aware: 1000x700, shrunk to leave room for the frame and a visible maximize on small work areas (a Windows test VM: 640x432);
            // GPX_DIAG_RESIZE=WxH overrides it.
            var target = ResizeTarget(w);
            d.Fact("resize_target", $"{target.Width}x{target.Height}");
            if (Environment.GetEnvironmentVariable("GPX_DIAG_RESIZE") is { } rs && rs.Split('x') is [var rw, var rh] && float.TryParse(rw, System.Globalization.CultureInfo.InvariantCulture, out var fw) && float.TryParse(rh, System.Globalization.CultureInfo.InvariantCulture, out var fh)) target = new Size(fw, fh);
            w.Resize(target);
            await Settle(3);
            var cs = NativeFacts.ClientLogicalSize(w); var vp = w.ViewportSize;
            d.Fact("size_after_resize", Sz());
            d.Add("window", "resize-client-size", Math.Abs(cs.Width - target.Width) <= 1 && Math.Abs(cs.Height - target.Height) <= 1, $"asked {target.Width}x{target.Height} logical; got {Sz()}");
            d.Add("window", "resize-gpx-viewport", Math.Abs(vp.Width - target.Width) <= 1 && Math.Abs(vp.Height - target.Height) <= 1, $"Gpx Window.ViewportSize {vp.Width}x{vp.Height}, scale {w.ScaleFactor}");
            d.Snapshot("window:after-resize");

            w.Zoom(); // maximize
            await Task.Delay(300); await Settle(3);
            var mx = NativeFacts.ClientLogicalSize(w); vp = w.ViewportSize;
            d.Fact("size_maximized", Sz());
            d.Add("window", "maximize", w.IsMaximized && mx.Width > target.Width && mx.Height > target.Height && Math.Abs(vp.Width - mx.Width) <= 1,
                $"maximized={w.IsMaximized}; {Sz()}; Gpx viewport {vp.Width}x{vp.Height}");
            d.Snapshot("window:maximized");
            Capture(d, w, "workbench-maximized");

            w.Zoom(); // restore
            await Task.Delay(300); await Settle(3);
            cs = NativeFacts.ClientLogicalSize(w);
            d.Fact("size_restored", Sz());
            d.Add("window", "restore", !w.IsMaximized && Math.Abs(cs.Width - target.Width) <= 1 && Math.Abs(cs.Height - target.Height) <= 1, $"maximized={w.IsMaximized}; {Sz()} (expected {target.Width}x{target.Height} logical again)");
            d.Snapshot("window:restored");
        });

        await Step(d, "synthetic-shortcuts", async () =>
        {
            bool vis0 = S().SidebarVisible;
            Ctrl(0x42, '\u0002'); await Settle();                 // ctrl-b
            bool hidden = !S().SidebarVisible;
            Ctrl(0x42, '\u0002'); await Settle();
            d.Add(Syn, "shortcut ctrl-b toggles sidebar", vis0 && hidden && S().SidebarVisible, $"visible before={vis0}, hidden after 1st={hidden}, visible after 2nd={S().SidebarVisible} (SendMessage WM_KEYDOWN VK_B + ctrl)");
            float w0 = S().SidebarWidth;
            Ctrl(0xDD, '\u001D'); await Settle();                 // ctrl-] (VK_OEM_6 on en-US)
            d.Add(Syn, "shortcut ctrl-] widens sidebar", Math.Abs(S().SidebarWidth - Math.Min(w0 + 20, WorkbenchState.MaxSidebar)) <= 1, $"sidebar {w0} -> {S().SidebarWidth} px");
            Ctrl(0x4B, '\u000B'); await Settle(3);                // ctrl-k
            bool palette = S().PaletteOpen;
            Plain(0x1B, '\u001B'); await Settle(3);               // escape
            d.Add(Syn, "shortcut ctrl-k opens palette, escape closes it", palette && !S().PaletteOpen, $"opened={palette}, open after escape={S().PaletteOpen}");
        });

        await Step(d, "synthetic-textinput", async () =>
        {
            Ctrl(0x46, '\u0006'); await Settle();                 // ctrl-f
            bool filterFocused = Focused(V().FilterInput);
            d.Add(Syn, "shortcut ctrl-f focuses the filter TextInput", filterFocused, $"filter focused={filterFocused}");
            string who = S().Data.Customer[0];
            w.SimulateText(who); await Settle(2);
            d.Add(Syn, "WM_CHAR text lands in the focused TextInput and narrows rows", S().Filter == who && S().Rows.Count >= 1 && S().Rows.Count < Orders.Count,
                $"typed “{who}”; state.Filter=“{S().Filter}”; rows {S().Rows.Count:N0} of {Orders.Count:N0}");
            Ctrl(0x41, '\u0001'); Plain(0x08, '\b'); await Settle(2); // ctrl-a, backspace
            d.Add(Syn, "ctrl-a + backspace clears the field", S().Filter.Length == 0 && S().Rows.Count == Orders.Count - S().DeletedCount, $"state.Filter=“{S().Filter}”, rows {S().Rows.Count:N0}");
        });

        await Step(d, "synthetic-tab-focus", async () =>
        {
            if (!Focused(V().FilterInput)) { Ctrl(0x46, '\u0006'); await Settle(); }
            string name0 = S().DatasetName, filter0 = S().Filter;
            Key(0x09, '\t', new Modifiers(Shift: true)); await Settle();   // shift-tab: filter -> name
            bool nameFocused = Focused(V().NameInput);
            Plain(0x09, '\t'); await Settle();                             // tab: name -> filter
            bool filterAgain = Focused(V().FilterInput);
            d.Add(Syn, "Shift-Tab / Tab move focus between the two TextInputs", nameFocused && filterAgain, $"after shift-tab name focused={nameFocused}; after tab filter focused={filterAgain}");
            d.Add(Syn, "the Tab key's WM_CHAR is not inserted", S().DatasetName == name0 && S().Filter == filter0, $"name “{S().DatasetName}” (was “{name0}”), filter “{S().Filter}” (was “{filter0}”)");
            Key(0x09, '\t', new Modifiers(Shift: true)); await Settle();
            Ctrl(0x41, '\u0001'); w.SimulateText("Q4 orders"); await Settle(3);
            d.Add(Syn, "name TextInput drives the header through app state", Focused(V().NameInput) && S().DatasetName == "Q4 orders" && V().RenderedTitle == "Q4 orders",
                $"name focused={Focused(V().NameInput)}, state=“{S().DatasetName}”, header=“{V().RenderedTitle}”");
            Capture(d, w, "workbench-after-input");
        });

        await Step(d, "surface", async () =>
        {
            Ctrl(0x32, null); await Settle(3);                       // ctrl-2: Live surface tab
            bool onSurface = S().Tab == "surface";
            d.Add(Syn, "shortcut ctrl-2 switches to the Live surface tab", onSurface, $"tab={S().Tab}");
            var src = V().Surface.Read(cx).Producer.Source;
            // Lane B1: make room for the surface on small work areas (the shared Workbench layout is unchanged; this only arranges the window).
            var layout = new List<string>();
            bool hidSidebar = false, maximized = false;
            d.Fact("surface_size_on_tab", $"{src.Size.Width}x{src.Size.Height}");
            bool TooSmall() => src.Size.Width < 64 || src.Size.Height < 64;   // not laid out (0) or a sliver
            if (TooSmall())
            {
                if (S().SidebarVisible)
                {
                    w.DispatchAction(new ToggleSidebar(), cx); await Settle(3);   // same action as ctrl-b; moves focus out of the sidebar first
                    hidSidebar = !S().SidebarVisible;
                    layout.Add(hidSidebar ? "sidebar hidden" : "sidebar hide failed");
                }
                if (TooSmall())
                {
                    w.Zoom(); await Task.Delay(300); await Settle(3);
                    maximized = w.IsMaximized;
                    layout.Add(maximized ? "window maximized" : "maximize failed");
                }
            }
            d.Fact("surface_layout", layout.Count == 0 ? "as is" : string.Join(", ", layout) + $" ({Sz()})");
            for (int i = 0; i < 40 && src.Status == SurfaceStatus.Pending && src.PresentedGeneration == 0; i++) { await Task.Delay(50); await Settle(1); }
            await Task.Delay(500); await Settle(2);
            d.Fact("surface_size", $"{src.Size.Width}x{src.Size.Height}");
            d.Add("surface", "surface laid out at a non-zero size", src.Size.Width > 0 && src.Size.Height > 0,
                $"surface {src.Size.Width}x{src.Size.Height} device px; layout: {(layout.Count == 0 ? "as is" : string.Join(", ", layout))}; {Sz()}");
            d.Fact("surface_status", src.Status.ToString());
            d.Fact("surface_last_error", src.LastError);
            d.Fact("surface_presented_generation", (double)src.PresentedGeneration);
            d.Add("surface", "app surface presents frames", src.Status != SurfaceStatus.Unsupported && src.PresentedGeneration > 0,
                $"status={src.Status}, presented generation={src.PresentedGeneration}, last error={src.LastError ?? "-"}", informational: true);
            Capture(d, w, "workbench-surface");
            if (w.RendererInfo.Renderer is "d3d11" or "wgpu")
            {
                state.Update(cx, (s, c) => s.SetGpuSurface(true, c));
                await Settle(2);
                for (int i = 0; i < 40 && (V().Surface.Read(cx).Gpu is null || V().Surface.Read(cx).Gpu!.Frames < 3 || src.NativePresentedGeneration == 0); i++)
                {
                    await Task.Delay(30);
                    await Settle(1);
                }
                var panel = V().Surface.Read(cx);
                var gpu = panel.Gpu;
                d.Fact("surface_gpu_renderer", gpu?.Name ?? "none");
                d.Fact("surface_gpu_frames", gpu?.Frames ?? 0);
                d.Fact("surface_gpu_native_gen", (double)src.NativePresentedGeneration);
                d.Fact("surface_gpu_reason", panel.GpuReason);
                d.Add("surface", "GPU mode renders native frames", gpu is not null && gpu.Frames >= 3 && src.NativePresentedGeneration > 0,
                    $"renderer={gpu?.Name ?? "none"}, frames={gpu?.Frames ?? 0}, native_gen={src.NativePresentedGeneration}, reason={panel.GpuReason ?? "-"}");
                Capture(d, w, "workbench-surface-gpu");
                state.Update(cx, (s, c) => s.SetGpuSurface(false, c));
                await Settle(2);
            }
            if (maximized) { w.Zoom(); await Task.Delay(300); await Settle(3); }
            if (hidSidebar) { w.DispatchAction(new ToggleSidebar(), cx); await Settle(2); }
            if (hidSidebar || maximized) d.Fact("surface_layout_restored", $"sidebar visible={S().SidebarVisible}; {Sz()}");
            Ctrl(0x31, null); await Settle(2);                       // ctrl-1: back to Orders
            d.Add(Syn, "shortcut ctrl-1 returns to Orders", S().Tab == "orders", $"tab={S().Tab}");
        });

        await Step(d, "uia", async () =>
        {
            var first = await UiaSummary.Collect(NativeFacts.Hwnd(w), TimeSpan.FromSeconds(10));
            await Settle(3);                                         // the first WM_GETOBJECT turns tree collection on; let a frame build it
            var second = await UiaSummary.Collect(NativeFacts.Hwnd(w), TimeSpan.FromSeconds(15));
            d.Raw("uia_in_process", second.Json(first.Elements));
            d.Add("uia", "in-process UIA client walks the window", second.Error is null && second.Elements > 1,
                $"IN-PROCESS client (CUIAutomation on an MTA thread of this process, not Narrator): {second.Elements} elements; types {second.TypeSummary()}; error={second.Error ?? "-"}", informational: true);
        });

        d.Phase("automation done");
    }

    // 1000x700 logical, at most 80 % / 70 % of the work area, so the whole frame fits and maximizing still grows the client.
    static Size ResizeTarget(Window native)
    {
        var work = native.Display?.VisibleBounds.Size ?? new Size(1280, 800);
        return new Size(MathF.Floor(MathF.Min(1000, work.Width * 0.8f)), MathF.Floor(MathF.Min(700, work.Height * 0.7f)));
    }

    static void Capture(WorkbenchDiagnostics d, Window native, string name)
    {
        try
        {
            var img = native.CaptureFrame();
            if (img is null) { d.Add("renderer", "capture " + name, false, "CaptureFrame returned null", informational: true); return; }
            int colors = PngWriter.CountColors(img.Pixels);
            string? file = null;
            if (d.Directory is { } dir) { file = Path.Combine(dir, name + ".png"); PngWriter.Write(file, img); }
            d.Add("renderer", "capture " + name, colors > 1, $"{img.Width}x{img.Height} px read back, ~{colors} distinct sampled colours, png {file ?? "-"}", informational: true);
        }
        catch (Exception e) { d.Exception("capture " + name, e); }
    }
}
