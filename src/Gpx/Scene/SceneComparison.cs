namespace Gpx;

// The view-reuse and component-memo differential tests compare different windows, so they ignore
// atlas placement. A replay in the same window uses the same atlas: include tile identity there
// so a change between two glyphs of the same size is visible too.
internal static class SceneComparison
{
    internal static List<string> Rows(Scene scene, SceneMark start = default, bool sameAtlas = false)
    {
        var rows = new List<(uint Order, string Row)>();
        foreach (var q in scene.Quads.AsSpan()[start.Quads..])
            rows.Add((q.Order, $"quad {q.Bounds} {q.ContentMask} {q.Background.Color0} {q.BorderColor} {q.CornerRadii} {q.BorderWidths} {q.BorderStyle}" +
                (sameAtlas && q.Background.Kind != BackgroundKind.Solid ? $" {q.Background}" : "")));
        foreach (var m in scene.MonochromeSprites.AsSpan()[start.MonochromeSprites..])
            rows.Add((m.Order, $"glyph {m.Bounds} {m.ContentMask} {m.Color}" + (sameAtlas ? $" {m.Tile}" : "")));
        foreach (var u in scene.Underlines.AsSpan()[start.Underlines..]) rows.Add((u.Order, $"underline {u.Bounds} {u.Color}"));
        foreach (var sh in scene.Shadows.AsSpan()[start.Shadows..]) rows.Add((sh.Order, $"shadow {sh.Bounds} {sh.Color}"));
        if (sameAtlas)
        {
            foreach (var s in scene.PolychromeSprites.AsSpan()[start.PolychromeSprites..])
                rows.Add((s.Order, $"sprite {s.Bounds} {s.ContentMask} {s.Opacity} {s.Grayscale} {s.Tile}"));
            foreach (var p in scene.Paths.AsSpan()[start.Paths..])
                rows.Add((p.Order, $"path {p.Bounds} {p.ContentMask} {p.Color} {p.VertexCount}"));
            foreach (var s in scene.InsetShadows.AsSpan()[start.InsetShadows..])
                rows.Add((s.Order, $"inset {s.Bounds} {s.HoleBounds} {s.Color} {s.BlurRadius}"));
        }
        return rows.OrderBy(r => r.Order).Select(r => r.Row).ToList();
    }

    internal static string? Difference(List<string> want, List<string> got, bool compact = false)
    {
        int at = 0;
        while (at < want.Count && at < got.Count && want[at] == got[at]) at++;
        if (at == want.Count && at == got.Count) return null;
        if (compact)
        {
            string fresh = at < want.Count ? want[at] : "nothing";
            string reused = at < got.Count ? got[at] : "nothing";
            int offset = 0;
            while (offset < fresh.Length && offset < reused.Length && fresh[offset] == reused[offset]) offset++;
            string Context(string row)
            {
                int first = Math.Max(0, offset - 20), last = Math.Min(row.Length, offset + 32);
                while (first > 0 && row[first - 1] != ' ') first--;
                while (last < row.Length && row[last] != ' ') last++;
                return row[first..last].Trim();
            }
            string kind = (at < want.Count ? fresh : reused).Split(' ')[0];
            return $"Primitive {at} ({kind}) differs: fresh '{Context(fresh)}', reused '{Context(reused)}'.";
        }
        return $"scene differs at primitive {at} of {want.Count}/{got.Count}: " +
            $"want {(at < want.Count ? want[at] : "nothing")}, got {(at < got.Count ? got[at] : "nothing")}";
    }
}
