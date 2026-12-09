using Gpx;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

// Keymap lookups visit only the bindings whose first keystroke has the typed key or the typed character. These tests pin the
// precedence, chord, context and modifier rules across both of those buckets, and compare every lookup of seeded random keymaps
// with a full scan over all bindings.
static class KeymapIndexTests
{
    static List<KeyContext> Ctx(params string[] s) => s.Select(KeyContext.Parse).ToList();
    static KeyBinding B(string keystrokes, IAction action, string? context = null) => new(keystrokes, action, context, secondaryIsPlatform: false);
    static Keystroke Typed(Modifiers modifiers, string key, string? keyChar = null) => new(modifiers, key, keyChar);
    static readonly Modifiers Shift = new(Shift: true), AltShift = new(Alt: true, Shift: true);
    static readonly string AlphaName = ((IAction)new Alpha()).Name, BetaName = ((IAction)new Beta()).Name, MoveName = ((IAction)new MoveBy(0)).Name;

    static void Expect(Keymap km, IReadOnlyList<Keystroke> input, IReadOnlyList<KeyContext> contexts, KeyBinding[] bindings, bool pending, string label)
    {
        var (got, gotPending) = km.BindingsForInput(input, contexts);
        Assert.Equal(pending, gotPending, label + ": pending");
        Assert.True(got.Count == bindings.Length && got.Zip(bindings).All(p => ReferenceEquals(p.First, p.Second)),
            $"{label}: want [{string.Join(", ", bindings.Select(b => b.ToString()))}], got [{string.Join(", ", got.Select(b => b.ToString()))}]");
        var (want, wantPending) = FullScan(km.Bindings, input, contexts);
        Assert.Equal(wantPending, gotPending, label + ": pending against the full scan");
        Assert.True(want.Count == got.Count && want.Zip(got).All(p => ReferenceEquals(p.First, p.Second)), label + ": bindings against the full scan");
    }

    public static void Register(TestRegistry tests) => tests.Group("keymap index", tests =>
    {
        tests.Test("the typed key and the typed character merge by context depth, then by binding order", () =>
        {
            var km = new Keymap();
            var q0 = B("?", new Alpha(), "Editor");
            var s1 = B("shift-/", new Beta(), "Editor");
            var q2 = B("?", new Gamma(), "Editor");
            var deep = B("shift-/", new MoveBy(1), "Editor && mode == full");
            var shallow = B("?", new MoveBy(2), "Workspace");
            var global = B("?", new MoveBy(3));
            km.Add([q0, s1, q2, deep, shallow, global]);
            var path = Ctx("Workspace", "Editor mode=full");
            Expect(km, [Typed(Shift, "/", "?")], path, [global, deep, q2, s1, q0, shallow], false, "shift-/ typing ?");
            Expect(km, [Typed(Shift, "/")], path, [deep, s1], false, "shift-/ without a character");
            Expect(km, [Typed(default, "?", "?")], path, [global, q2, q0, shallow], false, "a ? key");
            Expect(km, [Typed(default, "/", "/")], path, [], false, "plain / is not shift-/");
            Expect(km, [Typed(Shift, "/", "?")], Ctx("Workspace"), [global, shallow], false, "outside the editor");
            Expect(km, [Typed(Shift, "/", "?")], [], [global], false, "no context path");
        });

        tests.Test("NoAction and Unbind reach across the key and character buckets only as far as precedence and keystrokes allow", () =>
        {
            var path = Ctx("Workspace", "Editor");
            var typed = new[] { Typed(Shift, "/", "?") };

            var km = new Keymap();
            km.Add([B("shift-/", new Alpha(), "Editor"), B("?", new NoAction(), "Editor")]);
            Expect(km, typed, path, [], false, "a later NoAction on the character hides the key binding");

            var beta = B("shift-/", new Beta(), "Editor");
            km = new Keymap();
            km.Add([B("?", new NoAction(), "Editor"), beta]);
            Expect(km, typed, path, [beta], false, "an earlier NoAction does not hide a later binding");

            km = new Keymap();
            km.Add([B("?", new NoAction(), "Editor"), B("shift-/", new Beta(), "Workspace")]);
            Expect(km, typed, path, [], false, "a deeper NoAction hides a later, shallower binding");

            var later = B("?", new Alpha(), "Editor");
            km = new Keymap();
            km.Add([B("shift-/", new Alpha(), "Editor"), B("shift-/", new Unbind(AlphaName), "Editor"), later]);
            Expect(km, typed, path, [later], false, "Unbind removes the older binding on its own keystrokes only");

            var alpha = B("?", new Alpha(), "Editor");
            var gamma = B("?", new Gamma(), "Editor");
            km = new Keymap();
            km.Add([alpha, gamma, B("shift-/", new Unbind(AlphaName), "Editor")]);
            Expect(km, typed, path, [gamma, alpha], false, "Unbind on shift-/ leaves ? bound to the same action");
        });

        tests.Test("a binding with shift does not take the shifted character, and alt with the character still matches", () =>
        {
            var shiftQ = B("shift-?", new Alpha());
            var altQ = B("alt-?", new Beta());
            var q = B("?", new Gamma());
            var altShiftSlash = B("alt-shift-/", new MoveBy(1));
            var km = new Keymap();
            km.Add([shiftQ, altQ, q, altShiftSlash]);
            Expect(km, [Typed(Shift, "/", "?")], [], [q], false, "shift-/ typing ?");
            Expect(km, [Typed(AltShift, "/", "?")], [], [altShiftSlash, altQ], false, "alt-shift-/ typing ?");
            Expect(km, [Typed(Shift, "?", "?")], [], [q, shiftQ], false, "shift-? typing ? (key and character are the same)");
            Expect(km, [Typed(new Modifiers(Control: true, Shift: true), "/", "?")], [], [], false, "ctrl-shift-/ typing ?");
        });

        tests.Test("chords pend through the typed character, complete on the next stroke and yield to later bindings", () =>
        {
            var question = Typed(Shift, "/", "?");
            var g = Typed(default, "g", "g");
            var path = Ctx("Editor");

            var beta = B("?", new Beta(), "Editor");
            var chord = B("? g", new Alpha(), "Editor");
            var km = new Keymap();
            km.Add([beta, chord]);
            Expect(km, [question], path, [beta], true, "a later chord keeps ? pending");
            Expect(km, [question, g], path, [chord], false, "? g completes");
            Expect(km, [question, Typed(default, "x", "x")], path, [], false, "? x matches nothing");
            Expect(km, [question, g, g], path, [], false, "input longer than every binding");

            var later = B("?", new Beta(), "Editor");
            km = new Keymap();
            km.Add([B("? g", new Alpha(), "Editor"), later]);
            Expect(km, [question], path, [later], false, "a later complete binding wins over an older chord");

            km = new Keymap();
            km.Add([B("? g", new Alpha(), "Editor"), B("shift-/ g", new NoAction(), "Editor")]);
            Expect(km, [question], path, [], true, "NoAction on other keystrokes leaves the chord pending");

            km = new Keymap();
            km.Add([B("? g", new Alpha(), "Editor"), B("? g", new NoAction(), "Editor")]);
            Expect(km, [question], path, [], false, "NoAction on the same keystrokes cancels the pending chord");

            km = new Keymap();
            km.Add([B("? g", new Alpha(), "Terminal")]);
            Expect(km, [question], path, [], false, "a chord outside the context path does not pend");
        });

        tests.Test("lookups see bindings added or cleared after an earlier lookup", () =>
        {
            var km = new Keymap();
            var ctrlA = new[] { Typed(new Modifiers(Control: true), "a") };
            Expect(km, ctrlA, [], [], false, "empty keymap");
            var first = B("ctrl-a", new Alpha());
            km.Add(first);
            Expect(km, ctrlA, [], [first], false, "after one Add");
            var second = B("ctrl-a", new Beta());
            var other = B("ctrl-b", new Gamma());
            km.Add([second, other]);
            Expect(km, ctrlA, [], [second, first], false, "after a bulk Add");
            Expect(km, [Typed(new Modifiers(Control: true), "b")], [], [other], false, "a key first bound in the bulk Add");
            km.Clear();
            Expect(km, ctrlA, [], [], false, "after Clear");
            var third = B("ctrl-a", new Gamma());
            km.Add(third);
            Expect(km, ctrlA, [], [third], false, "after Clear and Add");
            km.Clear();
            var swapped = B("ctrl-b", new Beta());
            km.Add(swapped);
            Expect(km, ctrlA, [], [], false, "after Clear and Add of another key, same binding count");
            Expect(km, [Typed(new Modifiers(Control: true), "b")], [], [swapped], false, "the other key, same binding count");
        });

        tests.Test("empty input, input longer than any binding and a keystroke without a key give the full-scan answer", () =>
        {
            var a = B("a", new Alpha());
            var km = new Keymap();
            km.Add([a, B("a b", new Beta(), "Editor"), B("x", new Gamma(), "Terminal")]);
            var path = Ctx("Editor");
            Expect(km, [], path, [], true, "empty input is a prefix of every binding in context");
            Expect(km, [Typed(default, "a"), Typed(default, "b"), Typed(default, "c")], path, [], false, "three strokes");
            Expect(km, [new Keystroke(default, null!, "a")], path, [a], true, "no key, character a");
            Expect(km, [new Keystroke(default, null!, null)], path, [], false, "no key, no character");

            var disablers = new Keymap();
            disablers.Add(B("a", new NoAction()));
            Expect(disablers, [], [], [], false, "empty input against only a NoAction");
        });

        tests.Test("modifier equality and hash follow the five flags and keep the record hash value", () =>
        {
            // Equals and GetHashCode are written out by hand, so a sixth field has to be added to both.
            const System.Reflection.BindingFlags Fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic;
            Assert.Equal(5, typeof(Modifiers).GetFields(Fields).Length, "Modifiers has exactly the five flags Equals and GetHashCode compare");
            var all = new Modifiers[32];
            for (int i = 0; i < 32; i++) all[i] = new((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0, (i & 16) != 0);
            const int Factor = -1521134295;
            for (int i = 0; i < 32; i++)
            {
                int hash = unchecked(((((i & 1) * Factor + ((i >> 1) & 1)) * Factor + ((i >> 2) & 1)) * Factor + ((i >> 3) & 1)) * Factor + ((i >> 4) & 1));
                Assert.Equal(hash, all[i].GetHashCode(), $"hash of {all[i]}");
                for (int j = 0; j < 32; j++)
                {
                    bool same = i == j;
                    Assert.Equal(same, all[i].Equals(all[j]), $"{all[i]}.Equals({all[j]})");
                    Assert.Equal(same, all[i] == all[j], $"{all[i]} == {all[j]}");
                    Assert.Equal(!same, all[i] != all[j], $"{all[i]} != {all[j]}");
                    Assert.Equal(same, all[i].Equals((object)all[j]), $"{all[i]}.Equals((object){all[j]})");
                    Assert.Equal(same, EqualityComparer<Modifiers>.Default.Equals(all[i], all[j]), "default comparer");
                    Assert.Equal(same, (all[i] with { Alt = all[j].Alt }) == all[j] && all[i].Alt == all[j].Alt, "with keeps the other flags");
                }
                Assert.False(all[i].Equals((object?)null), "null");
                Assert.False(all[i].Equals((object)i), "another type");
            }
            Assert.Equal(32, new HashSet<Modifiers>(all).Count, "32 distinct values in a set");
            Assert.Equal(32, all.Select(m => m.GetHashCode()).Distinct().Count(), "32 distinct hashes");
            var k1 = new Keystroke(new Modifiers(Control: true, Shift: true), "a", "A");
            var k2 = new Keystroke(new Modifiers(Shift: true, Control: true), "a", "A");
            Assert.True(k1 == k2 && k1.GetHashCode() == k2.GetHashCode(), "keystroke equality goes through the modifiers");
            Assert.False(k1 == k2 with { Modifiers = k2.Modifiers with { Function = true } }, "fn differs");
        });

        tests.Test("keystroke matching agrees with the key, character and shift rule for every modifier set", () =>
        {
            string[] keys = ["a", "/", "?", "1", "!"];
            string?[] chars = [null, "", "a", "A", "/", "?", "!"];
            var mods = Enumerable.Range(0, 32).Select(i => new Modifiers((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0, (i & 16) != 0)).ToArray();
            var targets = (from m in mods from k in keys select new Keystroke(m, k)).ToArray();
            int matches = 0, checks = 0;
            foreach (var m in mods)
                foreach (var k in keys)
                    foreach (var c in chars)
                    {
                        var typed = new Keystroke(m, k, c);
                        foreach (var target in targets)
                        {
                            bool want = MatchesByRule(typed, target);
                            Assert.Equal(want, KeystrokeMatching.Matches(typed, target), $"{typed} ({c ?? "null"}) against {target}");
                            matches += want ? 1 : 0;
                            checks++;
                        }
                    }
            Assert.True(matches > 1000 && matches < checks, $"{matches} of {checks} pairs match");
        });

        tests.Test("seeded random keymaps give the same bindings and pending state as a full scan", () =>
        {
            var rng = new Random(20261209);
            int lookups = 0, complete = 0, several = 0, pending = 0, viaChar = 0, emptyResult = 0;
            for (int round = 0; round < 300; round++)
            {
                var km = new Keymap();
                var texts = new List<string>();
                for (int batch = 0, batches = rng.Next(1, 4); batch < batches; batch++)
                {
                    var add = Enumerable.Range(0, rng.Next(0, 25)).Select(_ => RandomBinding(rng, texts)).ToList();
                    if (rng.Next(2) == 0) km.Add(add); else foreach (var b in add) km.Add(b);
                    if (rng.Next(12) == 0) km.Clear();
                    for (int q = 0; q < 25; q++)
                    {
                        var input = RandomInput(rng, km.Bindings);
                        var path = Enumerable.Range(0, rng.Next(0, 5)).Select(_ => Levels[rng.Next(Levels.Length)]).ToList();
                        var (got, gotPending) = km.BindingsForInput(input, path);
                        var (want, wantPending) = FullScan(km.Bindings, input, path);
                        string label = $"round {round}, input [{string.Join(" ", input.Select(k => $"{k}/{k.KeyChar ?? "null"}"))}], " +
                            $"path [{string.Join(" > ", path)}], keymap:\n  {string.Join("\n  ", km.Bindings)}";
                        Assert.Equal(wantPending, gotPending, "pending: " + label);
                        Assert.True(want.Count == got.Count && want.Zip(got).All(p => ReferenceEquals(p.First, p.Second)),
                            $"want [{string.Join(", ", want)}], got [{string.Join(", ", got)}]: {label}");
                        lookups++;
                        if (want.Count > 0) complete++; else emptyResult++;
                        if (want.Count > 1) several++;
                        if (wantPending) pending++;
                        if (input.Count > 0 && want.Any(b => b.Keystrokes[0].Key != input[0].Key)) viaChar++;
                    }
                }
            }
            var coverage = $"{lookups} lookups, {complete} with bindings, {several} with several, {pending} pending, {viaChar} via the character, {emptyResult} empty";
            Console.WriteLine("keymap index coverage: " + coverage);
            Assert.True(complete > 1000 && several > 300 && pending > 300 && viaChar > 150 && emptyResult > 1000, "coverage: " + coverage);
        });

        tests.Test("a chord that stops matching replays its bound prefix, sends the unbound stroke to key listeners, then matches the rest", () =>
        {
            var log = new List<string>();
            FocusHandle fh = null!;
            var (cx, _) = Harness.Open((w, ctx) =>
            {
                fh ??= ctx.FocusHandle();
                return Div().KeyContext("Workspace").Child(Div().KeyContext("Editor").TrackFocus(fh).W(50).H(50)
                    .OnKeyDown((e, _, _) => log.Add("key " + e.Keystroke))
                    .OnAction<Alpha>((_, _, _) => log.Add("alpha")).OnAction<Beta>((_, _, _) => log.Add("beta"))
                    .OnAction<Gamma>((_, _, _) => log.Add("gamma")).OnAction<MoveBy>((m, _, _) => log.Add("move " + m.Lines)));
            });
            cx.Update(app => app.BindKeys(B("a", new Alpha(), "Editor"), B("a b c", new Beta(), "Editor"), B("x", new Gamma(), "Editor"),
                B("? g", new MoveBy(1), "Workspace"), B("ctrl-k ctrl-s", new MoveBy(2))));
            cx.Update(app => fh.Focus(cx.Window!)); cx.RunUntilParked();

            cx.SimulateKeystroke(Typed(default, "a", "a"));
            cx.SimulateKeystroke(Typed(default, "b", "b"));
            Assert.True(cx.Window!.HasPendingKeystrokes, "a b is a prefix of a b c");
            Assert.SequenceEqual(new[] { "a", "b" }, cx.Window!.PendingKeystrokeList.Select(k => k.Key));
            cx.SimulateKeystroke(Typed(default, "x", "x"));
            Assert.SequenceEqual(new[] { "alpha", "key b", "gamma" }, log, "replay a, b to listeners, then x");
            Assert.False(cx.Window!.HasPendingKeystrokes);

            log.Clear();
            cx.SimulateKeystroke(Typed(Shift, "/", "?"));
            Assert.True(cx.Window!.HasPendingKeystrokes, "? is a prefix of ? g");
            cx.SimulateKeystroke(Typed(default, "g", "g"));
            Assert.SequenceEqual(new[] { "move 1" }, log, "the chord's first stroke matched through its character");

            log.Clear();
            cx.SimulateKeystroke(Typed(new Modifiers(Control: true), "k"));
            cx.SimulateKeystroke(Typed(new Modifiers(Control: true), "s"));
            cx.SimulateKeystroke(Typed(new Modifiers(Control: true), "k"));
            cx.SimulateKeystroke(Typed(default, "x", "x"));
            Assert.SequenceEqual(new[] { "move 2", "key ctrl-k", "gamma" }, log, "global chord, then an unbound prefix replayed before x");
        });
    });

    // ---------------------------------------------------------------- the full scan the index must agree with

    static (List<KeyBinding> Bindings, bool Pending) FullScan(IReadOnlyList<KeyBinding> bindings, IReadOnlyList<Keystroke> input, IReadOnlyList<KeyContext> contexts)
    {
        var matched = new List<(int Depth, int Index, KeyBinding Binding)>();
        var pending = new List<(int Index, KeyBinding Binding)>();
        for (int i = bindings.Count - 1; i >= 0; i--)
        {
            var b = bindings[i];
            var match = ClassifyByRule(b, input);
            if (match == KeySequenceMatch.None) continue;
            int? depth = b.Predicate is null ? contexts.Count : b.Predicate.DepthOf(contexts);
            if (depth is null) continue;
            if (match == KeySequenceMatch.Complete) matched.Add((depth.Value, i, b));
            else pending.Add((i, b));
        }
        matched.Sort((x, y) => x.Depth != y.Depth ? y.Depth.CompareTo(x.Depth) : y.Index.CompareTo(x.Index));
        var result = new List<KeyBinding>();
        int? firstIndex = null;
        var unbinds = new List<KeyBinding>();
        foreach (var (_, ix, b) in matched)
        {
            if (b.Action is NoAction) break;
            if (b.Action is Unbind) { unbinds.Add(b); continue; }
            if (unbinds.Any(u => u.Action is Unbind un && un.ActionName == b.Action.Name && SameStrokes(u, b))) continue;
            result.Add(b);
            firstIndex ??= ix;
        }
        var pendingKeys = new HashSet<string>(StringComparer.Ordinal);
        for (int k = pending.Count - 1; k >= 0; k--)
        {
            var (ix, b) = pending[k];
            if (firstIndex is { } f && f > ix) continue;
            var key = string.Join(" ", b.Keystrokes);
            if (b.Action is NoAction or Unbind) pendingKeys.Remove(key);
            else pendingKeys.Add(key);
        }
        return (result, pendingKeys.Count > 0);
    }

    static bool SameStrokes(KeyBinding a, KeyBinding b) =>
        a.Keystrokes.Count == b.Keystrokes.Count && a.Keystrokes.Zip(b.Keystrokes).All(p => SameFlags(p.First.Modifiers, p.Second.Modifiers)
            && p.First.Key == p.Second.Key && p.First.KeyChar == p.Second.KeyChar);

    static KeySequenceMatch ClassifyByRule(KeyBinding b, IReadOnlyList<Keystroke> typed)
    {
        if (typed.Count > b.Keystrokes.Count) return KeySequenceMatch.None;
        for (int i = 0; i < typed.Count; i++) if (!MatchesByRule(typed[i], b.Keystrokes[i])) return KeySequenceMatch.None;
        return b.Keystrokes.Count > typed.Count ? KeySequenceMatch.Partial : KeySequenceMatch.Complete;
    }

    static bool SameFlags(Modifiers a, Modifiers b) =>
        a.Control == b.Control && a.Alt == b.Alt && a.Shift == b.Shift && a.Platform == b.Platform && a.Function == b.Function;

    // Equal key and modifiers, or the typed character equals a binding key without shift and the modifiers match with shift ignored.
    static bool MatchesByRule(Keystroke typed, Keystroke target) =>
        (SameFlags(typed.Modifiers, target.Modifiers) && string.Equals(typed.Key, target.Key, StringComparison.Ordinal))
        || (typed.KeyChar is { Length: > 0 } ch && ch == target.Key && !target.Modifiers.Shift && SameFlags(typed.Modifiers with { Shift = false }, target.Modifiers));

    // ---------------------------------------------------------------- random keymaps

    static readonly string[] Keys = ["a", "b", "g", "k", "A", "/", "?", "1", "!", "tab", "enter"];
    static readonly string[] Mods = ["", "", "", "ctrl-", "shift-", "alt-", "ctrl-shift-", "alt-shift-", "cmd-"];
    static readonly string?[] Contexts = [null, null, null, "Editor", "Pane", "Workspace", "Editor && mode == full", "!Terminal",
        "Workspace > Editor", "Pane || Terminal", "mode != vim", "Terminal", "Editor && !vim"];
    static readonly KeyContext[] Levels = new[] { "Workspace", "Pane", "Editor mode=full", "Editor", "Terminal", "Editor vim", "Picker" }
        .Select(KeyContext.Parse).ToArray();
    static readonly Dictionary<string, string> Unshifted = new() { ["?"] = "/", ["!"] = "1", ["A"] = "a" };
    static readonly string[] Chars = ["?", "!", "a", "A", "", "/", "g"];

    // A third of the bindings reuse the keystrokes of an earlier one in the same keymap, so precedence, NoAction and Unbind meet.
    static KeyBinding RandomBinding(Random rng, List<string> texts)
    {
        int strokes = rng.Next(10) switch { < 6 => 1, < 9 => 2, _ => 3 };
        var text = texts.Count > 0 && rng.Next(3) == 0 ? texts[rng.Next(texts.Count)]
            : string.Join(" ", Enumerable.Range(0, strokes).Select(_ => Mods[rng.Next(Mods.Length)] + Keys[rng.Next(Keys.Length)]));
        texts.Add(text);
        IAction action = rng.Next(20) switch
        {
            < 4 => new Alpha(),
            < 8 => new Beta(),
            < 11 => new Gamma(),
            < 14 => new MoveBy(rng.Next(3)),
            < 17 => new NoAction(),
            _ => new Unbind(rng.Next(3) switch { 0 => AlphaName, 1 => BetaName, _ => MoveName }),
        };
        return B(text, action, Contexts[rng.Next(Contexts.Length)]);
    }

    static List<Keystroke> RandomInput(Random rng, IReadOnlyList<KeyBinding> bindings)
    {
        // Mostly a prefix (or one stroke more) of an existing binding as a platform would report it, sometimes random strokes.
        if (bindings.Count > 0 && rng.Next(4) > 0)
        {
            var b = bindings[rng.Next(bindings.Count)];
            int count = Math.Min(rng.Next(1, b.Keystrokes.Count + 2), 4);
            return Enumerable.Range(0, count).Select(i => i < b.Keystrokes.Count ? AsTyped(rng, b.Keystrokes[i]) : RandomStroke(rng)).ToList();
        }
        return Enumerable.Range(0, rng.Next(0, 4)).Select(_ => RandomStroke(rng)).ToList();
    }

    static Keystroke AsTyped(Random rng, Keystroke target)
    {
        if (Unshifted.TryGetValue(target.Key, out var key) && !target.Modifiers.Shift && rng.Next(2) == 0)
            return new Keystroke(target.Modifiers with { Shift = true }, key, target.Key);
        return new Keystroke(target.Modifiers, target.Key, rng.Next(2) == 0 ? null : target.Key);
    }

    static Keystroke RandomStroke(Random rng)
    {
        var mods = new Modifiers(rng.Next(4) == 0, rng.Next(5) == 0, rng.Next(3) == 0, rng.Next(6) == 0, rng.Next(10) == 0);
        var key = Keys[rng.Next(Keys.Length)];
        string? ch = rng.Next(4) switch { 0 => null, 1 => key, _ => Chars[rng.Next(Chars.Length)] };
        return new Keystroke(mods, key, ch);
    }
}
