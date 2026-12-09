using System.Runtime.Versioning;
using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Rendering;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// The CPU presenters reuse their frame pixels between draws, so a capture has to be a copy that later frames leave alone. Their
// vectorized pixel packing must match the scalar formulas for every byte value and every tail length.
internal static class SoftwarePresenterTests
{
    internal static void Register(TestRegistry t) => t.Group("software-presenter", t =>
    {
        t.Test("socketpair/wayland captures keep their pixels while later frames reuse the renderer's frames", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            WaylandWindowTests.WithServer(CapturesSurviveLaterFrames);
        });
        t.Test("wayland premultiply equals (c * a + 127) / 255 for all 65,536 channel and alpha pairs", () =>
        {
            // Pixel k holds c = k % 256 in red, 255 - c in green and a spread of c in blue, with alpha k / 256.
            var rgba = new byte[65536 * 4];
            for (int k = 0; k < 65536; k++)
            {
                int c = k & 255;
                rgba[k * 4] = (byte)c; rgba[k * 4 + 1] = (byte)(255 - c); rgba[k * 4 + 2] = (byte)(c * 7 + 3); rgba[k * 4 + 3] = (byte)(k >> 8);
            }
            var packed = new uint[65536];
            foreach (bool opaque in new[] { false, true })
            {
                WaylandPixels.Pack(rgba, packed, opaque);
                for (int k = 0; k < packed.Length; k++)
                    if (packed[k] != WaylandScalar(rgba, k, opaque))
                        Assert.Fail($"opaque={opaque} pixel {k} (c={k & 255}, a={k >> 8}): expected {WaylandScalar(rgba, k, opaque):x8}, got {packed[k]:x8}");
            }
        });
        t.Test("wayland and x11 packing match the scalar formulas at every length from 0 to 40 pixels", () =>
        {
            var rng = new Random(7);
            var bytes = new byte[41 * 4 + 3];
            rng.NextBytes(bytes);
            for (int k = 0; k < 8; k++) { bytes[k * 4 + 3] = 0; bytes[(k + 8) * 4 + 3] = 255; }
            for (int offset = 0; offset < 4; offset++)
                for (int n = 0; n <= 40; n++)
                {
                    var rgba = bytes.AsSpan(offset, n * 4);
                    var x11 = new uint[n + 1];
                    X11Pixels.Pack(rgba, x11.AsSpan(1));
                    Assert.Equal(0u, x11[0], "x11 writes only its destination");
                    for (int k = 0; k < n; k++)
                        Assert.Equal((uint)(rgba[k * 4] << 16 | rgba[k * 4 + 1] << 8 | rgba[k * 4 + 2]), x11[k + 1], $"x11 n={n} offset={offset} pixel {k}");
                    foreach (bool opaque in new[] { false, true })
                    {
                        var wayland = new uint[n + 1];
                        WaylandPixels.Pack(rgba, wayland.AsSpan(1), opaque);
                        Assert.Equal(0u, wayland[0], "wayland writes only its destination");
                        for (int k = 0; k < n; k++)
                            Assert.Equal(WaylandScalar(rgba, k, opaque), wayland[k + 1], $"wayland opaque={opaque} n={n} offset={offset} pixel {k}");
                    }
                }
        });
        t.Test("x11 and wayland packing reject RGBA and destination sizes that differ", () =>
        {
            Assert.Throws<ArgumentException>(() => X11Pixels.Pack(new byte[16], new uint[3]));
            Assert.Throws<ArgumentException>(() => X11Pixels.Pack(new byte[15], new uint[4]));
            Assert.Throws<ArgumentException>(() => WaylandPixels.Pack(new byte[16], new uint[5], false));
            Assert.Throws<ArgumentException>(() => WaylandPixels.Pack(new byte[17], new uint[4], true));
        });
    });

    // The formula the vector path must reproduce (the pre-SIMD loop).
    static uint WaylandScalar(ReadOnlySpan<byte> rgba, int pixel, bool opaque)
    {
        int k = pixel * 4, a = opaque ? 255 : rgba[k + 3];
        int r = (rgba[k] * a + 127) / 255, g = (rgba[k + 1] * a + 127) / 255, b = (rgba[k + 2] * a + 127) / 255;
        return (uint)a << 24 | (uint)r << 16 | (uint)g << 8 | (uint)b;
    }

    [SupportedOSPlatform("linux")]
    static void CapturesSurviveLaterFrames(MockWaylandServer server, WaylandConnection conn, LinuxDispatcher dispatcher)
    {
        using var window = new WaylandWindow(conn, new() { Title = "pixels", AppId = "gpx.pixels", Bounds = new(0, 0, 6, 4) }, dispatcher);
        var scene = new Scene { ClearColor = new(1, 0, 0, 1), ViewportSize = new(6, 4) };
        window.OnRequestFrame = _ => window.Draw(scene);
        window.RequestFrame();
        Sync(conn);
        uint surface = Word(server.ReceivedRequests.Last(r => r.Interface == "wl_compositor" && r.Opcode == WlCompositorOp.CreateSurface));
        WaylandWindowTests.Configure(server, window, 6, 4);
        Sync(conn);
        dispatcher.Drain();
        Sync(conn);
        Assert.Equal(1L, window.DrawCount);
        var red = Assert.NotNull(window.CaptureFrame());
        Assert.True(ReferenceEquals(red, window.CaptureFrame()), "a second capture of the same frame reuses the copy");

        var captures = new List<(RgbaImage Image, byte[] Pixel)> { (red, [255, 0, 0, 255]) };
        (Rgba Color, byte[] Pixel)[] next = [(new(0, 0, 1, 1), [0, 0, 255, 255]), (new(0, 1, 0, 1), [0, 255, 0, 255]), (new(1, 1, 1, 1), [255, 255, 255, 255])];
        for (int i = 0; i < next.Length; i++)
        {
            server.SendEvent(Word(server.ReceivedRequests.Last(r => r.ObjectId == surface && r.Opcode == WlSurfaceOp.Frame)), (ushort)WlCallbackEvt.Done,
                w => w.WriteUInt((uint)(16 * (i + 1))));
            uint pool = Word(server.ReceivedRequests.Last(r => r.Interface == "wl_shm" && r.Opcode == WlShmOp.CreatePool));
            var buffers = server.ReceivedRequests.Where(r => r.ObjectId == pool && r.Opcode == WlShmPoolOp.CreateBuffer).ToArray();
            Assert.Equal(2, buffers.Length);
            foreach (var buffer in buffers) server.SendEvent(Word(buffer), (ushort)WlBufferEvt.Release);
            Sync(conn);
            dispatcher.Drain();
            scene.ClearColor = next[i].Color;
            window.RequestFrame();
            dispatcher.Drain();
            Sync(conn);
            Assert.Equal(i + 2L, window.DrawCount);
            var image = Assert.NotNull(window.CaptureFrame());
            Assert.False(captures.Any(c => ReferenceEquals(c.Image, image)), $"frame {i + 2} returns a new capture");
            captures.Add((image, next[i].Pixel));
        }
        foreach (var (image, pixel) in captures)
        {
            Assert.Equal(6, image.Width);
            Assert.Equal(4, image.Height);
            for (int k = 0; k < image.Pixels.Length; k += 4)
                Assert.SequenceEqual(pixel, image.Pixels.Skip(k).Take(4), $"capture of {string.Join(",", pixel)} at byte {k}");
        }
    }

    static uint Word(MockClientRequest request, int index = 0) => BitConverter.ToUInt32(request.Payload, index * 4);
    [SupportedOSPlatform("linux")]
    static void Sync(WaylandConnection connection) => Assert.True(connection.Roundtrip() >= 0);
}
