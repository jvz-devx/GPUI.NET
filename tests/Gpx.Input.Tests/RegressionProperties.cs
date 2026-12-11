using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Input.Tests;

// Seeded property tests that pin input bugs fixed in the past. Each names the fixing commit; it fails with that fix reverted.
static class RegressionProperties
{
    static bool WellFormed(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
            else if (char.IsSurrogate(s[i])) return false;
        }
        return true;
    }

    static bool SplitsPair(string s, int offset) => offset > 0 && offset < s.Length && char.IsSurrogatePair(s[offset - 1], s[offset]);

    static void InScalarBounds(string text, int offset, string what)
    {
        Assert.True(offset >= 0 && offset <= text.Length, $"{what} {offset} outside [0, {text.Length}]");
        Assert.False(SplitsPair(text, offset), $"{what} {offset} splits a surrogate pair");
    }

    sealed record EditStep(int Op, int Start, int End, string Text, Utf16Range? Sel, bool Range);
    sealed record EditCase(string Text, List<EditStep> Steps)
    {
        public override string ToString() => $"\"{Text}\" then {string.Join("; ", Steps)}";
    }

    // An element input handler whose methods throw on demand; otherwise each returns a value no guard fallback equals.
    sealed class FaultyInputHandler : IElementInputHandler
    {
        public Exception? Next;
        void Fault() { if (Next is { } e) { Next = null; throw e; } }
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput, Window window, App cx) { Fault(); return new(new(1, 2), false); }
        public Utf16Range? MarkedTextRange(Window window, App cx) { Fault(); return new(0, 1); }
        public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange, Window window, App cx)
        { adjustedRange = new(0, 3); Fault(); return "abc"; }
        public void ReplaceTextInRange(Utf16Range? replacementRange, string text, Window window, App cx) => Fault();
        public void CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval, Window window, App cx) => Fault();
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange, Window window, App cx) => Fault();
        public void UnmarkText(Window window, App cx) => Fault();
        public Bounds? BoundsForRange(Utf16Range range, Window window, App cx) { Fault(); return new Bounds(1, 2, 3, 4); }
        public int? CharacterIndexForPoint(Point point, Window window, App cx) { Fault(); return 7; }
        public bool AcceptsTextInput(Window window, App cx) { Fault(); return true; }
    }

    sealed record DragCase(int Mode, List<int> Ops)
    {
        public override string ToString() => $"mode {Mode}, ops {string.Join(",", Ops)}";
    }

    static string RandomCase(Gen g, string s) => string.Concat(s.Select(c => g.Bool() ? char.ToUpperInvariant(c) : c));

    static readonly string[][] ModifierAliases = [["ctrl", "control"], ["alt", "option"], ["shift"], ["cmd", "super", "win", "platform"], ["fn"]];
    static readonly string[] NamedKeys = ["enter", "tab", "escape", "backspace", "delete", "space", "left", "right", "up", "down", "home",
        "end", "pageup", "pagedown", "insert", "menu"];

    // A keystroke source with modifiers in random order and alias, and the keystroke it must parse to.
    static (string Source, Keystroke Want) KeystrokeSource(Gen g, bool lowercaseOnly = false)
    {
        var on = ModifierAliases.Select(_ => g.Bool()).ToArray();
        var mods = new Modifiers(on[0], on[1], on[2], on[3], on[4]);
        string Spell(string s) => lowercaseOnly ? s : RandomCase(g, s);
        var tokens = Enumerable.Range(0, 5).Where(i => on[i]).Select(i => Spell(g.Pick(ModifierAliases[i]))).OrderBy(_ => g.NextULong()).ToList();
        string key, want;
        switch (g.Int(0, 3))
        {
            case 0: want = g.Pick(NamedKeys); key = Spell(want); break;
            case 1: want = "f" + g.Int(1, 35); key = Spell(want); break;
            case 2:
                key = ((char)g.Int('a', 'z')).ToString();
                if (!lowercaseOnly && g.Bool()) key = key.ToUpperInvariant();
                want = mods.Any ? key.ToLowerInvariant() : key;
                break;
            default: want = key = g.Pick("0", "7", ",", ".", "/", ";", "[", "=", "-", "`"); break;
        }
        tokens.Add(key);
        return (string.Join("-", tokens), new Keystroke(mods, want));
    }

    public static void Register(TestRegistry tests) => tests.Group("regress", tests =>
    {
        // R11-INV counterexample: the selected column span is not clamped when a grid re-renders with fewer columns, and copy asked
        // the app for cells of the removed columns (Kit's DataGrid indexes its column array there and throws).
        tests.Test("grid copy: after the grid loses columns, copy asks only for cells of the columns it has", () =>
            Prop.ForAll(g => (Before: g.Int(2, 6), After: g.Int(1, 5), Row: g.Int(0, 7), Col: g.Int(0, 5),
                Keys: g.List(0, 4, g => g.Pick("right", "left", "down", "shift-right", "shift-left", "shift-down"))), x =>
            {
                var rows = GridRows.From(Enumerable.Range(0, 8).ToList());
                var sel = new GridSelection<int>();
                int columns = x.Before;
                FocusHandle? focus = null;
                using var cx = TestAppContext.New(new Size(400, 300));
                cx.Update(app => GridActions.UseBindings(app, GridActions.MacBindings));
                cx.OpenWindow(() => new TestView((w, c) =>
                {
                    focus ??= c.FocusHandle().TabStop(true);
                    int n = columns;
                    return GridActions.Wire(Ui.Div().Id("grid").KeyContext(GridActions.KeyContext).Size(Length.Full).TrackFocus(focus), sel, () => rows,
                        columnCount: n, pageRows: () => 4,
                        cell: (r, col) => col < n ? $"{r}:{col}" : throw new IndexOutOfRangeException($"column {col} of {n}"));
                }));
                cx.SimulateWindowActivation(true);
                cx.Update(app => focus!.Focus(cx.Window!));
                cx.RunUntilParked();
                sel.Click(rows, new GridCell<int>(x.Row, Math.Min(x.Col, x.Before - 1)));
                sel.Move(rows, GridMove.Right, extend: true, x.Before, 4);
                columns = Math.Min(x.After, x.Before);
                cx.Update(_ => cx.Window!.Refresh());
                cx.RunUntilParked();
                if (x.Keys.Count > 0) cx.SimulateKeystrokes(string.Join(" ", x.Keys));
                cx.ClipboardText = "";
                cx.SimulateKeystrokes("cmd-c");
                int start = Math.Min(sel.Columns.Start, columns), end = Math.Min(sel.Columns.End, columns);
                string want = end > start ? Tsv.Format(sel.SelectedRows(rows), (start, end), (r, col) => $"{r}:{col}") : "";
                Assert.Equal(want, cx.ClipboardText, $"columns {sel.Columns} of {columns}");
            }, cases: 60));

        // R11-INV counterexample: CharacterIndexForPoint maps a point through the last painted frame. After an edit that frame no
        // longer matches the text, and the offset it gave could fall inside a surrogate pair or cluster of the current text.
        tests.Test("ime point: the offset at any point is a grapheme boundary of the current text, also right after an edit", () =>
            Prop.ForAll(g =>
            {
                string Text(int min, int max) => string.Concat(g.List(min, max, g => g.Pick("a", "\U0001F600", "e\u0301", "\n")));
                return (MultiLine: g.Bool(), Text: Text(1, 6), Start: g.Int(0, 12), Length: g.Int(0, 4), Insert: Text(0, 4),
                    Points: g.List(1, 8, g => (X: g.Float(0, 120), Y: g.Float(0, 80))));
            }, x =>
            {
                Entity<TextInput> input = null!;
                var (cx, _) = Harness.Open((w, ctx) =>
                {
                    if (input is null)
                    {
                        input = TextInput.New(ctx, "", "");
                        input.Read(ctx).MultiLine = x.MultiLine;
                        input.Read(ctx).Model.SetText(x.Text);
                    }
                    return Ui.Div().W(200).H(120).Child(input);
                });
                cx.Update(app => input.Read(app).FocusHandle.Focus(cx.Window!));
                cx.RunUntilParked();
                var h = cx.PlatformWindow().InputHandler!;
                int len = cx.Read(input).Text.Length, start = Math.Min(x.Start, len);
                h.ReplaceTextInRange(new Utf16Range(start, Math.Min(start + x.Length, len)), x.Insert);
                var origin = cx.Read(input).LastBounds!.Value.Origin;
                var model = cx.Read(input).Model;
                foreach (var (px, py) in x.Points)
                    if (h.CharacterIndexForPoint(new Point(origin.X + px, origin.Y + py)) is { } i)
                        Assert.Equal(model.SnapToBoundary(i), i, $"offset {i} at ({px}, {py}) in \"{model.Text}\"");
            }));

        // R11-INV counterexample: IME bounds came from the last painted frame, so after an edit that had not been painted yet (keys
        // queued ahead of the frame, then a composition) Windows placed the candidate window over the old text. A platform that asks
        // right after the edit must get the same rectangle as after the next frame.
        tests.Test("ime bounds: the marked range's bounds right after an edit match the bounds after the next frame", () =>
            Prop.ForAll(g => (MultiLine: g.Bool(), Text: g.String(0, 8, "ab\n"), Insert: g.String(1, 6, "xy\n"), Mark: g.String(1, 3, "kq")), x =>
            {
                Entity<TextInput> input = null!;
                var (cx, _) = Harness.Open((w, ctx) =>
                {
                    if (input is null)
                    {
                        input = TextInput.New(ctx, "", "");
                        input.Read(ctx).MultiLine = x.MultiLine;
                        input.Read(ctx).Model.SetText(x.Text);
                    }
                    return Ui.Div().W(200).H(120).Child(input);
                });
                cx.Update(app => input.Read(app).FocusHandle.Focus(cx.Window!));
                cx.RunUntilParked();
                var h = cx.PlatformWindow().InputHandler!;
                h.ReplaceTextInRange(null, x.Insert);
                h.ReplaceAndMarkTextInRange(null, x.Mark, null);
                var marked = h.MarkedTextRange()!.Value;
                var early = h.BoundsForRange(marked);
                cx.RunUntilParked();
                var late = cx.PlatformWindow().InputHandler!.BoundsForRange(marked);
                Assert.Equal(late, early, $"marked {marked} in \"{cx.Read(input).Text}\"");
            }));

        // 1bc494e
        tests.Test("text edit ranges: any IME or replace range keeps text, caret and marked range on scalar boundaries in bounds", () =>
        {
            // The two examples 6212398 replaced: a composition clamped past the end, then a replace of its mark; a delete inside a
            // pair; a marked insert inside a pair with its selection inside the new text's pair.
            EditCase[] pinned =
            [
                new("abc", [new(1, 20, 20, "x", null, true), new(0, 0, 0, "y", null, false)]),
                new("A😀B", [new(0, 1, 2, "", null, true)]),
                new("A😀B", [new(1, 2, 2, "😺", new Utf16Range(1, 1), true)]),
            ];
            foreach (var example in pinned) CheckEdits(example);
            Prop.ForAll(g =>
            {
                var steps = g.List(1, 6, g => new EditStep(g.Int(0, 2), g.Int(-3, 12), g.Int(-3, 12), g.String(0, 4),
                    g.Bool() ? new Utf16Range(g.Int(-2, 6), g.Int(-2, 6)) : null, g.Chance(0.8)));
                return new EditCase(g.String(0, 8), steps);
            }, CheckEdits);
            static void CheckEdits(EditCase input)
            {
                var editor = new TextEditModel();
                editor.SetText(input.Text);
                foreach (var (op, start, end, raw, sel, useRange) in input.Steps)
                {
                    // The spec: clamp the range, widen it to whole scalars (an empty one moves back to the scalar start), splice.
                    string before = editor.Text, text = raw.Replace('\n', ' ');
                    var asked = useRange ? new Utf16Range(start, end) : editor.MarkedRange ?? editor.Selection;
                    int s = Math.Clamp(asked.Start, 0, before.Length), e = Math.Clamp(asked.End, s, before.Length);
                    int rs = SplitsPair(before, s) ? s - 1 : s, re = s == e ? rs : SplitsPair(before, e) ? e + 1 : e;
                    bool noop = op != 1 && rs == re && text.Length == 0 && editor.MarkedRange is null;
                    var (wantAnchor, wantCaret, wantMarked) = (editor.Anchor, editor.Caret, editor.MarkedRange);
                    if (!noop)
                    {
                        wantAnchor = wantCaret = rs + text.Length;
                        wantMarked = op == 1 && text.Length > 0 ? new Utf16Range(rs, rs + text.Length) : null;
                        if (op == 1 && sel is { } r)
                        {
                            int a = Math.Clamp(r.Start, 0, text.Length), h = Math.Clamp(r.End, 0, text.Length);
                            wantAnchor = rs + (SplitsPair(text, a) ? a - 1 : a);
                            wantCaret = rs + (SplitsPair(text, h) ? h - 1 : h);
                        }
                    }
                    Utf16Range? range = useRange ? asked : null;
                    if (op == 0) editor.ReplaceTextInRange(range, raw);
                    else if (op == 1) editor.ReplaceAndMarkTextInRange(range, raw, sel);
                    else editor.CommitComposition(range, raw);
                    var now = editor.Text;
                    Assert.Equal(noop ? before : string.Concat(before.AsSpan(0, rs), text, before.AsSpan(re)), now, "text");
                    Assert.True(WellFormed(now), $"text {now} has a lone surrogate");
                    InScalarBounds(now, editor.Anchor, "anchor");
                    InScalarBounds(now, editor.Caret, "caret");
                    Assert.Equal(wantAnchor, editor.Anchor, "anchor");
                    Assert.Equal(wantCaret, editor.Caret, "caret");
                    Assert.Equal(wantMarked, editor.MarkedRange, "marked range");
                    if (editor.MarkedRange is { } marked)
                    {
                        InScalarBounds(now, marked.Start, "marked start");
                        InScalarBounds(now, marked.End, "marked end");
                    }
                }
            }
        });

        // e7fcc1b: Parse split on '-' and matched exact lowercase names: "Ctrl-A" lost its modifier, unknown or repeated modifiers
        // were dropped silently, "" and "ctrl-" became the '-' key, and named keys kept their case.
        tests.Test("keystroke parse: spellings ignore case, modified letters are lowercase, and unknown or repeated modifiers or keys throw", () =>
            Prop.ForAll(g =>
            {
                var (source, want) = KeystrokeSource(g);
                if (g.Chance(0.6)) return (Source: source, Want: (Keystroke?)want, Platform: g.Bool());
                // Break it: a misspelled or repeated modifier in front, or a key name that does not exist.
                string bad = g.Int(0, 3) switch
                {
                    0 => g.Pick("ctl", "shfit", "meta", "hyper", "alt2", "command") + "-" + source,
                    1 => (want.Modifiers.Alt ? "option" : want.Modifiers.Control ? "control" : want.Modifiers.Shift ? "SHIFT" : "fn-fn") + "-" + source,
                    2 => string.Concat(source.AsSpan(0, source.Length - want.Key.Length), g.Pick("enterr", "esc", "f0", "f36", "pgup", "Return")),
                    _ => g.Pick("", " ", "ctrl-", "ctrl- ", "Ctrl-CONTROL-a", "f99"),   // no key at all, or a blank one
                };
                return (Source: bad, Want: null, Platform: g.Bool());
            }, input =>
            {
                if (input.Want is { } want)
                {
                    Assert.Equal(want, Keystroke.Parse(input.Source, input.Platform), input.Source);
                    Assert.Equal(want, Keystroke.Parse(want.ToString(), input.Platform), "round trip of " + input.Source);
                }
                else Assert.Throws<FormatException>(() => Keystroke.Parse(input.Source, input.Platform));
            }));

        // 4c140a2: "secondary-ctrl-s" silently meant ctrl+cmd on macOS (and threw only elsewhere), and recorded unmapped keys
        // ("unknown-50") did not parse back because "unknown" was read as a modifier.
        tests.Test("keystroke parse: unknown-<code> keys round-trip, and secondary with control or platform throws on every OS", () =>
            Prop.ForAll(g =>
            {
                var (source, _) = KeystrokeSource(g, lowercaseOnly: true);
                var parts = source.Split('-').ToList();
                if (source.EndsWith("--", StringComparison.Ordinal)) parts = [.. parts.Take(parts.Count - 2), "-"];
                if (g.Bool()) parts.Insert(g.Int(0, parts.Count - 1), g.Pick("secondary", "SECONDARY"));
                // Only names that are valid keys on their own, so a throw here comes from the secondary rule, not from an unknown key.
                if (g.Chance(0.3)) parts[^1] = g.Pick("ctrl", "cmd", "secondary", "control", "platform");
                var mods = new Modifiers(g.Bool(), g.Bool(), g.Bool(), g.Bool(), g.Bool());
                return (Source: string.Join("-", parts), Unknown: new Keystroke(mods, "unknown-" + (uint)g.NextULong()));
            }, input =>
            {
                Assert.Equal(input.Unknown, Keystroke.Parse(input.Unknown.ToString(), true), "unknown key on macOS");
                Assert.Equal(input.Unknown, Keystroke.Parse(input.Unknown.ToString(), false), "unknown key elsewhere");
                Exception? mac = null, other = null;
                try { Keystroke.Parse(input.Source, true); } catch (FormatException e) { mac = e; }
                try { Keystroke.Parse(input.Source, false); } catch (FormatException e) { other = e; }
                Assert.Equal(mac is null, other is null, $"'{input.Source}' parses on macOS: {mac is null}, elsewhere: {other is null}");
                var tokens = input.Source.ToLowerInvariant().Split('-');
                string[] modifiers = tokens[..^1], controlOrPlatform = ["ctrl", "control", "cmd", "super", "win", "platform"];
                bool secondary = modifiers.Contains("secondary"), named = modifiers.Any(controlOrPlatform.Contains);
                if (secondary && (named || controlOrPlatform.Contains(tokens[^1])) || named && tokens[^1] == "secondary")
                    Assert.True(mac is not null && other is not null, $"'{input.Source}' combines secondary with control or platform but parsed");
            }));

        // 2cb598f
        tests.Test("state styles: a builder call after a shared refinement edits a copy; shared refinements and other elements keep their values", () =>
            Prop.ForAll(g => g.List(1, 12, g => (Kind: g.Int(0, 4), Shared: g.Int(-1, 1), Opacity: g.Bool() ? g.Float(0, 1) : (float?)null,
                Bg: g.Bool() ? Rgba.FromRgb((uint)g.Int(0, 0xFFFFFF)) : (Rgba?)null)), steps =>
            {
                var red = Rgba.FromRgb(0xFF0000);
                StyleRefinement[] shared = [new StyleRefinement().Bg(red), new StyleRefinement().Opacity(0.3f)];
                var a = Ui.Div();
                var other = Ui.Div().Hover(shared[0]).Active(shared[1]);
                var want = new (Rgba? Bg, float? Opacity)[5];
                foreach (var (kind, sharedIndex, opacity, bg) in steps)
                {
                    if (sharedIndex >= 0)
                    {
                        var r = shared[sharedIndex];
                        _ = kind switch { 0 => a.Hover(r), 1 => a.Active(r), 2 => a.Focus(r), 3 => a.InFocus(r), _ => a.FocusVisible(r) };
                        want[kind] = (r.Background?.Color0, r.Opacity);
                        continue;
                    }
                    StyleRefinement Edit(StyleRefinement s)
                    {
                        if (opacity is { } o) s.Opacity(o);
                        if (bg is { } c) s.Bg(c);
                        return s;
                    }
                    _ = kind switch { 0 => a.Hover(Edit), 1 => a.Active(Edit), 2 => a.Focus(Edit), 3 => a.InFocus(Edit), _ => a.FocusVisible(Edit) };
                    want[kind] = (bg ?? want[kind].Bg, opacity ?? want[kind].Opacity);
                }
                Assert.Equal(red, shared[0].Background?.Color0, "shared background");
                Assert.Null(shared[0].Opacity, "shared background refinement gained no opacity");
                Assert.Equal(0.3f, shared[1].Opacity, "shared opacity");
                Assert.Null(shared[1].Background, "shared opacity refinement gained no background");
                Assert.True(ReferenceEquals(shared[0], other.Interactivity.HoverStyle) && ReferenceEquals(shared[1], other.Interactivity.ActiveStyle),
                    "another element keeps the shared instances");
                var i = a.Interactivity;
                StyleRefinement?[] got = [i.HoverStyle, i.ActiveStyle, i.FocusStyle, i.InFocusStyle, i.FocusVisibleStyle];
                for (int k = 0; k < 5; k++)
                {
                    Assert.Equal(want[k].Bg, got[k]?.Background?.Color0, $"state {k} background");
                    Assert.Equal(want[k].Opacity, got[k]?.Opacity, $"state {k} opacity");
                }
            }));

        // abd1c00
        tests.Test("accessibility actions: an action runs only while collection is on, a frame since then registered it, and the window is open", () =>
            Prop.ForAll(g => g.List(1, 10, g => g.Int(0, 3)), ops =>
            {
                int clicks = 0;
                var (cx, _) = Harness.Open((_, _) => Ui.Div().Id("button").Role(AccessibilityRole.Button).OnClick((_, _, _) => clicks++));
                using var dispose = cx;
                var window = cx.Window!;
                cx.RunUntilParked();
                // The model keeps its own active flag: a closed window ignores a toggle and reads as inactive.
                bool open = true, active = false, registered = false;
                string? id = null;
                foreach (var op in ops)
                {
                    if (op == 0)
                    {
                        window.AccessibilityActive = !active;
                        if (open) { active = !active; registered = false; }
                    }
                    else if (op == 1)
                    {
                        cx.RunUntilParked();
                        if (open && active) { registered = true; id ??= window.AccessibilityTree.Nodes.Single().Id; }
                    }
                    else if (op == 2 && id is not null)
                    {
                        int before = clicks;
                        bool ran = window.PerformAccessibilityAction(id, AccessibilityAction.Click, cx.App);
                        Assert.Equal(open && active && registered, ran, $"perform (open {open}, active {active})");
                        Assert.Equal(before + (ran ? 1 : 0), clicks, "click listener calls");
                    }
                    else if (op == 3 && open) { window.Close(); open = false; active = false; registered = false; }
                    Assert.Equal(active, window.AccessibilityActive, $"active after op {op} (open {open})");
                }
            }, cases: 60));

        // 75242a8, a608634
        tests.Test("drag previews: built previews are released when a drag ends, caller-owned ones never, and drops work after any release", () =>
            Prop.ForAll(g => new DragCase(g.Int(0, 2), g.List(1, 14, g => g.Int(0, 5))), input =>
            {
                static TestView Preview(Context<TestView> _) => new((_, _) => Ui.Empty());
                Entity<TestView>? shared = null, cached = null;
                var built = new List<Entity<TestView>>();
                int drops = 0;
                var (cx, _) = Harness.Open((_, _) => Ui.Div().Flex()
                    .Child(Ui.Div().Id("source").W(60).H(30).OnDrag("payload", (_, _, _, app) => input.Mode switch
                    {
                        0 => Track(app.New<TestView>(Preview)),
                        1 => cached ??= Track(app.New<TestView>(Preview)),
                        _ => shared!,
                    }))
                    .Child(Ui.Div().Id("target").W(60).H(30).OnDrop<string>((_, _, _) => drops++)));
                Entity<TestView> Track(Entity<TestView> e) { built.Add(e); return e; }
                using var dispose = cx;
                var window = cx.Window!;
                if (input.Mode == 2) { shared = cx.New<TestView>(Preview); cx.RunUntilParked(); }
                int baseline = cx.App.EntityCount;
                bool down = false, callerReleased = false;
                Point at = new(300, 200), target = new(80, 10);
                foreach (var op in input.Ops)
                {
                    switch (op)
                    {
                        case 0 when !down:
                            cx.SimulateMouseDown(at = new Point(10, 10));
                            cx.SimulateMouseMove(at = new Point(30, 10), MouseButton.Left);
                            down = true;
                            break;
                        case 1 when down: cx.SimulateMouseMove(at = target, MouseButton.Left); break;
                        case 2 when down: cx.SimulateMouseMove(at = new Point(250, 10), MouseButton.Left); break;
                        case 3 when down:
                            bool dragging = window.HasActiveDrag;
                            int before = drops;
                            cx.SimulateMouseUp(at);
                            down = false;
                            Assert.Equal(before + (dragging && at == target ? 1 : 0), drops, "a drag released over the target drops once");
                            break;
                        case 4 when shared is not null && !callerReleased:
                            cx.Update(app => shared.Release(app));
                            callerReleased = true;
                            cx.Update(_ => window.Refresh());
                            cx.RunUntilParked();
                            Assert.False(window.HasActiveDrag, "a drag whose caller released the preview ends on repaint");
                            break;
                        case 5:
                            cx.Update(_ => window.Refresh());
                            cx.RunUntilParked();
                            break;
                    }
                    if (!window.HasActiveDrag)
                        Assert.Equal(baseline - (callerReleased ? 1 : 0), cx.App.EntityCount, "no preview outlives its drag");
                    if (shared is not null) Assert.Equal(callerReleased, shared.IsReleased, "the caller's preview is released only by the caller");
                }
                window.Close();
                Assert.True(built.All(e => e.IsReleased), "built previews are released by close");
                if (shared is not null) Assert.Equal(callerReleased, shared.IsReleased, "close leaves the caller's preview alone");
            }, cases: 80));

        // d349ad0
        tests.Test("tooltips: a tooltip shows only after the delay over a rendered owner, and hides and is released once its owner goes", () =>
            Prop.ForAll(g => g.List(1, 14, g => (Op: g.Int(0, 3), Ms: g.Int(0, 160))), ops =>
            {
                const int Delay = 100;
                bool visible = true;
                var (cx, _) = Harness.Open((_, _) => visible
                    ? Ui.Div().Id("owner").W(60).H(30).TooltipShowDelay(TimeSpan.FromMilliseconds(Delay)).Tooltip("tip")
                    : Ui.Div());
                using var dispose = cx;
                var window = cx.Window!;
                cx.SimulateMouseMove(new Point(250, 150));
                int baseline = cx.App.EntityCount;
                bool over = false, shown = false;
                long now = 0, pendingSince = -1;
                foreach (var (op, ms) in ops)
                {
                    switch (op)
                    {
                        case 0:
                            cx.SimulateMouseMove(new Point(10 + ms % 40, 10));
                            over = true;
                            if (visible && pendingSince < 0 && !shown) pendingSince = now;
                            break;
                        case 1:
                            cx.SimulateMouseMove(new Point(250, 150));
                            over = false;
                            pendingSince = -1;
                            shown = false;
                            break;
                        case 2:
                            visible = !visible;
                            cx.Update(_ => window.Refresh());
                            cx.RunUntilParked();
                            if (!visible) { pendingSince = -1; shown = false; }
                            break;
                        default:
                            cx.AdvanceClock(TimeSpan.FromMilliseconds(ms));
                            now += ms;
                            if (pendingSince >= 0 && now - pendingSince >= Delay) { shown = true; pendingSince = -1; }
                            break;
                    }
                    Assert.Equal(shown, window.ActiveTooltip is not null, $"tooltip shown (owner rendered {visible}, mouse over {over})");
                    if (!shown) Assert.Equal(baseline, cx.App.EntityCount, "a hidden tooltip's view is released");
                }
            }, cases: 100));

        // 81a33bb
        tests.Test("input handler faults: every platform IME call that throws is reported once through CallbackDiagnostics and returns its fallback", () =>
            Prop.ForAll(g => g.List(1, 24, g => (Method: g.Int(0, 9), Throws: g.Chance(0.5))), calls =>
            {
                var (cx, _) = Harness.Open((_, _) => Ui.Div());
                using var dispose = cx;
                var handler = new FaultyInputHandler();
                var focus = cx.Update(app => app.FocusHandle());
                IPlatformInputHandler platform = new PlatformInputHandler(cx.Window!, handler, cx.App, focus);
                var reports = new List<Exception>();
                var expected = new List<Exception>();
                var previous = CallbackDiagnostics.OnCallbackException;
                CallbackDiagnostics.OnCallbackException = reports.Add;
                try
                {
                    foreach (var (method, throws) in calls)
                    {
                        if (throws) expected.Add(handler.Next = new InvalidOperationException($"input handler method {method}"));
                        object? got = method switch
                        {
                            0 => platform.SelectedTextRange(false),
                            1 => platform.MarkedTextRange(),
                            2 => platform.TextForRange(new(0, 3), out _),
                            3 => Run(() => platform.ReplaceTextInRange(null, "x")),
                            4 => Run(() => platform.CommitComposition(null, "x", false)),
                            5 => Run(() => platform.ReplaceAndMarkTextInRange(null, "x", null)),
                            6 => Run(platform.UnmarkText),
                            7 => platform.BoundsForRange(new(0, 1)),
                            8 => platform.CharacterIndexForPoint(new(1, 1)),
                            _ => platform.AcceptsTextInput,
                        };
                        bool returnsValue = method is not (3 or 4 or 5 or 6);
                        if (returnsValue && throws) Assert.True(got is null or false, $"method {method} returns its fallback after a fault, got {got}");
                        if (returnsValue && !throws) Assert.True(got is not null and not false, $"method {method} returns the handler's value");
                        Assert.SequenceEqual(expected, reports, $"faults reported once each, in order, after method {method}");
                    }
                }
                finally { CallbackDiagnostics.OnCallbackException = previous; }

                static object? Run(Action action) { action(); return null; }
            }, cases: 80));

        // R12-ARCH: headless click counts ignored the button, so a right press after a left one at the same spot counted 2.
        tests.Test("mouse: simulated presses count up only for the same button within the interval and 4 px, as on the desktop backends", () =>
            Prop.ForAll(g => g.List(2, 14, g => (Button: g.Pick(MouseButton.Left, MouseButton.Right, MouseButton.Middle),
                Ms: g.Chance(0.3) ? 500 + g.Int(-1, 1) : g.Int(0, 800), Dx: g.Int(0, 6), Dy: g.Int(0, 6))), presses =>
            {
                var downs = new List<int>();
                var ups = new List<int>();
                var (cx, _) = Harness.Open((_, _) => Ui.Div().Id("pad").W(300).H(300)
                    .OnAnyMouseDown((e, _, _) => downs.Add(e.ClickCount)).OnAnyMouseUp((e, _, _) => ups.Add(e.ClickCount)));
                using var dispose = cx;
                cx.DoubleClickInterval = TimeSpan.FromMilliseconds(500);
                var expected = new List<int>();
                (MouseButton B, int X, int Y)? last = null;
                foreach (var (button, ms, dx, dy) in presses)
                {
                    cx.AdvanceClock(TimeSpan.FromMilliseconds(ms));
                    bool same = last is { } l && l.B == button && ms <= 500 && Math.Abs(l.X - dx) <= 4 && Math.Abs(l.Y - dy) <= 4;
                    expected.Add(same ? expected[^1] + 1 : 1);
                    last = (button, dx, dy);
                    var at = new Point(100 + dx, 100 + dy);
                    cx.SimulateMouseDown(at, button);
                    cx.SimulateMouseUp(at, button);
                }
                Assert.SequenceEqual(expected, downs, "press counts");
                Assert.SequenceEqual(expected, ups, "each release carries its press's count");
            }, cases: 200));
    });
}
