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
        t.WindowsOnly("desktop/GPX_RENDERER=d3d11 presents, blocks and recovers after resize", "Windows HWND only", Desktop);
        t.WindowsOnly("desktop/DirectComposition live resize keeps 1:1 edge pixels in an oversized swap chain without black margins, and hwnd override falls back", "Windows HWND only", DirectCompositionResize);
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
}
#pragma warning restore CA1416
