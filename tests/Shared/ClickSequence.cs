using Gpx.Testing;

namespace Gpx.TestShared;

static class ClickSequence
{
    // The click-count rule both desktop backends promise: a press counts up when it is the same button as the previous press,
    // at most intervalMs later and at most slopX/slopY away on each axis; otherwise it starts again at 1.
    public static List<int> ClickModel(IEnumerable<(MouseButton B, float X, float Y, long Ms)> presses, long intervalMs, float slopX, float slopY)
    {
        var counts = new List<int>();
        (MouseButton B, float X, float Y, long Ms)? last = null;
        foreach (var p in presses)
        {
            bool same = last is { } l && l.B == p.B && p.Ms - l.Ms <= intervalMs && Math.Abs(p.X - l.X) <= slopX && Math.Abs(p.Y - l.Y) <= slopY;
            counts.Add(same ? counts[^1] + 1 : 1);
            last = p;
        }
        return counts;
    }

    // Gaps land on the interval and one either side often, so the boundary is always exercised.
    public static List<(MouseButton B, float X, float Y, long Ms)> Presses(Gen g, int intervalMs)
    {
        long ms = g.Int(0, 100_000);
        float x = g.Int(-50, 50), y = g.Int(-50, 50);
        return g.List(1, 30, g =>
        {
            ms += g.Chance(0.4) ? intervalMs + g.Int(-1, 1) : g.Int(0, 2 * intervalMs); x += g.Int(-6, 6); y += g.Int(-6, 6);
            return (g.Pick(MouseButton.Left, MouseButton.Right, MouseButton.Middle), x, y, ms);
        });
    }
}
