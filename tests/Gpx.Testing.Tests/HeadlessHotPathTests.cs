using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using Gpx.DevTools;
using Gpx.Headless;

namespace Gpx.Testing.Tests;

/// <summary>HeadlessPng, HeadlessTextSystem.LayoutLine and the inspector's pick, checked against the PNG format, grapheme
/// clusters and a mask-first pick. These paths were rewritten to allocate less; the results must not move.</summary>
static class HeadlessHotPathTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Group("headless png", tests =>
        {
            tests.Test("Encode writes IHDR, one IDAT of unfiltered rows and IEND, each with a correct CRC", EncodeWritesAPlainPng);
            tests.Test("Decode reads every row filter in every supported color type", DecodeReadsFiltersAndColorTypes);
            tests.Test("Decode joins IDAT chunks and skips chunks it does not know", DecodeJoinsIdatChunks);
            tests.Test("Decode returns null for damaged and unsupported files", DecodeTurnsDownBadFiles);
        });
        tests.Group("headless text layout", tests =>
        {
            tests.Test("LayoutLine places one glyph per grapheme cluster, in the run the cluster starts in", LayoutFollowsClusters);
        });
        tests.Group("inspector model", tests =>
        {
            tests.Test("Pick returns the last node under the point that is outside the panel", PickSkipsThePanel);
            tests.Test("Pick and DevToolsMask agree with a mask-first scan on random trees, as arrays and as lists", PickMatchesMaskFirstScan);
            tests.Test("Resolve finds a node by its id, or by index and type when it has none", ResolveFindsTheNode);
        });
    }

    // ---------------------------------------------------------------------------------------------------------------- png

    static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    static uint BitwiseCrc(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte x in data)
        {
            c ^= x;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return ~c;
    }

    static List<(string Type, byte[] Body)> Chunks(byte[] png, string what)
    {
        Assert.True(png.AsSpan(0, 8).SequenceEqual(Signature), what + ": signature");
        var chunks = new List<(string, byte[])>();
        int pos = 8;
        while (pos < png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
            var typeAndBody = png.AsSpan(pos + 4, 4 + len);
            string type = System.Text.Encoding.ASCII.GetString(typeAndBody[..4]);
            Assert.Equal(BitwiseCrc(typeAndBody), BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos + 8 + len)), $"{what}: CRC of {type} ({len} bytes)");
            chunks.Add((type, typeAndBody[4..].ToArray()));
            pos += 12 + len;
        }
        Assert.Equal(png.Length, pos, what + ": no bytes after the last chunk");
        return chunks;
    }

    static byte[] Inflate(byte[] data)
    {
        using var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var all = new MemoryStream();
        z.CopyTo(all);
        return all.ToArray();
    }

    static void EncodeWritesAPlainPng()
    {
        var random = new Random(7);
        var bodyLengths = new HashSet<int>();
        // Sizes from one pixel to several megabytes of pixels (so the output buffer grows many times), noisy and flat.
        foreach (var (w, h) in new[] { (1, 1), (1, 7), (7, 1), (3, 2), (5, 3), (16, 16), (17, 5), (64, 33), (257, 65), (1280, 720) })
            foreach (string kind in new[] { "noise", "flat", "gradient" })
            {
                string what = $"{kind} {w}x{h}";
                var px = new byte[w * h * 4];
                if (kind == "noise") random.NextBytes(px);
                else for (int i = 0; i < px.Length; i++) px[i] = kind == "flat" ? (byte)(i % 4 == 3 ? 255 : 0x40) : (byte)(i / 4 % w + i % 4 * 50);
                var png = HeadlessPng.Encode(new RgbaImage(w, h, px));

                var chunks = Chunks(png, what);
                Assert.SequenceEqual(new[] { "IHDR", "IDAT", "IEND" }, chunks.Select(c => c.Type), what);
                var header = chunks[0].Body;
                Assert.Equal(13, header.Length, what);
                Assert.Equal((w, h), (BinaryPrimitives.ReadInt32BigEndian(header), BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4))), what);
                Assert.SequenceEqual(new byte[] { 8, 6, 0, 0, 0 }, header[8..], what + ": 8-bit RGBA, no interlace");
                Assert.Equal(0, chunks[2].Body.Length, what);
                bodyLengths.Add(chunks[1].Body.Length % 8);

                var rows = Inflate(chunks[1].Body);
                Assert.Equal((w * 4 + 1) * h, rows.Length, what + ": inflated size");
                for (int y = 0; y < h; y++)
                {
                    Assert.Equal((byte)0, rows[y * (w * 4 + 1)], $"{what}: filter byte of row {y}");
                    Assert.True(rows.AsSpan(y * (w * 4 + 1) + 1, w * 4).SequenceEqual(px.AsSpan(y * w * 4, w * 4)), $"{what}: row {y}");
                }

                var back = Assert.NotNull(HeadlessPng.Decode(png), what + " decodes").First;
                Assert.Equal((w, h), (back.Width, back.Height), what);
                Assert.True(back.Pixels.AsSpan().SequenceEqual(px), what + ": pixels after a round trip");
                Assert.True(png.AsSpan().SequenceEqual(HeadlessPng.Encode(new RgbaImage(w, h, px))), what + ": the same image encodes to the same bytes");
            }
        // The CRC reads eight bytes at a time and then the rest, so the IDAT lengths must cover more than one remainder.
        Assert.True(bodyLengths.Count >= 4, $"IDAT lengths cover {bodyLengths.Count} remainders modulo 8");
    }

    static int Channels(int colorType) => colorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 };

    /// <summary>A PNG with a chosen filter per row and IDAT split (HeadlessPng.Encode only writes filter 0 in one chunk).</summary>
    static byte[] WritePng(int w, int h, int colorType, byte[] samples, Func<int, int> filterForRow, int idatChunk = int.MaxValue, bool extraChunks = false,
        int depth = 8, int interlace = 0)
    {
        int ch = Channels(colorType), stride = w * ch;
        using var ms = new MemoryStream();
        ms.Write(Signature);
        var hdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(hdr, w);
        BinaryPrimitives.WriteInt32BigEndian(hdr.AsSpan(4), h);
        hdr[8] = (byte)depth; hdr[9] = (byte)colorType; hdr[12] = (byte)interlace;
        Chunk(ms, "IHDR", hdr);
        if (extraChunks) Chunk(ms, "tEXt", "Comment\0made by a test"u8);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            var line = new byte[stride + 1];
            for (int y = 0; y < h; y++)
            {
                int f = filterForRow(y);
                line[0] = (byte)f;
                for (int i = 0; i < stride; i++)
                {
                    int left = i >= ch ? samples[y * stride + i - ch] : 0, up = y > 0 ? samples[(y - 1) * stride + i] : 0,
                        upLeft = i >= ch && y > 0 ? samples[(y - 1) * stride + i - ch] : 0;
                    int predicted = f switch { 1 => left, 2 => up, 3 => (left + up) / 2, 4 => Paeth(left, up, upLeft), _ => 0 };
                    line[i + 1] = (byte)(samples[y * stride + i] - predicted);
                }
                z.Write(line);
            }
        }
        var data = raw.ToArray();
        for (int at = 0; at < data.Length; at += Math.Min(idatChunk, data.Length - at))
        {
            Chunk(ms, "IDAT", data.AsSpan(at, Math.Min(idatChunk, data.Length - at)));
            if (extraChunks) Chunk(ms, "tIME", [7, 234, 12, 9, 12, 0, 0]);
        }
        Chunk(ms, "IEND", []);
        return ms.ToArray();

        // The predictor of filter 4, from the PNG specification.
        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }

        static void Chunk(Stream s, string type, ReadOnlySpan<byte> body)
        {
            var typeAndBody = new byte[4 + body.Length];
            System.Text.Encoding.ASCII.GetBytes(type, typeAndBody);
            body.CopyTo(typeAndBody.AsSpan(4));
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(word, body.Length);
            s.Write(word);
            s.Write(typeAndBody);
            BinaryPrimitives.WriteUInt32BigEndian(word, BitwiseCrc(typeAndBody));
            s.Write(word);
        }
    }

    static byte[] ToRgba(int colorType, byte[] samples)
    {
        int ch = Channels(colorType);
        var rgba = new byte[samples.Length / ch * 4];
        for (int p = 0, s = 0; p < rgba.Length; p += 4, s += ch)
        {
            bool gray = colorType is 0 or 4;
            rgba[p] = samples[s]; rgba[p + 1] = samples[gray ? s : s + 1]; rgba[p + 2] = samples[gray ? s : s + 2];
            rgba[p + 3] = colorType switch { 4 => samples[s + 1], 6 => samples[s + 3], _ => 255 };
        }
        return rgba;
    }

    static void DecodeReadsFiltersAndColorTypes()
    {
        var random = new Random(11);
        foreach (int colorType in new[] { 0, 2, 4, 6 })
            foreach (var (w, h) in new[] { (1, 1), (1, 6), (6, 1), (5, 4), (33, 17) })
                for (int filters = 0; filters <= 5; filters++)   // 0-4: that filter on every row; 5: a different one per row
                {
                    var samples = new byte[w * h * Channels(colorType)];
                    random.NextBytes(samples);
                    int f = filters;
                    var png = WritePng(w, h, colorType, samples, y => f == 5 ? y % 5 : f);
                    string what = $"color type {colorType}, {w}x{h}, filter {(f == 5 ? "0-4 in turn" : f.ToString(CultureInfo.InvariantCulture))}";
                    var image = Assert.NotNull(HeadlessPng.Decode(png), what).First;
                    Assert.Equal((w, h), (image.Width, image.Height), what);
                    Assert.True(image.Pixels.AsSpan().SequenceEqual(ToRgba(colorType, samples)), what + ": pixels");
                }
    }

    static void DecodeJoinsIdatChunks()
    {
        var random = new Random(13);
        var samples = new byte[40 * 30 * 4];
        random.NextBytes(samples);
        foreach (int chunk in new[] { 1, 7, 64, 1000 })
        {
            var png = WritePng(40, 30, 6, samples, static y => y % 5, idatChunk: chunk, extraChunks: true);
            Assert.True(Chunks(png, "split").Count(c => c.Type == "IDAT") >= 4, $"IDAT in pieces of {chunk}: several chunks");
            var image = Assert.NotNull(HeadlessPng.Decode(png), $"IDAT in pieces of {chunk}").First;
            Assert.True(image.Pixels.AsSpan().SequenceEqual(samples), $"IDAT in pieces of {chunk}: pixels");
        }
        // Bytes after IEND are not read.
        var withTail = WritePng(4, 4, 6, samples[..64], static _ => 1).Concat(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }).ToArray();
        Assert.True(Assert.NotNull(HeadlessPng.Decode(withTail)).First.Pixels.AsSpan().SequenceEqual(samples.AsSpan(0, 64)), "bytes after IEND");
    }

    static void DecodeTurnsDownBadFiles()
    {
        var samples = new byte[8 * 8 * 4];
        new Random(17).NextBytes(samples);
        var good = WritePng(8, 8, 6, samples, static y => y % 5);
        Assert.NotNull(HeadlessPng.Decode(good), "the file the cases below damage");

        Assert.Null(HeadlessPng.Decode([]), "empty");
        Assert.Null(HeadlessPng.Decode(good.AsSpan(0, 7)), "shorter than the signature");
        Assert.Null(HeadlessPng.Decode(Signature), "signature only");
        var wrongSignature = (byte[])good.Clone();
        wrongSignature[1] = (byte)'Q';
        Assert.Null(HeadlessPng.Decode(wrongSignature), "wrong signature");
        Assert.Null(HeadlessPng.Decode(good.AsSpan(0, good.Length - 20)), "cut inside the IDAT chunk");
        var longChunk = (byte[])good.Clone();
        BinaryPrimitives.WriteInt32BigEndian(longChunk.AsSpan(8), 1 << 20);
        Assert.Null(HeadlessPng.Decode(longChunk), "a chunk longer than the file");
        var negativeChunk = (byte[])good.Clone();
        BinaryPrimitives.WriteInt32BigEndian(negativeChunk.AsSpan(8), -1);
        Assert.Null(HeadlessPng.Decode(negativeChunk), "a chunk with a negative length");

        Assert.Null(HeadlessPng.Decode(WritePng(8, 8, 6, samples, static _ => 0, depth: 16)), "16-bit samples");
        Assert.Null(HeadlessPng.Decode(WritePng(8, 8, 6, samples, static _ => 0, interlace: 1)), "interlaced");
        Assert.Null(HeadlessPng.Decode(WritePng(8, 8, 3, samples, static _ => 0)), "palette");
        // The header promises 8x9 pixels, the data holds 8x8.
        var shortData = WritePng(8, 8, 6, samples, static _ => 0);
        var header = (byte[])shortData.Clone();
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20), 9);
        Assert.Null(HeadlessPng.Decode(header), "fewer rows than the header says");
    }

    // ---------------------------------------------------------------------------------------------------------------- text

    static void LayoutFollowsClusters()
    {
        var text = new HeadlessTextSystem();
        var regular = text.ResolveFont(new Font("Inter"));
        var bold = text.ResolveFont(new Font("Inter", new FontWeight(700)));
        string[] lines =
        [
            "", "a", "plain ascii", "a\r\nb", "\r\n", "a\rb\nc\n\rd", "e\u0301", "\u0301e", "ae\u0301\u0308o", "tab\tand\0nul",
            "😀", "a😀b", "👍🏽", "👨‍👩‍👧 family", "🇳🇱🇩🇪", "x\uFE0Fy", "☀\uFE0F", "☀", "日本語のテキスト", "héllo wörld", "ab\uD83D",
            string.Concat(Enumerable.Repeat("long ascii line ", 40)),                    // over 256 characters
            string.Concat(Enumerable.Repeat("e\u0301😀 a\r\n日本 x\uFE0F ", 30)),
        ];
        int clusters = 0;
        foreach (string line in lines)
        {
            Check(text, line, 12, []);
            Check(text, line, 12, [new FontRun(line.Length, regular)]);
            Check(text, line, 9.5f, [new FontRun(line.Length + 5, bold)]);                          // a run past the end of the text
            Check(text, line, 12, [new FontRun(line.Length / 2, regular)]);                         // runs that stop short of it
            Check(text, line, 12, [new FontRun(0, bold), new FontRun(line.Length, regular), new FontRun(3, bold)]);
            // Two runs split at every position, also inside clusters: a cluster belongs to the run it starts in.
            int step = line.Length > 64 ? 7 : 1;
            for (int split = 0; split <= line.Length; split += step)
                clusters += Check(text, line, 16, [new FontRun(split, regular), new FontRun(line.Length - split, bold)]);
        }
        Assert.True(clusters > 1000, "the cases shaped " + clusters + " clusters");
        Assert.SequenceEqual(new[] { regular, bold }.OrderBy(f => f.Value), text.LaidOutFonts.OrderBy(f => f.Value), "fonts LayoutLine was asked for");
    }

    static int Check(HeadlessTextSystem text, string line, float size, FontRun[] runs)
    {
        // The clusters, from the enumerator over the whole line.
        var starts = new List<int>();
        var e = StringInfo.GetTextElementEnumerator(line);
        while (e.MoveNext()) starts.Add(e.ElementIndex);
        starts.Add(line.Length);

        var expected = new List<(FontId Font, List<ShapedGlyph> Glyphs)>();
        float x = 0;
        int cluster = 0, runStart = 0;
        foreach (var run in runs)
        {
            int runEnd = Math.Min(line.Length, runStart + run.Length);
            var glyphs = new List<ShapedGlyph>();
            for (; cluster < starts.Count - 1 && starts[cluster] < runEnd; cluster++)
            {
                int at = starts[cluster];
                string element = line[at..starts[cluster + 1]];
                int codePoint = char.IsHighSurrogate(line[at]) && at + 1 < line.Length ? char.ConvertToUtf32(line[at], line[at + 1]) : line[at];
                bool emoji = HeadlessTextSystem.IsEmoji(codePoint) || element.Contains('\uFE0F');
                glyphs.Add(new ShapedGlyph(new GlyphId((uint)codePoint), new Point(x, 0), at, emoji));
                x += size * HeadlessTextSystem.AdvanceEm * (emoji ? 2 : 1);
            }
            if (glyphs.Count > 0) expected.Add((run.FontId, glyphs));
            runStart = runEnd;
        }

        string what = $"\"{line.Replace("\r", "\\r").Replace("\n", "\\n")}\" with runs [{string.Join(", ", runs.Select(r => r.Length))}]";
        var layout = text.LayoutLine(line, size, runs);
        Assert.Equal(size, layout.FontSize, what);
        Assert.Equal(line.Length, layout.Length, what);
        Assert.Equal(x, layout.Width, what + ": width");
        Assert.Equal(expected.Count, layout.Runs.Length, what + ": runs with glyphs");
        for (int r = 0; r < expected.Count; r++)
        {
            Assert.Equal(expected[r].Font, layout.Runs[r].FontId, $"{what}: font of run {r}");
            Assert.SequenceEqual(expected[r].Glyphs, layout.Runs[r].Glyphs, $"{what}: glyphs of run {r}");
        }
        return expected.Sum(r => r.Glyphs.Count);
    }

    // ---------------------------------------------------------------------------------------------------------------- inspector

    static InspectorNode Node(int index, int parent, Bounds bounds, Bounds? mask = null, GlobalElementId? id = null) =>
        new(index, parent, 0, "Div", id, null, bounds, mask ?? new Bounds(0, 0, 1000, 1000), null, null);

    static void PickSkipsThePanel()
    {
        var panel = new GlobalElementId("root", InspectorModel.PanelId);
        InspectorNode[] nodes =
        [
            Node(0, -1, new Bounds(0, 0, 400, 300), id: new GlobalElementId("root")),
            Node(1, 0, new Bounds(10, 10, 200, 100), id: new GlobalElementId("root", "card")),
            Node(2, 1, new Bounds(20, 20, 50, 20)),                                              // the card's label
            Node(3, 1, new Bounds(100, 20, 300, 20), mask: new Bounds(10, 10, 200, 100)),        // clipped by the card
            Node(4, 0, new Bounds(150, 0, 250, 150), id: panel),                                 // the panel covers the card's right side
            Node(5, 4, new Bounds(160, 10, 100, 20)),                                            // a row in the panel, without an id
            Node(6, 5, new Bounds(160, 10, 40, 20), id: new GlobalElementId("root", InspectorModel.PanelId, 3)),
            Node(7, 0, new Bounds(0, 250, 400, 50), id: new GlobalElementId(7)),                 // a status bar with a numbered id
        ];
        Assert.SequenceEqual(new[] { false, false, false, false, true, true, true, false }, InspectorModel.DevToolsMask(nodes));
        Assert.Equal(2, InspectorModel.Pick(nodes, new Point(30, 30))?.Index, "the label, the innermost node");
        Assert.Equal(1, InspectorModel.Pick(nodes, new Point(15, 90))?.Index, "the card around it");
        Assert.Equal(3, InspectorModel.Pick(nodes, new Point(170, 25))?.Index, "under the panel row: the clipped node, not the row");
        Assert.Equal(1, InspectorModel.Pick(nodes, new Point(170, 60))?.Index, "under the panel: the card");
        Assert.Equal(0, InspectorModel.Pick(nodes, new Point(300, 25))?.Index, "past the card's clip, under the panel: the root");
        Assert.Equal(7, InspectorModel.Pick(nodes, new Point(5, 260))?.Index, "the status bar");
        Assert.Null(InspectorModel.Pick(nodes, new Point(500, 500)), "outside every node");
        Assert.Null(InspectorModel.Pick([], new Point(1, 1)), "no nodes");
    }

    static void PickMatchesMaskFirstScan()
    {
        var random = new Random(23);
        int picked = 0, inPanel = 0;
        for (int tree = 0; tree < 40; tree++)
        {
            var nodes = new InspectorNode[1 + random.Next(120)];
            for (int i = 0; i < nodes.Length; i++)
            {
                // Mostly a parent before the node; now and then none, itself or a later one, which end the walk to the root.
                int parent = random.Next(12) switch { 0 => -1, 1 => i, 2 => i + 1 + random.Next(5), _ => i == 0 ? -1 : random.Next(i) };
                GlobalElementId? id = random.Next(4) switch
                {
                    0 => null,
                    1 => new GlobalElementId("root", random.Next(9)),
                    2 => new GlobalElementId("root", "n" + i, random.Next(6) == 0 ? InspectorModel.PanelId : "leaf"),
                    _ => random.Next(8) == 0 ? new GlobalElementId(InspectorModel.PanelId, i) : new GlobalElementId("n" + i),
                };
                var bounds = new Bounds(random.Next(80), random.Next(80), 5 + random.Next(60), 5 + random.Next(60));
                var mask = random.Next(3) == 0 ? new Bounds(random.Next(50), random.Next(50), 20 + random.Next(60), 20 + random.Next(60)) : new Bounds(0, 0, 200, 200);
                nodes[i] = Node(i, parent, bounds, mask, id);
            }

            // The mask as its own pass: a node is in the panel when its id names the panel or its parent is in the panel.
            var mask1 = new bool[nodes.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                var n = nodes[i];
                bool own = n.Id is { } id && id.Path.Any(p => p.Name == InspectorModel.PanelId);
                mask1[i] = own || (n.Parent >= 0 && n.Parent < i && mask1[n.Parent]);
            }
            // The frame report hands out an array; any other list must give the same answers.
            var list = new List<InspectorNode>(nodes);
            Assert.SequenceEqual(mask1, InspectorModel.DevToolsMask(nodes), $"mask of tree {tree}");
            Assert.SequenceEqual(mask1, InspectorModel.DevToolsMask(list), $"mask of tree {tree} as a list");
            inPanel += mask1.Count(m => m);

            for (int k = 0; k < 60; k++)
            {
                var p = new Point(random.Next(150), random.Next(150));
                InspectorNode? expected = null;
                for (int i = nodes.Length - 1; i >= 0 && expected is null; i--)
                    if (!mask1[i] && nodes[i].Bounds.Contains(p) && nodes[i].ContentMask.Contains(p)) expected = nodes[i];
                Assert.True(ReferenceEquals(expected, InspectorModel.Pick(nodes, p)), $"tree {tree}, point {p}: expected node {expected?.Index}");
                Assert.True(ReferenceEquals(expected, InspectorModel.Pick(list, p)), $"tree {tree} as a list, point {p}: expected node {expected?.Index}");
                if (expected is not null) picked++;
            }
        }
        Assert.True(picked > 500 && inPanel > 100, $"the trees gave {picked} picks and {inPanel} panel nodes");
    }

    static void ResolveFindsTheNode()
    {
        var shared = new GlobalElementId("root", "row", 2);
        InspectorNode[] nodes =
        [
            Node(0, -1, new Bounds(0, 0, 100, 100), id: new GlobalElementId("root")),
            Node(1, 0, new Bounds(0, 0, 50, 10)),
            Node(2, 0, new Bounds(0, 10, 50, 10), id: shared),
            Node(3, 0, new Bounds(0, 20, 50, 10), id: new GlobalElementId("root", "row", 2)),   // the same id again, later in the frame
            new(4, 0, 1, "Text", null, null, new Bounds(0, 30, 50, 10), new Bounds(0, 0, 100, 100), null, null),
        ];
        foreach (IReadOnlyList<InspectorNode> frame in new IReadOnlyList<InspectorNode>[] { nodes, new List<InspectorNode>(nodes) })
        {
            // A node from an older frame: equal id, other bounds and index.
            Assert.True(ReferenceEquals(nodes[0], InspectorModel.Resolve(frame, Node(9, -1, new Bounds(1, 2, 3, 4), id: new GlobalElementId("root")))), "by id");
            Assert.True(ReferenceEquals(nodes[2], InspectorModel.Resolve(frame, Node(3, 0, new Bounds(1, 2, 3, 4), id: shared))), "the first node with the id");
            Assert.Null(InspectorModel.Resolve(frame, Node(1, 0, new Bounds(0, 0, 50, 10), id: new GlobalElementId("root", "gone"))), "an id the frame lost");
            // Without an id: the node at the same index, when it is the same kind of element.
            Assert.True(ReferenceEquals(nodes[1], InspectorModel.Resolve(frame, Node(1, 0, new Bounds(5, 5, 5, 5)))), "by index and type");
            Assert.Null(InspectorModel.Resolve(frame, Node(4, 0, new Bounds(5, 5, 5, 5))), "the index now holds another element type");
            Assert.Null(InspectorModel.Resolve(frame, Node(5, 0, new Bounds(5, 5, 5, 5))), "an index past the end of the frame");
        }
    }
}
