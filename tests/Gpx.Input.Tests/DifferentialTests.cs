using Gpx;
using Gpx.Testing;

namespace Gpx.Input.Tests;

// Differential tests: an optimized path against a plain reference written here, on generated inputs and operation sequences.
static class DifferentialTests
{
    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        // Keymap.BindingsForInputCore visits only the first-key buckets of its index (rebuilt after Version or Count changes).
        // The reference keeps its own binding list and scans all of it with the matching rule written out.
        tests.Test("keymap: lookups after random Add, AddRange, Clear and same-count reload sequences equal a full scan of a plain binding list", () =>
            Prop.ForAll(g => g.List(1, 40, NextKeymapOp), ops =>
            {
                var km = new Keymap();
                var model = new List<KeyBinding>();
                for (int step = 0; step < ops.Count; step++)
                {
                    switch (ops[step])
                    {
                        case AddOne a: km.Add(a.Binding); model.Add(a.Binding); break;
                        case AddMany a: km.Add(a.Bindings); model.AddRange(a.Bindings); break;
                        case ClearAll: km.Clear(); model.Clear(); break;
                        case Reload r:
                        {
                            // Clear and add the same bindings rotated: the count stays, only Version tells the index it is stale.
                            int n = model.Count, shift = n == 0 ? 0 : r.Rotate % n;
                            var rotated = model.Skip(shift).Concat(model.Take(shift)).ToList();
                            km.Clear(); km.Add(rotated);
                            model.Clear(); model.AddRange(rotated);
                            break;
                        }
                        case Lookup q:
                        {
                            var input = TypedInput(new Gen(q.Seed), model);
                            var (got, gotPending) = km.BindingsForInput(input, q.Path);
                            var (want, wantPending) = ReferenceLookup(model, input, q.Path);
                            string at = $"step {step} [{string.Join(" ", input.Select(k => $"{k}/{k.KeyChar ?? "null"}"))}] " +
                                $"in [{string.Join(" > ", q.Path)}], bindings [{string.Join("; ", model)}]";
                            Assert.Equal(wantPending, gotPending, at + ": pending");
                            Assert.True(want.Count == got.Count && want.Zip(got).All(p => ReferenceEquals(p.First, p.Second)),
                                $"{at}: want [{string.Join(", ", want)}], got [{string.Join(", ", got)}]");
                            break;
                        }
                    }
                    Assert.True(km.Bindings.SequenceEqual(model), $"step {step}: Bindings differ from the model");
                }
            }, cases: 300));
    });

    // ---------------------------------------------------------------- keymap

    abstract record KeymapOp;
    sealed record AddOne(KeyBinding Binding) : KeymapOp { public override string ToString() => $"Add({Binding})"; }
    sealed record AddMany(List<KeyBinding> Bindings) : KeymapOp { public override string ToString() => $"Add[{string.Join(", ", Bindings)}]"; }
    sealed record ClearAll : KeymapOp { public override string ToString() => "Clear"; }
    sealed record Reload(int Rotate) : KeymapOp { public override string ToString() => $"Reload(rotate {Rotate})"; }
    // The typed input is drawn from Seed when the lookup runs, mostly as a prefix (or one stroke more) of a binding then present.
    sealed record Lookup(ulong Seed, List<KeyContext> Path) : KeymapOp
    {
        public override string ToString() => $"Lookup(seed {Seed:x}, [{string.Join(" > ", Path)}])";
    }

    static readonly string[] Keys = ["a", "b", "k", "A", "/", "?", "1", "!", "tab"];
    static readonly string[] Mods = ["", "", "ctrl-", "shift-", "alt-", "ctrl-shift-", "alt-shift-", "cmd-"];
    static readonly string?[] Predicates = [null, null, "Editor", "Pane", "Workspace", "Editor && mode == full", "!Terminal",
        "Workspace > Editor", "Pane || Terminal", "Terminal"];
    static readonly string[] Levels = ["Workspace", "Pane", "Editor mode=full", "Editor", "Terminal"];
    static readonly string[] Shifted = ["?", "!", "A"], Unshifted = ["/", "1", "a"];

    static KeymapOp NextKeymapOp(Gen g) => g.Int(0, 19) switch
    {
        < 6 => new AddOne(Binding(g)),
        < 8 => new AddMany(g.List(0, 6, Binding)),
        8 => new ClearAll(),
        < 11 => new Reload(g.Int(1, 50)),
        _ => new Lookup(g.NextULong(), g.List(0, 4, g => KeyContext.Parse(g.Pick(Levels)))),
    };

    static KeyBinding Binding(Gen g)
    {
        var text = string.Join(" ", g.List(1, 3, g => g.Pick(Mods) + g.Pick(Keys)));
        IAction action = g.Int(0, 9) switch
        {
            < 3 => new Alpha(),
            < 5 => new Beta(),
            < 7 => new MoveBy(g.Int(0, 1)),
            < 9 => new NoAction(),
            _ => new Unbind(g.Bool() ? ((IAction)new Alpha()).Name : ((IAction)new MoveBy(0)).Name),
        };
        return new KeyBinding(text, action, g.Pick(Predicates), secondaryIsPlatform: false);
    }

    // Strokes as a platform reports them: a key with or without its character, or a shifted key whose character is the bound key.
    static List<Keystroke> TypedInput(Gen g, List<KeyBinding> bindings)
    {
        if (bindings.Count == 0 || g.Int(0, 3) == 0) return g.List(0, 3, g => AsTyped(g, new Keystroke(
            new Modifiers(g.Chance(0.3), g.Chance(0.2), g.Chance(0.3), g.Chance(0.1)), g.Pick(Keys), null)));
        var strokes = bindings[g.Int(0, bindings.Count - 1)].Keystrokes;
        int count = Math.Min(g.Int(1, strokes.Count + 1), 4);
        return Enumerable.Range(0, count).Select(i => AsTyped(g, i < strokes.Count ? strokes[i] : new Keystroke(default, g.Pick(Keys), null))).ToList();
    }

    static Keystroke AsTyped(Gen g, Keystroke bound)
    {
        int shifted = Array.IndexOf(Shifted, bound.Key);
        if (shifted >= 0 && !bound.Modifiers.Shift && g.Bool()) return new Keystroke(bound.Modifiers with { Shift = true }, Unshifted[shifted], bound.Key);
        return new Keystroke(bound.Modifiers, bound.Key, g.Int(0, 3) switch { 0 => null, 1 => bound.Key, 2 => g.Pick(Shifted), _ => "" });
    }

    static bool SameFlags(Modifiers a, Modifiers b) =>
        a.Control == b.Control && a.Alt == b.Alt && a.Shift == b.Shift && a.Platform == b.Platform && a.Function == b.Function;

    static bool StrokeMatches(Keystroke typed, Keystroke bound) =>
        (SameFlags(typed.Modifiers, bound.Modifiers) && typed.Key == bound.Key)
        || (!string.IsNullOrEmpty(typed.KeyChar) && typed.KeyChar == bound.Key && !bound.Modifiers.Shift
            && SameFlags(typed.Modifiers with { Shift = false }, bound.Modifiers));

    static bool SameStrokes(KeyBinding a, KeyBinding b) => a.Keystrokes.Count == b.Keystrokes.Count
        && a.Keystrokes.Zip(b.Keystrokes).All(p => SameFlags(p.First.Modifiers, p.Second.Modifiers) && p.First.Key == p.Second.Key);

    // GPUI's resolution written plainly over every binding: deepest context first, then newest; NoAction stops, Unbind removes the
    // named action on the same keystrokes; a chord pends unless a newer complete match exists or a newer disabler cancels it.
    static (List<KeyBinding>, bool) ReferenceLookup(List<KeyBinding> bindings, List<Keystroke> input, List<KeyContext> path)
    {
        var complete = new List<(int Depth, int Index)>();
        var partial = new List<int>();
        for (int i = 0; i < bindings.Count; i++)
        {
            var b = bindings[i];
            if (input.Count > b.Keystrokes.Count) continue;
            bool all = true;
            for (int s = 0; s < input.Count && all; s++) all = StrokeMatches(input[s], b.Keystrokes[s]);
            if (!all) continue;
            int? depth = b.Predicate is null ? path.Count : b.Predicate.DepthOf(path);
            if (depth is null) continue;
            if (input.Count == b.Keystrokes.Count) complete.Add((depth.Value, i)); else partial.Add(i);
        }
        var ordered = complete.OrderByDescending(m => m.Depth).ThenByDescending(m => m.Index).ToList();
        var result = new List<KeyBinding>();
        var unbinds = new List<KeyBinding>();
        int newestResult = -1;
        foreach (var (_, i) in ordered)
        {
            var b = bindings[i];
            if (b.Action is NoAction) break;
            if (b.Action is Unbind) { unbinds.Add(b); continue; }
            if (unbinds.Any(u => ((Unbind)u.Action).ActionName == b.Action.Name && SameStrokes(u, b))) continue;
            if (result.Count == 0) newestResult = i;
            result.Add(b);
        }
        var pendingTexts = new HashSet<string>();
        foreach (int i in partial)   // oldest first, so a newer disabler removes an older chord's text
        {
            if (newestResult > i) continue;
            var text = string.Join(" ", bindings[i].Keystrokes);
            if (bindings[i].Action is NoAction or Unbind) pendingTexts.Remove(text); else pendingTexts.Add(text);
        }
        return (result, pendingTexts.Count > 0);
    }
}
