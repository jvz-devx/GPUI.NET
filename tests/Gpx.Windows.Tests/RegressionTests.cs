using System.Buffers.Binary;
using System.Text.Json;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Accessibility;
using Gpx.Platform.Windows.Input;
using Gpx.Platform.Windows.Interop;
using Gpx.Platform.Windows.Rendering;
using Gpx.Testing;
using Gpx.TestShared;

namespace Gpx.Windows.Tests;

/// <summary>Seeded property tests, one per bug fixed in the Windows backend. The comment above each names the fixing commit.</summary>
#pragma warning disable CA1416 // pure code and the dispatcher without a message window: no Win32 call
static unsafe class RegressionTests
{
    /// <summary>Runs <paramref name="check"/> on the pinned inputs (the examples the property replaced), then on generated ones.</summary>
    static void Cases<T>(T[] pinned, Func<Gen, T> generate, Action<T> check, int cases = Prop.DefaultCases)
    {
        foreach (var input in pinned) check(input);
        Prop.ForAll(generate, check, cases);
    }

    static readonly string[] Strokes = ["ctrl", "alt", "shift", "cmd", "fn", "secondary", "a", "K", "f5", "f99", "enter", "-", "+", "Ctrl+D", "then", "漢", "unknown-12", ""];

    public static void Register(TestRegistry suite) => suite.Group("regress", t =>
    {
        // WindowsEnvironment.Json dropped \r, wrote tabs and other control characters raw and never escaped keys (invalid JSON).
        t.Test("environment: Json escapes control characters, quotes and backslashes in extra keys and values so the evidence parses", () =>
        {
            const string nasty = "a\"b\\c\nd\re\tf\u0001g\u001f é 中 😀 \u2028";
            string json = WindowsEnvironment.Json([new(nasty, nasty), new("plain", "x\r\n")]);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Assert.Equal(nasty, doc.RootElement.GetProperty(nasty).GetString(), json);
            Assert.Equal("x\r\n", doc.RootElement.GetProperty("plain").GetString(), "\\r is kept, not dropped");
            Assert.True(doc.RootElement.TryGetProperty("execution_mode", out _) && doc.RootElement.TryGetProperty("utc", out _), json);
        });
        // R12-WINDESK: ExecutionMode keyed on RuntimeFeature.IsDynamicCodeSupported, which PublishAot=true also turns off in the JIT
        // build, so the examples' Debug builds on the Windows VM reported "aot". Runs this suite's dll again under dotnet exec with that
        // switch off in a copy of its runtimeconfig.
        t.Test("environment: a JIT process with IsDynamicCodeSupported switched off (PublishAot builds) reports a jit execution mode", () =>
        {
            string dotnet = Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..",
                OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
            string dll = Path.Combine(AppContext.BaseDirectory, "Gpx.Windows.Tests.dll"), config = Path.ChangeExtension(dll, ".runtimeconfig.json");
            if (!File.Exists(dotnet) || !File.Exists(config))
                throw new TestSkippedException($"needs a framework-dependent JIT run with the dotnet host ({dotnet}) and {Path.GetFileName(config)}");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(config))!.AsObject();
            var options = json["runtimeOptions"]!.AsObject();
            if (options["configProperties"] is not System.Text.Json.Nodes.JsonObject properties) options["configProperties"] = properties = new();
            properties["System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported"] = false;
            string copy = Path.Combine(Path.GetTempPath(), $"gpx-execution-mode-{Environment.ProcessId}.runtimeconfig.json");
            File.WriteAllText(copy, json.ToJsonString());
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(dotnet) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var arg in new[] { "exec", "--runtimeconfig", copy, dll, ChildProcess.Flag, "execution-mode" }) psi.ArgumentList.Add(arg);
                using var p = System.Diagnostics.Process.Start(psi)!;
                var stderr = p.StandardError.ReadToEndAsync();
                string stdout = p.StandardOutput.ReadToEnd();
                Assert.True(p.WaitForExit(60_000), "child exited");
                string show = stdout.Trim() + " | " + stderr.Result.Trim();
                Assert.Equal(0, p.ExitCode, show);
                Assert.True(stdout.Contains("dynamic-code=False", StringComparison.Ordinal), "the child runs with the PublishAot switch off: " + show);
                Assert.True(stdout.Contains("mode=jit-", StringComparison.Ordinal), "a JIT process reports jit-*: " + show);
            }
            finally { File.Delete(copy); }
        });

        // 4c140a2: Format threw FormatException on text that is not binding syntax (a hand-written label).
        t.Test("keys: menu shortcut text never throws and shows text it cannot parse as written", () => Prop.ForAll(
            g => string.Join(g.Pick(" ", "  ", "-", "+"), g.List(0, 4, g => g.Pick(Strokes))),
            text =>
            {
                string shown = WindowsKeyDisplay.Format(text);
                if (string.IsNullOrWhiteSpace(text)) { Assert.Equal("", shown); return; }
                bool parses = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(s => { try { Keystroke.Parse(s); return true; } catch (FormatException) { return false; } });
                if (!parses) Assert.Equal(text, shown);
                else Assert.True(shown.Length > 0, "parsed strokes are shown");
            }));

        // 535ec81: OEM key names are the layout's unshifted character lower-cased, so a recorded "ctrl-<key>" parses back to the same key.
        t.Test("keys: every virtual-key name round-trips through Keystroke.Parse", () => Cases(
            Enumerable.Range(0, 256).Select(vk => (Vk: vk, Char: '\0')).ToArray(),
            g => (Vk: g.Int(0, 255), Char: g.Pick('a', 'A', 'Ö', ';', '-', '+', '=', '[', '#', 'ß', '漢', (char)g.Int(0x21, 0xD7FF))),
            x =>
            {
                if (char.IsWhiteSpace(x.Char)) return; // MapVirtualKey never reports a blank as an OEM key's character
                var name = Win32InputMapping.KeyName(x.Vk, x.Char);
                if (name is null) return;
                Assert.Equal(name, Keystroke.Parse("ctrl-" + name).Key);
                Assert.Equal(new Modifiers(Control: true), Keystroke.Parse("ctrl-" + name).Modifiers);
            }));

        // 4c140a2 (src/Gpx/Platform/Input.cs): keys recorded as unknown-<code> did not parse back.
        t.Test("keys: recorded unknown-<code> keys round-trip with any modifiers; malformed codes are rejected", () =>
        {
            Cases([new Keystroke(Modifiers.None, "unknown-50"), new Keystroke(new Modifiers(Control: true, Platform: true), "unknown-50")],
                g => new Keystroke(new Modifiers(g.Bool(), g.Bool(), g.Bool(), g.Bool(), g.Bool()), "unknown-" + g.Int(0, 65535)),
                k => Assert.Equal(k, Keystroke.Parse(k.ToString())));
            Assert.Equal("unknown-65535", Keystroke.Parse("CTRL-UNKNOWN-65535").Key);
            foreach (var text in new[] { "unknown-", "unknown-x", "unknown-１２", "ctrl-unknown-1x" })
                Assert.Throws<FormatException>(() => Keystroke.Parse(text));
        });

        // 535ec81: mouse lParam coordinates are signed 16-bit (GET_X_LPARAM); LOWORD gave 65535 left of or above the client area.
        t.Test("input: mouse lParam coordinates are signed 16-bit whatever the upper bits hold", () => Cases(
            [(X: (short)10, Y: (short)20, High: 0), (X: (short)-5, Y: (short)-7, High: 0), (X: (short)-5, Y: (short)-7, High: -1)],
            g => (X: (short)g.Int(short.MinValue, short.MaxValue), Y: (short)g.Int(short.MinValue, short.MaxValue), High: g.Int(int.MinValue, int.MaxValue)),
            p =>
            {
                nint lParam = (nint)(((long)p.High << 32) | ((long)(ushort)p.Y << 16) | (ushort)p.X);
                Assert.Equal(((int)p.X, (int)p.Y), Win32InputMapping.PointFromLParam(lParam));
            }));

        // 535ec81: AltGr arrives as ctrl+alt and must still type; ctrl alone, the Windows key and control characters never type.
        t.Test("input: AltGr (ctrl+alt) types; ctrl alone, the Windows key and control characters do not", () => Cases<(string? Typed, Modifiers Mods)>(
            [(Typed: (string?)"a", Mods: Modifiers.None), ("a", new Modifiers(Control: true)), ("€", new Modifiers(Control: true, Alt: true)),
             ("a", new Modifiers(Platform: true)), ("\r", Modifiers.None), (null, Modifiers.None)],
            g => (Typed: g.Chance(0.1) ? null : g.String(0, 3, "aé€\r\t\u0001😀"), Mods: new Modifiers(g.Bool(), g.Bool(), g.Bool(), g.Bool())),
            x =>
            {
                bool types = !string.IsNullOrEmpty(x.Typed) && !x.Mods.Platform && (!x.Mods.Control || x.Mods.Alt) && !x.Typed.Any(char.IsControl);
                Assert.Equal(types ? x.Typed : null, KeyText.KeyChar(x.Typed, x.Mods));
            }));

        // 535ec81: CF_UNICODETEXT must hold no embedded NUL (a reader stops there) and carry CRLF; metadata is kept only for its own text.
        t.Test("clipboard: any text survives the CF_UNICODETEXT round trip and keeps its metadata hash only for that text", () =>
        {
            Prop.ForAll(g => (Text: g.String(0, 24, "ab \r\n\0é漢"), Other: g.String(0, 6, "ab\n")), x =>
            {
                char[] wire = ClipboardCodec.WireText(x.Text);
                Assert.True(wire[^1] == '\0' && Array.IndexOf(wire, '\0') == wire.Length - 1, "exactly one NUL, at the end");
                for (int i = 0; i < wire.Length; i++) if (wire[i] == '\n') Assert.True(i > 0 && wire[i - 1] == '\r', "LF only as CRLF on the wire");
                string read = ClipboardCodec.ReadWireText(wire);
                Assert.Equal(ClipboardCodec.NormalizedText(x.Text), read);
                Assert.Equal(read, ClipboardCodec.ReadWireText(new string(wire) + "garbage after the terminator"));
                var block = ClipboardCodec.HashBlock(read);
                Assert.Equal(8, block.Length, "metadata hash block is exactly 8 bytes");
                Assert.True(ClipboardCodec.HashMatches(block, read), "own text");
                Assert.Equal(read == x.Other, ClipboardCodec.HashMatches(block, x.Other));
                Assert.False(ClipboardCodec.HashMatches(block.AsSpan(0, 7), read), "short block");
            });
            Assert.Equal("a b\r\nc\r\n\0", new string(ClipboardCodec.WireText("a\0b\r\nc\n")));
            Assert.Equal("a b\nc\n", ClipboardCodec.NormalizedText("a\0b\r\nc\n"));
            Assert.Equal("x\ny", ClipboardCodec.ReadWireText("x\r\ny\0garbage after the terminator".AsSpan()));
            Assert.Equal("no terminator", ClipboardCodec.ReadWireText("no terminator".AsSpan()));
            Assert.Equal("", ClipboardCodec.ReadWireText("\0".AsSpan()));
            Assert.Equal("π 😀\n", ClipboardCodec.ReadWireText(ClipboardCodec.WireText("π 😀\n")));
            Assert.Equal(ClipboardString.TextHash("a\nb"), BinaryPrimitives.ReadUInt64LittleEndian(ClipboardCodec.HashBlock("a\nb")));
            Assert.Equal("Gpx internal text hash", ClipboardCodec.HashFormatName);
            Assert.Equal("Gpx internal metadata", ClipboardCodec.MetadataFormatName);
        });

        // 535ec81: CF_DIB → BMP counts BI_BITFIELDS/BI_ALPHABITFIELDS masks only after a 40-byte header (V4/V5 headers contain them).
        t.Test("clipboard: CF_DIB → BMP puts the pixel offset after header and colour table for any header, depth and compression", () =>
        {
            static void Check((int Header, ushort Bits, uint Compression, uint Used, int Extra, int Claimed) x)
            {
                var dib = new byte[x.Header + x.Extra];
                if (dib.Length >= 4) BinaryPrimitives.WriteUInt32LittleEndian(dib, (uint)x.Claimed);
                if (dib.Length >= 36)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), x.Bits);
                    BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), x.Compression);
                    BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(32), x.Used);
                }
                for (int i = 36; i < dib.Length; i++) dib[i] = (byte)i;
                var bmp = ClipboardCodec.DibToBmp(dib);
                if (dib.Length < 40 || x.Claimed < 40 || x.Claimed > dib.Length) { Assert.Null(bmp); return; }
                // Above 8 bpp the optional colour table of biClrUsed entries follows the masks (R13-INV2, V21; it was left out before).
                uint table = x.Bits <= 8 ? (x.Used == 0 ? 1u << x.Bits : x.Used) * 4
                    : (x.Claimed == 40 ? x.Compression switch { 3 => 12u, 6 => 16u, _ => 0u } : 0u) + x.Used * 4;
                Assert.True(bmp![0] == 'B' && bmp[1] == 'M', "BM signature");
                Assert.Equal((uint)(14 + dib.Length), BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(2)), "file size");
                Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(6)), "reserved");
                Assert.Equal(14 + (uint)x.Claimed + table, BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(10)), "pixel offset");
                Assert.SequenceEqual(dib, bmp.Skip(14), "the DIB follows the file header unchanged");
            }
            foreach (var pinned in new[] { (40, (ushort)32, 0u, 0u, 16, 40), (40, (ushort)8, 0u, 0u, 1028, 40), (40, (ushort)8, 0u, 16u, 68, 40),
                         (40, (ushort)32, 3u, 0u, 28, 40), (124, (ushort)32, 3u, 0u, 16, 124), (39, (ushort)32, 0u, 0u, 0, 39), (40, (ushort)32, 0u, 0u, 0, 500),
                         (40, (ushort)32, 3u, 2u, 36, 40), (40, (ushort)24, 0u, 3u, 24, 40), (124, (ushort)32, 3u, 1u, 20, 124) })
                Check(pinned);
            Prop.ForAll(g =>
            {
                int header = g.Pick(40, 52, 56, 108, 124, g.Int(0, 160));
                return (header, g.Pick<ushort>(1, 4, 8, 16, 24, 32), g.Pick(0u, 1u, 3u, 6u), g.Chance(0.5) ? 0u : (uint)g.Int(1, 256), g.Int(0, 64),
                    g.Chance(0.9) ? header : g.Int(0, 300));
            }, Check);
        });

        // R13-INV2 counterexample (V21): at 16/24/32 bpp the pixel offset left out the optional colour table that biClrUsed sizes
        // (BITMAPINFOHEADER: "If biBitCount is 16 or greater, the biClrUsed member specifies the size of the color table ... If
        // biBitCount equals 16 or 32, the optimal color palette starts immediately following the three DWORD masks"), so a reader
        // took the table for the first pixels. A huge biClrUsed also wrapped the 32-bit offset back inside the block.
        t.Test("clipboard: CF_DIB → BMP pixel offset lands on the first pixel of any well-formed packed DIB, and never wraps", () =>
        {
            Prop.ForAll(g =>
            {
                ushort bits = g.Pick<ushort>(1, 4, 8, 16, 24, 32);
                int header = g.Pick(40, 108, 124);
                uint compression = bits is 16 or 32 && g.Bool() ? 3u : 0u;
                uint used = g.Chance(0.4) ? 0u : (uint)g.Int(1, bits <= 8 ? 1 << bits : 256);
                return (Header: header, Bits: bits, Compression: compression, Used: used, Pixels: g.Int(1, 48), Seed: g.Int(0, 255));
            }, x =>
            {
                int masks = x.Header == 40 && x.Compression == 3 ? 12 : 0;
                int table = (x.Bits <= 8 && x.Used == 0 ? 1 << x.Bits : (int)x.Used) * 4;
                var dib = new byte[x.Header + masks + table + x.Pixels];
                BinaryPrimitives.WriteUInt32LittleEndian(dib, (uint)x.Header);
                BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12), 1);
                BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), x.Bits);
                BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), x.Compression);
                BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(32), x.Used);
                for (int i = x.Header; i < x.Header + masks + table; i++) dib[i] = 0xAA;                       // masks and palette entries
                for (int i = 0; i < x.Pixels; i++) dib[x.Header + masks + table + i] = (byte)(x.Seed + i + 1); // pixels, never 0xAA first
                if (dib[x.Header + masks + table] == 0xAA) dib[x.Header + masks + table] = 0x55;
                var bmp = ClipboardCodec.DibToBmp(dib)!;
                uint offset = BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(10));
                Assert.Equal((uint)(14 + x.Header + masks + table), offset, $"{x.Bits} bpp, header {x.Header}, compression {x.Compression}, biClrUsed {x.Used}");
                Assert.SequenceEqual(dib.AsSpan(x.Header + masks + table).ToArray(), bmp.AsSpan((int)offset).ToArray(), "the bytes at the offset are the pixels");
            }, cases: 200);
            // A biClrUsed whose table would put the pixels past 4 GiB has no valid offset: no image, rather than a wrapped offset.
            Prop.ForAll(g => (Bits: g.Pick<ushort>(1, 8, 16, 24, 32), Used: (uint)g.Int(0x3FFF_FFF0, int.MaxValue) | (g.Bool() ? 0x8000_0000u : 0u)), x =>
            {
                var dib = new byte[64];
                BinaryPrimitives.WriteUInt32LittleEndian(dib, 40);
                BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), x.Bits);
                BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(32), x.Used);
                var bmp = ClipboardCodec.DibToBmp(dib);
                ulong want = 14ul + 40 + (ulong)x.Used * 4;
                if (want > uint.MaxValue) Assert.Null(bmp, $"biClrUsed {x.Used:x}: offset {want:x} does not fit 32 bits");
                else Assert.Equal((uint)want, BinaryPrimitives.ReadUInt32LittleEndian(bmp!.AsSpan(10)), $"biClrUsed {x.Used:x}");
            }, cases: 60);
        });

        // 535ec81 (docs/WINDOWS-BACKEND.md 6b): the fixed 1024x700 default overflowed a 640x432 work area, so centering margins went negative.
        t.Test("window: the default client size plus frame fits any work area at any scale and is at least 1 px", () =>
        {
            var frame = new RECT { left = -8, top = -31, right = 8, bottom = 8 };
            Assert.Equal(new Size(1024, 700), WindowsWindow.FitDefault(new Size(1024, 700), new RECT { right = 1920, bottom = 1040 }, frame, 1f));
            Assert.Equal(new Size(624, 393), WindowsWindow.FitDefault(new Size(1024, 700), new RECT { right = 640, bottom = 432 }, frame, 1f));
            Assert.Equal(new Size(1, 1), WindowsWindow.FitDefault(new Size(1024, 700), new RECT(), frame, 1f));
            Assert.Equal(new Size(628, 331), WindowsWindow.FitDefault(new Size(1024, 700), new RECT { right = 1280, bottom = 720 }, new RECT { left = -12, top = -45, right = 12, bottom = 12 }, 2f));
            Prop.ForAll(g =>
            {
                int left = g.Int(-2000, 2000), top = g.Int(-1000, 1000), inset = g.Int(0, 16);
                return (Work: new RECT { left = left, top = top, right = left + g.Int(0, 4000), bottom = top + g.Int(0, 2400) },
                    Frame: new RECT { left = -inset, top = -g.Int(0, 64), right = inset, bottom = inset }, Scale: g.Pick(1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f, 3f));
            }, x =>
            {
                var size = WindowsWindow.FitDefault(new Size(1024, 700), x.Work, x.Frame, x.Scale);
                Assert.True(size.Width >= 1 && size.Height >= 1 && size.Width <= 1024 && size.Height <= 700, "1 px .. preferred: " + size);
                Assert.True(size.Width == MathF.Floor(size.Width) && size.Height == MathF.Floor(size.Height), "whole logical pixels");
                int workW = x.Work.right - x.Work.left, workH = x.Work.bottom - x.Work.top;
                int frameW = x.Frame.right - x.Frame.left, frameH = x.Frame.bottom - x.Frame.top;
                if (workW - frameW >= x.Scale) Assert.True(size.Width * x.Scale + frameW <= workW + 0.01f, $"width {size.Width} fits {workW}");
                if (workH - frameH >= x.Scale) Assert.True(size.Height * x.Scale + frameH <= workH + 0.01f, $"height {size.Height} fits {workH}");
            });
        });

        // 535ec81 (docs 6b, power mode): only a 4-byte GUID_POWER_SAVING_STATUS payload of 0 or 1 is a Battery Saver change.
        t.Test("power: only a 4-byte GUID_POWER_SAVING_STATUS payload of 0 or 1 changes the power mode", () =>
        {
            Assert.Null(PowerSettings.PowerSavingStatus(null));
            Assert.Equal("e00958c0-c213-4ace-ac77-fecced2eeea5", PowerSettings.GUID_POWER_SAVING_STATUS.ToString());
            byte* b = stackalloc byte[24];
            var on = PowerSettings.GUID_POWER_SAVING_STATUS;
            Cases<(Guid Guid, uint Length, uint Value)>([(on, Length: 4u, Value: 1u), (on, 4u, 0u), (on, 4u, 2u), (on, 1u, 1u), (Guid.Empty, 4u, 1u)], g => (Guid: g.Chance(0.7) ? PowerSettings.GUID_POWER_SAVING_STATUS : new Guid(g.Int(int.MinValue, int.MaxValue), 0, 0, new byte[8]),
                Length: g.Chance(0.7) ? 4u : (uint)g.Int(0, 64), Value: g.Chance(0.8) ? (uint)g.Int(0, 2) : (uint)g.Int(int.MinValue, int.MaxValue)), x =>
            {
                *(Guid*)b = x.Guid; *(uint*)(b + 16) = x.Length; *(uint*)(b + 20) = x.Value;
                bool? expected = x.Guid == PowerSettings.GUID_POWER_SAVING_STATUS && x.Length == 4 && x.Value <= 1 ? x.Value == 1 : null;
                Assert.Equal(expected, PowerSettings.PowerSavingStatus(b));
            });
        });

        // bed8a8e: an explicit CPU renderer was reported as a fallback reason. 1fff5cb: a Direct3D11 request fell through to wgpu or GDI.
        t.Test("renderer: CPU and Direct3D11 bypass registered factories; only Direct3D11 probes and starts its built-in renderer", () => Cases(
            [(Name: "d3d11", Upper: false, Pad: "", Factory: 0, Preference: RendererPreference.Direct3D11)],
            g => (Name: g.Pick("software", "cpu", "cg", "coregraphics", "d3d11"), Upper: g.Bool(), Pad: g.Pick("", " ", "\t"),
                Factory: g.Pick(0, 1, 2), Preference: g.Pick(RendererPreference.Auto, RendererPreference.Wgpu, RendererPreference.Software)),
            x =>
            {
                string? spelled = x.Preference == RendererPreference.Direct3D11 ? null : x.Pad + (x.Upper ? x.Name.ToUpperInvariant() : x.Name) + x.Pad;
                var request = RendererSelection.Choice(spelled, x.Preference);
                var factory = x.Factory switch { 0 => null, 1 => new StubFactory(SurfaceKind.WaylandSurface), _ => (IRendererFactoryBackend)new StubFactory(SurfaceKind.Win32Hwnd) };
                int preflights = 0, creates = 0, lookups = 0;
                var startup = new RendererSelection.Startup(request, () => { preflights++; return SurfacePreflight.Passed(); },
                    _ => throw new Exception("unexpected registered renderer"), () => { creates++; return new StubRenderer("d3d11"); },
                    _ => { lookups++; return factory; });
                using var renderer = startup.TryCreateGpu(out var reason);
                Assert.Null(reason);
                Assert.Equal(0, lookups);
                if (x.Name == "d3d11")
                {
                    Assert.Equal("d3d11", renderer?.Info.Renderer);
                    Assert.Equal((1, 1), (preflights, creates));
                }
                else
                {
                    Assert.True(request.UsesCpu, spelled);
                    Assert.Null(renderer);
                    Assert.Equal((0, 0), (preflights, creates));
                }
            }));

        // 9cddd45: due timers ran in alarm-delivery order, and a timer whose alarm fired early ran early.
        t.Test("dispatcher: DispatchAfter runs every action in deadline order, never before its deadline, whatever the alarm delivery", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new WindowsDispatcher(new ManualDispatcherClock()).DispatchAfter(TimeSpan.MaxValue, () => { }));
            Cases([[(0, 90), (0, 30), (0, 60), (0, 30), (3, 0), (2, 100), (0, 0), (4, 0)]], g => g.List(1, 24, g => (Op: g.Int(0, 4), Ms: g.Int(0, 80))).ToArray(), ops =>
            {
                var clock = new ManualDispatcherClock();
                var dispatcher = new WindowsDispatcher(clock);
                var deadlines = new List<long>();
                var ran = new List<int>();
                long now = 0;
                void Run() { dispatcher.Drain(); foreach (int id in ran) Assert.True(deadlines[id] <= now, $"timer {id} (due {deadlines[id]} ms) ran early at {now} ms"); }
                foreach (var (op, ms) in ops)
                    switch (op)
                    {
                        case 0 or 1: int id = deadlines.Count; deadlines.Add(now + ms); dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(ms), () => ran.Add(id)); break;
                        case 2: now += ms; clock.Advance(TimeSpan.FromMilliseconds(ms)); break;
                        case 3: if (clock.ArmedCount > 0) clock.FireEarly(); clock.DeliverDueNewestFirst(); Run(); break;
                        default: clock.DeliverDueNewestFirst(); Run(); break;
                    }
                now += 100; clock.Advance(TimeSpan.FromMilliseconds(100));
                clock.DeliverDueNewestFirst();
                Run();
                Assert.SequenceEqual(Enumerable.Range(0, deadlines.Count).OrderBy(i => deadlines[i]), ran, "deadline order, ties in registration order");
                dispatcher.Shutdown();
            });
        });

        // 535ec81: evidence JSON escaped only quotes and backslashes; a control character made the file unparseable.
        t.Test("evidence: every string round-trips through the JSON writer", () =>
        {
            Assert.Equal("null", Evidence.Q(null));
            string controls = new(Enumerable.Range(0, 32).Select(i => (char)i).ToArray());
            foreach (char c in controls) Assert.True(Evidence.Q(controls).Contains($"\\u{(int)c:x4}", StringComparison.OrdinalIgnoreCase), $"escape for U+{(int)c:X4}");
            Cases([controls + "\"\\ literal \\u001a\r\n\t"], g => string.Concat(g.List(0, 8, g => g.Chance(0.4) ? ((char)g.Int(0, 31)).ToString() : g.Pick("\"", "\\", "\\u001a", g.String(0, 4)))), s =>
            {
                using var document = JsonDocument.Parse(Evidence.Q(s));
                Assert.Equal(s, document.RootElement.GetString());
            });
        });

        // 535ec81 (docs 6b, console-session a11y lifecycle failure): every surviving node got a UIA element on each tree update,
        // even when nothing a UIA client listens for had changed. This checks RaisesPropertyChange, the predicate ApplyTree uses to
        // skip a node; ApplyTree itself needs a UIA provider and runs only on Windows.
        t.Test("a11y: a node whose announced properties did not change raises no property change", () => Prop.ForAll(g =>
        {
            AccessibilityNode Node() => new(0, -1, "n", null, AccessibilityRole.Button, g.Pick<string?>(null, "a", "b"), null, g.Pick<string?>(null, "v", "w"),
                null, null, g.Pick<AccessibilityToggled?>(null, AccessibilityToggled.False, AccessibilityToggled.True), g.Pick<bool?>(null, true, false),
                g.Pick<bool?>(null, true, false), g.Bool(), g.Pick<double?>(null, 0, 1), null, null, null, null, null, null, null, null, null, null,
                new Bounds(new Point(0, 0), new Size(10, 10)), false, AccessibilityActions.None) { IsSecure = g.Bool(), ValueLength = g.Pick<int?>(null, 3) };
            // Each announced field moves to another value one time in five, so some cases change none, one or several.
            T Flip<T>(T current, params T[] values) => g.Chance(0.2) ? g.Pick(values.Where(v => !EqualityComparer<T>.Default.Equals(v, current)).ToArray()) : current;
            var old = Node();
            var moved = old with { Bounds = new Bounds(new Point(g.Int(0, 99), g.Int(0, 99)), new Size(g.Int(1, 99), 10)), Focused = g.Bool(),
                Description = g.Pick<string?>(null, "d"), Placeholder = g.Pick<string?>(null, "p"), Index = g.Int(0, 9), Actions = AccessibilityActions.Click };
            var other = moved with
            {
                Label = Flip(old.Label, null, "a", "b"), Value = Flip(old.Value, null, "v", "w"), IsSecure = Flip(old.IsSecure, false, true),
                ValueLength = Flip(old.ValueLength, null, 3), Disabled = Flip(old.Disabled, false, true),
                Toggled = Flip(old.Toggled, null, AccessibilityToggled.False, AccessibilityToggled.True), Selected = Flip(old.Selected, null, true, false),
                Expanded = Flip(old.Expanded, null, true, false), NumericValue = Flip(old.NumericValue, null, 0, 1),
            };
            return (Old: old, Moved: moved, Other: other);
        }, x =>
        {
            Assert.False(WindowsAccessibility.RaisesPropertyChange(x.Old, x.Moved), "layout, focus and description changes raise nothing");
            var (o, n) = (x.Old, x.Other);
            // UIA has no "unset" toggle, range, expand or selection state: a change to null in those is not announced.
            string[] changed = [.. new (string Field, bool Announced)[]
            {
                ("Label", o.Label != n.Label), ("Value", o.Value != n.Value), ("IsSecure", o.IsSecure != n.IsSecure),
                ("ValueLength", o.ValueLength != n.ValueLength), ("Disabled", o.Disabled != n.Disabled),
                ("Toggled", o.Toggled != n.Toggled && n.Toggled is not null), ("NumericValue", o.NumericValue != n.NumericValue && n.NumericValue is not null),
                ("Expanded", o.Expanded != n.Expanded && n.Expanded is not null), ("Selected", o.Selected != n.Selected && n.Selected is not null),
            }.Where(f => f.Announced).Select(f => f.Field)];
            Assert.Equal(changed.Length > 0, WindowsAccessibility.RaisesPropertyChange(o, n), $"announced changes [{string.Join(", ", changed)}]");
        }));
    });
}
#pragma warning restore CA1416
