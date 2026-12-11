using Gpx.Components;
using Gpx.Testing;

namespace Gpx.ComponentKit.Tests;

// Fuzzing of Tsv.Parse (R12-FUZZ): pasted text comes from any application. Parse reads any text in one pass into rows of at least
// one cell, and a rectangular result written back with Format parses to itself.
static class FuzzTsvTests
{
    public static void Register(TestRegistry t) => t.Group("fuzz", t =>
        t.Test("tsv: Parse takes any text, in linear time, and Format writes back a rectangular result unchanged", () =>
            Prop.ForAll(g => g.Chance(0.1)
                ? string.Concat(Enumerable.Repeat(g.Pick("\"", "\"\"", "\t", "\r\n", "\"a\tb", "\r"), g.Int(1000, 20000)))
                : g.String(0, 40, "ab \t\n\r\"\"\"\u2028\0"), text =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                List<string[]> rows;
                try { rows = Tsv.Parse(text); }
                catch (Exception e) { throw new AssertionException($"Parse threw {e.GetType().Name}: {e.Message}"); }
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{text.Length} characters took {watch.Elapsed.TotalMilliseconds:0} ms");
                Assert.True(rows.All(r => r.Length > 0), "every row has a cell");
                if (rows.Count == 0 || rows.Any(r => r.Length != rows[0].Length)) return;
                var back = Tsv.Parse(Tsv.Format(Enumerable.Range(0, rows.Count), (0, rows[0].Length), (r, col) => rows[r][col]));
                Assert.Equal(rows.Count, back.Count, "row count");
                for (int r = 0; r < rows.Count; r++) Assert.SequenceEqual(rows[r], back[r], $"row {r}");
            }, cases: 400, seed: 0x52313246555a5a60)));
}
