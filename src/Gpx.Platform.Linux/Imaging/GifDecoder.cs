// GIF decoder for IPlatformBackend.DecodeImage on Linux. Written from the GIF89a specification: logical screen,
// global/local colour tables, graphic control extension (disposal, transparency, delay), variable-width LZW with clear/end codes,
// interlaced rows, and frame composition onto a canvas the size of the logical screen. Like upstream (gpui img.rs decode_gif_image
// via the image crate's GifDecoder::into_frames) every frame is the fully composited canvas with its own delay; the canvas starts
// transparent and "restore to background" clears the frame's rectangle to transparent. Original code.
using System.Buffers.Binary;

namespace Gpx.Platform.Linux.Imaging;

/// <summary>Managed GIF decoder: all frames, composited, with their delays. Thread-safe (no state).</summary>
internal static class GifDecoder
{
    /// <summary>True when data starts with "GIF87a" or "GIF89a".</summary>
    public static bool IsGif(ReadOnlySpan<byte> data) =>
        data.Length >= 6 && data[..3].SequenceEqual("GIF"u8) && (data.Slice(3, 3).SequenceEqual("87a"u8) || data.Slice(3, 3).SequenceEqual("89a"u8));

    /// <summary>Decodes every frame; null when the data is not a GIF or has no decodable frame. A truncated file keeps the frames read so far.</summary>
    public static DecodedImage? Decode(ReadOnlySpan<byte> data)
    {
        if (!IsGif(data) || data.Length < 13) return null;
        int sw = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]), sh = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        int flags = data[10];
        int pos = 13;
        byte[]? global = null;
        if ((flags & 0x80) != 0)
        {
            int n = 3 << ((flags & 7) + 1);
            if (pos + n > data.Length) return null;
            global = data.Slice(pos, n).ToArray();
            pos += n;
        }
        var frames = new List<ImageFrame>();
        byte[]? canvas = null;
        int disposal = 0, delayCs = 0, transparent = -1;
        while (pos < data.Length)
        {
            byte b = data[pos++];
            if (b == 0x3B) break; // trailer
            if (b == 0x21) // extension
            {
                if (pos >= data.Length) break;
                byte label = data[pos++];
                if (label == 0xF9 && pos < data.Length && data[pos] >= 4 && pos + 5 <= data.Length)
                {
                    int pf = data[pos + 1];
                    disposal = (pf >> 2) & 7;
                    delayCs = BinaryPrimitives.ReadUInt16LittleEndian(data[(pos + 2)..]);
                    transparent = (pf & 1) != 0 ? data[pos + 4] : -1;
                }
                if (!SkipSubBlocks(data, ref pos)) break;
                continue;
            }
            if (b != 0x2C) break; // unknown block: stop with what we have
            if (pos + 9 > data.Length) break;
            int fx = BinaryPrimitives.ReadUInt16LittleEndian(data[pos..]), fy = BinaryPrimitives.ReadUInt16LittleEndian(data[(pos + 2)..]);
            int fw = BinaryPrimitives.ReadUInt16LittleEndian(data[(pos + 4)..]), fh = BinaryPrimitives.ReadUInt16LittleEndian(data[(pos + 6)..]);
            int ff = data[pos + 8];
            pos += 9;
            if (!ImageLimits.Fits(fw, fh)) return null;
            byte[]? table = global;
            if ((ff & 0x80) != 0)
            {
                int n = 3 << ((ff & 7) + 1);
                if (pos + n > data.Length) break;
                table = data.Slice(pos, n).ToArray();
                pos += n;
            }
            bool interlaced = (ff & 0x40) != 0;
            if (pos >= data.Length) break;
            int minCode = data[pos++];
            var lzw = new MemoryStream();
            while (pos < data.Length)
            {
                int len = data[pos++];
                if (len == 0) break;
                if (pos + len > data.Length) { len = data.Length - pos; }
                lzw.Write(data.Slice(pos, len));
                pos += len;
            }
            // A logical screen of 0×0 (seen in the wild) takes the first frame's extent.
            if (canvas is null)
            {
                if (sw <= 0 || sh <= 0) { sw = Math.Max(sw, fx + fw); sh = Math.Max(sh, fy + fh); }
                if (!ImageLimits.Fits(sw, sh)) return null;
                canvas = new byte[checked(sw * sh * 4)];
            }
            if (table is null || minCode is < 2 or > 8) { ResetControl(); continue; }
            var indices = Lzw(lzw.GetBuffer().AsSpan(0, (int)lzw.Length), minCode, fw * fh);
            if (indices.Length != fw * fh) { ResetControl(); continue; }
            if (!ImageLimits.FitsAnimation(canvas.Length, frames.Count + 1L)) return null;
            byte[]? previous = disposal == 3 ? (byte[])canvas.Clone() : null;
            Blit(canvas, sw, sh, indices, fx, fy, fw, fh, interlaced, table, transparent);
            frames.Add(new ImageFrame(new RgbaImage(sw, sh, (byte[])canvas.Clone()), TimeSpan.FromMilliseconds(delayCs * 10)));
            if (disposal == 2) Clear(canvas, sw, sh, fx, fy, fw, fh);
            else if (disposal == 3 && previous is not null) canvas = previous;
            ResetControl();
        }
        return frames.Count == 0 ? null : new DecodedImage(frames);

        void ResetControl() { disposal = 0; delayCs = 0; transparent = -1; }
    }

    static bool SkipSubBlocks(ReadOnlySpan<byte> data, ref int pos)
    {
        while (pos < data.Length)
        {
            int len = data[pos++];
            if (len == 0) return true;
            pos += len;
        }
        return false;
    }

    static void Clear(byte[] canvas, int sw, int sh, int fx, int fy, int fw, int fh)
    {
        for (int y = Math.Max(0, fy); y < Math.Min(sh, fy + fh); y++)
            for (int x = Math.Max(0, fx); x < Math.Min(sw, fx + fw); x++)
                canvas.AsSpan((y * sw + x) * 4, 4).Clear();
    }

    static void Blit(byte[] canvas, int sw, int sh, byte[] indices, int fx, int fy, int fw, int fh, bool interlaced, byte[] table, int transparent)
    {
        int colors = table.Length / 3;
        for (int row = 0; row < fh; row++)
        {
            int y = interlaced ? InterlacedRow(row, fh) : row;
            int cy = fy + y;
            if ((uint)cy >= (uint)sh) continue;
            for (int x = 0; x < fw; x++)
            {
                int i = row * fw + x;
                if (i >= indices.Length) return; // truncated data: the rest stays as it was
                int ci = indices[i];
                if (ci == transparent || ci >= colors) continue;
                int cx = fx + x;
                if ((uint)cx >= (uint)sw) continue;
                int o = (cy * sw + cx) * 4;
                canvas[o] = table[ci * 3]; canvas[o + 1] = table[ci * 3 + 1]; canvas[o + 2] = table[ci * 3 + 2]; canvas[o + 3] = 255;
            }
        }
    }

    /// <summary>Image row for the n-th stored row of an interlaced frame (passes: every 8th from 0, every 8th from 4, every 4th from 2, every 2nd from 1).</summary>
    internal static int InterlacedRow(int n, int h)
    {
        int p1 = (h + 7) / 8, p2 = (h + 3) / 8, p3 = (h + 1) / 4;
        if (n < p1) return n * 8;
        n -= p1;
        if (n < p2) return 4 + n * 8;
        n -= p2;
        if (n < p3) return 2 + n * 4;
        n -= p3;
        return 1 + n * 2;
    }

    /// <summary>Variable-width LZW (GIF flavour: LSB-first codes, clear = 2^min, end = clear + 1, codes up to 12 bits). Returns up to count indices.</summary>
    internal static byte[] Lzw(ReadOnlySpan<byte> src, int minCode, int count)
    {
        // Grows with the decoded data: a frame may declare 32M pixels with no data behind it.
        var output = new byte[Math.Min(count, 4096)];
        int outPos = 0;
        int clear = 1 << minCode, end = clear + 1;
        var prefix = new short[4096];
        var suffix = new byte[4096];
        var stack = new byte[4097];
        int codeSize = minCode + 1, next = clear + 2, old = -1;
        byte first = 0;
        int bits = 0, buf = 0, sp = 0;
        for (int i = 0; outPos < count;)
        {
            while (bits < codeSize && i < src.Length) { buf |= src[i++] << bits; bits += 8; }
            if (bits < codeSize) break;
            int code = buf & ((1 << codeSize) - 1);
            buf >>= codeSize; bits -= codeSize;
            if (code == clear) { codeSize = minCode + 1; next = clear + 2; old = -1; continue; }
            if (code == end) break;
            if (old == -1)
            {
                if (code >= clear) break; // first code after a clear must be a literal
                Put((byte)code);
                first = (byte)code; old = code;
                continue;
            }
            int c = code;
            if (code >= next)
            {
                if (code > next) break; // corrupt
                stack[sp++] = first;
                c = old;
            }
            while (c >= clear) { if (sp >= stack.Length - 1) return []; stack[sp++] = suffix[c]; c = prefix[c]; }
            first = (byte)c;
            stack[sp++] = first;
            while (sp > 0 && outPos < count) Put(stack[--sp]);
            sp = 0;
            if (next < 4096)
            {
                prefix[next] = (short)old; suffix[next] = first; next++;
                if (next == (1 << codeSize) && codeSize < 12) codeSize++;
            }
            old = code;
        }
        if (outPos < output.Length) Array.Resize(ref output, outPos); // truncated data: pixels past the end stay untouched
        return output;

        void Put(byte index)
        {
            if (outPos == output.Length) Array.Resize(ref output, (int)Math.Min(count, 2L * output.Length));
            output[outPos++] = index;
        }
    }
}
