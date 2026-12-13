using Gpx.Platform.Windows.Rendering;
using Gpx.Platform.Windows.Text;
using Gpx.Renderer.Wgpu;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416 // All bodies run through WindowsOnly.
static class D3D11Tests
{
    static readonly Rgba Red = new(1, 0, 0, 1), Green = new(0, 1, 0, 1), Blue = new(0, 0, 1, 1);
    static readonly Bounds Clip = new(0, 0, 64, 48);

    public static void Register(TestRegistry t) => t.Group("d3d11", t =>
    {
        void Offscreen(string name, Action<D3D11Renderer, Scene> check) => t.WindowsOnly("offscreen/" + name, "Windows D3D11 only", () =>
        {
            bool warp = UseWarp();
            var scene = new Scene { ViewportSize = new(64, 48), ClearColor = Rgba.Transparent };
            using var r = new D3D11Renderer(0, scene.ViewportSize, 1, warp);
            CheckInfo(r.Info, warp);
            check(r, scene);
        });

        Offscreen("overlapping batches use their own first instance, clip and blend", Batches);
        Offscreen("blurred shadow and inset hole", Shadows);
        Offscreen("hollow quads draw their border bands and leave the inside to what is under them", Hollow);
        Offscreen("translated paths preserve winding, curve coverage and clip", Paths);
        Offscreen("DirectWrite glyph and premultiplied BGRA image atlas", Atlas);
        Offscreen("surface generations, resize and destroy", Surfaces);
        Offscreen("native GPU surface target renders premultiplied content, handles generations, replacement, destroy and disposal", NativeSurfaces);
        t.WindowsOnly("offscreen/partial redraw matches full redraw pixel for pixel", "Windows D3D11 only", PartialDifferential);
        t.WindowsOnly("desktop/GPX_RENDERER=d3d11 presents, blocks and recovers after resize", "Windows HWND only", Desktop);
        t.WindowsOnly("desktop/DirectComposition live resize keeps 1:1 edge pixels in an oversized swap chain without black margins, and hwnd override falls back", "Windows HWND only", DirectCompositionResize);
        t.WindowsOnly("desktop/partial redraw through FLIP_SEQUENTIAL Present1 matches full redraw and redraws only damage on paint-only animation frames", "Windows HWND only", PartialDesktopAnimation);
        t.WindowsOnly("desktop/animation patch reuses glyph version and spatial clipped batches pixel-for-pixel", "Windows HWND only", PartialDesktopAnimReuse);
        t.WindowsOnly("desktop/SurfaceSource.TryCreateNativeTarget renders GPU content on the default Direct3D 11 window", "Windows HWND only", NativeSurfaceDesktop);
        t.WindowsOnly("desktop/two windows share one D3D11 device and atlas, and device loss recovers both onto a fresh shared device", "Windows HWND only", SharedDeviceAndRecovery);
        t.WindowsOnly("desktop/Auto opens a window on Direct3D 11 when a hardware device exists, and not on software-only machines", "Windows HWND only", AutoDesktop);
    });

    // D3D_DRIVER_TYPE_HARDWARE can succeed on Basic Render. Use the independent DXGI inventory
    // to select WARP only on software-only machines; a required hardware lane must still fail.
    static unsafe bool UseWarp()
    {
        if (Environment.GetEnvironmentVariable("GPX_TEST_D3D11") == "1") return false;
        var adapters = WgpuBackendChoice.Probe();
        if (adapters.Count > 0 && adapters.All(a => a.Basic)) return true;
        nint device = 0;
        int level = 0;
        int hr = D3D11.D3D11CreateDeviceAndSwapChain(0, 1 /* hardware */, 0, 0, null, 0, 7,
            null, null, &device, &level, null);
        Com.Release((void*)device);
        if (hr == unchecked((int)0x887A0004) /* DXGI_ERROR_UNSUPPORTED */ || (hr >= 0 && level < 0xb000))
            throw new TestSkippedException($"No D3D11 hardware at FL11_0 (HRESULT 0x{hr:X8}, level 0x{level:X})");
        Assert.True(hr >= 0, $"D3D11 hardware probe failed: 0x{hr:X8}");
        return false;
    }

    static void CheckInfo(RendererInfo info, bool warp)
    {
        Console.WriteLine("   " + info);
        Assert.Equal("d3d11", info.Renderer);
        Assert.Equal("Dx11", info.Backend);
        Assert.Equal(warp, info.IsSoftware, info.ToString());
        Assert.Equal(warp, info.DeviceType == "Cpu", info.DeviceType);
        Assert.False(string.IsNullOrWhiteSpace(info.Adapter));
        if (!warp) Assert.False(info.Adapter.Contains("Basic Render Driver"), info.Adapter);
        Assert.True(info.Driver.Contains("FL11_0"), info.Driver);
        if (info.Adapter.Contains("VMware", StringComparison.OrdinalIgnoreCase)) Assert.Equal("VirtualGpu", info.DeviceType);
        if (!warp) Assert.True(info.DeviceType is "IntegratedGpu" or "DiscreteGpu" or "VirtualGpu", info.DeviceType);
    }

    static RgbaImage Draw(IRenderer r, Scene scene)
    {
        r.Draw(scene);
        Assert.False(((IPresentationResult)r).LastDrawPresented, "an offscreen draw did not present to an HWND");
        var image = Assert.NotNull(r.Capture());
        Assert.Equal(scene.ViewportSize, new IntSize(image.Width, image.Height));
        return image;
    }

    static void Pixel(RgbaImage image, int x, int y, Rgba expected)
    {
        var p = image.GetPixel(x, y);
        const float tolerance = 3f / 255;
        Assert.True(Math.Abs(p.R - expected.R) <= tolerance && Math.Abs(p.G - expected.G) <= tolerance &&
            Math.Abs(p.B - expected.B) <= tolerance && Math.Abs(p.A - expected.A) <= tolerance,
            $"pixel ({x},{y}): expected {expected}, got {p}");
    }

    static void Batches(D3D11Renderer r, Scene s)
    {
        s.Insert(new Quad { Bounds = new(0, 0, 44, 20), ContentMask = new(2, 0, 42, 20), Background = Red });
        s.Insert(new Underline { Bounds = new(8, 8, 32, 4), Thickness = 4, ContentMask = Clip, Color = Green });
        s.Insert(new Quad { Bounds = new(16, 4, 16, 12), ContentMask = Clip, Background = Blue.WithAlpha(.5f) });
        s.Insert(new Quad { Bounds = new(32, 4, 24, 12), ContentMask = Clip, Background = Red.WithAlpha(.5f) });
        var image = Draw(r, s);
        Pixel(image, 1, 9, Rgba.Transparent);
        Pixel(image, 2, 9, Red);
        Pixel(image, 12, 9, Green);
        Pixel(image, 20, 9, new(0, .5f, .5f, 1));
        Pixel(image, 20, 12, new(.5f, 0, .5f, 1));
        Pixel(image, 36, 9, new(.5f, .5f, 0, 1));
        Pixel(image, 48, 9, Red.WithAlpha(.5f)); // capture must unpremultiply
    }

    // R16-SCROLLGPU: vs_quad draws a quad whose fill is transparent as four border bands (22 strip vertices, gpx.wgsl quad_piece).
    // The pixels must match the same quads with a nearly transparent fill, which are drawn as one whole rectangle.
    static void Hollow(D3D11Renderer r, Scene s)
    {
        Scene Build(float fillAlpha)
        {
            var scene = new Scene { ViewportSize = s.ViewportSize, ClearColor = Rgba.Transparent };
            scene.Insert(new Quad { Bounds = new(0, 0, 64, 48), ContentMask = Clip, Background = Background.LinearGradient(45, Red, Green) });
            scene.Insert(new Quad
            {
                Bounds = new(6.5f, 5, 40, 30), ContentMask = Clip, Background = Blue.WithAlpha(fillAlpha), BorderColor = Blue,
                BorderWidths = new Edges(1, 2, 3, 2.5f), CornerRadii = new Corners(4, 0, 7.5f, 2),
            });
            scene.Insert(new Quad
            {
                Bounds = new(30, 20, 30, 24), ContentMask = new(0, 0, 52, 40), Background = Blue.WithAlpha(fillAlpha),
                BorderColor = Rgba.Black.WithAlpha(.5f), BorderWidths = Edges.All(2), CornerRadii = Corners.All(3), BorderStyle = BorderStyle.Dashed,
            });
            return scene;
        }
        var filled = Draw(r, Build(1e-7f));
        var hollow = Draw(r, Build(0));
        Pixel(hollow, 7, 20, Blue);                         // left border band
        Pixel(hollow, 45, 20, Blue);                        // right border band
        Pixel(hollow, 25, 20, filled.GetPixel(25, 20));     // inside: the gradient under the quad
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 64; x++)
                Pixel(hollow, x, y, filled.GetPixel(x, y));
    }

    static void Shadows(D3D11Renderer r, Scene s)
    {
        s.Insert(new Shadow { Bounds = new(8, 8, 20, 28), ContentMask = Clip, Color = Rgba.Black, BlurRadius = 4 });
        s.Insert(new InsetShadow { Bounds = new(36, 8, 24, 28), HoleBounds = new(42, 14, 12, 16), ContentMask = Clip, Color = Blue });
        var image = Draw(r, s);
        Pixel(image, 18, 20, Rgba.Black);
        float edge = image.GetPixel(8, 20).A, outside = image.GetPixel(6, 20).A;
        Assert.True(outside > 0 && outside < edge && edge < 1, $"shadow falloff: {outside}, {edge}");
        Pixel(image, 38, 20, Blue);
        Pixel(image, 48, 20, Rgba.Transparent);
        Pixel(image, 61, 20, Rgba.Transparent);
    }

    static void Paths(D3D11Renderer r, Scene s)
    {
        var ring = new PathBuilder(new(6, 12)).LineTo(new(26, 12)).LineTo(new(26, 36)).LineTo(new(6, 36)).Close()
            .MoveTo(new(12, 18)).LineTo(new(12, 30)).LineTo(new(20, 30)).LineTo(new(20, 18)).Close();
        s.Insert(new PathPrimitive { Color = Red, ContentMask = Clip }, ring.Vertices.ToArray());
        // Same shape on the second draw, different origin. A cached coverage mask must move with the path.
        foreach (int x in new[] { 30, 38 })
        {
            var scene = s.Clone();
            var arch = new PathBuilder(new(x, 36)).CurveTo(new(x + 24, 36), new(x + 12, 4)).Close();
            scene.Insert(new PathPrimitive { Color = Green, ContentMask = new(x + 6, 0, 18, 48) }, arch.Vertices.ToArray());
            var image = Draw(r, scene);
            Pixel(image, 8, 24, Red);
            Pixel(image, 16, 24, Rgba.Transparent);
            Pixel(image, x + 12, 18, Rgba.Transparent); // above the curve, inside its control triangle
            Pixel(image, x + 12, 23, Green);
            Pixel(image, x + 4, 32, Rgba.Transparent); // clipped, and under the prior arch on the second frame
            Pixel(image, x + 19, 32, Green);
            Assert.True(Enumerable.Range(20, 16).Any(y => image.GetPixel(x + 19, y).A is > 0 and < 1), "missing curve antialiasing");
        }
    }

    static void Atlas(D3D11Renderer r, Scene s)
    {
        using var text = new DirectWriteTextSystem();
        var font = text.ResolveFont(new Font(Font.SystemUi));
        var glyph = text.GlyphForChar(font, 'A') ?? throw new AssertionException("missing system glyph A");
        var p = new RenderGlyphParams(font, glyph, 24, 0, 0, 1, false);
        var bounds = text.GlyphRasterBounds(p);
        var mask = Assert.NotNull(text.RasterizeGlyph(p, bounds));
        Assert.True(mask.Any(a => a > 200) && mask.Any(a => a == 0), "expected both ink and gaps");
        var mono = r.Atlas.GetOrInsertWith(new AtlasKey(AtlasTextureKind.Monochrome, p), () => (bounds.Size, mask))
            ?? throw new AssertionException("glyph upload failed");
        var bgra = new RgbaImage(2, 2, [255, 0, 0, 255, 0, 0, 255, 255, 255, 0, 0, 128, 0, 0, 0, 0]).ToPremultipliedBgra();
        var tile = r.Atlas.GetOrInsertWith(AtlasKey.ForImage(42), () => (new IntSize(2, 2), bgra))
            ?? throw new AssertionException("image upload failed");
        s.ClearColor = Rgba.White;
        s.Insert(new MonochromeSprite { Bounds = new(4, 5, bounds.Width, bounds.Height), ContentMask = Clip, Color = Red, Tile = mono });
        s.Insert(new PolychromeSprite { Bounds = new(40, 5, 2, 2), ContentMask = Clip, Tile = tile, Opacity = 1 });
        var image = Draw(r, s);
        for (int i = 0; i < mask.Length; i++)
        {
            float v = 1 - mask[i] / 255f;
            Pixel(image, 4 + i % bounds.Width, 5 + i / bounds.Width, new(1, v, v, 1));
        }
        Pixel(image, 40, 5, Red);
        Pixel(image, 41, 5, Blue);
        Pixel(image, 40, 6, new(1, .5f, .5f, 1));
        Pixel(image, 41, 6, Rgba.White);

        // Add a tile after the page is resident. Both the new offset and the original texels must survive.
        var next = r.Atlas.GetOrInsertWith(AtlasKey.ForImage(43), () => (new IntSize(1, 1), new byte[] { 0, 255, 0, 255 }))
            ?? throw new AssertionException("second image upload failed");
        s.Insert(new PolychromeSprite { Bounds = new(45, 5, 1, 1), ContentMask = Clip, Tile = next, Opacity = 1 });
        image = Draw(r, s);
        Pixel(image, 40, 5, Red);
        Pixel(image, 45, 5, Green);
    }

    static void Surfaces(D3D11Renderer r, Scene s)
    {
        ISurfaceHost host = r;
        var id = new SurfaceId(17);
        byte[] source = [255, 0, 0, 128];
        host.UploadSurface(id, 1, new(1, 1), source);
        Array.Clear(source); // the host cannot retain the caller's span
        var sprite = new SurfaceSprite { SurfaceId = id, Generation = 1, Bounds = new(8, 8, 24, 16),
            ContentMask = new(12, 8, 20, 16), Opacity = .5f };
        s.Insert(sprite);
        var image = Draw(r, s);
        Pixel(image, 10, 16, Rgba.Transparent);
        Pixel(image, 20, 16, Red.WithAlpha(.25f));

        host.UploadSurface(id, 2, new(2, 1), [0, 255, 0, 255, 0, 0, 255, 255]);
        host.UploadSurface(id, 1, new(1, 1), [255, 0, 0, 255]); // a late upload must not replace the newer frame
        Pixel(Draw(r, s), 20, 16, Rgba.Transparent); // generation 1 must not sample generation 2
        s.Clear();
        s.ViewportSize = new(91, 37);
        s.ScaleFactor = 2;
        r.Resize(s.ViewportSize, s.ScaleFactor);
        sprite.Generation = 2;
        sprite.Opacity = 1;
        sprite.Bounds = sprite.ContentMask = new(89, 36, 2, 1);
        s.Insert(sprite);
        image = Draw(r, s);
        Pixel(image, 89, 36, Green);
        Pixel(image, 90, 36, Blue);
        host.DestroySurface(id);
        host.DestroySurface(id);
        Pixel(Draw(r, s), 90, 36, Rgba.Transparent);
        host.UploadSurface(id, 3, new(1, 1), [255, 0, 0, 255]);
        r.Dispose(); // with live content; the using scope disposes again
        host.DestroySurface(id); // SurfaceSource detaches after a switch to the software renderer
        Assert.Throws<ObjectDisposedException>(() => host.UploadSurface(id, 4, new(1, 1), [0, 0, 0, 0]));
    }

    static void AutoDesktop()
    {
        if (WindowsEnvironment.SessionId == 0 || !WindowsEnvironment.WindowStationVisible)
            throw new TestSkippedException("No interactive desktop for an HWND swap chain");
        bool warp = UseWarp();
        var preflight = SwapChainPreflight.Run();
        if (!preflight.Ok) throw new TestSkippedException("HWND preflight: " + preflight.Problem);

        using var restore = Shared.WithoutRendererOverride();
        var w = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions { Title = "gpx-auto", Show = false,
            Focus = false, Bounds = new(50, 50, 120, 80) });
        try
        {
            Console.WriteLine("   " + w.RendererInfo + " | fallback: " + (w.FallbackReason ?? "-"));
            if (warp) Assert.False(w.Renderer is D3D11Renderer, "Auto must not open software-only D3D11: " + w.RendererInfo);
            else
            {
                Assert.True(w.Renderer is D3D11Renderer, $"got {w.RendererInfo}, fallback: {w.FallbackReason}");
                Assert.Null(w.FallbackReason);
                CheckInfo(w.RendererInfo, warp: false);
            }
            w.DrawSolid(Green);
            Pixel(Assert.NotNull(w.CaptureFrame()), 5, 5, Green);
        }
        finally { w.Dispose(); Shared.Pump(); }
    }

    static void Desktop()
    {
        if (WindowsEnvironment.SessionId == 0 || !WindowsEnvironment.WindowStationVisible)
            throw new TestSkippedException("No interactive desktop for an HWND swap chain");
        bool warp = UseWarp();
        var preflight = SwapChainPreflight.Run();
        if (!preflight.Ok) throw new TestSkippedException("HWND preflight: " + preflight.Problem);

        using var restore = Shared.WithoutRendererOverride();
        Environment.SetEnvironmentVariable("GPX_RENDERER", "d3d11");
        var w = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions { Title = "gpx-d3d11", Show = true,
            Focus = false, Bounds = new(50, 50, 180, 110), Renderer = RendererPreference.Software });
        try
        {
            if (warp)
            {
                Assert.Equal("software-gdi", w.RendererName);
                Assert.True(w.FallbackReason?.StartsWith("d3d11 startup failed:", StringComparison.Ordinal) == true, w.FallbackReason);
            }
            else
            {
                Assert.True(w.Renderer is D3D11Renderer, $"got {w.RendererInfo}, fallback: {w.FallbackReason}");
                Assert.Null(w.FallbackReason);
            }
            // Still exercise a real flip chain and the same pixel checks when the app correctly chose GDI.
            using var softwareDevice = warp ? new D3D11Renderer(w.Hwnd, w.DevicePixelSize, w.ScaleFactor, warp: true)
                { PresentPrecondition = WindowsPresentGate.ForWindow(w.Hwnd).Check } : null;
            var renderer = softwareDevice ?? w.Renderer!;
            CheckInfo(renderer.Info, warp);
            var result = (IPresentationResult)renderer;
            var gate = (IPresentGatedRenderer)renderer;
            var check = Assert.NotNull(gate.PresentPrecondition, "window did not wire the present gate");
            void Paint(Rgba color)
            {
                var scene = new Scene { ViewportSize = w.DevicePixelSize, ScaleFactor = w.ScaleFactor, ClearColor = color };
                if (softwareDevice == null) w.Draw(scene);
                else softwareDevice.Draw(scene);
            }
            Paint(Red);
            Assert.True(result.LastDrawPresented, gate.PresentBlockedReason);
            Pixel(Assert.NotNull(softwareDevice == null ? w.CaptureFrame() : softwareDevice.Capture()), 5, 5, Red);
            var before = w.DevicePixelSize;
            gate.PresentPrecondition = () => "test block";
            try
            {
                w.Resize(new Size(230, 150));
                softwareDevice?.Resize(w.DevicePixelSize, w.ScaleFactor);
                Paint(Green);
                Assert.False(result.LastDrawPresented);
                Assert.Equal("test block", gate.PresentBlockedReason);
            }
            finally { gate.PresentPrecondition = check; }
            Paint(Blue);
            Assert.True(result.LastDrawPresented, gate.PresentBlockedReason);
            Assert.Null(gate.PresentBlockedReason);
            Assert.NotEqual(before, w.DevicePixelSize);
            var image = Assert.NotNull(softwareDevice == null ? w.CaptureFrame() : softwareDevice.Capture());
            Assert.Equal(w.DevicePixelSize, new IntSize(image.Width, image.Height));
            Pixel(image, image.Width - 1, image.Height - 1, Blue);
        }
        finally { w.Dispose(); Shared.Pump(); }
    }

    static void DirectCompositionResize()
    {
        if (WindowsEnvironment.SessionId == 0 || !WindowsEnvironment.WindowStationVisible)
            throw new TestSkippedException("No interactive desktop for an HWND swap chain");
        bool warp = UseWarp();
        var preflight = SwapChainPreflight.Run();
        if (!preflight.Ok) throw new TestSkippedException("HWND preflight: " + preflight.Problem);

        var Yellow = new Rgba(1, 1, 0, 1);
        using var restore = Shared.WithoutRendererOverride();
        string? prevPresentation = Environment.GetEnvironmentVariable("GPX_D3D11_PRESENTATION");
        try
        {
            Environment.SetEnvironmentVariable("GPX_D3D11_PRESENTATION", null);
            Environment.SetEnvironmentVariable("GPX_RENDERER", "d3d11");
            var w = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions
            {
                Title = "gpx-d3d11-dcomp", Show = true, Focus = false, Bounds = new(40, 40, 180, 110),
            });
            try
            {
                using var softwareDevice = warp ? new D3D11Renderer(w.Hwnd, w.DevicePixelSize, w.ScaleFactor, warp: true)
                    { PresentPrecondition = WindowsPresentGate.ForWindow(w.Hwnd).Check } : null;
                var renderer = (D3D11Renderer)(softwareDevice ?? w.Renderer!);
                var gpu = renderer.Gpu;
                Assert.True(gpu.UsesComposition, "DirectComposition should be active on Windows desktop");
                Assert.Equal(gpu.Size, gpu.BufferSize, "startup allocates exact client size");
                Assert.Equal(gpu.BufferSize, gpu.SwapChainDescSizeForTest());
                gpu.CaptureSwapChainForTest = true;

                void CheckFrame(string step, bool expectOversized)
                {
                    var size = w.DevicePixelSize;
                    var clip = new Bounds(0, 0, size.Width, size.Height);
                    var scene = new Scene { ViewportSize = size, ScaleFactor = w.ScaleFactor, ClearColor = Blue };
                    scene.Insert(new Quad { Bounds = new(0, 0, 4, size.Height), ContentMask = clip, Background = Red });
                    scene.Insert(new Quad { Bounds = new(size.Width - 4, 0, 4, size.Height), ContentMask = clip, Background = Green });
                    scene.Insert(new Quad { Bounds = new(4, 0, size.Width - 8, 4), ContentMask = clip, Background = Rgba.White });
                    scene.Insert(new Quad { Bounds = new(4, size.Height - 4, size.Width - 8, 4), ContentMask = clip, Background = Yellow });
                    if (softwareDevice is null) w.Draw(scene);
                    else softwareDevice.Draw(scene);
                    Assert.True(renderer.LastDrawPresented, $"{step}: {renderer.PresentBlockedReason}");

                    // Client capture has exact dimensions and exact 1:1 edge pixels.
                    var client = Assert.NotNull(softwareDevice is null ? w.CaptureFrame() : softwareDevice.Capture());
                    Assert.Equal(size, new IntSize(client.Width, client.Height), $"{step}: capture size");
                    Pixel(client, 0, size.Height / 2, Red);
                    Pixel(client, size.Width - 1, size.Height / 2, Green);
                    Pixel(client, size.Width / 2, 0, Rgba.White);
                    Pixel(client, size.Width / 2, size.Height - 1, Yellow);
                    Pixel(client, size.Width / 2, size.Height / 2, Blue);

                    // Swap chain back buffer matches BufferSize, places client content 1:1, and fills margins with ClearColor (no black edge).
                    var scDesc = gpu.SwapChainDescSizeForTest();
                    Assert.Equal(gpu.BufferSize, scDesc, $"{step}: swapchain desc size");
                    var sc = Assert.NotNull(gpu.LastSwapChainCaptureForTest);
                    Assert.Equal(gpu.BufferSize, new IntSize(sc.Width, sc.Height), $"{step}: swapchain capture size");
                    Pixel(sc, 0, size.Height / 2, Red);
                    Pixel(sc, size.Width - 1, size.Height / 2, Green);
                    Pixel(sc, size.Width / 2, 0, Rgba.White);
                    Pixel(sc, size.Width / 2, size.Height - 1, Yellow);
                    if (expectOversized)
                    {
                        Assert.True(sc.Width > size.Width || sc.Height > size.Height, $"{step}: expected oversized buffer {sc.Width}x{sc.Height} > {size}");
                        if (sc.Width > size.Width)
                        {
                            Pixel(sc, size.Width, size.Height / 2, Blue);
                            Pixel(sc, sc.Width - 1, size.Height / 2, Blue);
                        }
                        if (sc.Height > size.Height)
                        {
                            Pixel(sc, size.Width / 2, size.Height, Blue);
                            Pixel(sc, size.Width / 2, sc.Height - 1, Blue);
                        }
                    }
                }

                CheckFrame("initial", expectOversized: false);
                Assert.Equal(0, gpu.SwapChainResizes);

                // First live resize: rounds up to 256x192 step.
                w.Resize(new Size(210, 130));
                softwareDevice?.Resize(w.DevicePixelSize, w.ScaleFactor);
                CheckFrame("resize-1", expectOversized: true);
                int resizesAfterFirst = gpu.SwapChainResizes;
                var firstOversized = gpu.BufferSize;
                Assert.Equal(1, resizesAfterFirst);

                // Second live resize inside the oversized buffer: zero ResizeBuffers calls!
                w.Resize(new Size(240, 165));
                softwareDevice?.Resize(w.DevicePixelSize, w.ScaleFactor);
                CheckFrame("resize-2-inside", expectOversized: true);
                Assert.Equal(firstOversized, gpu.BufferSize, "resize within step must keep buffer");
                Assert.Equal(resizesAfterFirst, gpu.SwapChainResizes, "resize within step must not call ResizeBuffers");

                // Third live resize crossing step boundary: grows to next step.
                w.Resize(new Size(300, 220));
                softwareDevice?.Resize(w.DevicePixelSize, w.ScaleFactor);
                CheckFrame("resize-3-grow", expectOversized: true);
                Assert.True(gpu.BufferSize.Width >= 512 && gpu.BufferSize.Height >= 384, $"expected >= 512x384, got {gpu.BufferSize}");
                Assert.Equal(resizesAfterFirst + 1, gpu.SwapChainResizes);

                // Fourth live resize shrinking within hysteresis: keeps buffer without reallocating.
                var grownBuffer = gpu.BufferSize;
                w.Resize(new Size(260, 200));
                softwareDevice?.Resize(w.DevicePixelSize, w.ScaleFactor);
                CheckFrame("resize-4-hysteresis", expectOversized: true);
                Assert.Equal(grownBuffer, gpu.BufferSize);
                Assert.Equal(resizesAfterFirst + 1, gpu.SwapChainResizes);
            }
            finally { w.Dispose(); Shared.Pump(); }

            // Explicit HWND fallback must work without DirectComposition.
            Environment.SetEnvironmentVariable("GPX_D3D11_PRESENTATION", "hwnd");
            var wHwnd = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions
            {
                Title = "gpx-d3d11-hwnd", Show = true, Focus = false, Bounds = new(40, 40, 180, 110),
            });
            try
            {
                using var softwareDevice = warp ? new D3D11Renderer(wHwnd.Hwnd, wHwnd.DevicePixelSize, wHwnd.ScaleFactor, warp: true)
                    { PresentPrecondition = WindowsPresentGate.ForWindow(wHwnd.Hwnd).Check } : null;
                var renderer = (D3D11Renderer)(softwareDevice ?? wHwnd.Renderer!);
                Assert.False(renderer.Gpu.UsesComposition, "GPX_D3D11_PRESENTATION=hwnd must disable DirectComposition");
                wHwnd.Resize(new Size(210, 130));
                softwareDevice?.Resize(wHwnd.DevicePixelSize, wHwnd.ScaleFactor);
                var scene = new Scene { ViewportSize = wHwnd.DevicePixelSize, ScaleFactor = wHwnd.ScaleFactor, ClearColor = Green };
                if (softwareDevice is null) wHwnd.Draw(scene);
                else softwareDevice.Draw(scene);
                Assert.True(renderer.LastDrawPresented, renderer.PresentBlockedReason);
                Assert.Equal(renderer.Gpu.Size, renderer.Gpu.BufferSize, "hwnd fallback uses exact buffer size");
                var img = Assert.NotNull(softwareDevice is null ? wHwnd.CaptureFrame() : softwareDevice.Capture());
                Pixel(img, img.Width - 1, img.Height - 1, Green);
            }
            finally { wHwnd.Dispose(); Shared.Pump(); }
        }
        finally { Environment.SetEnvironmentVariable("GPX_D3D11_PRESENTATION", prevPresentation); }
    }

    static void AssertImagesExact(RgbaImage actual, RgbaImage expected, string label)
    {
        Assert.Equal(expected.Width, actual.Width, $"{label}: width");
        Assert.Equal(expected.Height, actual.Height, $"{label}: height");
        if (actual.Pixels.AsSpan().SequenceEqual(expected.Pixels)) return;
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
            {
                int i = (y * expected.Width + x) * 4;
                if (actual.Pixels[i] != expected.Pixels[i] || actual.Pixels[i + 1] != expected.Pixels[i + 1]
                    || actual.Pixels[i + 2] != expected.Pixels[i + 2] || actual.Pixels[i + 3] != expected.Pixels[i + 3])
                    throw new AssertionException(
                        $"{label}: pixel ({x},{y}) expected ({expected.Pixels[i]},{expected.Pixels[i + 1]},{expected.Pixels[i + 2]},{expected.Pixels[i + 3]}) " +
                        $"but got ({actual.Pixels[i]},{actual.Pixels[i + 1]},{actual.Pixels[i + 2]},{actual.Pixels[i + 3]})");
            }
    }

    static void PartialDifferential()
    {
        bool warp = UseWarp();
        var size = new IntSize(160, 120);
        var clip = new Bounds(0, 0, size.Width, size.Height);
        using var partial = new D3D11Renderer(0, size, 1, warp) { PartialRedraw = true };
        using var full = new D3D11Renderer(0, size, 1, warp) { PartialRedraw = false };
        Assert.True(partial.Gpu.SupportsPartialClear, "D3D11 partial clear (ID3D11DeviceContext1.ClearView) should be supported");

        Scene BuildScene(int animX, Rgba animColor, bool insertExtra, float shadowBlur, Rgba clear)
        {
            var s = new Scene { ViewportSize = size, ScaleFactor = 1, ClearColor = clear };
            s.Insert(new Quad { Bounds = new(4, 4, 60, 40), ContentMask = clip, Background = Red.WithAlpha(0.8f), CornerRadii = Corners.All(6) });
            s.Insert(new Underline { Bounds = new(8, 22, 48, 3), Thickness = 2, ContentMask = clip, Color = Rgba.White });
            s.Insert(new Shadow { Bounds = new(80, 12, 24, 24), ContentMask = clip, Color = Rgba.Black.WithAlpha(0.6f), BlurRadius = shadowBlur });
            s.Insert(new InsetShadow { Bounds = new(115, 12, 30, 30), HoleBounds = new(121, 18, 18, 18), ContentMask = clip, Color = Blue });
            if (insertExtra)
                s.Insert(new Quad { Bounds = new(10, 60, 16, 16), ContentMask = clip, Background = Green.WithAlpha(0.75f) });
            s.Insert(new Quad { Bounds = new(animX, 90, 18, 10), ContentMask = clip, Background = animColor });
            s.Insert(new Underline { Bounds = new(100, 96, 40, 2), Thickness = 2, ContentMask = clip, Color = Red });
            return s;
        }

        void Step(string label, Scene s, bool expectPartial, bool expectEmpty = false)
        {
            partial.Draw(s);
            full.Draw(s);
            if (expectPartial)
            {
                Assert.True(partial.LastDamage.HasValue, $"{label}: expected partial redraw");
                var d = partial.LastDamage!.Value;
                if (expectEmpty) Assert.Equal(new IntBounds(0, 0, 0, 0), d, $"{label}: expected empty damage");
                else Assert.True(d.Width > 0 && d.Height > 0, $"{label}: expected non-empty damage");
            }
            else Assert.False(partial.LastDamage.HasValue, $"{label}: expected full redraw");
            AssertImagesExact(Assert.NotNull(partial.Capture()), Assert.NotNull(full.Capture()), label);
        }

        // 1: initial full frame
        var s1 = BuildScene(20, Blue, insertExtra: false, shadowBlur: 4, clear: new(0.1f, 0.15f, 0.2f, 1));
        Step("frame-1-initial", s1, expectPartial: false);
        long fullBytes = partial.LastFrameBytesUploaded;
        long fullDraws = partial.LastFrameDraws;
        Assert.Equal(1, partial.FullFrames);
        Assert.Equal(0, partial.PartialFrames);

        // 2: small moving quad -> partial redraw, fewer bytes uploaded and fewer draws
        Step("frame-2-move-quad", BuildScene(26, Green, insertExtra: false, shadowBlur: 4, clear: new(0.1f, 0.15f, 0.2f, 1)), expectPartial: true);
        Assert.Equal(1, partial.PartialFrames);
        Assert.True(partial.LastFrameBytesUploaded < fullBytes, $"expected uploaded {partial.LastFrameBytesUploaded} < full {fullBytes}");
        Assert.True(partial.LastFrameDraws < fullDraws, $"expected draws {partial.LastFrameDraws} < full {fullDraws}");

        // 3: identical frame -> empty damage, zero uploads, zero draws
        Step("frame-3-identical", BuildScene(26, Green, insertExtra: false, shadowBlur: 4, clear: new(0.1f, 0.15f, 0.2f, 1)), expectPartial: true, expectEmpty: true);
        Assert.Equal(0, partial.LastFrameBytesUploaded);
        Assert.Equal(0, partial.LastFrameDraws);

        // 4: appearing quad in the middle (shifts trailing Orders by +1) -> still partial and bit-exact!
        Step("frame-4-appear", BuildScene(26, Green, insertExtra: true, shadowBlur: 4, clear: new(0.1f, 0.15f, 0.2f, 1)), expectPartial: true);

        // 5: disappearing quad (shifts Orders back by -1) -> still partial and bit-exact!
        Step("frame-5-disappear", BuildScene(26, Green, insertExtra: false, shadowBlur: 4, clear: new(0.1f, 0.15f, 0.2f, 1)), expectPartial: true);

        // 6: shadow blur grows -> blur margin included in damage, bit-exact!
        Step("frame-6-shadow", BuildScene(26, Green, insertExtra: false, shadowBlur: 8, clear: new(0.1f, 0.15f, 0.2f, 1)), expectPartial: true);

        // 7: clear color change -> full redraw, bit-exact!
        Step("frame-7-clear-color", BuildScene(26, Green, insertExtra: false, shadowBlur: 8, clear: Rgba.Transparent), expectPartial: false);
        Assert.Equal(2, partial.FullFrames);
    }

    sealed class AnimBarView : IRender<AnimBarView>
    {
        public int Tick;
        public IIntoElement Render(Window window, Context<AnimBarView> cx)
        {
            return Ui.Div().W(Length.Px(80)).H(Length.Px(14)).Bg(new Rgba(0.12f, 0.12f, 0.16f, 1))
                .Child(Ui.Canvas<int>((_, _, _) => 0, (bounds, _, w, _) =>
                {
                    w.RequestAnimationPaint();
                    int x = 8 + (Tick % 8) * 6;
                    var b = new Bounds(bounds.Origin.X + x, bounds.Origin.Y + 3, 16, 8);
                    w.PaintQuad(new PaintQuad(b, default, Green, default, Rgba.Transparent));
                }).W(Length.Full).H(Length.Full));
        }
    }

    sealed class StaticBoardView(Entity<AnimBarView> bar) : IRender<StaticBoardView>
    {
        public IIntoElement Render(Window window, Context<StaticBoardView> cx)
        {
            var grid = Ui.Div().Flex().FlexRow().Gap(4);
            for (int i = 0; i < 6; i++)
                grid = grid.Child(Ui.Div().W(Length.Px(24)).H(Length.Px(24)).Bg(i % 2 == 0 ? Red : Blue));
            return Ui.Div().Flex().FlexCol().Gap(12).P(8).W(Length.Full).H(Length.Full).Bg(new Rgba(0.08f, 0.09f, 0.12f, 1))
                .Child(grid)
                .Child(Ui.Div().W(Length.Px(140)).H(Length.Px(20)).Bg(Rgba.White.WithAlpha(0.15f)))
                .Child(bar);
        }
    }

    static void PartialDesktopAnimation()
    {
        if (WindowsEnvironment.SessionId == 0 || !WindowsEnvironment.WindowStationVisible)
            throw new TestSkippedException("No interactive desktop for an HWND swap chain");
        bool warp = UseWarp();
        if (warp) throw new TestSkippedException("Hardware D3D11 required for desktop animation window test");
        var preflight = SwapChainPreflight.Run();
        if (!preflight.Ok) throw new TestSkippedException("HWND preflight: " + preflight.Problem);

        using var restore = Shared.WithoutRendererOverride();
        string? prevPartial = Environment.GetEnvironmentVariable("GPX_D3D11_PARTIAL");
        try
        {
            Environment.SetEnvironmentVariable("GPX_D3D11_PARTIAL", null);
            Environment.SetEnvironmentVariable("GPX_RENDERER", "d3d11");
            var app = Shared.Application.App;
            Entity<AnimBarView> bar = default!;
            var handle = app.OpenWindow(
                new WindowOptions { Title = "gpx-d3d11-partial", Show = true, Focus = false, Bounds = new(40, 40, 220, 140), InactiveFrameInterval = null },
                (w, cx) =>
                {
                    bar = cx.New<AnimBarView>(_ => new AnimBarView());
                    return cx.New<StaticBoardView>(_ => new StaticBoardView(bar));
                });
            var win = Assert.NotNull(Shared.Platform.LastOpenedPlatformWindow as WindowsWindow, "no native window");
            try
            {
                var d3d = Assert.NotNull(win.Renderer as D3D11Renderer, $"expected D3D11Renderer, got {win.RendererInfo}");
                var gpu = d3d.Gpu;
                gpu.CaptureSwapChainForTest = true;

                // Frame 1: initial full draw + full Present1.
                win.DrawNow();
                Assert.True(d3d.LastDrawPresented, d3d.PresentBlockedReason);
                Assert.True(d3d.FullFrames >= 1, "frame 1 should be full");
                long fullUploaded = d3d.LastFrameBytesUploaded;
                long fullDraws = d3d.LastFrameDraws;
                long initialPartialFrames = d3d.PartialFrames;
                long initialPartialPresents = gpu.PartialPresents;

                // Frames 2..5: paint-only animation frames (RequestAnimationPaint).
                RgbaImage? lastPartialClient = null;
                for (int tick = 1; tick <= 4; tick++)
                {
                    long totalBefore = d3d.FullFrames + d3d.PartialFrames;
                    bar.Update(app, (b, _) => { b.Tick = tick; });
                    // Trigger a paint-only animation frame via Window.Draw (respecting RequestAnimationPaint) without full Notify.
                    win.OnRequestFrame?.Invoke(new RequestFrameOptions(false, false));
                    Assert.Equal(totalBefore + 1, d3d.FullFrames + d3d.PartialFrames, $"tick {tick}: frame was not drawn");
                    Assert.True(d3d.LastDrawPresented, $"tick {tick}: {d3d.PresentBlockedReason}");
                    Assert.True(d3d.LastDamage.HasValue, $"tick {tick}: expected partial redraw");
                    var damage = d3d.LastDamage!.Value;
                    long windowArea = (long)gpu.Size.Width * gpu.Size.Height;
                    long damageArea = (long)damage.Width * damage.Height;
                    Assert.True(damageArea > 0 && damageArea < windowArea / 4,
                        $"tick {tick}: damage {damage} ({damageArea} px) should be a small fraction of {gpu.Size} ({windowArea} px)");
                    Assert.True(d3d.LastFrameBytesUploaded < fullUploaded,
                        $"tick {tick}: uploaded {d3d.LastFrameBytesUploaded} B should be less than full {fullUploaded} B");
                    Assert.True(d3d.LastFrameDraws <= fullDraws,
                        $"tick {tick}: draws {d3d.LastFrameDraws} should not exceed full {fullDraws}");
                    // The swap chain back buffer (cycling across both FLIP_SEQUENTIAL buffers) must match Capture() bit-for-bit!
                    var client = Assert.NotNull(d3d.Capture());
                    var sc = Assert.NotNull(gpu.LastSwapChainCaptureForTest);
                    AssertImagesExact(client, sc, $"tick-{tick}-swapchain-vs-target");
                    lastPartialClient = client;
                }

                Assert.Equal(initialPartialFrames + 4, d3d.PartialFrames, "all 4 paint-only animation frames should be partial");
                Assert.Equal(initialPartialPresents + 4, gpu.PartialPresents, "all 4 animation presents should use Present1 dirty rects");

                // Re-draw tick 4 with PartialRedraw disabled and verify the partial result matched a full redraw bit-for-bit.
                d3d.PartialRedraw = false;
                win.DrawNow();
                Assert.False(d3d.LastDamage.HasValue);
                AssertImagesExact(Assert.NotNull(lastPartialClient), Assert.NotNull(d3d.Capture()), "tick-4-partial-vs-full");
            }
            finally { win.Close(); Shared.Pump(); }
        }
        finally { Environment.SetEnvironmentVariable("GPX_D3D11_PARTIAL", prevPartial); }
    }

    sealed class TextAndAnimView(Entity<AnimBarView> bar) : IRender<TextAndAnimView>
    {
        public Rgba TextColor = Rgba.White;
        public IIntoElement Render(Window window, Context<TextAndAnimView> cx)
        {
            // Enough interleaved tinted rows + text runs to cross Scene.CoalesceMinBatches and arm animation batch indexing.
            var list = Ui.Div().Flex().FlexCol().Gap(2);
            for (int i = 0; i < 10; i++)
                list = list.Child(Ui.Div().Px(4).Py(1)
                    .Bg(i % 2 == 0 ? new Rgba(0.14f, 0.16f, 0.22f, 1) : new Rgba(0.11f, 0.13f, 0.18f, 1))
                    .TextColor(TextColor).Child($"Row {i} · D3D11 reuse check"));
            return Ui.Div().Flex().FlexCol().Gap(6).P(6).W(Length.Full).H(Length.Full).Bg(new Rgba(0.08f, 0.09f, 0.12f, 1))
                .Child(bar)
                .Child(list);
        }
    }

    static void PartialDesktopAnimReuse()
    {
        if (WindowsEnvironment.SessionId == 0 || !WindowsEnvironment.WindowStationVisible)
            throw new TestSkippedException("No interactive desktop for an HWND swap chain");
        bool warp = UseWarp();
        if (warp) throw new TestSkippedException("Hardware D3D11 required for desktop animation reuse test");
        var preflight = SwapChainPreflight.Run();
        if (!preflight.Ok) throw new TestSkippedException("HWND preflight: " + preflight.Problem);

        using var restore = Shared.WithoutRendererOverride();
        string? prevPartial = Environment.GetEnvironmentVariable("GPX_D3D11_PARTIAL");
        try
        {
            Environment.SetEnvironmentVariable("GPX_D3D11_PARTIAL", null);
            Environment.SetEnvironmentVariable("GPX_RENDERER", "d3d11");
            var app = Shared.Application.App;
            Entity<AnimBarView> bar = default!;
            Entity<TextAndAnimView> root = default!;
            app.OpenWindow(
                new WindowOptions { Title = "gpx-d3d11-anim-reuse", Show = true, Focus = false, Bounds = new(40, 40, 260, 280), InactiveFrameInterval = null },
                (w, cx) =>
                {
                    bar = cx.New<AnimBarView>(_ => new AnimBarView());
                    return root = cx.New<TextAndAnimView>(_ => new TextAndAnimView(bar));
                });
            var win = Assert.NotNull(Shared.Platform.LastOpenedPlatformWindow as WindowsWindow, "no native window");
            try
            {
                var d3d = Assert.NotNull(win.Renderer as D3D11Renderer, $"expected D3D11Renderer, got {win.RendererInfo}");
                // Frame 1: initial full draw.
                win.DrawNow();
                Assert.True(d3d.LastDrawPresented, d3d.PresentBlockedReason);
                // Frame 2: first animation frame arms Scene animation index & GlyphVersion.
                bar.Update(app, (b, _) => { b.Tick = 1; });
                win.OnRequestFrame?.Invoke(new RequestFrameOptions(false, false));
                Assert.True(d3d.LastDamage.HasValue, "frame 2 should be partial");

                long glyphReusesBefore = d3d.GlyphVersionReuses;
                long clippedBefore = d3d.ClippedBatchFrames;
                RgbaImage? lastPartial = null;

                // Frames 3..6: steady animation frames must reuse GlyphVersion and spatial clipped batches.
                for (int tick = 2; tick <= 5; tick++)
                {
                    bar.Update(app, (b, _) => { b.Tick = tick; });
                    win.OnRequestFrame?.Invoke(new RequestFrameOptions(false, false));
                    Assert.True(d3d.LastDrawPresented, $"tick {tick}: {d3d.PresentBlockedReason}");
                    Assert.True(d3d.LastDamage is { Width: > 0, Height: > 0 }, $"tick {tick}: expected non-empty partial redraw, got {d3d.LastDamage}");
                    lastPartial = Assert.NotNull(d3d.Capture());
                }

                Assert.True(d3d.GlyphVersionReuses >= glyphReusesBefore + 3,
                    $"expected >= 3 glyph version reuses, got {d3d.GlyphVersionReuses - glyphReusesBefore}");
                Assert.True(d3d.ClippedBatchFrames >= clippedBefore + 3,
                    $"expected >= 3 spatial clipped batch frames, got {d3d.ClippedBatchFrames - clippedBefore}");

                // Verify bit-exact pixels against a full redraw.
                d3d.PartialRedraw = false;
                win.DrawNow();
                AssertImagesExact(Assert.NotNull(lastPartial), Assert.NotNull(d3d.Capture()), "anim-reuse-vs-full");

                // Re-enable partial redraw and change glyph color: must re-upload glyphs and match full redraw bit-for-bit.
                d3d.PartialRedraw = true;
                win.DrawNow();
                root.Update(app, (r, cx) => { r.TextColor = Green; cx.Notify(); });
                win.DrawNow();
                var coloredPartial = Assert.NotNull(d3d.Capture());
                d3d.PartialRedraw = false;
                win.DrawNow();
                AssertImagesExact(coloredPartial, Assert.NotNull(d3d.Capture()), "glyph-color-change-vs-full");
            }
            finally { win.Close(); Shared.Pump(); }
        }
        finally { Environment.SetEnvironmentVariable("GPX_D3D11_PARTIAL", prevPartial); }
    }

    static void NativeSurfaces(D3D11Renderer r, Scene s)
    {
        INativeSurfaceHost nativeHost = r;
        ISurfaceHost cpuHost = r;
        var id = new SurfaceId(91);

        Assert.Null(nativeHost.CreateNativeTarget(id, new(0, 8)), "empty width returns null");
        Assert.Null(nativeHost.CreateNativeTarget(id, new(8, 0)), "empty height returns null");

        using var t1 = Assert.NotNull(nativeHost.CreateNativeTarget(id, new(16, 16)) as D3D11SurfaceTarget, "expected D3D11SurfaceTarget");
        Assert.Equal("d3d11", t1.Backend);
        Assert.Equal(28u, t1.DxgiFormat);
        Assert.True(t1.Premultiplied);
        Assert.True(t1.IsValid);
        Assert.Equal(new IntSize(16, 16), t1.Size);
        Assert.True(t1.Device != 0 && t1.Context != 0 && t1.Texture != 0 && t1.RenderTargetView != 0);

        var sprite = new SurfaceSprite { SurfaceId = id, Generation = 1, Bounds = new(8, 8, 24, 24), ContentMask = Clip, Opacity = 1 };
        s.Insert(sprite);
        // Not presented yet: sprite is skipped.
        Pixel(Draw(r, s), 16, 16, Rgba.Transparent);

        // Premultiplied 50% red: must NOT be double-premultiplied by the shader; capture unpremultiplies back to (1, 0, 0, 0.5).
        Assert.True(t1.DebugClear(new(0.5f, 0, 0, 0.5f)));
        Assert.True(t1.Present(1));
        Assert.False(t1.Present(1), "stale generation must return false");
        Pixel(Draw(r, s), 16, 16, Red.WithAlpha(0.5f));

        // Newer CPU upload (straight alpha green) wins over GPU generation 1.
        cpuHost.UploadSurface(id, 2, new(1, 1), [0, 255, 0, 255]);
        s.Clear();
        sprite.Generation = 2;
        s.Insert(sprite);
        Pixel(Draw(r, s), 16, 16, Green);

        // Newer GPU present (generation 3, opaque blue) wins back over CPU generation 2.
        Assert.True(t1.DebugClear(Blue));
        Assert.True(t1.Present(3));
        s.Clear();
        sprite.Generation = 3;
        s.Insert(sprite);
        Pixel(Draw(r, s), 16, 16, Blue);

        // Replacement invalidates t1 and its handles throw ObjectDisposedException.
        using var t2 = Assert.NotNull(nativeHost.CreateNativeTarget(id, new(12, 12)) as D3D11SurfaceTarget);
        Assert.False(t1.IsValid, "replaced target must become invalid");
        Assert.False(t1.Present(4), "replaced target cannot present");
        Assert.Throws<ObjectDisposedException>(() => _ = t1.Texture);
        Assert.True(t2.DebugClear(Green));
        Assert.True(t2.Present(4));
        s.Clear();
        sprite.Generation = 4;
        s.Insert(sprite);
        Pixel(Draw(r, s), 16, 16, Green);

        // DestroySurface invalidates t2 and skips drawing.
        cpuHost.DestroySurface(id);
        Assert.False(t2.IsValid);
        Assert.False(t2.Present(5));
        Pixel(Draw(r, s), 16, 16, Rgba.Transparent);

        // Renderer disposal invalidates live targets and blocks new creation.
        using var t3 = Assert.NotNull(nativeHost.CreateNativeTarget(id, new(8, 8)) as D3D11SurfaceTarget);
        Assert.True(t3.IsValid);
        r.Dispose();
        Assert.False(t3.IsValid);
        Assert.False(t3.Present(6));
        Assert.Null(nativeHost.CreateNativeTarget(id, new(8, 8)));
    }

    sealed class NativeSurfaceView : IRender<NativeSurfaceView>
    {
        public readonly SurfaceSource Source;
        public NativeSurfaceView(Context<NativeSurfaceView> cx) => Source = SurfaceSource.Create(cx);
        public IIntoElement Render(Window window, Context<NativeSurfaceView> cx) =>
            Ui.Div().Flex().FlexRow().SizeFull().Bg(Blue)
                .Child(Ui.Surface(Source).W(Length.Px(80)).H(Length.Px(80)))
                .Child(Ui.Div().W(Length.Px(40)).H(Length.Px(80)).Bg(Red));
    }

    static void NativeSurfaceDesktop()
    {
        if (WindowsEnvironment.SessionId == 0 || !WindowsEnvironment.WindowStationVisible)
            throw new TestSkippedException("No interactive desktop for an HWND swap chain");
        bool warp = UseWarp();
        if (warp) throw new TestSkippedException("Hardware D3D11 required for desktop native surface test");
        var preflight = SwapChainPreflight.Run();
        if (!preflight.Ok) throw new TestSkippedException("HWND preflight: " + preflight.Problem);

        using var restore = Shared.WithoutRendererOverride();
        var app = Shared.Application.App;
        Entity<NativeSurfaceView> view = default!;
        app.OpenWindow(
            new WindowOptions { Title = "gpx-d3d11-native-surface", Show = true, Focus = false, Bounds = new(40, 40, 160, 100) },
            (w, cx) => view = cx.New<NativeSurfaceView>(c => new NativeSurfaceView(c)));
        var win = Assert.NotNull(Shared.Platform.LastOpenedPlatformWindow as WindowsWindow, "no native window");
        try
        {
            Assert.True(win.Renderer is D3D11Renderer, $"expected default D3D11Renderer, got {win.RendererInfo}");
            win.DrawNow(); // lay out surface at 80x80
            var src = view.Read(app).Source;
            var target = Assert.NotNull(src.TryCreateNativeTarget(out var why) as D3D11SurfaceTarget, "TryCreateNativeTarget failed: " + why);
            Assert.Null(why);
            Assert.Equal("d3d11", target.Backend);
            Assert.True(target.DebugClear(Green));
            Assert.True(src.PresentNative(target));
            win.DrawNow();
            var img = Assert.NotNull(win.CaptureFrame());
            Pixel(img, 40, 40, Green); // GPU surface pixel
            Pixel(img, 100, 40, Red);  // adjacent UI quad pixel (immediate context state preserved)
            Pixel(img, 140, 40, Blue); // background pixel
        }
        finally { win.Close(); Shared.Pump(); }
    }

    static void SharedDeviceAndRecovery()
    {
        if (WindowsEnvironment.SessionId == 0 || !WindowsEnvironment.WindowStationVisible)
            throw new TestSkippedException("No interactive desktop for an HWND swap chain");
        bool warp = UseWarp();
        if (warp) throw new TestSkippedException("Hardware D3D11 required for shared-device test");
        var preflight = SwapChainPreflight.Run();
        if (!preflight.Ok) throw new TestSkippedException("HWND preflight: " + preflight.Problem);

        using var restore = Shared.WithoutRendererOverride();
        string? prevSwitchBack = Environment.GetEnvironmentVariable(SwitchBackOptions.AfterVariable);
        try
        {
            Environment.SetEnvironmentVariable("GPX_RENDERER", "d3d11");
            Environment.SetEnvironmentVariable(SwitchBackOptions.AfterVariable, "100");

            var w1 = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions
            {
                Title = "gpx-d3d11-shared-1", Show = true, Focus = false, Bounds = new(20, 20, 160, 100),
            });
            var w2 = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions
            {
                Title = "gpx-d3d11-shared-2", Show = true, Focus = false, Bounds = new(200, 20, 180, 120),
            });
            try
            {
                var r1 = Assert.NotNull(w1.Renderer as D3D11Renderer, $"w1 got {w1.RendererInfo}");
                var r2 = Assert.NotNull(w2.Renderer as D3D11Renderer, $"w2 got {w2.RendererInfo}");
                var oldCtx = r1.Gpu.SharedContext;
                var oldAtlas = r1.Atlas;
                nint oldDevice = r1.Gpu.Device;
                Assert.True(oldDevice != 0, "expected live ID3D11Device");
                Assert.True(ReferenceEquals(oldCtx, r2.Gpu.SharedContext), "two windows must share one D3D11Context");
                Assert.Equal(oldDevice, r2.Gpu.Device, "two windows must share one ID3D11Device");
                Assert.True(ReferenceEquals(oldAtlas, r2.Atlas), "two windows must share one D3D11Atlas");
                Assert.True(D3D11Context.SharedReferenceCount >= 2, $"expected refcount >= 2, got {D3D11Context.SharedReferenceCount}");

                w1.DrawSolid(Red);
                w2.DrawSolid(Green);
                Pixel(Assert.NotNull(w1.CaptureFrame()), 10, 10, Red);
                Pixel(Assert.NotNull(w2.CaptureFrame()), 10, 10, Green);

                // Broadcast device loss on the shared context: BOTH windows must fall back to software-gdi.
                oldCtx.SimulateDeviceLossForTest("simulated shared D3D11 device loss");
                Assert.True(oldCtx.DeviceLost);
                WindowFixture.PumpUntil(() => w1.RendererName == "software-gdi" && w2.RendererName == "software-gdi", timeoutMs: 3000);
                Assert.Equal("software-gdi", w1.RendererName, "w1 must fall back on shared device loss");
                Assert.Equal("software-gdi", w2.RendererName, "w2 must fall back on shared device loss");
                Assert.Equal(0, oldCtx.RefCount, "lost context must be released once all windows switched");
                Assert.Equal((nint)0, oldCtx.Device, "lost context must have released its ID3D11Device");

                // Switch-back timers fire after 100 ms open gate: BOTH windows must recover onto ONE fresh shared D3D11 device.
                WindowFixture.PumpUntil(() => w1.Renderer is D3D11Renderer && w2.Renderer is D3D11Renderer, timeoutMs: 4000);
                var newR1 = Assert.NotNull(w1.Renderer as D3D11Renderer, $"w1 did not recover to D3D11 (got {w1.RendererInfo}, fallback={w1.FallbackReason})");
                var newR2 = Assert.NotNull(w2.Renderer as D3D11Renderer, $"w2 did not recover to D3D11 (got {w2.RendererInfo}, fallback={w2.FallbackReason})");
                Assert.False(ReferenceEquals(oldCtx, newR1.Gpu.SharedContext), "recovered window must use a fresh D3D11Context");
                Assert.False(ReferenceEquals(oldAtlas, newR1.Atlas), "recovered window must use a fresh D3D11Atlas");
                Assert.True(newR1.Gpu.SharedContext.Generation > oldCtx.Generation, "recovered window must have a newer context generation");
                Assert.True(newR1.Gpu.Device != 0, "recovered window must have a live ID3D11Device");
                Assert.True(ReferenceEquals(newR1.Gpu.SharedContext, newR2.Gpu.SharedContext), "both recovered windows must share the new D3D11Context");
                Assert.Equal(newR1.Gpu.Device, newR2.Gpu.Device, "both recovered windows must share the new ID3D11Device");
                Assert.True(ReferenceEquals(newR1.Atlas, newR2.Atlas), "both recovered windows must share the new D3D11Atlas");

                w1.DrawSolid(Blue);
                w2.DrawSolid(Red);
                Pixel(Assert.NotNull(w1.CaptureFrame()), 10, 10, Blue);
                Pixel(Assert.NotNull(w2.CaptureFrame()), 10, 10, Red);

                // Disposing w1 must keep w2 working on the shared device.
                w1.Dispose();
                Shared.Pump();
                w2.DrawSolid(Green);
                Pixel(Assert.NotNull(w2.CaptureFrame()), 10, 10, Green);
            }
            finally
            {
                w1.Dispose();
                w2.Dispose();
                Shared.Pump();
            }
            Assert.Equal(0, D3D11Context.SharedReferenceCount, "shared D3D11Context must be released when all windows close");
        }
        finally { Environment.SetEnvironmentVariable(SwitchBackOptions.AfterVariable, prevSwitchBack); }
    }
}
#pragma warning restore CA1416
