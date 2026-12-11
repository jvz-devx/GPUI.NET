using System.Buffers.Binary;
using System.IO.Compression;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// The shared PNG writer and CRC-32 against a bitwise reference: the decoders in the test suites do not check CRCs.
static class PngWriterProperties
{
    // CRC-32 with the zlib polynomial, one bit at a time; returns the running value (not inverted).
    static uint ReferenceCrc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }

    public static void Register(TestRegistry t)
    {
        t.Test("regress/png crc: Crc matches a bitwise CRC-32 on any data, also when continued across a split", () =>
            Prop.ForAll(g => (Data: g.List(0, 40, g2 => (byte)g2.Pick(0, 1, 0x7f, 0x80, 0xff, g2.Int(0, 255))).ToArray(), Split: g.Int(0, 40),
                Start: g.Pick(0xFFFFFFFFu, 0u, (uint)g.Int(0, int.MaxValue))), x =>
            {
                Assert.Equal(ReferenceCrc(x.Start, x.Data), Png.Crc(x.Start, x.Data), "whole");
                int split = Math.Min(x.Split, x.Data.Length);
                Assert.Equal(ReferenceCrc(x.Start, x.Data), Png.Crc(Png.Crc(x.Start, x.Data.AsSpan(0, split)), x.Data.AsSpan(split)), $"split at {split}");
            }, cases: 400));

        t.Test("regress/png writer: Encode writes the signature, IHDR, one IDAT of filter-0 rows and IEND, each chunk with its CRC-32", () =>
            Prop.ForAll(g => (W: g.Int(1, 12), H: g.Int(1, 12), Seed: g.Int(0, int.MaxValue), Level: g.Pick(CompressionLevel.Fastest, CompressionLevel.Optimal)), x =>
            {
                var rng = new Random(x.Seed);
                var pixels = new byte[x.W * x.H * 4];
                rng.NextBytes(pixels);
                var png = Png.Encode(new RgbaImage(x.W, x.H, pixels), x.Level);
                Assert.True(png.AsSpan(0, 8).SequenceEqual(Png.Signature), "signature");

                var chunks = new List<(string Type, byte[] Body)>();
                int pos = 8;
                while (pos < png.Length)
                {
                    int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
                    Assert.True(length >= 0 && pos + 12 + length <= png.Length, $"chunk at {pos} fits");
                    var typeAndBody = png.AsSpan(pos + 4, 4 + length);
                    uint crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos + 8 + length));
                    string type = System.Text.Encoding.ASCII.GetString(typeAndBody[..4]);
                    Assert.Equal(~ReferenceCrc(0xFFFFFFFF, typeAndBody), crc, $"{type} CRC");
                    chunks.Add((type, typeAndBody[4..].ToArray()));
                    pos += 12 + length;
                }
                Assert.SequenceEqual(["IHDR", "IDAT", "IEND"], chunks.Select(c => c.Type), "chunks");

                var ihdr = new byte[13];
                BinaryPrimitives.WriteInt32BigEndian(ihdr, x.W);
                BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), x.H);
                ihdr[8] = 8; ihdr[9] = 6;
                Assert.SequenceEqual(ihdr, chunks[0].Body, "IHDR: size, 8-bit RGBA, no interlace");
                Assert.Equal(0, chunks[2].Body.Length, "IEND is empty");

                using var inflate = new ZLibStream(new MemoryStream(chunks[1].Body), CompressionMode.Decompress);
                var raw = new MemoryStream();
                inflate.CopyTo(raw);
                var expected = new List<byte>();
                for (int y = 0; y < x.H; y++) { expected.Add(0); expected.AddRange(pixels.AsSpan(y * x.W * 4, x.W * 4).ToArray()); }
                Assert.SequenceEqual(expected, raw.ToArray(), "IDAT: each row is filter 0 then its pixels");
            }, cases: 100));
    }
}
