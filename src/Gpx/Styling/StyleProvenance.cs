// DX10 token provenance: which theme token / preset / state layer produced a resolved style value.
// Dev-only: recording happens only while StyleProvenance.Enabled is true; otherwise presets are returned unwrapped (one static
// bool check, no allocation). Release builds can trim it entirely with the feature switch below. Not upstream GPUI API.
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Gpx.Styling;

/// <summary>Which state layer of an element set a value (GPUI precedence order, div.rs compute_style).</summary>
[Flags]
public enum StyleLayers
{
    /// <summary>No layer.</summary>
    None = 0,
    /// <summary>The element's base style (fluent calls and .Apply presets).</summary>
    Base = 1,
    /// <summary>.InFocus refinement.</summary>
    InFocus = 2,
    /// <summary>.Focus refinement.</summary>
    Focus = 4,
    /// <summary>.FocusVisible refinement.</summary>
    FocusVisible = 8,
    /// <summary>.GroupHover refinement.</summary>
    GroupHover = 16,
    /// <summary>.Hover refinement.</summary>
    Hover = 32,
    /// <summary>.GroupActive refinement.</summary>
    GroupActive = 64,
    /// <summary>.Active refinement.</summary>
    Active = 128,
    /// <summary>Every layer.</summary>
    All = 255,
}

/// <summary>A value a named preset wrote into a refinement, with the theme tokens it matched when it was written.</summary>
/// <param name="Field">Field path, e.g. <c>Background</c> or <c>Text.Color</c>.</param>
/// <param name="Value">The value the preset wrote (boxed).</param>
/// <param name="Source">Preset name, e.g. <c>ThemeStyles.Card</c>.</param>
/// <param name="Theme">Name of the theme the preset was built from, or null.</param>
/// <param name="Tokens">Theme tokens whose value equals <paramref name="Value"/> (e.g. <c>Colors.Surface</c>).</param>
public sealed record ProvenanceEntry(string Field, object? Value, string Source, string? Theme, IReadOnlyList<string> Tokens);

/// <summary>Where one resolved style value came from.</summary>
/// <param name="Field">Field path, e.g. <c>Background</c> or <c>Text.FontSize</c>.</param>
/// <param name="Value">The resolved value.</param>
/// <param name="Layer">The state layer whose refinement produced the value; None when no layer of this element set it.</param>
/// <param name="Source">The named preset that wrote it (e.g. <c>ThemeStyles.CardHover</c>), or null for a direct fluent call.</param>
/// <param name="Tokens">Theme tokens recorded by the preset, or (without a preset) tokens of <c>theme</c> with the same value.</param>
/// <param name="Note">Extra explanation, e.g. that a later direct call replaced a preset's value.</param>
public sealed record ProvenanceRow(string Field, object? Value, StyleLayers Layer, string? Source, IReadOnlyList<string> Tokens, string? Note);

/// <summary>
/// DX10 token provenance (.NET convenience, dev-only): records which named preset wrote each field of a refinement and which theme
/// tokens the value came from, and explains a resolved <see cref="Style"/> field by field for an inspector.
/// Off by default. Turn on with <see cref="Enabled"/> (or <c>GPX_STYLE_PROVENANCE=1</c>) before the views render. Release builds can
/// remove it with <c>&lt;RuntimeHostConfigurationOption Include="Gpx.Styling.StyleProvenance.IsSupported" Value="false" Trim="true" /&gt;</c>.
/// </summary>
public static partial class StyleProvenance
{
    /// <summary>Feature switch; false in builds that trim provenance out (then <see cref="Enabled"/> stays false).</summary>
    [FeatureSwitchDefinition("Gpx.Styling.StyleProvenance.IsSupported")]
    public static bool IsSupported { get; } = !AppContext.TryGetSwitch("Gpx.Styling.StyleProvenance.IsSupported", out bool on) || on;

    static bool s_enabled = Environment.GetEnvironmentVariable("GPX_STYLE_PROVENANCE") == "1";

    /// <summary>Records provenance for presets created while this is true (takes effect on the next render).</summary>
    public static bool Enabled
    {
        get => IsSupported && s_enabled;
        set => s_enabled = value;
    }

    static readonly ConditionalWeakTable<StyleRefinement, List<ProvenanceEntry>> s_records = new();

    /// <summary>
    /// Names a preset for provenance. While <see cref="Enabled"/> is false this returns <paramref name="preset"/> itself.
    /// While enabled it returns a wrapper that, each time it runs (via .Apply or a state method like .Hover), records the fields
    /// the preset changed on the refinement it ran on, with the matching tokens of <paramref name="theme"/>.
    /// </summary>
    public static Func<StyleRefinement, StyleRefinement> Named(string name, Func<StyleRefinement, StyleRefinement> preset, Theme? theme = null)
    {
        if (!Enabled) return preset;
        return s =>
        {
            var before = Snapshot(s);
            var r = preset(s);
            bool same = ReferenceEquals(r, s);
            var list = s_records.GetOrCreateValue(r);
            for (int i = 0; i < Fields.Length; i++)
            {
                object? v = Fields[i].Get(r);
                if (v is null || (same && ValueEquals(v, before[i]))) continue;
                list.RemoveAll(e => e.Field == Fields[i].Name);
                list.Add(new ProvenanceEntry(Fields[i].Name, v, name, theme?.Name, theme is null ? [] : TokensFor(Fields[i].Name, v, theme)));
            }
            return r;
        };
    }

    /// <summary>Gives a copy of a refinement the entries recorded on the original (state styles are copied before a second edit).</summary>
    internal static void CopyRecords(StyleRefinement from, StyleRefinement to)
    {
        if (s_records.TryGetValue(from, out var list)) s_records.AddOrUpdate(to, new List<ProvenanceEntry>(list));
    }

    /// <summary>Provenance entries recorded on a refinement (empty when nothing was recorded).</summary>
    public static IReadOnlyList<ProvenanceEntry> Of(StyleRefinement refinement)
        => s_records.TryGetValue(refinement, out var l) ? l : [];

    /// <summary>
    /// Explains a resolved style field by field. For each field that differs from the default <see cref="Style"/> (or that any
    /// considered layer sets), finds the last layer in GPUI precedence order whose refinement holds the resolved value, then the
    /// preset that wrote it and its tokens. Without a recorded preset the tokens are found by value in <paramref name="theme"/>.
    /// With inspector data: <c>Explain(node.LayoutStyle!, node.Interactivity, cx.Theme())</c>.
    /// </summary>
    /// <param name="resolved">The resolved style (e.g. an inspector node's style, or Interactivity.ComputeStyle).</param>
    /// <param name="interactivity">The element's refinements (base and state layers); null explains by token value only.</param>
    /// <param name="theme">Theme for value matching when no preset recorded tokens (usually <c>cx.Theme()</c>).</param>
    /// <param name="activeLayers">Layers active for this element (per-node state); default: all layers are considered.</param>
    public static IReadOnlyList<ProvenanceRow> Explain(Style resolved, Interactivity? interactivity = null, Theme? theme = null, StyleLayers activeLayers = StyleLayers.All)
    {
        var defaults = new Style();
        var layers = new List<(StyleLayers Layer, StyleRefinement Ref)>();
        if (interactivity is { } i)
        {
            void Add(StyleLayers l, StyleRefinement? r) { if (r is not null && (activeLayers & l) != 0) layers.Add((l, r)); }
            Add(StyleLayers.Base, i.BaseStyle);
            Add(StyleLayers.InFocus, i.InFocusStyle);
            Add(StyleLayers.Focus, i.FocusStyle);
            Add(StyleLayers.FocusVisible, i.FocusVisibleStyle);
            Add(StyleLayers.GroupHover, i.GroupHoverStyle?.Style);
            Add(StyleLayers.Hover, i.HoverStyle);
            Add(StyleLayers.GroupActive, i.GroupActiveStyle?.Style);
            Add(StyleLayers.Active, i.ActiveStyle);
        }
        var rows = new List<ProvenanceRow>();
        foreach (var f in Fields)
        {
            object? value = f.Resolved(resolved);
            bool anyLayerSets = layers.Exists(l => f.Get(l.Ref) is not null);
            if (!anyLayerSets && ValueEquals(value, f.Resolved(defaults))) continue;
            // The last layer whose value equals the resolved value wins; if none matches (layer inactive, or the value was
            // inherited / changed by the engine), report the last layer that sets the field with a note.
            StyleLayers winner = StyleLayers.None; StyleRefinement? winnerRef = null; object? winnerValue = null;
            StyleLayers match = StyleLayers.None; StyleRefinement? matchRef = null; object? matchValue = null;
            foreach (var (layer, r) in layers)
            {
                var v = f.Get(r);
                if (v is null) continue;
                winner = layer; winnerRef = r; winnerValue = v;
                if (ValueEquals(v, value)) { match = layer; matchRef = r; matchValue = v; }
            }
            if (matchRef is not null) { winner = match; winnerRef = matchRef; winnerValue = matchValue; }
            string? source = null, note = null; IReadOnlyList<string> tokens = [];
            if (winnerRef is not null && !ValueEquals(winnerValue, value))
                note = $"{winner} sets {Show(winnerValue)}, but the resolved value differs (layer not active, or inherited)";
            if (winnerRef is not null && s_records.TryGetValue(winnerRef, out var entries) && entries.Find(e => e.Field == f.Name) is { } entry)
            {
                if (ValueEquals(entry.Value, winnerValue)) { source = entry.Source; tokens = entry.Tokens; }
                else note = $"{entry.Source} set {Show(entry.Value)}; a later direct call replaced it";
            }
            if (tokens.Count == 0 && theme is not null && value is not null) tokens = TokensFor(f.Name, value, theme);
            rows.Add(new ProvenanceRow(f.Name, value, winner, source, tokens, note));
        }
        return rows;
    }

    /// <summary>Theme tokens whose value equals <paramref name="value"/> for a field (colors for color fields, lengths for lengths…).</summary>
    public static IReadOnlyList<string> TokensFor(string field, object value, Theme theme)
    {
        var result = new List<string>();
        object v = value is Background { Kind: BackgroundKind.Solid } bg ? bg.Color0 : value;
        string[] groups = TokenGroups(field);
        foreach (var (name, token) in Tokens(theme))
            if (Array.Exists(groups, g => name.StartsWith(g, StringComparison.Ordinal)) && ValueEquals(token, v)) result.Add(name);
        return result;
    }

    // Which token groups can explain a field, so 1rem padding reads as Spacing.Md and not Typography.SizeBase.
    static string[] TokenGroups(string field) => field switch
    {
        "Background" or "BorderColor" or "Text.Color" or "Text.BackgroundColor" => ["Colors."],
        "Text.FontSize" => ["Typography.Size"],
        "Text.LineHeight" => ["Typography.LineHeight"],
        "Text.FontFamily" => ["Typography.FontFamily", "Typography.MonoFamily"],
        "Text.FontWeight" => ["Typography.Body", "Typography.Strong"],
        _ when field.StartsWith("Radius", StringComparison.Ordinal) => ["Radii."],
        _ => ["Spacing."],
    };

    /// <summary>Every token of a theme by name (Colors.*, Spacing.*, Radii.*, Typography.*), no reflection.</summary>
    public static IEnumerable<(string Name, object Value)> Tokens(Theme t)
    {
        var c = t.Colors;
        yield return ("Colors.Background", c.Background); yield return ("Colors.Surface", c.Surface);
        yield return ("Colors.SurfaceRaised", c.SurfaceRaised); yield return ("Colors.Border", c.Border);
        yield return ("Colors.BorderStrong", c.BorderStrong); yield return ("Colors.Text", c.Text);
        yield return ("Colors.TextMuted", c.TextMuted); yield return ("Colors.TextOnAccent", c.TextOnAccent);
        yield return ("Colors.Accent", c.Accent); yield return ("Colors.AccentHover", c.AccentHover);
        yield return ("Colors.AccentActive", c.AccentActive); yield return ("Colors.Focus", c.Focus);
        yield return ("Colors.Danger", c.Danger); yield return ("Colors.Success", c.Success);
        yield return ("Colors.Warning", c.Warning); yield return ("Colors.Shadow", c.Shadow);
        var s = t.Spacing;
        yield return ("Spacing.Xs", s.Xs); yield return ("Spacing.Sm", s.Sm); yield return ("Spacing.Md", s.Md);
        yield return ("Spacing.Lg", s.Lg); yield return ("Spacing.Xl", s.Xl);
        var r = t.Radii;
        yield return ("Radii.Sm", r.Sm); yield return ("Radii.Md", r.Md); yield return ("Radii.Lg", r.Lg); yield return ("Radii.Full", r.Full);
        var ty = t.Typography;
        yield return ("Typography.FontFamily", ty.FontFamily); yield return ("Typography.MonoFamily", ty.MonoFamily);
        yield return ("Typography.SizeSm", ty.SizeSm); yield return ("Typography.SizeBase", ty.SizeBase);
        yield return ("Typography.SizeLg", ty.SizeLg); yield return ("Typography.SizeHeading", ty.SizeHeading);
        yield return ("Typography.LineHeight", ty.LineHeight); yield return ("Typography.Body", ty.Body); yield return ("Typography.Strong", ty.Strong);
    }

    static string Show(object? v) => v is null ? "null" : v.ToString() ?? "";

    static bool ValueEquals(object? a, object? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a is IReadOnlyList<BoxShadow> la && b is IReadOnlyList<BoxShadow> lb) return la.SequenceEqual(lb);
        return a.Equals(b);
    }

    static object?[] Snapshot(StyleRefinement r)
    {
        var values = new object?[Fields.Length];
        for (int i = 0; i < Fields.Length; i++)
        {
            var v = Fields[i].Get(r);
            values[i] = v is IReadOnlyList<BoxShadow> l ? l.ToArray() : v;
        }
        return values;
    }

    readonly record struct Field(string Name, Func<StyleRefinement, object?> Get, Func<Style, object?> Resolved);

    // The field table (Fields) is generated from tools/stylegen/style-fields.tsv and text-fields.tsv (src/Gpx/Style/StyleFields.g.cs).
}
