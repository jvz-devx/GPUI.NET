using Gpx;
using Gpx.Components;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace WorkbenchExample;

/// <summary>
/// GPX_SELFTEST=1: drives the Workbench through real AppKit events (MacWindowSimulation.Simulate*: NSEvents via [NSWindow sendEvent:],
/// text via NSTextInputClient) and checks app state, focus and presented pixels. Clipboard steps only run with GPX_PASTEBOARD_NAME
/// (a private pasteboard); steps the renderer cannot support are recorded as BLOCKED, never as passed.
/// </summary>
static class WorkbenchSelfTest
{
    static readonly float[] ColumnWidths = [80, 220, 90, 70, 100, 120, 90];
    const float HeaderHeight = 36, RowHeight = 28;

    public static void Run(SelfTestRunner t, App cx, Entity<WorkbenchState> state, WindowHandle<WorkbenchView> handle, IPlatformWindow native)
    {
        t.Start(cx, async cx =>
        {
            // Pixel probes on the window chrome, with the colours the Kit theme says they must have: the header's top-left corner and
            // the status bar's bottom-right corner are plain c.Background (WorkbenchView: header and status bar .Bg(c.Background)).
            // The expected theme is passed explicitly, so a capture labelled "dark" fails when the app did not switch.
            SelfTestRunner.PixelProbe[] ChromeProbes(Gpx.ComponentKit.KitTheme theme)
            {
                float sc = native.ScaleFactor;
                var vp = handle.Window.ViewportSize;
                uint bg = Rgb(theme.Colors.Background);
                return [
                    new("header-top-left", (int)(3 * sc), (int)(3 * sc), bg, 6),
                    new("statusbar-bottom-right", (int)((vp.Width - 3) * sc), (int)((vp.Height - 3) * sc), bg, 6),
                ];
            }
            static uint Rgb(Rgba c) => (uint)((int)MathF.Round(c.R * 255) << 16 | (int)MathF.Round(c.G * 255) << 8 | (int)MathF.Round(c.B * 255));
            var w = handle.Window;
            WorkbenchView V() => handle.Read(cx);
            WorkbenchState S() => state.Read(cx);
            DataGridStateView G() => new(V().Grid, S().Rows);
            async Task Settle(int n = 2) => await SelfTestRunner.Frames(w, n);
            Bounds B(string probe) => Probe.BoundsOf(probe) ?? throw new InvalidOperationException($"probe '{probe}' was not painted");
            Point Cell(int visibleRow, int col)
            {
                var g = B("grid");
                float x = g.Left + 1;
                for (int i = 0; i < col; i++) x += ColumnWidths[i];
                return new Point(x + ColumnWidths[col] / 2, g.Top + 1 + HeaderHeight + visibleRow * RowHeight + RowHeight / 2);
            }
            string Focus() => w.FocusedHandle?.Id.ToString() ?? "none";

            await Settle(3);
            t.Renderer(native);
            t.Fact("rows", S().Rows.Count);

            // 1. Grid basics: 100k rows, click focuses the grid and places the cursor.
            t.Check("grid:100k-rows", S().Rows.Count == Orders.Count && Probe.BoundsOf("grid") is not null, $"rows={S().Rows.Count:N0}");
            native.SimulateClick(Cell(0, 1));
            await Settle();
            var gridFocus = V().Grid.FocusHandle;              // DataGridState.FocusHandle (K2, 01:34)
            t.Check("grid:click-selects-cell", G().Cursor == (0, 1) && gridFocus is not null && Equals(w.FocusedHandle, gridFocus), $"cursor={G().Cursor}, focus={Focus()}, grid has focus={Equals(w.FocusedHandle, gridFocus)}");

            // 2. Scroll with the wheel, then keyboard jumps to the end and back.
            var gb = B("grid");
            native.SimulateScroll(new Point(gb.Left + gb.Width / 2, gb.Top + gb.Height / 2), new Point(0, -2400));
            await Settle(3);
            var vr = V().Grid.ScrollHandle.VisibleRange;
            t.Check("grid:wheel-scroll", vr.Start > 30, $"visible {vr.Start}..{vr.End} after 2400 px wheel");
            native.SimulateKeystrokes("secondary-down");
            await Settle(3);
            vr = V().Grid.ScrollHandle.VisibleRange;
            t.Check("grid:cmd-down-last-row", G().Cursor?.Row == Orders.Count - 1 && vr.End == Orders.Count, $"cursor={G().Cursor}, visible {vr.Start}..{vr.End}");
            native.SimulateKeystrokes("secondary-up");
            await Settle(3);
            vr = V().Grid.ScrollHandle.VisibleRange;
            t.Check("grid:cmd-up-first-row", G().Cursor?.Row == 0 && vr.Start == 0, $"cursor={G().Cursor}, visible {vr.Start}..{vr.End}");

            // 3. Range selection: click row 1, shift-down x4.
            native.SimulateClick(Cell(1, 1));
            native.SimulateKeystrokes("shift-down shift-down shift-down shift-down");
            await Settle();
            t.Check("grid:range-select", G().SelectedCount == 5 && G().Cursor == (5, 1), $"selected={G().SelectedCount}, cursor={G().Cursor}");

            // 4. Copy as TSV, only through the private pasteboard.
            if (Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") is { Length: > 0 } pb)
            {
                native.SimulateKeystrokes("secondary-c");
                await Settle();
                var text = t.Platform.ReadClipboardText() ?? "";
                var parsed = Tsv.Parse(text);
                var want = Enumerable.Range(1, 5).Select(i => S().Data.Customer[i]).ToArray();
                bool ok = parsed.Count == 5 && parsed.Select(r => r.Length > 0 ? r[0] : "").SequenceEqual(want);
                t.Check("grid:copy-tsv", ok, $"pasteboard {pb}: {parsed.Count} rows, first “{(parsed.Count > 0 ? string.Join("\t", parsed[0]) : "")}”");
            }
            else t.Blocked("grid:copy-tsv", "GPX_PASTEBOARD_NAME not set: copy is only tested on a private pasteboard");

            // 5. Inline edit: Enter edits, Enter commits, Escape cancels; focus returns to the grid each time.
            native.SimulateClick(Cell(0, 1));
            await Settle();
            native.SimulateKeystrokes("enter");
            await Settle();
            bool editing = V().Grid.EditingCell is not null && !Equals(w.FocusedHandle, gridFocus);
            native.SimulateKeystrokes("secondary-a");
            native.SimulateImeInsert("Acme Workbench Ltd");
            native.SimulateKeystrokes("enter");
            await Settle();
            t.Check("grid:edit-commit", editing && S().Data.Customer[0] == "Acme Workbench Ltd" && V().Grid.EditingCell is null && Equals(w.FocusedHandle, gridFocus) && S().Edits == 1,
                $"editor opened={editing}, customer[0]=“{S().Data.Customer[0]}”, edits={S().Edits}, focus back on grid={Equals(w.FocusedHandle, gridFocus)}");
            native.SimulateKeystrokes("enter");
            await Settle();
            native.SimulateKeystrokes("secondary-a");
            native.SimulateImeInsert("should not stick");
            native.SimulateKeystrokes("escape");
            await Settle();
            t.Check("grid:edit-cancel", S().Data.Customer[0] == "Acme Workbench Ltd" && V().Grid.EditingCell is null && Equals(w.FocusedHandle, gridFocus),
                $"customer[0]=“{S().Data.Customer[0]}”, focus back on grid={Equals(w.FocusedHandle, gridFocus)}");
            native.SimulateKeystrokes("right right enter");
            await Settle();
            native.SimulateKeystrokes("secondary-a");
            native.SimulateImeInsert("42");
            native.SimulateKeystrokes("enter");
            await Settle();
            t.Check("grid:edit-number-column", S().Data.Qty[0] == 42 && G().Cursor == (0, 3), $"qty[0]={S().Data.Qty[0]}, cursor={G().Cursor}");

            // 6. Filter field (app state) narrows the rows; the grid keeps the selected record across the refresh.
            native.SimulateKeystrokes("secondary-f");
            await Settle();
            bool filterFocused = V().FilterInput.Read(cx).FocusHandle.IsFocused(w);
            native.SimulateImeInsert("Acme Workbench");
            await Settle();
            t.Check("field:filter-narrows-rows", filterFocused && S().Rows.Count == 1 && G().Cursor?.Row == 0,
                $"filter focused={filterFocused}, rows={S().Rows.Count:N0}, cursor={G().Cursor}");
            native.SimulateKeystrokes("secondary-a backspace");
            await Settle();
            t.Check("field:filter-cleared-selection-kept", S().Rows.Count == Orders.Count && G().Cursor?.Row == 0, $"rows={S().Rows.Count:N0}, cursor={G().Cursor}");

            // 7. Dataset name field drives the header through the shared state.
            native.SimulateKeystrokes("shift-tab");
            await Settle();
            bool nameFocused = V().NameInput.Read(cx).FocusHandle.IsFocused(w);
            native.SimulateKeystrokes("secondary-a");
            native.SimulateImeInsert("Q4 orders");
            await Settle();
            t.Check("field:name-updates-header", nameFocused && S().DatasetName == "Q4 orders" && V().RenderedTitle == "Q4 orders",
                $"name focused={nameFocused}, state=“{S().DatasetName}”, header=“{V().RenderedTitle}”");

            // 8. Dialog: Escape closes it and focus returns to the button that opened it; Delete removes the selected rows.
            native.SimulateClick(Cell(2, 1));
            native.SimulateKeystrokes("shift-down shift-down");
            await Settle();
            var del = B("delete-button");
            var delCenter = new Point(del.Left + del.Width / 2, del.Top + del.Height / 2);
            native.SimulateMouseDown(delCenter);
            await Settle();
            var opener = w.FocusedHandle;
            native.SimulateMouseUp(delCenter);
            await Settle(3);
            bool open = S().DeleteDialogOpen, focusMoved = !Equals(w.FocusedHandle, opener);
            native.SimulateKeystrokes("escape");
            await Settle(3);
            t.Check("dialog:escape-restores-focus", open && focusMoved && !S().DeleteDialogOpen && opener is not null && Equals(w.FocusedHandle, opener),
                $"opened={open}, focus moved into dialog={focusMoved}, closed={!S().DeleteDialogOpen}, focus back on opener={Equals(w.FocusedHandle, opener)}");
            native.SimulateClick(delCenter);
            await Settle(3);
            if (Probe.BoundsOf("delete-confirm") is { } dc) native.SimulateClick(new Point(dc.Left + dc.Width / 2, dc.Top + dc.Height / 2));
            await Settle(3);
            var stillSelected = V().Grid.Selection.SelectedRows(S().Rows).Where(k => k is >= 2 and <= 4).Count();
            t.Check("dialog:delete-confirms", S().DeletedCount == 3 && S().Rows.Count == Orders.Count - 3 && !S().DeleteDialogOpen && stillSelected == 0,
                $"deleted={S().DeletedCount}, rows={S().Rows.Count:N0}, dialog open={S().DeleteDialogOpen}, deleted rows still selected={stillSelected}, cursor after reconcile={G().Cursor}");

            // 9. Split view: drag the splitter, then resize and hide/show from the keyboard.
            float w0 = S().SidebarWidth;
            var sp = B("splitter");
            var p0 = new Point(sp.Left + sp.Width / 2, sp.Top + sp.Height / 2);
            native.SimulateMouseMove(p0);
            native.SimulateMouseDown(p0);
            native.SimulateMouseMove(new Point(p0.X + 40, p0.Y), MouseButton.Left);
            native.SimulateMouseMove(new Point(p0.X + 80, p0.Y), MouseButton.Left);
            native.SimulateMouseUp(new Point(p0.X + 80, p0.Y));
            await Settle();
            float w1 = S().SidebarWidth;
            t.Check("split:drag-resizes-sidebar", Math.Abs(w1 - (w0 + 80)) <= 1 && Math.Abs(B("splitter").Left - (sp.Left + 80)) <= 1,
                $"sidebar {w0} → {w1} px, splitter x {sp.Left} → {B("splitter").Left}");
            native.SimulateKeystrokes("secondary-]");
            await Settle();
            t.Check("split:cmd-]-widens", Math.Abs(S().SidebarWidth - (w1 + 20)) <= 1, $"sidebar {w1} → {S().SidebarWidth} px");
            native.SimulateKeystrokes("secondary-b");
            await Settle();
            bool hidden = !S().SidebarVisible;
            native.SimulateKeystrokes("secondary-b");
            await Settle();
            t.Check("split:cmd-b-toggles-sidebar", hidden && S().SidebarVisible, $"hidden={hidden}, shown again={S().SidebarVisible}, focus={Focus()}");
            t.Capture("workbench-orders", native, ChromeProbes(Gpx.ComponentKit.KitTheme.Light));

            // 10. Command palette: cmd-k, type, enter runs the command; the palette closes.
            native.SimulateKeystrokes("secondary-k");
            await Settle(3);
            bool paletteOpen = S().PaletteOpen;
            native.SimulateImeInsert("live surface");
            await Settle();
            native.SimulateKeystrokes("enter");
            await Settle(3);
            t.Check("palette:runs-command", paletteOpen && !S().PaletteOpen && S().Tab == "surface", $"opened={paletteOpen}, tab={S().Tab}, still open={S().PaletteOpen}");

            // 11. Surface (DX13): frames arrive, pixels change between frames, pointer input reaches the app.
            var surf = V().Surface.Read(cx).Producer;
            for (int i = 0; i < 40 && surf.Source.Status == SurfaceStatus.Pending && surf.Source.PresentedGeneration == 0; i++) { await SelfTestRunner.Delay(50); await Settle(1); }
            t.Fact("surfaceStatus", surf.Source.Status.ToString());
            t.Fact("surfaceLastError", surf.Source.LastError);
            t.Fact("surfaceSize", $"{surf.Source.Size.Width}x{surf.Source.Size.Height}");
            var sb = B("surface");
            if (surf.Source.Status == SurfaceStatus.Unsupported)
            {
                t.Blocked("surface:pixels-change", "renderer has no surface host: " + surf.Source.LastError);
                t.Blocked("surface:pause-stops-frames", "renderer has no surface host");
            }
            else
            {
                await Settle(2);
                var a = ((IPlatformWindow)native).CaptureFrame();
                await SelfTestRunner.Delay(250);
                await Settle(3);
                var b = ((IPlatformWindow)native).CaptureFrame();
                var (changed, sampled) = Diff(a, b, sb, native.ScaleFactor);
                t.Check("surface:pixels-change", sampled > 0 && changed > sampled / 4,
                    $"{changed}/{sampled} sampled pixels inside the surface changed in 250 ms; presented generation {surf.Source.PresentedGeneration}, produced {surf.Produced}");
                t.Capture("workbench-surface", native);
            }

            var sc = new Point(sb.Left + sb.Width / 2, sb.Top + sb.Height / 2);
            int ev0 = S().SurfacePointerEvents;
            native.SimulateMouseMove(sc);
            native.SimulateMouseDown(sc);
            native.SimulateMouseMove(new Point(sc.X + 30, sc.Y + 10), MouseButton.Left);
            native.SimulateMouseUp(new Point(sc.X + 30, sc.Y + 10));
            await Settle();
            float scale = native.ScaleFactor;
            var lp = S().LastSurfacePoint;
            bool posOk = Math.Abs(lp.X - 30 * scale - sb.Width / 2 * scale) <= 2 * scale && Math.Abs(lp.Y - 10 * scale - sb.Height / 2 * scale) <= 2 * scale;
            t.Check("surface:input-reaches-app", S().SurfacePointerEvents - ev0 >= 3 && S().LastSurfaceEvent == SurfacePointerKind.Up && posOk
                    && V().Surface.Read(cx).SurfaceFocus.IsFocused(w),
                $"events +{S().SurfacePointerEvents - ev0}, last {S().LastSurfaceEvent} at {lp.X:0},{lp.Y:0} device px (want ≈{(sb.Width / 2 + 30) * scale:0},{(sb.Height / 2 + 10) * scale:0}), surface focused={V().Surface.Read(cx).SurfaceFocus.IsFocused(w)}");

            if (surf.Source.Status != SurfaceStatus.Unsupported)
            {
                var sw = B("animate-switch");
                native.SimulateClick(new Point(sw.Left + 12, sw.Top + sw.Height / 2));
                await Settle(2);
                await SelfTestRunner.Delay(120);
                ulong g1 = surf.Source.PresentedGeneration;
                await SelfTestRunner.Delay(300);
                await Settle(2);
                ulong g2 = surf.Source.PresentedGeneration;
                native.SimulateClick(new Point(sw.Left + 12, sw.Top + sw.Height / 2));
                await SelfTestRunner.Delay(300);
                await Settle(2);
                ulong g3 = surf.Source.PresentedGeneration;
                t.Check("surface:pause-stops-frames", S().Animate && g2 - g1 <= 1 && g3 > g2 + 3,
                    $"paused: generation {g1} → {g2} in 300 ms; resumed: {g2} → {g3}; animate now={S().Animate}");
            }

            // 11b. GPU producer (DX13 phase 2): "Render on the GPU" renders the surface with a WGSL shader straight into the
            // renderer's texture (wgpu). On Metal the switch falls back to CPU frames and says why.
            {
                SurfacePanel P() => V().Surface.Read(cx);
                string rname = ((IPlatformWindow)native).RendererInfo?.Renderer ?? "?";
                bool expectGpu = rname is "wgpu" or "metal";   // both renderers have GPU targets and the sample has a shader for each
                var gsw = B("gpu-switch");
                var gswAt = new Point(gsw.Left + 12, gsw.Top + gsw.Height / 2);
                native.SimulateClick(gswAt);
                await Settle(2);
                long cpu0 = surf.Produced; long gf0 = P().Gpu?.Frames ?? 0;
                await SelfTestRunner.Delay(300);
                await Settle(2);
                long cpu1 = surf.Produced; long gf1 = P().Gpu?.Frames ?? 0; ulong nat1 = surf.Source.NativePresentedGeneration;
                var gpu = P().Gpu;
                t.Fact("gpuSurfaceMode", gpu is not null ? "gpu" : "cpu");
                t.Fact("gpuSurfaceReason", P().GpuReason);
                if (expectGpu)
                    t.Check("surface:gpu-mode", S().GpuSurface && gpu is not null && gf1 - gf0 >= 5 && nat1 > 0 && cpu1 - cpu0 <= 1,
                        $"{rname}: {gpu?.Name} GPU frames +{gf1 - gf0} in 300 ms (presented generation {nat1}), CPU frames +{cpu1 - cpu0}, target {gpu?.Size.Width}x{gpu?.Size.Height}");
                else
                    t.Check("surface:gpu-mode", S().GpuSurface && gpu is null && P().GpuReason is { Length: > 0 } && cpu1 - cpu0 >= 5,
                        $"{rname}: CPU frames continue (+{cpu1 - cpu0} in 300 ms); reason shown: {P().GpuReason}");
                if (gpu is not null)
                {
                    var ga = ((IPlatformWindow)native).CaptureFrame();
                    await SelfTestRunner.Delay(250);
                    await Settle(3);
                    var gfb = ((IPlatformWindow)native).CaptureFrame();
                    var (gchanged, gsampled) = Diff(ga, gfb, sb, native.ScaleFactor);
                    t.Check("surface:gpu-pixels-change", gsampled > 0 && gchanged > gsampled / 4,
                        $"{gchanged}/{gsampled} sampled pixels changed in 250 ms; GPU frames rendered {gpu.Frames}, presented generation {surf.Source.NativePresentedGeneration}");
                    // Pointer input drives the shader: a click puts the crosshair (rgb 255,219,0) under the pointer.
                    var at = new Point(sb.Left + sb.Width / 2 - 60, sb.Top + sb.Height / 2 - 30);
                    native.SimulateClick(at);
                    await Settle(2);
                    await SelfTestRunner.Delay(80);
                    await Settle(2);
                    var gc = ((IPlatformWindow)native).CaptureFrame();
                    float sc2 = native.ScaleFactor;
                    var px = gc?.GetPixel((int)(at.X * sc2), (int)(at.Y * sc2)) ?? default;
                    var off = gc?.GetPixel((int)((at.X + 20) * sc2), (int)((at.Y + 20) * sc2)) ?? default;
                    bool yellow(Rgba p) => p.R > 0.85f && p.G > 0.7f && p.B < 0.25f;
                    t.Check("surface:gpu-crosshair-at-pointer", yellow(px) && !yellow(off),
                        $"pixel under the pointer {px.R * 255:0},{px.G * 255:0},{px.B * 255:0} (want ≈255,219,0); 20 px away {off.R * 255:0},{off.G * 255:0},{off.B * 255:0}");
                    t.Capture("workbench-surface-gpu", native);
                    // Resize while GPU mode is on: the panel takes a new target from SurfaceSource.Resized and keeps rendering.
                    var size0 = gpu.Size;
                    native.SimulateKeystrokes("secondary-b");           // hide the sidebar: the surface gets wider
                    await Settle(3);
                    await SelfTestRunner.Delay(150);
                    long rf0 = P().Gpu?.Frames ?? 0;
                    await SelfTestRunner.Delay(200);
                    await Settle(2);
                    var g2 = P().Gpu;
                    var srcSize = surf.Source.Size;
                    t.Check("surface:gpu-follows-resize", g2 is not null && g2.Size == srcSize && g2.Size.Width > size0.Width && g2.Frames - rf0 >= 5,
                        $"target {size0.Width}x{size0.Height} → {g2?.Size.Width}x{g2?.Size.Height} (surface {srcSize.Width}x{srcSize.Height}); frames +{(g2?.Frames ?? 0) - rf0} in 200 ms after the resize");
                    native.SimulateKeystrokes("secondary-b");
                    await Settle(3);
                }
                native.SimulateClick(gswAt);
                await Settle(2);
                ulong cg0 = surf.Source.PresentedGeneration;
                await SelfTestRunner.Delay(300);
                await Settle(2);
                ulong cg1 = surf.Source.PresentedGeneration;
                t.Check("surface:gpu-off-back-to-cpu", !S().GpuSurface && P().Gpu is null && P().GpuReason is null && cg1 > cg0 + 3,
                    $"CPU generation {cg0} → {cg1} in 300 ms; gpu={P().Gpu is not null}, reason={P().GpuReason ?? "none"}");
            }

            // 12. Theme from the palette, back to the grid with cmd-1.
            string path = string.Join(" > ", w.FocusPath.Select(p => p.KeyContext ?? p.Id?.ToString() ?? "?"));
            native.SimulateKeystrokes("secondary-k");
            await Settle(3);
            t.Check("palette:opens-from-surface-controls", S().PaletteOpen, $"open={S().PaletteOpen}, focus={Focus()}, focus path before cmd-k: {path}");
            native.SimulateImeInsert("dark theme");
            await Settle(2);
            t.Capture("workbench-palette-query", native);
            if (Environment.GetEnvironmentVariable("WORKBENCH_PALETTE_PROBE") == "1")
            {
                // Diagnosis only (not part of the default run): force the root view to re-render, then capture again.
                handle.Update(cx, (_, _, c) => c.Notify());
                await Settle(2);
                t.Capture("workbench-palette-query-after-notify", native);
            }
            native.SimulateKeystrokes("enter");
            await Settle(3);
            t.Check("palette:dark-theme", S().Dark, $"dark={S().Dark}");
            t.Capture("workbench-surface-dark", native, ChromeProbes(Gpx.ComponentKit.KitTheme.Dark));
            native.SimulateKeystrokes("secondary-1");
            await Settle(3);
            t.Check("key:cmd-1-orders-tab", S().Tab == "orders" && Probe.BoundsOf("grid") is not null, $"tab={S().Tab}");
            t.Capture("workbench-orders-dark", native, ChromeProbes(Gpx.ComponentKit.KitTheme.Dark));

            // 13. Accessibility (PARITY 3.4): walk the window's NSAccessibility tree in-process, as an assistive client would.
            native.AccessibilityDump();                       // first query activates collection
            await Settle(2);
            native.SimulateClick(Cell(2, 1));                 // put the grid cursor on a known cell
            await Settle(2);
            var dump = native.AccessibilityDump();
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump.txt"), dump);
            var lines = dump.Split('\n');
            string[] axWant = ["AXTextField label=Dataset name", "AXTextField label=Filter customers", "AXTable label=Orders", "AXTabGroup label=Views", "label=Live surface", "AXCell label=Customer", "AXButton label=Commands"];
            var missing = axWant.Where(s => !dump.Contains(s, StringComparison.Ordinal)).ToArray();
            int rowsInTree = lines.Count(l => l.TrimStart().StartsWith("AXRow", StringComparison.Ordinal));
            t.Check("a11y:workbench-roles", missing.Length == 0, $"{lines.Length} lines in a11y-dump.txt; missing: {(missing.Length == 0 ? "none" : string.Join(", ", missing))}");
            t.Check("a11y:grid-visible-rows-only", rowsInTree > 1 && rowsInTree < 60, $"{rowsInTree} AXRow elements for {S().Rows.Count:N0} rows");
            t.Fact("a11y.focusedElement", lines[0].Trim());
            int pressed = native.AccessibilityPerform("Live surface", AccessibilityAction.Click);
            await Settle(3);
            string tabAfter = S().Tab;
            int back = native.AccessibilityPerform("Orders", AccessibilityAction.Click);
            await Settle(3);
            // 14. Layout: the grid fills the tab panel (Kit.Tabs.Fill + DataGrid.Fill) and follows a window resize.
            float GridGap() { var gb = Probe.BoundsOf("grid") ?? default; return w.ViewportSize.Height - 30 - (gb.Top + gb.Height); }   // 30 = status bar
            float gap1 = GridGap();
            native.Resize(new Size(1100, 700));
            await Settle(3);
            float gap2 = GridGap();
            t.Check("layout:grid-fills-tab", gap1 >= 0 && gap1 <= 24 && MathF.Abs(gap2 - gap1) <= 1,
                $"space between grid bottom and status bar: {gap1:0.0} px at 1280×820, {gap2:0.0} px at 1100×700 (grid height {(Probe.BoundsOf("grid") ?? default).Height:0.0})");
            t.Check("a11y:press-tab", pressed == 1 && tabAfter == "surface" && S().Tab == "orders", $"perform(Live surface)={pressed} → tab {tabAfter}; perform(Orders)={back} → tab {S().Tab}");
        }, TimeSpan.FromSeconds(60));
    }

    static (int Changed, int Sampled) Diff(RgbaImage? a, RgbaImage? b, Bounds logical, float scale)
    {
        if (a is null || b is null || a.Width != b.Width || a.Height != b.Height) return (0, 0);
        int x0 = (int)((logical.Left + 4) * scale), y0 = (int)((logical.Top + 4) * scale);
        int x1 = (int)((logical.Left + logical.Width - 4) * scale), y1 = (int)((logical.Top + logical.Height - 4) * scale);
        int changed = 0, sampled = 0;
        for (int i = 0; i < 24; i++)
            for (int j = 0; j < 24; j++)
            {
                int x = x0 + (x1 - x0) * i / 23, y = y0 + (y1 - y0) * j / 23;
                if (x < 0 || y < 0 || x >= a.Width || y >= a.Height) continue;
                sampled++;
                var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 0.06f) changed++;
            }
        return (changed, sampled);
    }

    /// <summary>Small read-only view of the grid selection for the checks.</summary>
    readonly record struct DataGridStateView(Gpx.ComponentKit.DataGridState<int> Grid, IGridRows<int> Rows)
    {
        public (int Row, int Col)? Cursor => Grid.Selection.Cursor is { } c ? (c.Row, c.Column) : null;
        public int SelectedCount => Grid.Selection.SelectedCount(Rows);
    }
}
