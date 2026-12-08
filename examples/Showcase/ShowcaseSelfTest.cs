using Gpx;
using Gpx.Components;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace ShowcaseExample;

/// <summary>A tiny view for the lifecycle step (extra windows opened and closed).</summary>
sealed class InfoView(string text) : IRender<InfoView>
{
    public static int Released;
    public IIntoElement Render(Window window, Context<InfoView> cx) => Ui.Div().SizeFull().P4().Bg(Colors.Rgb(0xffffff)).Child(text);
}

/// <summary>
/// GPX_SELFTEST=1 / --self-test. Every step injects input through AppKit (MacWindow.Simulate*), lets frames render, then checks
/// the shared state and what the views rendered; captures read back the presented frame. Evidence: selftest.json + PNGs.
/// </summary>
static class ShowcaseSelfTest
{
    public static void Run(SelfTestRunner t, App cx, WindowHandle<ShowcaseView> handle, MacWindow native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            var root = handle.Read(cx);
            ShowcaseState S() => root.State.Read(cx);
            RowsPanel R() => root.Rows.Read(cx);
            TextInput Note() => root.Controls.Read(cx).Note.Read(cx);
            async Task F(int n = 1) => await SelfTestRunner.Frames(window, n);
            bool AllViewsAt(long rev) => root.Controls.Read(cx).RenderedRevision == rev && R().RenderedRevision == rev && root.Inspector.Read(cx).RenderedRevision == rev;
            int Dev(float v) => (int)(v * native.ScaleFactor);

            await F(3);
            t.Renderer(native);
            t.Check("start:list-focused", R().Focus.IsFocused(window), "the list has keyboard focus at start");

            // ---- buttons → shared state → three views
            for (int i = 0; i < 3; i++) native.SimulateClick(Probe.CenterOf("btn-inc"));
            await F();
            t.Check("click:+1 ×3", S().Clicks == 3, $"clicks={S().Clicks}");
            t.Check("shared-state:all-views-rendered", AllViewsAt(S().Revision),
                $"revision {S().Revision}; controls {root.Controls.Read(cx).RenderedRevision}, list {R().RenderedRevision}, inspector {root.Inspector.Read(cx).RenderedRevision}");
            native.SimulateClick(Probe.CenterOf("btn-dec"));
            await F();
            t.Check("click:−1", S().Clicks == 2, $"clicks={S().Clicks}");

            // ---- keybindings (context "Showcase", focus is inside it)
            native.SimulateKeystrokes("secondary-= secondary-=");
            await F();
            t.Check("key:cmd-= ×2", S().Clicks == 4, $"clicks={S().Clicks}");
            native.SimulateKeystrokes("secondary-0");
            await F();
            t.Check("key:cmd-0", S().Clicks == 0, $"clicks={S().Clicks}");

            var bgPoint = new Point(5, window.ViewportSize.Height / 2);
            t.Capture("showcase-light", native,
                new SelfTestRunner.PixelProbe("root-background", Dev(bgPoint.X), Dev(bgPoint.Y), 0xeff1f5, 3));
            native.SimulateKeystrokes("secondary-d");
            await F(2);
            t.Check("key:cmd-d dark", S().Dark, $"dark={S().Dark}");
            t.Capture("showcase-dark", native,
                new SelfTestRunner.PixelProbe("root-background", Dev(bgPoint.X), Dev(bgPoint.Y), 0x11111b, 3));

            // ---- switch + checkbox by mouse
            native.SimulateClick(Probe.CenterOf("switch-dark"));
            await F();
            t.Check("click:switch", !S().Dark, $"dark={S().Dark}");
            native.SimulateClick(Probe.CenterOf("check-zebra"));
            await F();
            t.Check("click:checkbox", !S().Zebra, $"zebra={S().Zebra}");
            native.SimulateClick(Probe.CenterOf("check-zebra"));
            await F();

            // ---- text input: focus by shortcut, type through key events, IME commit + marked text
            native.SimulateKeystrokes("secondary-l");
            await F();
            t.Check("key:cmd-l focuses note", Note().FocusHandle.IsFocused(window), "note focused");
            native.SimulateKeystrokes("h i space");
            await F();
            t.Check("type:ascii keystrokes", S().Note == "hi ", $"note=“{S().Note}”");
            const string unicode = "Grüße 日本語 👩‍👩‍👧 مرحبا שלום";
            native.SimulateImeInsert(unicode);
            await F();
            t.Check("type:non-ascii via insertText", S().Note == "hi " + unicode, $"note=“{S().Note}”");
            native.SimulateImeSetMarkedText("にほ", new Utf16Range(2, 2));
            await F();
            var marked = Note().Model.MarkedRange;
            t.Check("ime:marked text", marked is { } m && Note().Text.Substring(m.Start, m.Length) == "にほ",
                $"marked={marked?.ToString() ?? "none"}, text=“{Note().Text}”");
            native.SimulateImeInsert("日本");
            await F();
            t.Check("ime:commit replaces marked", Note().Model.MarkedRange is null && S().Note == "hi " + unicode + "日本", $"note=“{S().Note}”");

            // ---- clipboard (private pasteboard only)
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME")))
            {
                var before = S().Note;
                native.SimulateKeystrokes("secondary-a secondary-c");
                await F();
                var clip = t.Platform.ReadClipboardText();
                native.SimulateKeystrokes("backspace");
                await F();
                bool cleared = S().Note.Length == 0;
                native.SimulateKeystrokes("secondary-v");
                await F();
                t.Check("clipboard:copy/paste roundtrip (private pasteboard)", clip == before && cleared && S().Note == before,
                    $"clipboard=“{clip}”, cleared={cleared}, note after paste=“{S().Note}”");
            }
            else t.Fact("clipboardStep", "skipped: GPX_PASTEBOARD_NAME not set (never touches the general pasteboard)");

            // ---- focus traversal: Tab from the note goes to the list, Shift-Tab back
            native.SimulateKeystrokes("tab");
            await F();
            t.Check("tab:note→list", R().Focus.IsFocused(window), $"list focused={R().Focus.IsFocused(window)}");
            native.SimulateKeystrokes("shift-tab");
            await F();
            t.Check("shift-tab:list→note", Note().FocusHandle.IsFocused(window), $"note focused={Note().FocusHandle.IsFocused(window)}");
            native.SimulateKeystrokes("secondary-j");
            await F();

            // ---- list keyboard + click + scroll
            native.SimulateKeystrokes("down down down");
            await F();
            t.Check("key:down ×3", S().SelectedRow == 3, $"selected={S().SelectedRow}");
            native.SimulateKeystrokes("end");
            await F(2);
            t.Check("key:end → row 9,999 visible", S().SelectedRow == ShowcaseState.RowCount - 1 && R().Scroll.VisibleRange.Contains(ShowcaseState.RowCount - 1),
                $"selected={S().SelectedRow}, visible={R().Scroll.VisibleRange}");
            native.SimulateKeystrokes("home");
            await F(2);
            native.SimulateClick(Probe.CenterOf("row-5"));
            await F();
            t.Check("click:row-5", S().SelectedRow == 5, $"selected={S().SelectedRow}");
            var list = Probe.BoundsOf("list") ?? default;
            native.SimulateScroll(list.Center, new Point(0, -400));
            await F(2);
            var vis = R().Scroll.VisibleRange;
            t.Check("scroll:wheel moves the list", vis.Start >= 10, $"visible={vis}, offset={R().Scroll.Offset}");

            // ---- hover a row (not selected) and read the pixel
            int hoverRow = vis.Start + 4;
            var rb = Probe.BoundsOf($"row-{hoverRow}") ?? default;
            native.SimulateMouseMove(new Point(rb.Left + 30, rb.Center.Y));
            await F(2);
            t.Capture("showcase-hover", native,
                new SelfTestRunner.PixelProbe("hovered-row", Dev(rb.Left + 4), Dev(rb.Center.Y), 0xdce0e8, 4),
                new SelfTestRunner.PixelProbe("unhovered-odd-row", Dev(rb.Left + 4), Dev(rb.Center.Y + RowsPanel.RowHeight), (hoverRow + 1) % 2 == 1 ? 0xf4f5f8u : 0xffffffu, 4));

            // ---- resize
            native.Resize(new Size(900, 600));
            await F(3);
            var cap = native.CaptureFrame();
            bool sized = window.ViewportSize == new Size(900, 600) && cap is not null && cap.Width == (int)(900 * native.ScaleFactor) && cap.Height == (int)(600 * native.ScaleFactor);
            t.Check("resize:900×600", sized, $"viewport={window.ViewportSize}, frame={(cap is null ? "null" : $"{cap.Width}x{cap.Height}")}, list visible={R().Scroll.VisibleRange}");
            t.Capture("showcase-resized", native,
                new SelfTestRunner.PixelProbe("root-background", Dev(5), Dev(300), 0xeff1f5, 3));

            // ---- lifecycle: open 3 extra windows, close them, views released, native windows gone
            int baseline = t.Platform.Windows.Count;
            var extra = new List<(WindowHandle<InfoView> H, WeakEntity<InfoView> W)>();
            for (int i = 0; i < 3; i++)
            {
                var h = cx.OpenWindow(new WindowOptions { Title = $"extra {i}", Bounds = new Bounds(200 + 40 * i, 200 + 40 * i, 260, 120) },
                    (_, c) => c.New<InfoView>(cc => { cc.OnRelease((_, _) => InfoView.Released++); return new InfoView($"extra window {i}"); }));
                extra.Add((h, h.RootView.Downgrade()));
            }
            await SelfTestRunner.Frames(extra[^1].H.Window, 2);
            int opened = t.Platform.Windows.Count;
            foreach (var (h, _) in extra) h.Window.Close();
            await F(2);
            bool released = extra.All(e => e.W.Upgrade() is null) && InfoView.Released == 3;
            t.Check("lifecycle:3 windows open/close", opened == baseline + 3 && t.Platform.Windows.Count == baseline && released,
                $"native windows {baseline} → {opened} → {t.Platform.Windows.Count}; views released={InfoView.Released}/3, weak upgrades null={extra.All(e => e.W.Upgrade() is null)}");
            t.Fact("lifecycle.nativeWindowsBaseline", baseline);

            // ---- main window still alive and interactive after the others closed
            native.SimulateKeystrokes("secondary-=");
            await F();
            t.Check("after-lifecycle:still-interactive", S().Clicks == 1, $"clicks={S().Clicks}");

            // ---- accessibility (PARITY 3.4): walk our own window's NSAccessibility tree in-process, as an assistive client would
            // (MacWindow.AccessibilityDump/Perform/HitTest call the NSAccessibility protocol on the view; no TCC permission needed).
            bool offBefore = !native.AccessibilityRequested && !window.AccessibilityActive;
            native.AccessibilityDump();                       // the first query counts as a client asking: collection turns on
            await F(2);
            var dump = native.AccessibilityDump();
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump.txt"), dump);
            string[] expected = ["AXButton", "+1", "−1", "Reset", "AXCheckBox", "Zebra rows", "Show Unicode samples", "AXSwitch", "Dark theme", "AXTextField label=Note"];
            var missing = expected.Where(s => !dump.Contains(s, StringComparison.Ordinal)).ToArray();
            t.Check("a11y:off-until-asked", offBefore && window.AccessibilityActive, $"before: requested={!offBefore}; after the first query: active={window.AccessibilityActive}");
            t.Check("a11y:tree-roles-and-labels", missing.Length == 0,
                $"{dump.Split('\n').Length} lines in a11y-dump.txt; missing: {(missing.Length == 0 ? "none" : string.Join(", ", missing))}");

            int clicksBefore = S().Clicks;
            int pressed = native.AccessibilityPerform("+1", AccessibilityAction.Click);
            await F();
            t.Check("a11y:press-button", pressed == 1 && S().Clicks == clicksBefore + 1, $"perform(+1, Click)={pressed}; clicks {clicksBefore} → {S().Clicks}");

            bool zebra = S().Zebra;
            int toggled = native.AccessibilityPerform("Zebra rows", AccessibilityAction.Click);
            await F(2);
            var dump2 = native.AccessibilityDump();
            t.Check("a11y:toggle-checkbox", toggled == 1 && S().Zebra == !zebra, $"perform(Zebra rows, Click)={toggled}; zebra {zebra} → {S().Zebra}");

            var hit = native.AccessibilityHitTest(Probe.CenterOf("btn-reset"));
            t.Check("a11y:hit-test", hit.Contains("Reset", StringComparison.Ordinal), $"hit test at the Reset button's center → \"{hit}\"");
            int missingAction = native.AccessibilityPerform("no such label", AccessibilityAction.Click);
            t.Check("a11y:unknown-element", missingAction == -2, $"perform on an unknown label → {missingAction} (expected -2)");
            // the 10,000-row list is one AXList with only its visible rows as children; the selected row follows focus
            window.Focus(R().Focus);
            native.SimulateKeystrokes("down");
            await F(2);
            var dump3 = native.AccessibilityDump();
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump-list.txt"), dump3);
            int sel = S().SelectedRow;
            var rowLines = dump3.Split('\n').Where(l => l.Contains("label=Item ", StringComparison.Ordinal)).ToArray();
            var visible = R().Scroll.VisibleRange;
            t.Check("a11y:list-visible-rows-only", dump3.Contains("AXList label=Rows", StringComparison.Ordinal) && rowLines.Length > 0 && rowLines.Length <= visible.Count + 2,
                $"AXList present={dump3.Contains("AXList label=Rows", StringComparison.Ordinal)}; row elements={rowLines.Length} (visible range {visible}, 10,000 rows in the model)");
            var firstLine = dump3.Split('\n')[0];
            t.Check("a11y:focus-follows-selection", firstLine.EndsWith($"focused-element=Item {sel}", StringComparison.Ordinal),
                $"selected row {sel}; root line: {firstLine.Trim()}");
            var notes = native.AccessibilityNotifications;
            t.Fact("a11y.notifications", $"updates={notes.Updates} layout={notes.LayoutChanged} focus={notes.FocusChanged} value={notes.ValueChanged} destroyed={notes.Destroyed}");
            t.Fact("a11y.dumpChangedAfterToggle", dump2 != dump);
        }, TimeSpan.FromSeconds(60));
    }
}
