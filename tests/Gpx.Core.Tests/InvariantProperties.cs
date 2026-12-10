using Gpx.Components;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>Differential tests against the Dafny models under proofs/: each runs the real method against the model's
/// specification on generated inputs. That is evidence that the code agrees with its verified model, not a proof of the code.</summary>
static class InvariantProperties
{
    public static void Register(TestRegistry t) => t.Group("invariant", t =>
    {
        // proofs/Components/LineOf.dfy
        t.Test("LineOf: matches the linear-scan model on sorted starts", () =>
            Prop.ForAll(g =>
            {
                var starts = new int[g.Int(1, 40)];
                for (int i = 1; i < starts.Length; i++) starts[i] = starts[i - 1] + g.Int(1, 5);
                return (starts, offset: g.Int(-2, starts[^1] + 3));
            }, x =>
            {
                int expected = 0;
                for (int k = 0; k < x.starts.Length; k++) if (x.starts[k] <= x.offset) expected = k;
                Assert.Equal(expected, TextInput.LineOf(x.starts, x.offset), $"offset {x.offset} in [{string.Join(",", x.starts)}]");
            }));
        t.Test("LineOf: any non-empty input gives an in-range local boundary, sorted or not", () =>
            Prop.ForAll(g => (starts: g.List(1, 30, g => g.Int(-10, 10)).ToArray(), offset: g.Int(-12, 12)), x =>
            {
                int lo = TextInput.LineOf(x.starts, x.offset);
                Assert.True(lo >= 0 && lo < x.starts.Length, $"index {lo} out of range");
                Assert.True(lo == 0 || x.starts[lo] <= x.offset, "start after offset");
                Assert.True(lo == x.starts.Length - 1 || x.starts[lo + 1] > x.offset, "next start not after offset");
            }));
    });
}
