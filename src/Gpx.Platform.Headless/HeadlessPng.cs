// Minimal PNG decoder for headless tests (8-bit, non-interlaced, color types 0/2/4/6). Written from the PNG specification
// (chunks, zlib IDAT, per-row filters 0–4). Not a general-purpose decoder: palette, 16-bit and interlaced images return null.
using System.Buffers.Binary;
using System.IO.Compression;

namespace Gpx.Headless;

/// <summary>Tiny PNG decoder used by HeadlessPlatform.DecodeImage.</summary>
public static class HeadlessPng
{
    static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Decodes data, or returns null when it is not a supported PNG.</summary>
    public static DecodedImage? Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || !data[..8].SequenceEqual(Signature)) return null;
        int pos = 8, width = 0, height = 0, colorType = -1;
        using var idat = new MemoryStream();
        while (pos + 8 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data[pos..]);
            var type = System.Text.Encoding.ASCII.GetString(data.Slice(pos + 4, 4));
            if (len < 0 || pos + 12 + len > data.Length) return null;
            var body = data.Slice(pos + 8, len);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(body); height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                int depth = body[8]; colorType = body[9]; int interlace = body[12];
                if (depth != 8 || interlace != 0 || colorType is not (0 or 2 or 4 or 6)) return null;
            }
            else if (type == "IDAT") idat.Write(body);
            else if (type == "IEND") break;
            pos += 12 + len;
        }
        if (width <= 0 || height <= 0 || colorType < 0) return null;
        int channels = colorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 };
        int stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            int read = 0, n;
            while (read < raw.Length && (n = z.Read(raw, read, raw.Length - read)) > 0) read += n;
            if (read != raw.Length) return null;
        }
        var cur = new byte[stride]; var prev = new byte[stride];
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int f = raw[y * (stride + 1)];
            Array.Copy(raw, y * (stride + 1) + 1, cur, 0, stride);
            for (int i = 0; i < stride; i++)
            {
                int a = i >= channels ? cur[i - channels] : 0, b = prev[i], c = i >= channels ? prev[i - channels] : 0;
                cur[i] = (byte)(cur[i] + f switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => 0 });
            }
            for (int x = 0; x < width; x++)
            {
                int o = (y * width + x) * 4, s = x * channels;
                switch (colorType)
                {
                    case 0: rgba[o] = rgba[o + 1] = rgba[o + 2] = cur[s]; rgba[o + 3] = 255; break;
                    case 4: rgba[o] = rgba[o + 1] = rgba[o + 2] = cur[s]; rgba[o + 3] = cur[s + 1]; break;
                    case 2: rgba[o] = cur[s]; rgba[o + 1] = cur[s + 1]; rgba[o + 2] = cur[s + 2]; rgba[o + 3] = 255; break;
                    default: rgba[o] = cur[s]; rgba[o + 1] = cur[s + 1]; rgba[o + 2] = cur[s + 2]; rgba[o + 3] = cur[s + 3]; break;
                }
            }
            (cur, prev) = (prev, cur);
        }
        return new DecodedImage([new ImageFrame(new RgbaImage(width, height, rgba), TimeSpan.Zero)]);
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>Encodes straight RGBA as an uncompressed-filter PNG (tests use it to make fixtures).</summary>
    public static byte[] Encode(RgbaImage image)
    {
        using var ms = new MemoryStream();
        ms.Write(Signature);
        Span<byte> hdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(hdr, image.Width); BinaryPrimitives.WriteInt32BigEndian(hdr[4..], image.Height);
        hdr[8] = 8; hdr[9] = 6; hdr[10] = 0; hdr[11] = 0; hdr[12] = 0;
        Chunk(ms, "IHDR", hdr);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
            for (int y = 0; y < image.Height; y++) { z.WriteByte(0); z.Write(image.Pixels, y * image.Width * 4, image.Width * 4); }
        Chunk(ms, "IDAT", raw.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    static void Chunk(Stream s, string type, ReadOnlySpan<byte> body)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, body.Length);
        s.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(t); s.Write(body);
        uint crc = Crc(t, body);
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        s.Write(len);
    }

    static uint Crc(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        uint c = 0xFFFFFFFF;
        foreach (var x in a) c = Step(c, x);
        foreach (var x in b) c = Step(c, x);
        return c ^ 0xFFFFFFFF;
        static uint Step(uint c, byte x)
        {
            c ^= x;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            return c;
        }
    }
}
