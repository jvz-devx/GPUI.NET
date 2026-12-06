using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Imaging;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Windows.Tests;

/// <summary>
/// Child scenario "clipboard-isolated" (lane W4, G11): the real Win32 clipboard, proven without touching the user's. The clipboard
/// belongs to a window station, so the child creates its own (GpxClipboardTest-&lt;pid&gt;, CWF_CREATE_ONLY), makes it the process window
/// station, creates a desktop in it and runs a fresh UI thread on that desktop. Only after reading back the station name does it turn
/// the private clipboard off (GPX_PASTEBOARD_NAME) and write the real clipboard. Any isolation failure exits before a clipboard call.
/// Prints "child: ok|FAIL &lt;case&gt; ..." lines; exit 0 = all ok.
/// </summary>
#pragma warning disable CA1416 // Windows only
static unsafe partial class ChildProcess
{
    internal const string CreateStationFailure = "child: isolation failed: CreateWindowStationW error ";

    static int ClipboardIsolated()
    {
        string parentStation = User32.ObjectName(User32.GetProcessWindowStation()) ?? "?";
        string name = "GpxClipboardTest-" + Environment.ProcessId;
        nint ws;
        fixed (char* n = name) ws = User32.CreateWindowStationW(n, User32.CWF_CREATE_ONLY, User32.WINSTA_ALL_ACCESS, null);
        if (ws == 0)
        {
            int error = Marshal.GetLastPInvokeError();
            Console.Error.WriteLine(CreateStationFailure + error);
            return 10;
        }
        if (User32.SetProcessWindowStation(ws) == 0) { Console.WriteLine($"child: isolation failed: SetProcessWindowStation error {Marshal.GetLastPInvokeError()}"); return 11; }
        nint desk;
        fixed (char* d = "Default") desk = User32.CreateDesktopW(d, null, null, 0, User32.DESKTOP_ALL_ACCESS, null);
        if (desk == 0) { Console.WriteLine($"child: isolation failed: CreateDesktopW error {Marshal.GetLastPInvokeError()}"); return 12; }
        int code = 13;
        var thread = new Thread(() =>
        {
            if (User32.SetThreadDesktop(desk) == 0) { Console.WriteLine($"child: isolation failed: SetThreadDesktop error {Marshal.GetLastPInvokeError()}"); code = 14; return; }
            string? station = User32.ObjectName(User32.GetProcessWindowStation());
            string? desktop = User32.ObjectName(User32.GetThreadDesktop(Kernel32.GetCurrentThreadId()));
            if (station != name || station == parentStation) { Console.WriteLine($"child: isolation failed: process window station is {station}"); code = 15; return; }
            Console.WriteLine($"child: isolated station={station} desktop={desktop} (parent station {parentStation})");
            Environment.SetEnvironmentVariable("GPX_PASTEBOARD_NAME", null); // from here on: the real clipboard of the private station
            try { code = ClipboardRoundTrips(); }
            catch (Exception e) { Console.WriteLine("child: FAIL exception " + e); code = 20; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Console.WriteLine("child: done code=" + code);
        return code;
    }

    static int ClipboardRoundTrips()
    {
        var p = new WindowsPlatform();
        IPlatform ip = p;
        if (WindowsPlatform.UsesPrivateClipboard) { Console.WriteLine("child: FAIL private clipboard still on"); return 20; }
        int failures = 0;
        void Check(string what, bool ok, string detail = "")
        {
            Console.WriteLine($"child: {(ok ? "ok" : "FAIL")} {what}{(detail.Length > 0 ? " — " + detail : "")}");
            if (!ok) failures++;
        }
        uint seq0 = User32.GetClipboardSequenceNumber();

        var px = new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255, 10, 20, 30, 255, 200, 100, 50, 255 }; // 3x2, opaque
        var png = ClipboardCodec.EncodePng(new RgbaImage(3, 2, px));

        // 1. PNG: offered once, read back byte-identical.
        ip.WriteToClipboard(ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Png, png)));
        var r = ip.ReadFromClipboard();
        Check("png round trip", r?.Entries.Count == 1 && r.Image is { Format: ImageFormat.Png } i1 && i1.Bytes.AsSpan().SequenceEqual(png), Describe(r));
        Check("png formats", Formats() == "PNG", Formats());

        // 2. BMP (no common Windows name): only the PNG copy is offered; its pixels are the BMP's.
        var bmp = Bmp32(3, 2, px);
        ip.WriteToClipboard(ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Bmp, bmp)));
        r = ip.ReadFromClipboard();
        var copy = r?.Image is { Format: ImageFormat.Png } i2 ? WicImageDecoder.Decode(i2.Bytes)?.First : null;
        Check("bmp → png copy", copy is not null && copy.Width == 3 && copy.Height == 2 && copy.Pixels.AsSpan().SequenceEqual(px), Describe(r) + " " + (p.LastClipboardError ?? ""));
        Check("bmp formats", Formats() == "PNG", Formats());

        // 3. GIF: own format first (read back as GIF, byte-identical), PNG copy second.
        var gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");
        ip.WriteToClipboard(ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Gif, gif)));
        r = ip.ReadFromClipboard();
        Check("gif round trip", r?.Image is { Format: ImageFormat.Gif } i3 && i3.Bytes.AsSpan().SequenceEqual(gif), Describe(r));
        Check("gif formats", Formats() == "GIF,PNG", Formats());

        // 4. SVG: own format only (no PNG copy, as upstream).
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"4\" height=\"4\"><rect width=\"4\" height=\"4\" fill=\"red\"/></svg>"u8.ToArray();
        ip.WriteToClipboard(ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Svg, svg)));
        r = ip.ReadFromClipboard();
        Check("svg round trip", r?.Image is { Format: ImageFormat.Svg } i4 && i4.Bytes.AsSpan().SequenceEqual(svg), Describe(r));
        Check("svg formats", Formats() == "image/svg+xml", Formats());

        // 5. Text with metadata + image in one item; CRLF on the wire, LF read back, metadata kept.
        const string meta = "{\"kind\":\"lines\"}";
        ip.WriteToClipboard(new ClipboardItem(new ClipboardString("a\nb\0c", meta), new ClipboardImage(ImageFormat.Png, png)));
        r = ip.ReadFromClipboard();
        Check("text+metadata+image", r is not null && r.Entries.Count == 2 && r.Entries[0] == new ClipboardString("a\nb c", meta)
            && r.Entries[1] is ClipboardImage { Format: ImageFormat.Png } i5 && i5.Bytes.AsSpan().SequenceEqual(png), Describe(r));
        Check("text wire is CRLF + NUL", RawText() == "a\r\nb c\0", Escape(RawText()));
        Check("text+image formats", Formats().StartsWith("CF_UNICODETEXT,Gpx internal text hash,Gpx internal metadata,PNG", StringComparison.Ordinal), Formats());

        // 6. Another app replaces the text but leaves Gpx's metadata formats: the stale metadata is dropped (hash mismatch).
        WithClipboard(p, () => SetRaw(User32.CF_UNICODETEXT, U16("other\0")));
        r = ip.ReadFromClipboard();
        Check("stale metadata dropped", r?.Entries.FirstOrDefault() == new ClipboardString("other", null), Describe(r));

        // 7. CF_DIB from another app → BMP with a file header; WIC decodes it to the same pixels.
        var dib = bmp.AsSpan(14).ToArray();
        WithClipboard(p, () => { User32.EmptyClipboard(); SetRaw(User32.CF_DIB, dib); });
        r = ip.ReadFromClipboard();
        var dibPixels = r?.Image is { Format: ImageFormat.Bmp } i7 ? WicImageDecoder.Decode(i7.Bytes)?.First : null;
        Check("CF_DIB → BMP", r?.Image is { } i7b && i7b.Bytes.AsSpan().SequenceEqual(bmp) && dibPixels is not null && dibPixels.Pixels.AsSpan().SequenceEqual(px), Describe(r));

        // 8. CF_HDROP from another app → external paths (no files needed).
        string[] paths = [@"C:\gpx w4\a.txt", @"D:\ünï\b.png"];
        WithClipboard(p, () => { User32.EmptyClipboard(); SetRaw(User32.CF_HDROP, DropFiles(paths)); });
        r = ip.ReadFromClipboard();
        Check("CF_HDROP → paths", r?.Paths is { } got && got.SequenceEqual(paths), Describe(r));

        // 9. Paths are not written (as upstream): the clipboard ends up empty. 10. An empty item empties it.
        ip.WriteToClipboard(ClipboardItem.FromPaths(paths));
        Check("paths not written", ip.ReadFromClipboard() is null && Formats() == "", Formats());
        p.WriteClipboardText("x");
        ip.WriteToClipboard(new ClipboardItem());
        Check("empty item clears", ip.ReadFromClipboard() is null && Formats() == "", Formats());

        // 11. Plain text API.
        p.WriteClipboardText("x\ny");
        Check("WriteClipboardText/ReadClipboardText", p.ReadClipboardText() == "x\ny" && RawText() == "x\r\ny\0", Escape(RawText()));

        uint seq1 = User32.GetClipboardSequenceNumber();
        Check("private station clipboard was written", seq1 > seq0, $"sequence {seq0} -> {seq1}");
        Console.WriteLine($"child: failures={failures}");
        return failures == 0 ? 0 : 20;
    }

    static string Describe(ClipboardItem? item) => item?.ToString() ?? "null";
    static string Escape(string? s) => s is null ? "null" : s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\0", "\\0");
    static byte[] U16(string s) => MemoryMarshal.AsBytes(s.AsSpan()).ToArray();

    static void WithClipboard(WindowsPlatform p, Action body)
    {
        if (User32.OpenClipboard(p.WinDispatcher.MessageWindow) == 0) throw new InvalidOperationException("OpenClipboard failed");
        try { body(); } finally { User32.CloseClipboard(); }
    }

    static void SetRaw(uint format, ReadOnlySpan<byte> data)
    {
        nint h = Kernel32.GlobalAlloc(Kernel32.GMEM_MOVEABLE, (nuint)data.Length);
        var ptr = Kernel32.GlobalLock(h);
        data.CopyTo(new Span<byte>(ptr, data.Length));
        Kernel32.GlobalUnlock(h);
        if (User32.SetClipboardData(format, h) == 0) { Kernel32.GlobalFree(h); throw new InvalidOperationException($"SetClipboardData({format}) failed"); }
    }

    /// <summary>The formats on the clipboard in placement order, without the ones Windows synthesizes for text (CF_TEXT, CF_OEMTEXT,
    /// CF_LOCALE).</summary>
    static string Formats()
    {
        if (User32.OpenClipboard(0) == 0) return "(open failed)";
        try
        {
            var names = new List<string>();
            uint f = 0;
            char* buf = stackalloc char[128];
            while ((f = User32.EnumClipboardFormats(f)) != 0)
            {
                string n = f switch
                {
                    13 => "CF_UNICODETEXT", 8 => "CF_DIB", 15 => "CF_HDROP", 1 or 7 or 16 => "",
                    _ => User32.GetClipboardFormatNameW(f, buf, 128) is var len and > 0 ? new string(buf, 0, len) : "#" + f,
                };
                if (n.Length > 0) names.Add(n);
            }
            return string.Join(",", names);
        }
        finally { User32.CloseClipboard(); }
    }

    static string? RawText()
    {
        if (User32.OpenClipboard(0) == 0) return null;
        try { return WindowsPlatform.ReadBytes(User32.CF_UNICODETEXT) is { } b ? new string(MemoryMarshal.Cast<byte, char>(b)) : null; }
        finally { User32.CloseClipboard(); }
    }

    /// <summary>A bottom-up 32-bit BI_RGB BMP file (BGRA rows) for straight RGBA pixels.</summary>
    static byte[] Bmp32(int w, int h, byte[] rgba)
    {
        int size = 14 + 40 + w * h * 4;
        var b = new byte[size];
        b[0] = (byte)'B'; b[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(2), size);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(18), w);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(22), h);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(28), 32);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(34), w * h * 4);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int s = (y * w + x) * 4, d = 54 + ((h - 1 - y) * w + x) * 4;
                b[d] = rgba[s + 2]; b[d + 1] = rgba[s + 1]; b[d + 2] = rgba[s]; b[d + 3] = rgba[s + 3];
            }
        return b;
    }

    /// <summary>A CF_HDROP block: DROPFILES (pFiles = 20, wide) then the NUL-separated paths and a final NUL.</summary>
    static byte[] DropFiles(string[] paths)
    {
        var text = string.Join("\0", paths) + "\0\0";
        var b = new byte[20 + text.Length * 2];
        BinaryPrimitives.WriteInt32LittleEndian(b, 20);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 1); // fWide
        MemoryMarshal.AsBytes(text.AsSpan()).CopyTo(b.AsSpan(20));
        return b;
    }
}
#pragma warning restore CA1416
