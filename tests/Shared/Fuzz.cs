// Shared pieces of the fuzz properties (R12-FUZZ): a bounded run that measures time and allocation, and byte mutations of seed
// files. Linked into the suites that fuzz a parser; Prop.ForAll supplies the seeds and the replay line.
using System.Buffers.Binary;

namespace Gpx.Testing;

static class Fuzz
{
    /// <summary>What one bounded call did: its result or the exception it threw, and the bytes it allocated on its thread.</summary>
    public readonly record struct Outcome<T>(T? Result, Exception? Error, long Allocated);

    /// <summary>Runs <paramref name="call"/> on its own thread and fails when it has not returned after <paramref name="timeout"/> (a hang;
    /// the thread is left behind as a background thread). Allocation is counted on that thread only, so the bound is about this call.
    /// <paramref name="stackSize"/> (bytes, 0 = the runtime's default) runs it on a smaller stack, e.g. Windows' 1 MB main thread.</summary>
    public static Outcome<T> Run<T>(Func<T> call, TimeSpan timeout, int stackSize = 0)
    {
        Outcome<T> outcome = default;
        var thread = new Thread(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            T? result = default; Exception? error = null;
            try { result = call(); }
            catch (Exception e) { error = e; }
            outcome = new(result, error, GC.GetAllocatedBytesForCurrentThread() - before);
        }, stackSize) { IsBackground = true, Name = "fuzz case" };
        thread.Start();
        if (!thread.Join(timeout)) throw new AssertionException($"did not return within {timeout.TotalSeconds:0.#} s");
        return outcome;
    }

    /// <summary>Fails unless the outcome is a result (no exception at all) that allocated at most <paramref name="allowed"/> bytes.</summary>
    public static T? NoThrow<T>(Outcome<T> o, long allowed, string what)
    {
        if (o.Error is { } e) throw new AssertionException($"{what} threw {e.GetType().Name}: {e.Message}");
        if (o.Allocated > allowed) throw new AssertionException($"{what} allocated {o.Allocated:N0} bytes, more than the {allowed:N0} allowed");
        return o.Result;
    }

    /// <summary>Integers where length and size checks go wrong.</summary>
    public static int Edge(Gen g) => g.Pick(0, 1, 2, -1, -2, 7, 8, 255, 256, 32767, 32768, 32769, 65535, 65536, 46341, 1 << 24,
        int.MaxValue, int.MaxValue - 1, int.MaxValue - 12, int.MinValue, g.Int(0, 1 << 16), g.Int(int.MinValue, int.MaxValue));

    /// <summary>One to <paramref name="maxSteps"/> byte-level mutations of <paramref name="seed"/>: bit flips, random bytes, truncation,
    /// deleted, duplicated or moved ranges, and 1/2/4-byte fields overwritten with <see cref="Edge"/> values in either byte order.</summary>
    public static byte[] Mutate(Gen g, byte[] seed, int maxSteps = 4)
    {
        var b = new List<byte>(seed);
        int steps = g.Int(1, maxSteps);
        for (int s = 0; s < steps; s++)
        {
            int n = b.Count;
            switch (g.Int(0, 7))
            {
                case 0 when n > 0: { int i = g.Int(0, n - 1); b[i] ^= (byte)(1 << g.Int(0, 7)); break; }
                case 1 when n > 0: { int i = g.Int(0, n - 1); b[i] = (byte)g.Pick(0, 0xFF, 0x7F, 0x80, g.Int(0, 255)); break; }
                case 2 when n > 0: { int keep = g.Int(0, n - 1); b.RemoveRange(keep, n - keep); break; }
                case 3 when n > 1: { int i = g.Int(0, n - 2); b.RemoveRange(i, g.Int(1, Math.Min(64, n - i))); break; }
                case 4 when n > 1:
                {
                    int i = g.Int(0, n - 1), len = g.Int(1, Math.Min(256, n - i));
                    var part = b.GetRange(i, len);
                    int copies = g.Pick(1, 2, g.Int(1, 16));
                    for (int c = 0; c < copies; c++) b.InsertRange(g.Int(0, b.Count), part);
                    break;
                }
                case 5 when n > 4:
                {
                    int i = g.Int(0, n - 1);
                    var field = new byte[4];
                    int v = Edge(g);
                    if (g.Bool()) BinaryPrimitives.WriteInt32LittleEndian(field, v); else BinaryPrimitives.WriteInt32BigEndian(field, v);
                    int width = g.Pick(1, 2, 4);
                    for (int k = 0; k < width && i + k < n; k++) b[i + k] = field[g.Bool() ? k : 4 - width + k];
                    break;
                }
                case 6: { int i = g.Int(0, n); var junk = new byte[g.Int(1, 64)]; foreach (ref var x in junk.AsSpan()) x = (byte)g.NextULong(); b.InsertRange(i, junk); break; }
                default:
                    if (n > 2) { int i = g.Int(0, n - 2), j = g.Int(i + 1, n - 1); (b[i], b[j]) = (b[j], b[i]); }
                    break;
            }
        }
        return [.. b];
    }

    /// <summary><paramref name="length"/> random bytes.</summary>
    public static byte[] Bytes(Gen g, int length)
    {
        var bytes = new byte[length];
        for (int i = 0; i < length; i++) bytes[i] = (byte)g.NextULong();
        return bytes;
    }
}
