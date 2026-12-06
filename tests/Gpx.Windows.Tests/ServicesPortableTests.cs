using System.Buffers.Binary;
using System.IO.Compression;
using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>
/// Lane W4, OS-independent parts (run on macOS too): the open_with_system launcher seam, the clipboard byte formats (text wire format,
/// metadata hash, DIB→BMP, the PNG copy encoder, the private-clipboard model) and the UI-thread dispatcher queue without its window.
/// Nothing here calls Win32; the Win32 halves are in ServicesTests and DispatcherTests.
/// </summary>
#pragma warning disable CA1416 // WindowsDispatcher is Windows-annotated; with no message window it makes no Win32 call
static class ServicesPortableTests
{
    public static void Register(TestRegistry t) => t.Group("portable", t =>
    {
        // ---- open_with_system -------------------------------------------------------------------------------------------------
        t.Test("open-with-system/request: ShellExecuteW(no owner, \"open\", the path unchanged, no parameters, no directory, SW_SHOWDEFAULT) on a named background thread; an empty path starts nothing", () =>
        {
            const string path = @"C:\Users\tester\My Documents\report — draft (2).pdf";
            using var done = new ManualResetEventSlim(false);
            ShellExecuteRequest seen = default; string? error = "unset"; int launchTid = 0, doneTid = 0; bool background = false; string? name = null;
            var ui = Environment.CurrentManagedThreadId;
            Assert.True(ShellOpen.Start(path, r =>
            {
                seen = r; launchTid = Environment.CurrentManagedThreadId;
                background = Thread.CurrentThread.IsBackground; name = Thread.CurrentThread.Name;
                return 42;
            }, (r, e) => { error = e; doneTid = Environment.CurrentManagedThreadId; done.Set(); }), "started");
            Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "the launcher ran and completed");
            Assert.Equal(new ShellExecuteRequest(0, "open", path, null, null, 10), seen);
            Assert.True(launchTid != ui && doneTid == launchTid, "launched and completed off the calling (UI) thread");
            Assert.True(background, "background thread (never keeps the process alive)");
            Assert.Equal(ShellOpen.ThreadName, name);
            Assert.Null(error, "42 > 32 is success");
            bool called = false;
            Assert.False(ShellOpen.Start("", _ => { called = true; return 42; }, (_, _) => { }), "empty path: nothing started (upstream returns early)");
            Thread.Sleep(20);
            Assert.False(called, "launcher not called for an empty path");
        });

        t.Test("open-with-system/result: a return value <= 32 or a launcher exception becomes the reported error, never an exception", () =>
        {
            var r = ShellOpen.RequestFor(@"C:\missing.txt");
            Assert.Null(ShellOpen.ErrorFor(r, 33));
            Assert.Equal(@"ShellExecuteW(open, C:\missing.txt) failed with code 2", ShellOpen.ErrorFor(r, 2)); // SE_ERR_FNF
            Assert.Equal(@"ShellExecuteW(open, C:\missing.txt) failed with code 32", ShellOpen.ErrorFor(r, 32));
            using var done = new ManualResetEventSlim(false);
            string? error = null;
            ShellOpen.Start(@"C:\x.txt", _ => throw new InvalidOperationException("boom"), (_, e) => { error = e; done.Set(); });
            Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "completed");
            Assert.True(error is not null && error.Contains("InvalidOperationException") && error.Contains("boom"), "exception reported: " + error);
        });

        // ---- clipboard byte formats ---------------------------------------------------------------------------------------------
        t.Test("clipboard/text: CF_UNICODETEXT is CRLF with a terminating NUL and no embedded NUL; reads stop at NUL and give LF", () =>
        {
            Assert.Equal("a b\nc\n", ClipboardCodec.NormalizedText("a\0b\r\nc\n"));
            Assert.Equal("a b\r\nc\r\n\0", new string(ClipboardCodec.WireText("a\0b\r\nc\n")));
            Assert.Equal("x\ny", ClipboardCodec.ReadWireText("x\r\ny\0garbage after the terminator".AsSpan()));
            Assert.Equal("no terminator", ClipboardCodec.ReadWireText("no terminator".AsSpan()));
            Assert.Equal("", ClipboardCodec.ReadWireText("\0".AsSpan()));
            Assert.Equal("π 😀\n", ClipboardCodec.ReadWireText(ClipboardCodec.WireText("π 😀\n")));
        });

        t.Test("clipboard/metadata hash: 8-byte little-endian FNV-1a of the normalized text; matches only that text (metadata of replaced text is dropped)", () =>
        {
            var block = ClipboardCodec.HashBlock("a\nb");
            Assert.Equal(8, block.Length);
            Assert.Equal(ClipboardString.TextHash("a\nb"), BinaryPrimitives.ReadUInt64LittleEndian(block));
            Assert.True(ClipboardCodec.HashMatches(block, "a\nb"), "same text");
            Assert.False(ClipboardCodec.HashMatches(block, "a\nc"), "other text");
            Assert.False(ClipboardCodec.HashMatches(block.AsSpan(0, 7), "a\nb"), "short block");
            Assert.Equal("Gpx internal text hash", ClipboardCodec.HashFormatName);
            Assert.Equal("Gpx internal metadata", ClipboardCodec.MetadataFormatName);
        });

        t.Test("clipboard/image formats: PNG/GIF/JFIF/image/svg+xml registered names (as upstream); every format except PNG and SVG also gets a PNG copy", () =>
        {
            Assert.Equal("PNG", ClipboardCodec.NativeFormatName(ImageFormat.Png));
            Assert.Equal("GIF", ClipboardCodec.NativeFormatName(ImageFormat.Gif));
            Assert.Equal("JFIF", ClipboardCodec.NativeFormatName(ImageFormat.Jpeg));
            Assert.Equal("image/svg+xml", ClipboardCodec.NativeFormatName(ImageFormat.Svg));
            foreach (var f in new[] { ImageFormat.Webp, ImageFormat.Bmp, ImageFormat.Tiff, ImageFormat.Ico, ImageFormat.Pnm })
            {
                Assert.Null(ClipboardCodec.NativeFormatName(f));
                Assert.True(ClipboardCodec.NeedsPngCopy(f), f + " gets a PNG copy");
            }
            Assert.False(ClipboardCodec.NeedsPngCopy(ImageFormat.Png));
            Assert.False(ClipboardCodec.NeedsPngCopy(ImageFormat.Svg));
            Assert.True(ClipboardCodec.NeedsPngCopy(ImageFormat.Gif) && ClipboardCodec.NeedsPngCopy(ImageFormat.Jpeg), "GIF and JPEG too");
            foreach (var f in new[] { ImageFormat.Png, ImageFormat.Gif, ImageFormat.Jpeg, ImageFormat.Svg })
                Assert.Equal(f, ClipboardCodec.FromFormatName(ClipboardCodec.NativeFormatName(f)!));
            Assert.Null(ClipboardCodec.FromFormatName("Bitmap"));
        });

        t.Test("clipboard/CF_DIB → BMP: 14-byte file header with the right pixel offset (32-bit, 8-bit palette, BI_BITFIELDS v3 and v5 headers); short blocks are rejected", () =>
        {
            static byte[] Dib(int headerSize, ushort bits, uint compression, uint clrUsed, int extra)
            {
                var d = new byte[headerSize + extra];
                BinaryPrimitives.WriteUInt32LittleEndian(d, (uint)headerSize);
                BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(4), 2);
                BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(8), 2);
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(12), 1);
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(14), bits);
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), compression);
                BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(32), clrUsed);
                for (int i = headerSize; i < d.Length; i++) d[i] = (byte)i;
                return d;
            }
            static (uint Size, uint Offset) Header(byte[] bmp)
            {
                Assert.True(bmp[0] == 'B' && bmp[1] == 'M', "BM signature");
                Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(6)), "reserved");
                return (BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(2)), BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(10)));
            }
            var rgb32 = Dib(40, 32, 0, 0, 16);
            var bmp = ClipboardCodec.DibToBmp(rgb32)!;
            Assert.Equal((70u, 54u), Header(bmp));
            Assert.SequenceEqual(rgb32, bmp.Skip(14), "the DIB follows the file header unchanged");
            Assert.Equal((14u + 40 + 1024 + 4, 14u + 40 + 1024), Header(ClipboardCodec.DibToBmp(Dib(40, 8, 0, 0, 1024 + 4))!));
            Assert.Equal((14u + 40 + 64 + 4, 14u + 40 + 64), Header(ClipboardCodec.DibToBmp(Dib(40, 8, 0, 16, 64 + 4))!));
            Assert.Equal((14u + 40 + 12 + 16, 14u + 40 + 12), Header(ClipboardCodec.DibToBmp(Dib(40, 32, 3, 0, 12 + 16))!));
            Assert.Equal((14u + 124 + 16, 14u + 124), Header(ClipboardCodec.DibToBmp(Dib(124, 32, 3, 0, 16))!)); // v5: masks inside the header
            Assert.Null(ClipboardCodec.DibToBmp(new byte[39]));
            var lying = Dib(40, 32, 0, 0, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(lying, 500); // header size larger than the block
            Assert.Null(ClipboardCodec.DibToBmp(lying));
        });

        t.Test("clipboard/PNG copy encoder: signature, IHDR (RGBA8), chunk CRCs (CRC-32 check values), zlib rows give the pixels back", () =>
        {
            Assert.Equal(0xCBF43926u, ClipboardCodec.Crc32("123456789"u8, 0xFFFFFFFFu) ^ 0xFFFFFFFFu);
            var px = new byte[3 * 2 * 4];
            for (int i = 0; i < px.Length; i++) px[i] = (byte)(i * 11 + 3);
            var png = ClipboardCodec.EncodePng(new RgbaImage(3, 2, px));
            Assert.SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8));
            var chunks = new List<(string Type, byte[] Data)>();
            int at = 8;
            while (at < png.Length)
            {
                int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
                string type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
                var data = png.AsSpan(at + 8, len).ToArray();
                uint crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + len));
                Assert.Equal(ClipboardCodec.Crc32(png.AsSpan(at + 4, 4 + len), 0xFFFFFFFFu) ^ 0xFFFFFFFFu, crc, type + " CRC");
                chunks.Add((type, data));
                at += 12 + len;
            }
            Assert.SequenceEqual(new[] { "IHDR", "IDAT", "IEND" }, chunks.Select(c => c.Type));
            Assert.Equal(0xAE426082u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(png.Length - 4)), "IEND CRC is the well-known constant");
            var ihdr = chunks[0].Data;
            Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(ihdr));
            Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(ihdr.AsSpan(4)));
            Assert.SequenceEqual(new byte[] { 8, 6, 0, 0, 0 }, ihdr.Skip(8), "8-bit RGBA, deflate, filter method 0, no interlace");
            using var z = new ZLibStream(new MemoryStream(chunks[1].Data), CompressionMode.Decompress);
            using var raw = new MemoryStream();
            z.CopyTo(raw);
            var rows = raw.ToArray();
            Assert.Equal(2 * (1 + 12), rows.Length);
            Assert.True(rows[0] == 0 && rows[13] == 0, "filter type 0 on each row");
            Assert.SequenceEqual(px.Take(12), rows.Skip(1).Take(12));
            Assert.SequenceEqual(px.Skip(12), rows.Skip(14));
            Assert.Throws<ArgumentException>(() => ClipboardCodec.EncodePng(new RgbaImage(0, 1, [])));
        });

        t.Test("clipboard/private clipboard model: strings combined + normalized at the first string's place (metadata kept), first image kept, paths dropped, nothing → null", () =>
        {
            var img = new ClipboardImage(ImageFormat.Png, [1, 2, 3]);
            var img2 = new ClipboardImage(ImageFormat.Gif, [4]);
            var got = ClipboardCodec.PrivateRoundTrip(new ClipboardItem(new ClipboardExternalPaths([@"C:\a"]), new ClipboardString("a\r\n", "m"), img, "b\0", img2))!;
            Assert.Equal(2, got.Entries.Count);
            Assert.Equal(new ClipboardString("a\nb ", "m"), got.Entries[0]);
            Assert.Equal<ClipboardEntry>(img, got.Entries[1]);
            Assert.Null(ClipboardCodec.PrivateRoundTrip(new ClipboardItem()));
            Assert.Null(ClipboardCodec.PrivateRoundTrip(ClipboardItem.FromPaths([@"C:\a"])));
            Assert.Equal<ClipboardEntry>(img2, ClipboardCodec.PrivateRoundTrip(ClipboardItem.FromImage(img2))!.Entries.Single());
        });

        // ---- dispatcher queue (no window: no Win32 call) -----------------------------------------------------------------------
        t.Test("dispatcher/queue: work from many threads runs on the draining (UI) thread, FIFO per producer; IsMainThread only on the creating thread", () =>
        {
            var d = new WindowsDispatcher();
            int ui = Environment.CurrentManagedThreadId;
            Assert.True(d.IsMainThread, "creating thread is the UI thread");
            bool bgMain = true;
            var t0 = new Thread(() => bgMain = d.IsMainThread); t0.Start(); t0.Join();
            Assert.False(bgMain, "another thread is not");
            const int producers = 4, each = 250;
            var seen = new List<(int P, int I, int Tid)>();
            var threads = Enumerable.Range(0, producers).Select(p => new Thread(() => { for (int i = 0; i < each; i++) { int ii = i; d.DispatchOnMainThread(() => seen.Add((p, ii, Environment.CurrentManagedThreadId))); } })).ToList();
            threads.ForEach(x => x.Start()); threads.ForEach(x => x.Join());
            while (d.Pending > 0) d.Drain();
            Assert.Equal(producers * each, seen.Count);
            Assert.True(seen.All(s => s.Tid == ui), "every item ran on the draining thread");
            for (int p = 0; p < producers; p++)
                Assert.SequenceEqual(Enumerable.Range(0, each), seen.Where(s => s.P == p).Select(s => s.I), $"producer {p} order kept");
        });

        t.Test("dispatcher/wake: one wake-up request per batch (upstream wake_posted), re-armed by the drain", () =>
        {
            var d = new WindowsDispatcher();
            Assert.Equal(0, d.WakeRequests);
            var bg = new Thread(() => { for (int i = 0; i < 100; i++) d.DispatchOnMainThread(() => { }); });
            bg.Start(); bg.Join();
            Assert.Equal(1, d.WakeRequests, "100 items, one wake-up");
            d.Drain();
            Assert.Equal(0, d.Pending);
            d.DispatchOnMainThread(() => { });
            d.DispatchOnMainThread(() => { });
            Assert.Equal(2, d.WakeRequests, "next batch, next wake-up");
            d.Drain();
        });

        t.Test("dispatcher/drain turn: only work queued before the turn runs; work queued meanwhile waits for the next turn and requests a wake-up; a throwing item does not stop the rest", () =>
        {
            var d = new WindowsDispatcher();
            var log = new List<string>();
            d.DispatchOnMainThread(() => { log.Add("a"); d.DispatchOnMainThread(() => log.Add("c")); });
            d.DispatchOnMainThread(() => throw new InvalidOperationException("expected test exception (lane W4 drain test)"));
            d.DispatchOnMainThread(() => log.Add("b"));
            int wakes = d.WakeRequests;
            d.Drain();
            Assert.SequenceEqual(new[] { "a", "b" }, log, "the throwing item was skipped, b still ran; c waits");
            Assert.Equal(1, d.Pending);
            Assert.Equal(wakes + 1, d.WakeRequests, "leftover work re-posts a wake-up");
            d.Drain();
            Assert.SequenceEqual(new[] { "a", "b", "c" }, log);
        });

        t.Test("dispatcher/DispatchAfter: queued after the delay on the real clock (never early), in delay order; zero delay queues at once", () =>
        {
            var d = new WindowsDispatcher();
            d.DispatchAfter(TimeSpan.Zero, () => { });
            Assert.Equal(1, d.Pending, "zero delay: queued immediately");
            d.Drain();
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var fired = new List<(int Ms, double At)>();
            foreach (var ms in new[] { 90, 30, 60 }) { int m = ms; d.DispatchAfter(TimeSpan.FromMilliseconds(m), () => fired.Add((m, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds))); }
            Assert.Equal(0, d.Pending, "nothing queued before the delays");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (fired.Count < 3 && sw.Elapsed < TimeSpan.FromSeconds(10)) { d.Drain(); Thread.Sleep(1); }
            Console.WriteLine("   timers: " + string.Join(" ", fired.Select(f => $"{f.Ms}ms->{f.At:F1}")));
            Assert.SequenceEqual(new[] { 30, 60, 90 }, fired.Select(f => f.Ms), "delay order");
            foreach (var f in fired)
            {
                Assert.True(f.At >= f.Ms - 1, $"{f.Ms} ms not early ({f.At:F1})");
                Assert.True(f.At <= f.Ms + 500, $"{f.Ms} ms within 500 ms ({f.At:F1})");
            }
        });
    });
}
#pragma warning restore CA1416
