using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: Window.ResolveDivBaseStyle returns a shared Style from a per-window bucket cache, the previous frame's style or the
// last resolved one whenever Style.MatchesBase says it equals what refining a default Style gives. The reference refines a new Style
// every time and compares every public property by reflection, so a field the generated match code leaves out shows up here.
static class DifferentialStyleTests
{
    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("div style cache: random refinements, in-place edits and previous styles resolve to what a fresh Style.Refine gives", () =>
        {
            using var cx = TestAppContext.New(new Size(40, 30));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(10))).Window;
            Prop.ForAll(g => g.List(1, 60, NextOp), ops =>
            {
                var divs = new List<(StyleRefinement Refinement, Style? Last)>();
                var handed = new List<(Style Style, string Snapshot)>();
                void Check(int step, int div, int previousChoice)
                {
                    int i = div % divs.Count;
                    var (r, last) = divs[i];
                    var previous = previousChoice switch { 0 => null, 1 => last, _ => handed.Count > 0 ? handed[div % handed.Count].Style : null };
                    var got = window.ResolveDivBaseStyle(r, previous);
                    var want = new Style().Refine(r);
                    if (Describe(want) is var w && Describe(got) is var a && w != a)
                        Assert.Fail($"step {step}, div {i}: cached style differs from a fresh one\n  want {w}\n  got  {a}");
                    divs[i] = (r, got);
                    handed.Add((got, a));
                }
                for (int step = 0; step < ops.Count; step++)
                {
                    switch (ops[step])
                    {
                        case NewDiv n:
                        {
                            var r = new StyleRefinement();
                            foreach (var set in n.Sets) set.Apply(r);
                            divs.Add((r, null));
                            break;
                        }
                        case Edit e when divs.Count > 0:
                            e.Set.Apply(divs[e.Div % divs.Count].Refinement);
                            if (e.ThenResolve) Check(step, e.Div, 1);
                            break;
                        case Resolve q when divs.Count > 0:
                            Check(step, q.Div, q.Previous);
                            break;
                    }
                }
                // Shared styles are handed to many divs: none may change after it was handed out.
                foreach (var (style, snapshot) in handed)
                    Assert.Equal(snapshot, Describe(style), "a style handed out earlier changed afterwards");
            }, cases: 150);
        });

        // StyleRefinement and its TextStyleRefinement keep their rarely set fields in lazily created objects that Clone copies and
        // Refine fills: a model of the last value set per property must read back from every refinement, whichever refinement or
        // clone was written.
        tests.Test("style refinement storage: random sets, clears, clones and refines read back what a per-property model holds", () =>
        {
            Prop.ForAll(g => g.List(1, 80, NextStorageOp), ops =>
            {
                var refinements = new List<(StyleRefinement R, Dictionary<string, object?> Model)> { (new(), new()) };
                for (int step = 0; step < ops.Count; step++)
                {
                    var (kind, a, b, set) = ops[step];
                    var (ra, ma) = refinements[a % refinements.Count];
                    switch (kind)
                    {
                        case 0:
                            set!.Apply(ra);
                            ma[Key(set.Property, set.OnText)] = set.Value;
                            break;
                        case 1:
                            refinements.Add((ra.Clone(), new(ma)));
                            break;
                        case 2:
                            var (rb, mb) = refinements[b % refinements.Count];
                            ra.Refine(rb);
                            foreach (var (name, value) in mb) if (value is not null) ma[name] = value;
                            break;
                    }
                    foreach (var (r, model) in refinements)
                    {
                        foreach (var p in StyleProps) Check(step, kind, Key(p, false), p.GetValue(r), model);
                        foreach (var p in TextProps) Check(step, kind, Key(p, true), r.TextOrNull is { } t ? p.GetValue(t) : null, model);
                    }
                }
            }, cases: 150);
        });
    });

    static string Key(PropertyInfo p, bool onText) => onText ? "Text." + p.Name : p.Name;

    static void Check(int step, int kind, string key, object? value, Dictionary<string, object?> model)
    {
        var want = Show(model.GetValueOrDefault(key));
        var got = Show(value);
        if (want != got) Assert.Fail($"step {step} ({kind}): {key} reads {got}, the model holds {want}");
    }

    // 0: set or clear one style or text field, 1: clone, 2: refine with another refinement.
    static (int Kind, int A, int B, Set? Set) NextStorageOp(Gen g)
    {
        int kind = g.Int(0, 9) switch { < 6 => 0, < 8 => 1, _ => 2 };
        Set? set = null;
        if (kind == 0)
        {
            bool text = g.Chance(0.3);
            var p = g.Pick(text ? TextProps : StyleProps);
            set = new Set(p, text, g.Chance(0.2) ? null : Value(g, Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType));
        }
        return (kind, g.Int(0, 99), g.Int(0, 99), set);
    }

    // ---------------------------------------------------------------- operations

    abstract record Op;
    sealed record NewDiv(List<Set> Sets) : Op { public override string ToString() => $"New[{string.Join(", ", Sets)}]"; }
    // ThenResolve: the div restyles one field and resolves at once with its last style as the previous one.
    sealed record Edit(int Div, Set Set, bool ThenResolve) : Op
    {
        public override string ToString() => $"Edit(div {Div}, {Set}{(ThenResolve ? ", resolve" : "")})";
    }
    sealed record Resolve(int Div, int Previous) : Op { public override string ToString() => $"Resolve(div {Div}, previous {Previous})"; }

    // One property assignment on a refinement, or on its text refinement.
    sealed record Set(PropertyInfo Property, bool OnText, object? Value)
    {
        public void Apply(StyleRefinement r) => Property.SetValue(OnText ? r.Text : r, Value);
        public override string ToString() => $"{(OnText ? "Text." : "")}{Property.Name}={Show(Value)}";
    }

    static readonly PropertyInfo[] StyleProps = Settable(typeof(StyleRefinement)).Where(p => p.Name != nameof(StyleRefinement.Text)).ToArray();
    static readonly PropertyInfo[] TextProps = Settable(typeof(TextStyleRefinement));

    static PropertyInfo[] Settable([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0).OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();

    static Op NextOp(Gen g) => g.Int(0, 9) switch
    {
        < 2 => new NewDiv(g.List(0, 5, NextSet)),
        < 5 => new Edit(g.Int(0, 99), NextSet(g), g.Bool()),
        _ => new Resolve(g.Int(0, 99), g.Int(0, 2)),
    };

    static Set NextSet(Gen g)
    {
        bool text = g.Chance(0.25);
        // The shadow list is matched by reference, unlike every other field: give it a fifth of the style assignments.
        var p = !text && g.Chance(0.2) ? typeof(StyleRefinement).GetProperty(nameof(StyleRefinement.BoxShadows))! : g.Pick(text ? TextProps : StyleProps);
        // A fifth of the assignments clear the field again.
        return new Set(p, text, g.Chance(0.2) ? null : Value(g, Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType));
    }

    // Few distinct values per type, so refinements collide in the cache and differ in one field from a cached style.
    static readonly Rgba[] Colors = [Rgba.Black, Rgba.White, Rgba.FromRgb(0x336699), new Rgba(1, 0, 0, 0.5f)];
    static readonly IReadOnlyList<BoxShadow> SharedShadows = [new BoxShadow(Rgba.Black, new Point(0, 1), 2)];

    static object Value(Gen g, Type t)
    {
        if (t.IsEnum) { var values = Enum.GetValuesAsUnderlyingType(t); return Enum.ToObject(t, values.GetValue(g.Int(0, values.Length - 1))!); }
        if (t == typeof(Length)) return g.Int(0, 4) switch { 0 => Length.Auto, 1 => Length.Zero, 2 => Length.Px(g.Pick(1f, 2.5f, 10f)), 3 => Length.Rems(g.Pick(0.5f, 1f)), _ => Length.Fraction(g.Pick(0.5f, 1f)) };
        if (t == typeof(float)) return g.Pick(0f, 0.5f, 1f, 2f);
        if (t == typeof(bool)) return g.Bool();
        if (t == typeof(int)) return g.Int(0, 3);
        if (t == typeof(string)) return g.Pick("Inter", "Mono");
        if (t == typeof(Rgba)) return g.Pick(Colors);
        if (t == typeof(FontWeight)) return new FontWeight(g.Pick(400f, 700f));
        if (t == typeof(Background)) return Background.Solid(g.Pick(Colors));
        if (t == typeof(GridTemplate)) return new GridTemplate((ushort)g.Int(1, 3), g.Pick(GridTemplateMinSize.Zero, GridTemplateMinSize.MinContent));
        if (t == typeof(GridLocation)) return g.Bool() ? GridLocation.Auto : new GridLocation(new GridLine(GridPlacement.Span((ushort)g.Int(1, 2)), GridPlacement.Auto), GridLine.Auto);
        if (t == typeof(UnderlineStyle)) return new UnderlineStyle(g.Pick(1f, 2f), g.Bool() ? null : g.Pick(Colors), g.Bool());
        if (t == typeof(StrikethroughStyle)) return new StrikethroughStyle(g.Pick(1f, 2f), g.Bool() ? null : g.Pick(Colors));
        if (t == typeof(FontFeatures)) return g.Bool() ? FontFeatures.Empty : new FontFeatures(("liga", (uint)g.Int(0, 1)));
        if (t == typeof(FontFallbacks)) return new FontFallbacks(g.Pick("Noto", "Emoji"));
        if (t == typeof(TextOverflow)) return new TextOverflow(g.Pick("…", "..."));
        if (t == typeof(IReadOnlyList<BoxShadow>))
            return g.Int(0, 2) switch { 0 => SharedShadows, 1 => new[] { new BoxShadow(g.Pick(Colors), new Point(0, 2), 4) }, _ => Array.Empty<BoxShadow>() };
        throw new InvalidOperationException($"no generator for {t}: add one so the new style field is covered");
    }

    // ---------------------------------------------------------------- reference comparison

    // Every public property of the style and of its text refinement, by value (lists by their items).
    static string Describe(Style s)
    {
        var parts = new List<string>();
        foreach (var p in typeof(Style).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0) continue;
            if (p.Name == nameof(Style.Text))
                foreach (var tp in TextProps) parts.Add($"Text.{tp.Name}={Show(tp.GetValue(s.Text))}");
            else parts.Add($"{p.Name}={Show(p.GetValue(s))}");
        }
        return string.Join(" ", parts);
    }

    static string Show(object? v) => v switch
    {
        null => "null",
        IReadOnlyList<BoxShadow> list => "[" + string.Join(", ", list) + "]",
        FontFallbacks f => "fallbacks(" + string.Join(",", f.Families) + ")",
        _ => v.ToString() ?? "",
    };
}
