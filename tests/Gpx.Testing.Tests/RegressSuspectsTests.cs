using System.Buffers.Binary;
using System.Globalization;
using Gpx.Headless;

namespace Gpx.Testing.Tests;

// Property tests for headless platform suspects settled by R12-SUSPECTS: the PNG decoder and window-state restore.
static class RegressSuspectsTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("regress/png", t =>
        {
            // R12-SUSPECTS item 1: HeadlessPng.Decode threw raw exceptions on a short IHDR, corrupt zlib, oversized dimensions and a
            // chunk length so close to int.MaxValue that the bounds check wrapped
            t.Test("Decode returns null or an image of the header's size for any damage to a valid file and never throws", () =>
                Prop.ForAll(g =>
                {
                    int w = g.Int(1, 6), h = g.Int(1, 6);
                    var px = new byte[w * h * 4];
                    for (int i = 0; i < px.Length; i++) px[i] = (byte)g.Int(0, 255);
                    var png = HeadlessPng.Encode(new RgbaImage(w, h, px));
                    int kind = g.Int(0, 5);
                    var (damaged, what) = kind switch
                    {
                        1 => ShortHeader(png, g.Int(0, 12)),
                        2 => FlipIdatBytes(png, g),
                        3 => Oversize(png, g),
                        4 => RandomIdat(png, g),
                        5 => HugeChunkLength(png, g),
                        _ => (png, "undamaged"),
                    };
                    return (What: what, Png: damaged, Pixels: px, W: w, H: h);
                }, c =>
                {
                    DecodedImage? decoded;
                    try { decoded = HeadlessPng.Decode(c.Png); }
                    catch (Exception e) { throw new AssertionException($"{c.What}: Decode threw {e.GetType().Name}: {e.Message}"); }
                    if (c.What == "undamaged")
                    {
                        var image = Assert.NotNull(decoded, "an undamaged file decodes").First;
                        Assert.True(image.Pixels.AsSpan().SequenceEqual(c.Pixels), "an undamaged file decodes to its pixels");
                        return;
                    }
                    if (decoded is null) return;
                    int hw = BinaryPrimitives.ReadInt32BigEndian(c.Png.AsSpan(16)), hh = BinaryPrimitives.ReadInt32BigEndian(c.Png.AsSpan(20));
                    var img = decoded.First;
                    Assert.Equal((hw, hh), (img.Width, img.Height), c.What + ": a decoded image has the header's size");
                    Assert.Equal(hw * hh * 4, img.Pixels.Length, c.What + ": a decoded image has four bytes per pixel");
                }));
        });

        t.Group("regress/window-state", t =>
        {
            // R12-SUSPECTS item 2: RestoreNativeWindowState applied the size before a later field failed to parse, and accepted NaN
            t.Test("an invalid state blob changes nothing and a valid one restores bounds and zoom exactly", () =>
                Prop.ForAll(g =>
                {
                    (float X, float Y, float W, float H, bool Zoom) State() =>
                        (g.Float(-3000, 3000), g.Float(-3000, 3000), g.Float(1, 4000), g.Float(1, 4000), g.Bool());
                    int field = g.Int(1, 5);
                    string junk = field == 5 ? g.Pick("2", "", "yes", "01", " 1", "true")
                        : field >= 3 && g.Chance(0.3) ? g.Pick("-1", "-1500.25", "-1e-3")   // a negative size
                        : g.Pick("NaN", "Infinity", "-Infinity", "1e39", "-1e39", "abc", "", "0x10", "1.5.2", "∞");
                    return (First: State(), Second: State(), Field: field, Junk: junk);
                }, c =>
                {
                    using var cx = TestAppContext.New(new Size(300, 200));
                    var win = cx.OpenWindow(() => new Host()).Window;
                    string[] Blob((float X, float Y, float W, float H, bool Zoom) s) =>
                    [
                        "gpx-headless-1", F(s.X), F(s.Y), F(s.W), F(s.H), s.Zoom ? "1" : "0",
                    ];
                    void Restore(string[] parts) => win.RestoreNativeWindowState(System.Text.Encoding.UTF8.GetBytes(string.Join(";", parts)));
                    (Bounds, bool) Now() => (win.ScreenBounds, win.IsMaximized);

                    Restore(Blob(c.First));
                    var first = (new Bounds(c.First.X, c.First.Y, c.First.W, c.First.H), c.First.Zoom);
                    Assert.Equal(first, Now(), "a valid blob restores its bounds and zoom");

                    var bad = Blob(c.Second);
                    bad[c.Field] = c.Junk;
                    Restore(bad);
                    Assert.Equal(first, Now(), $"field {c.Field} = \"{c.Junk}\": an invalid blob changes nothing");

                    var saved = win.NativeWindowState()!;
                    win.RestoreNativeWindowState(saved);
                    Assert.Equal(first, Now(), "restoring the window's own state changes nothing");
                }));
        });
    }

    static string F(float v) => v.ToString(CultureInfo.InvariantCulture);

    // Layout of a HeadlessPng.Encode file: signature (8), IHDR chunk at 8 (body at 16, 13 bytes, CRC to 33), IDAT chunk at 33
    // (body at 41), then IEND.
    const int IhdrEnd = 33, IdatBody = 41;

    static int IdatLength(byte[] png) => BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(IhdrEnd));

    static (byte[], string) ShortHeader(byte[] png, int length)
    {
        var o = new List<byte>(png[..8]);
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, length);
        o.AddRange(len); o.AddRange("IHDR"u8.ToArray()); o.AddRange(png[16..(16 + length)]); o.AddRange(new byte[4]);
        o.AddRange(png[IhdrEnd..]);
        return ([.. o], $"IHDR of {length} bytes");
    }

    static (byte[], string) FlipIdatBytes(byte[] png, Gen g)
    {
        var o = (byte[])png.Clone();
        int n = g.Int(1, 4), len = IdatLength(png);
        var at = new List<int>();
        for (int i = 0; i < n; i++)
        {
            int p = IdatBody + g.Int(0, len - 1);
            o[p] ^= (byte)g.Int(1, 255);
            at.Add(p - IdatBody);
        }
        return (o, "IDAT bytes flipped at " + string.Join(",", at));
    }

    static (byte[], string) HugeChunkLength(byte[] png, Gen g)
    {
        var o = (byte[])png.Clone();
        int at = g.Pick(8, IhdrEnd, IdatBody + IdatLength(png) + 4), length = g.Int(int.MaxValue - 40, int.MaxValue);
        BinaryPrimitives.WriteInt32BigEndian(o.AsSpan(at), length);
        return (o, $"chunk length {length} at byte {at}");
    }

    static (byte[], string) RandomIdat(byte[] png, Gen g)
    {
        var body = new byte[g.Int(0, 40)];
        for (int i = 0; i < body.Length; i++) body[i] = (byte)g.Int(0, 255);
        var o = new List<byte>(png[..IhdrEnd]);
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, body.Length);
        o.AddRange(len); o.AddRange("IDAT"u8.ToArray()); o.AddRange(body); o.AddRange(new byte[4]);
        o.AddRange(png[(IdatBody + IdatLength(png) + 4)..]);
        return ([.. o], $"IDAT replaced by {body.Length} random bytes ({Convert.ToHexString(body)})");
    }

    // A header past the size limit (each side at most 32768, at most 32M pixels). Only sizes whose row buffer size wraps
    // to a negative int are drawn, so the unguarded decoder fails at its first allocation instead of allocating gigabytes.
    static (byte[], string) Oversize(byte[] png, Gen g)
    {
        int Side() => g.Int(0, 3) switch
        {
            0 => g.Int(1, 32768),
            1 => g.Int(32769, 1 << 20),
            2 => g.Pick(32769, 65536, 1 << 20, 1 << 24, 1 << 30, int.MaxValue),
            _ => g.Int(1 << 20, int.MaxValue),
        };
        for (int tries = 0; ; tries++)
        {
            int w = Side(), h = Side();
            bool over = w > 32768 || h > 32768 || (long)w * h > 32L * 1024 * 1024;
            bool wraps = unchecked((w * 4 + 1) * h) < 0;
            if (!(over && wraps) && tries < 1000) continue;
            if (!(over && wraps)) (w, h) = (int.MaxValue, 2);
            var o = (byte[])png.Clone();
            BinaryPrimitives.WriteInt32BigEndian(o.AsSpan(16), w);
            BinaryPrimitives.WriteInt32BigEndian(o.AsSpan(20), h);
            return (o, $"header size {w}x{h}");
        }
    }
}
