using System.Buffers.Binary;
using System.IO.Compression;
using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>W4, OS-independent parts: the open_with_system seam, clipboard byte formats and the dispatcher queue without its
/// window. Nothing here calls Win32.</summary>
#pragma warning disable CA1416 // WindowsDispatcher is Windows-annotated; with no message window it makes no Win32 call
static class ServicesPortableTests
{
    public static void Register(TestRegistry t) => t.Group("portable", t =>
    {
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

        t.Test("clipboard/PNG copy encoder: signature, IHDR (RGBA8), chunk CRCs (CRC-32 check values), zlib rows give the pixels back", () =>
        {
            Assert.Equal(0xCBF43926u, ~Png.Crc(0xFFFFFFFFu, "123456789"u8));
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
                Assert.Equal(~Png.Crc(0xFFFFFFFFu, png.AsSpan(at + 4, 4 + len)), crc, type + " CRC");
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

        // R12-ARCH: the PNG writer moved to src/Gpx (shared with HeadlessPng); the clipboard copy must keep its exact bytes.
        t.Test("clipboard/PNG copy encoder: bytes match the pre-sharing encoder on random images", () =>
            Prop.ForAll(g => (W: g.Int(1, 40), H: g.Int(1, 40), Seed: g.Int(0, int.MaxValue), Flat: g.Bool()), c =>
            {
                var px = new byte[c.W * c.H * 4];
                if (c.Flat) px.AsSpan().Fill((byte)c.Seed); else new Random(c.Seed).NextBytes(px);
                var image = new RgbaImage(c.W, c.H, px);
                Assert.SequenceEqual(OldClipboardPng.Encode(image), ClipboardCodec.EncodePng(image));
            }, cases: 60));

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
            d.DispatchOnMainThread(() => throw new InvalidOperationException("expected test exception (dispatcher drain test)"));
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
            foreach (var f in fired) Assert.True(f.At >= f.Ms - 1, $"{f.Ms} ms not early ({f.At:F1})");
        });
    });
    // ClipboardCodec.EncodePng with its chunk writer and CRC as they were before the PNG writer was shared (R12-ARCH), verbatim.
    static class OldClipboardPng
    {
        public static byte[] Encode(RgbaImage image)
        {
            using var png = new MemoryStream();
            png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
            var ihdr = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(ihdr, image.Width);
            BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), image.Height);
            ihdr[8] = 8; ihdr[9] = 6;
            Chunk(png, "IHDR", ihdr);
            using (var raw = new MemoryStream())
            {
                using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
                {
                    int stride = image.Width * 4;
                    for (int y = 0; y < image.Height; y++) { z.WriteByte(0); z.Write(image.Pixels, y * stride, stride); }
                }
                Chunk(png, "IDAT", raw.ToArray());
            }
            Chunk(png, "IEND", []);
            return png.ToArray();
        }

        static void Chunk(Stream s, string type, byte[] data)
        {
            Span<byte> head = stackalloc byte[8];
            BinaryPrimitives.WriteInt32BigEndian(head, data.Length);
            for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
            s.Write(head);
            s.Write(data);
            uint crc = Crc32(data, Crc32(head[4..], 0xFFFFFFFFu)) ^ 0xFFFFFFFFu;
            Span<byte> tail = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
            s.Write(tail);
        }

        static uint Crc32(ReadOnlySpan<byte> data, uint crc)
        {
            foreach (var b in data)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
            return crc;
        }
    }
}
#pragma warning restore CA1416
