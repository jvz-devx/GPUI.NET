using Gpx.DevTools;
using Gpx.Styling;
using static Gpx.Ui;

namespace Gpx.HeadlessBench.Suites;

/// <summary>A key-bound action for the dispatch scenarios.</summary>
sealed record BenchAction(int N) : IAction;

/// <summary>
/// Div trees in a 1280x800 window: paint-only frames of a wide and a deep tree, a root notify that rebuilds the wide tree,
/// pointer moves over 1,000 hoverable and clickable divs, keymap lookup and keystroke dispatch through a 13-level focus path,
/// and a frame with the DevTools inspector attached.
/// </summary>
static class DivSuite
{
    static readonly Size WindowSize = new(1280, 800);
    static readonly Rgba HoverColor = Rgba.FromRgb(0xffcc00);
    static readonly Func<StyleRefinement, StyleRefinement> HoverStyle = static s => s.Bg(HoverColor);
    static readonly Action<ClickEvent, Window, App> NoClick = static (_, _, _) => { };

    public static IEnumerable<Scenario> Scenarios()
    {
        yield return new Scenario("div", "wide-4000-paint", () =>
        {
            var stage = Stage.Open(WindowSize, static (_, _, _) => Wide(4000));
            Expect.AtLeast(stage.Scene.Quads.Count, 4000, "wide tree quads");
            return stage.Run(stage.RefreshPaint);
        });

        yield return new Scenario("div", "deep-5461-paint", () =>
        {
            var stage = Stage.Open(WindowSize, static (_, _, _) => { int leaf = 0; return Deep(6, 4, 0, false, ref leaf); });
            Expect.AtLeast(stage.Scene.Quads.Count, 4096, "deep tree leaf quads");
            return stage.Run(stage.RefreshPaint, detail: () => $"layout_nodes={stage.Window.Diagnostics.LayoutNodes}");
        });

        yield return new Scenario("div", "wide-4000-notify-root", () =>
        {
            // The tick picks one div to paint black, so the frame after a notify differs from the frame before it.
            var stage = Stage.Open(WindowSize, static (view, _, _) => Wide(4000, view.Tick % 4000));
            Expect.AtLeast(stage.Scene.Quads.Count, 4000, "wide tree quads");
            return stage.Run(stage.NotifyRoot);
        });

        yield return new Scenario("div", "hover-1000-interactive", () =>
        {
            var stage = Stage.Open(WindowSize, static (_, _, _) => HoverGrid(1000));
            Expect.AtLeast(stage.Scene.Quads.Count, 1000, "hover grid quads");
            // 53 divs of 24 px per 1280 px row, 20 px tall: walk the centres with a stride that changes row and column each move.
            var centres = new Point[1000];
            for (int i = 0; i < centres.Length; i++) centres[i] = new Point(i % 53 * 24 + 12, i / 53 * 20 + 10);
            var cx = stage.Cx;
            int move = 0;
            return stage.Run(() => cx.SimulateMouseMove(centres[++move * 37 % centres.Length]));
        });

        yield return new Scenario("div", "keymap-lookup-x192", KeymapLookup);
        yield return new Scenario("div", "key-dispatch-x64", KeyDispatch);

        yield return new Scenario("div", "inspector-1000-frame", () =>
        {
            bool provenance = StyleProvenance.Enabled;   // Inspector.Activate turns it on
            var stage = Stage.Open(WindowSize, static (_, _, _) => HoverGrid(1000));
            try
            {
                var inspector = Inspector.Install(stage.Window);
                inspector.ShowPanel = false;   // the panel prints frame times, which would make the picture differ run to run
                stage.Update(_ => inspector.Activate());
                stage.Refresh();
                stage.Update(_ => inspector.SelectAt(new Point(36, 30)));
                if (inspector.Selected is null) throw new ScenarioShapeException("the inspector selected no node at (36, 30)");
                return stage.Run(stage.Refresh, detail: () => $"nodes={inspector.LastFrame?.Nodes.Count ?? 0}", cleanup: () =>
                {
                    try { inspector.Deactivate(); }
                    finally { StyleProvenance.Enabled = provenance; }
                });
            }
            catch
            {
                StyleProvenance.Enabled = provenance;
                stage.Dispose();
                throw;
            }
        });
    }

    internal static IIntoElement Wide(int count, int marked = -1)
    {
        var children = new IIntoElement[count];
        for (int i = 0; i < count; i++) children[i] = Div().W(12).H(10).Bg(i == marked ? Rgba.Black : Sample.Color(i));
        return Div().Flex().FlexWrap().SizeFull().Children(children);
    }

    /// <summary>Nested flex, fanout^depth leaves, rows and columns alternating, with padding, gap and grow. With dirty set,
    /// leaf 0 changes width by one pixel on every tick.</summary>
    internal static IIntoElement Deep(int depth, int fanout, int tick, bool dirty, ref int leaf)
    {
        if (depth == 0)
        {
            int id = leaf++;
            return Div().MinW(4).H(6).FlexGrow().W(id == 0 && dirty ? 8 + (tick & 1) : 8).Bg(Sample.Color(id));
        }
        var node = Div().Flex().P(1).Gap(1).FlexGrow();
        if ((depth & 1) == 0) node.FlexCol(); else node.FlexRow();
        for (int i = 0; i < fanout; i++) node.Child(Deep(depth - 1, fanout, tick, dirty, ref leaf));
        return node;
    }

    static IIntoElement HoverGrid(int count)
    {
        var children = new IIntoElement[count];
        for (int i = 0; i < count; i++)
            children[i] = Div().Id(i).W(24).H(20).Bg(Sample.Color(i)).Hover(HoverStyle).OnClick(NoClick);
        return Div().Flex().FlexWrap().SizeFull().Children(children);
    }

    /// <summary>Keymap.BindingsForInput over about 350 bindings in 8 contexts: a bound chord key, a pending prefix and a miss,
    /// 64 lookups each per step. No window involved.</summary>
    static ScenarioRun KeymapLookup()
    {
        var keymap = new Keymap();
        string[] contexts = ["Editor", "Pane", "Workspace", "Terminal", "ProjectPanel", "Editor && mode == full", "Picker", "Menu"];
        string[] modifiers = ["ctrl-", "alt-", "ctrl-shift-", "alt-shift-", ""];
        var bindings = new List<KeyBinding>();
        int action = 0;
        for (int m = 0; m < modifiers.Length; m++)
            for (char c = 'a'; c <= 'z'; c++)
                for (int k = 0; k < contexts.Length; k++)
                    if ((c + k + m) % 3 == 0) bindings.Add(new KeyBinding(modifiers[m] + c, new BenchAction(action++), contexts[k]));
        bindings.Add(new KeyBinding("g g", new BenchAction(-1), "Editor"));
        keymap.Add(bindings);
        var path = new List<KeyContext> { KeyContext.Parse("Workspace"), KeyContext.Parse("Pane"), KeyContext.Parse("Editor mode=full") };
        var inputs = new List<Keystroke>[] { [Keystroke.Parse("ctrl-s")], [Keystroke.Parse("g")], [Keystroke.Parse("x")] };
        long sink = 0;
        return new ScenarioRun
        {
            Step = () =>
            {
                for (int i = 0; i < 64; i++)
                    foreach (var input in inputs)
                    {
                        var (matched, pending) = keymap.BindingsForInput(input, path);
                        sink += matched.Count + (pending ? 1 : 0);
                    }
            },
            CanonicalSteps = 1,
            Checksum = () =>
            {
                var h = Fnv64.New();
                foreach (var input in inputs)
                {
                    var (matched, pending) = keymap.BindingsForInput(input, path);
                    h.Add(matched.Count); h.Add(pending);
                    foreach (var binding in matched) h.Add(binding.Action is BenchAction bench ? bench.N : int.MinValue);
                }
                return h.Value;
            },
            Detail = () => $"bindings={bindings.Count}",
            Cleanup = () => GC.KeepAlive(sink),
        };
    }

    /// <summary>Keystrokes dispatched to a focused leaf 13 key contexts deep, against an editor-sized keymap: a bound key, a
    /// shifted character, plain text, a NoAction override and a function key. One step is 64 keystrokes (down and up).</summary>
    static ScenarioRun KeyDispatch()
    {
        string[] contexts = ["Editor", "Pane", "Workspace", "Terminal", "ProjectPanel", "Picker", "Menu"];
        var bindings = new List<KeyBinding>();
        int action = 0;
        foreach (string modifier in (string[])["ctrl-", "alt-", "ctrl-shift-"])
            for (char c = 'a'; c <= 'z'; c++)
                foreach (string context in contexts)
                    if ((c + context.Length) % 2 == 0) bindings.Add(new KeyBinding(modifier + c, new BenchAction(action++), context));
        foreach (string chord in (string[])["ctrl-k ctrl-s", "ctrl-k ctrl-c", "ctrl-k up", "g g", "g d", "space f f"])
            bindings.Add(new KeyBinding(chord, new BenchAction(action++), "Editor"));
        foreach (string key in (string[])["?", "!", "shift-tab", "f1", "f2", "f5", "escape", "enter"])
            bindings.Add(new KeyBinding(key, new BenchAction(action++), "Workspace"));
        bindings.Add(new KeyBinding("ctrl-x", new NoAction(), "Editor"));

        int hits = 0;
        FocusHandle? focus = null;
        var stage = Stage.Open(new Size(800, 600), (_, _, c) =>
        {
            focus ??= c.FocusHandle();
            IIntoElement inner = Div().Id("leaf").KeyContext("Editor").TrackFocus(focus).Size(100).Bg(HoverColor).OnAction<BenchAction>((_, _, _) => hits++);
            for (int depth = 0; depth < 12; depth++) inner = Div().Id(("level", depth)).KeyContext(contexts[depth % contexts.Length]).Child(inner);
            return inner;
        });
        var window = stage.Window;
        stage.Update(app => { app.BindKeys(bindings); focus!.Focus(window); });
        var cx = stage.Cx;
        Keystroke[] strokes =
        [
            Keystroke.Parse("ctrl-b"),
            new Keystroke(new Modifiers(Shift: true), "/", "?"),
            new Keystroke(default, "q", "q"),
            Keystroke.Parse("ctrl-x"),
            Keystroke.Parse("f5"),
        ];
        int next = 0;
        return new ScenarioRun
        {
            Step = () => { for (int i = 0; i < 64; i++) cx.SimulateKeystroke(strokes[next++ % strokes.Length]); },
            CanonicalSteps = 1,
            Checksum = () =>
            {
                var h = Fnv64.New();
                h.Add(hits);
                h.Add(stage.Checksum());
                return h.Value;
            },
            Detail = () => $"bindings={bindings.Count} depth=13 hits_after_64={hits} {stage.Detail()}",
            Picture = () => cx.Capture(stage.Window),
            Cleanup = stage.Dispose,
        };
    }
}
