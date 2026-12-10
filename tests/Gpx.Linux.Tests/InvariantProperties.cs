using Gpx.Platform.Linux.Imaging;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Differential tests against the Dafny models under proofs/: each runs the real method against the model's
/// specification on generated inputs. That is evidence that the code agrees with its verified model, not a proof of the code.</summary>
static class InvariantProperties
{
    public static void Register(TestRegistry t) => t.Group("invariant", t =>
    {
        // proofs/Imaging/InterlacedRow.dfy
        t.Test("InterlacedRow: matches the four-pass enumeration and is a permutation", () =>
            Prop.ForAll(g => g.Chance(0.2) ? g.Int(1, 65535) : g.Int(1, 40), h =>
            {
                // GIF89a: every 8th row from 0, every 8th from 4, every 4th from 2, every 2nd from 1.
                var expected = new List<int>(h);
                foreach (var (start, step) in new[] { (0, 8), (4, 8), (2, 4), (1, 2) })
                    for (int row = start; row < h; row += step) expected.Add(row);
                var seen = new bool[h];
                for (int n = 0; n < h; n++)
                {
                    int row = GifDecoder.InterlacedRow(n, h);
                    Assert.Equal(expected[n], row, $"stored row {n} of {h}");
                    Assert.False(seen[row], $"row {row} written twice");
                    seen[row] = true;
                }
            }));
    });
}
