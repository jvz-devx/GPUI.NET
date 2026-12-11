using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>
/// Invariants of flex and grid track sizing (R13-INV2 sweep of LayoutEngine.ResolveFlexible, SizeFlexTracks, StretchAutoTracks).
/// The flex oracle is a direct transcription of CSS Flexbox 1 §9.7 "Resolving Flexible Lengths"; the grid oracles follow CSS Grid 1
/// §11.7 "Expand Flexible Tracks" (W3C TR numbering) for this engine's tracks (repeat(n, minmax(0 | min-content | max-content, 1fr)) plus auto tracks).
/// </summary>
static class InvariantLayoutProperties
{
    // Layout is rounded to device pixels; at this scale a pixel is 1/64 px, so rounding moves an edge by at most 1/128 px.
    const float Scale = 64, Eps = 0.05f;

    internal record struct FlexItem(float Basis, float Min, float Max, float Grow, float Shrink, float Margin);

    /// <summary>CSS Flexbox 1 §9.7 for one line of items with a definite flex base size and definite min/max. Sizes are border
    /// boxes; paddingBorder[k] (default 0) is item k's main padding + border: the flex base size is at least that (a border box
    /// holds its padding + border), and step 4c takes it off the flex base size to weight flex-shrink by the inner base size.</summary>
    internal static float[] SpecFlex(float container, float gap, FlexItem[] items, float[]? paddingBorder = null)
    {
        if (paddingBorder is not null) items = [.. items.Select((it, k) => it with { Basis = MathF.Max(it.Basis, paddingBorder[k]) })];
        float Inner(int k) => MathF.Max(0, items[k].Basis - (paddingBorder?[k] ?? 0));
        int n = items.Length;
        float gaps = gap * Math.Max(0, n - 1);
        var max = items.Select(i => MathF.Max(i.Max, i.Min)).ToArray();   // min wins over max (CSS 2 §10.4)
        var hypo = items.Select((i, k) => MathF.Max(i.Min, MathF.Min(i.Basis, max[k]))).ToArray();
        // 1. used flex factor
        bool growing = gaps + items.Select((i, k) => hypo[k] + i.Margin).Sum() < container;
        float Factor(int k) => growing ? items[k].Grow : items[k].Shrink;
        // 2. size inflexible items
        var target = hypo.ToArray();
        var frozen = new bool[n];
        for (int k = 0; k < n; k++)
            frozen[k] = Factor(k) == 0 || (growing && items[k].Basis > hypo[k]) || (!growing && items[k].Basis < hypo[k]);
        // 3. initial free space: frozen items count their outer target size, the others their outer flex base size
        float Used() { float u = gaps; for (int k = 0; k < n; k++) u += (frozen[k] ? target[k] : items[k].Basis) + items[k].Margin; return u; }
        float initialFree = container - Used();
        // 4. loop
        for (int guard = 0; guard <= n && frozen.Any(f => !f); guard++)
        {
            float free = container - Used();
            float sumFactor = 0, sumScaled = 0;
            for (int k = 0; k < n; k++) if (!frozen[k]) { sumFactor += Factor(k); sumScaled += items[k].Shrink * Inner(k); }
            if (sumFactor < 1 && MathF.Abs(initialFree * sumFactor) < MathF.Abs(free)) free = initialFree * sumFactor;
            var raw = new float[n];
            float total = 0;
            for (int k = 0; k < n; k++)
            {
                if (frozen[k]) continue;
                raw[k] = items[k].Basis;
                if (free != 0 && growing && sumFactor > 0) raw[k] += free * items[k].Grow / sumFactor;
                else if (free != 0 && !growing && sumScaled > 0) raw[k] += free * (items[k].Shrink * Inner(k)) / sumScaled;
                target[k] = MathF.Max(0, MathF.Max(items[k].Min, MathF.Min(raw[k], max[k])));
                total += target[k] - raw[k];
            }
            for (int k = 0; k < n; k++)
                if (!frozen[k]) frozen[k] = total == 0 || (total > 0 && target[k] > raw[k]) || (total < 0 && target[k] < raw[k]);
        }
        return target;
    }

    internal static float[] EngineFlex(float container, float gap, FlexItem[] items, AvailableSize? available = null) =>
        EngineFlexBoxes(container, gap, items, null, available).Select(b => b.Width).ToArray();

    /// <summary>Border boxes of a row of items; padding[i] is put on both sides of item i (its padding + border is 2 * padding[i]).</summary>
    internal static Bounds[] EngineFlexBoxes(float container, float gap, FlexItem[] items, float[]? padding, AvailableSize? available = null)
    {
        var engine = new LayoutEngine();
        var ids = items.Select((i, k) => engine.RequestLayout(new Style
        {
            Width = Length.Px(i.Basis), MinWidth = Length.Px(i.Min), MaxWidth = float.IsFinite(i.Max) ? Length.Px(i.Max) : Length.Auto,
            FlexGrow = i.Grow, FlexShrink = i.Shrink, MarginLeft = Length.Px(i.Margin), Height = Length.Px(10),
            PaddingLeft = Length.Px(padding?[k] ?? 0), PaddingRight = Length.Px(padding?[k] ?? 0),
        }, 16, [])).ToArray();
        var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = Length.Px(container), Height = Length.Px(40), GapX = Length.Px(gap) }, 16, ids);
        engine.ComputeLayout(root, available ?? AvailableSize.MaxContent, Scale);
        return ids.Select(engine.LayoutBounds).ToArray();
    }

    internal static FlexItem NextItem(Gen g) => new(
        Basis: g.Chance(0.15) ? 0 : g.Float(0, 300),
        Min: g.Chance(0.3) ? g.Float(0, 200) : 0,
        Max: g.Chance(0.3) ? g.Float(0, 300) : float.PositiveInfinity,
        Grow: g.Chance(0.5) ? g.Pick(0f, 0.25f, 0.5f, 1f, 2f) : g.Float(0, 3),
        Shrink: g.Chance(0.5) ? g.Pick(0f, 0.25f, 0.5f, 1f, 2f) : g.Float(0, 3),
        Margin: g.Chance(0.2) ? g.Float(0, 20) : 0);

    internal static string Show(float container, float gap, FlexItem[] items) =>
        $"container {container}, gap {gap}, items [{string.Join("; ", items.Select(i => $"basis {i.Basis} min {i.Min} max {i.Max} grow {i.Grow} shrink {i.Shrink} margin {i.Margin}"))}]";

    /// <summary>Track widths of a grid with n explicit columns, read from one stretched (width auto) item per column.</summary>
    internal static float[] GridTracks(int n, GridTemplateMinSize kind, float? width, float gap, float[] contentWidths, AvailableSize available,
        float? minWidth = null, float? maxWidth = null)
    {
        var engine = new LayoutEngine();
        var children = new List<LayoutId>();
        for (int c = 0; c < n; c++)   // row 1: fixed-width items give the content contributions
            children.Add(engine.RequestLayout(new Style { Width = Length.Px(contentWidths[c]), Height = Length.Px(5) }, 16, []));
        var probes = Enumerable.Range(0, n).Select(_ => engine.RequestLayout(new Style { Height = Length.Px(5) }, 16, [])).ToArray();
        children.AddRange(probes);
        var root = engine.RequestLayout(new Style
        {
            Display = Display.Grid, GridCols = new GridTemplate((ushort)n, kind), GapX = Length.Px(gap),
            Width = width is { } w ? Length.Px(w) : Length.Auto,
            MinWidth = minWidth is { } mn ? Length.Px(mn) : Length.Auto, MaxWidth = maxWidth is { } mx ? Length.Px(mx) : Length.Auto,
        }, 16, children);
        engine.ComputeLayout(root, available, Scale);
        return probes.Select(id => engine.LayoutBounds(id).Width).ToArray();
    }

    public static void Register(TestRegistry tests) => tests.Group("invariant", t =>
    {
        t.Test("flex: sizes are finite, non-negative and inside [min, max]; unclamped lines fill the container exactly", () =>
            Prop.ForAll(g => (Container: g.Chance(0.2) ? g.Pick(0f, 1e-3f, 1e6f) : g.Float(0, 600), Gap: g.Chance(0.3) ? g.Float(0, 20) : 0f,
                Items: g.List(1, 5, g => NextItem(g) with { Basis = g.Chance(0.1) ? g.Pick(0f, 1e6f) : g.Float(0, 300) }).ToArray()), c =>
            {
                var got = EngineFlex(c.Container, c.Gap, c.Items);
                string what = Show(c.Container, c.Gap, c.Items) + $": engine [{string.Join(", ", got)}]";
                for (int k = 0; k < got.Length; k++)
                {
                    var it = c.Items[k];
                    Assert.True(float.IsFinite(got[k]) && got[k] >= 0, $"item {k} size {got[k]}: " + what);
                    Assert.True(got[k] >= it.Min - Eps && got[k] <= MathF.Max(it.Max, it.Min) + Eps * MathF.Max(1, got[k] / 1000), $"item {k} outside [min, max]: " + what);
                }
                // With no min/max in play, every factor positive and the factor sums at least 1, the line is exactly the container.
                if (c.Items.All(i => i.Min == 0 && float.IsPositiveInfinity(i.Max) && i.Grow >= 1 && i.Shrink >= 1 && i.Basis > 0))
                {
                    float sum = got.Sum() + c.Items.Sum(i => i.Margin) + c.Gap * (got.Length - 1);
                    float hypo = c.Items.Sum(i => i.Basis + i.Margin) + c.Gap * (got.Length - 1);
                    bool shrinkPastZero = hypo > c.Container && c.Container < c.Items.Sum(i => i.Margin) + c.Gap * (got.Length - 1);
                    // float: a 1e6 px basis minus the overflow keeps ~0.06 px steps (one ulp at 1e6), so allow a few ulps of the largest term
                    float tol = Eps + 4e-7f * MathF.Max(c.Container, c.Items.Max(i => i.Basis));
                    if (!shrinkPastZero) Assert.Near(c.Container, sum, tol, "line fills the container: " + what);
                }
            }, cases: 300));

        t.Test("flex: in a single-line row no item gets smaller when the container gets wider", () =>
            Prop.ForAll(g => (Container: g.Float(0, 600), More: g.Float(0, 200), Gap: g.Chance(0.3) ? g.Float(0, 20) : 0f, Items: g.List(1, 5, NextItem).ToArray()), c =>
            {
                var a = EngineFlex(c.Container, c.Gap, c.Items);
                var b = EngineFlex(c.Container + c.More, c.Gap, c.Items);
                for (int k = 0; k < a.Length; k++)
                    Assert.True(b[k] >= a[k] - Eps, $"item {k}: {a[k]} at {c.Container}, {b[k]} at {c.Container + c.More}; {Show(c.Container, c.Gap, c.Items)}");
            }, cases: 300));

        t.Test("grid: minmax(0, 1fr) columns split the definite width minus gaps equally, never below zero", () =>
            Prop.ForAll(g => (N: g.Int(1, 6), Width: g.Chance(0.1) ? g.Pick(0f, 1e6f) : g.Float(0, 800), Gap: g.Chance(0.5) ? g.Float(0, 60) : 0f,
                Content: g.List(6, 6, g => g.Float(0, 400)).ToArray()), c =>
            {
                var tracks = GridTracks(c.N, GridTemplateMinSize.Zero, c.Width, c.Gap, c.Content, AvailableSize.MaxContent);
                float want = MathF.Max(0, (c.Width - c.Gap * (c.N - 1)) / c.N);
                foreach (var w in tracks) Assert.Near(want, w, Eps * MathF.Max(1, want / 1000), $"{c.N} columns in {c.Width} px, gap {c.Gap}: [{string.Join(", ", tracks)}]");
            }, cases: 200));

        t.Test("grid: minmax(min-content, 1fr) columns keep their content and fill the definite width when the content fits (find the size of an fr)", () =>
            Prop.ForAll(g => (N: g.Int(1, 5), Width: g.Float(0, 800), Gap: g.Chance(0.5) ? g.Float(0, 30) : 0f, Content: g.List(6, 6, g => g.Float(0, 300)).ToArray()), c =>
            {
                var tracks = GridTracks(c.N, GridTemplateMinSize.MinContent, c.Width, c.Gap, c.Content, AvailableSize.MaxContent);
                float space = c.Width - c.Gap * (c.N - 1);
                // CSS Grid 1 §11.7.1: an fr is the leftover space over the flexible tracks; a track whose base exceeds it keeps its base.
                var flexible = Enumerable.Range(0, c.N).ToList();
                float fr = 0;
                while (true)
                {
                    float leftover = space - Enumerable.Range(0, c.N).Where(k => !flexible.Contains(k)).Sum(k => c.Content[k]);
                    fr = flexible.Count == 0 ? 0 : MathF.Max(0, leftover / flexible.Count);
                    var over = flexible.Where(k => c.Content[k] > fr).ToList();
                    if (over.Count == 0) break;
                    flexible.RemoveAll(over.Contains);
                }
                string what = $"{c.N} columns in {c.Width} px, gap {c.Gap}, content [{string.Join(", ", c.Content.Take(c.N))}]: [{string.Join(", ", tracks)}]";
                for (int k = 0; k < c.N; k++)
                {
                    Assert.True(tracks[k] >= c.Content[k] - Eps, $"column {k} below its content: " + what);
                    Assert.Near(MathF.Max(c.Content[k], fr), tracks[k], Eps, $"column {k}: " + what);
                }
                if (c.Content.Take(c.N).Sum() <= space) Assert.Near(space, tracks.Sum(), Eps, "columns fill the width: " + what);
            }, cases: 200));

        t.Test("grid: under max-content sizing every 1fr column gets the largest max-content contribution", () =>
            Prop.ForAll(g => (N: g.Int(1, 5), Gap: g.Chance(0.5) ? g.Float(0, 30) : 0f, Content: g.List(6, 6, g => g.Float(0, 300)).ToArray()), c =>
            {
                var tracks = GridTracks(c.N, GridTemplateMinSize.Zero, null, c.Gap, c.Content, AvailableSize.MaxContent);
                float want = c.Content.Take(c.N).Max();
                foreach (var w in tracks) Assert.Near(want, w, Eps, $"content [{string.Join(", ", c.Content.Take(c.N))}]: [{string.Join(", ", tracks)}]");
            }, cases: 150));

        t.Test("grid: columns never shrink when the definite width grows", () =>
            Prop.ForAll(g => (N: g.Int(1, 5), Kind: g.Pick(GridTemplateMinSize.Zero, GridTemplateMinSize.MinContent, GridTemplateMinSize.MaxContent),
                Width: g.Float(0, 600), More: g.Float(0, 300), Gap: g.Chance(0.5) ? g.Float(0, 30) : 0f, Content: g.List(6, 6, g => g.Float(0, 300)).ToArray()), c =>
            {
                var a = GridTracks(c.N, c.Kind, c.Width, c.Gap, c.Content, AvailableSize.MaxContent);
                var b = GridTracks(c.N, c.Kind, c.Width + c.More, c.Gap, c.Content, AvailableSize.MaxContent);
                for (int k = 0; k < c.N; k++)
                    Assert.True(b[k] >= a[k] - Eps, $"{c.Kind} column {k}: {a[k]} at {c.Width}, {b[k]} at {c.Width + c.More}");
            }, cases: 150));
    });
}
