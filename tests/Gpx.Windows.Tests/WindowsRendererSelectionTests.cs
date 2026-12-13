using Gpx.TestShared;
using Gpx.Platform.Windows.Rendering;

namespace Gpx.Windows.Tests;

static class WindowsRendererSelectionTests
{
    public static void Register(TestRegistry tests)
    {
        const SurfaceKind surface = SurfaceKind.Win32Hwnd;
        IRenderer Create(IRendererFactoryBackend factory) => factory.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(4, 4), 1);
        IRenderer NoFallback(string? reason) => throw new Exception("unexpected fallback: " + reason);
        IRenderer NoDirect3D11() => throw new Exception("unexpected D3D11 startup");

        tests.Test("windows renderer: Windows honors a registered explicit renderer and rejects an unknown name", () =>
            RendererSelectionConformance.HonorsExplicit("r6", name => new RendererSelection.Startup(
                RendererSelection.Choice(name, RendererPreference.Direct3D11),
                () => throw new Exception("unexpected preflight"), Create, NoDirect3D11).Create(NoFallback, out _)));

        tests.Test("windows renderer: Auto picks hardware Direct3D11 first, then wgpu, then software-gdi, after one preflight", () =>
        {
            int preflights = 0, direct3D11 = 0;
            SurfacePreflight Passed() { preflights++; return SurfacePreflight.Passed(); }
            RendererSelection.Startup Auto(StubFactory factory, Func<IRenderer> createDirect3D11) => new(
                RendererSelection.Choice(null, RendererPreference.Auto), Passed, Create, createDirect3D11, key => key == "wgpu" ? factory : null);

            var wgpu = new StubFactory(surface);
            var first = Auto(wgpu, () => { direct3D11++; return new StubRenderer("d3d11"); });
            using (var renderer = first.Create(NoFallback, out var reason))
            {
                Assert.Equal("d3d11", renderer.Info.Renderer);
                Assert.Null(reason);
            }
            Assert.Equal(1, preflights);
            Assert.Equal(1, direct3D11);
            Assert.Equal(0, wgpu.Created, "wgpu is not started when Direct3D 11 is");
            Assert.Null(first.Direct3D11Skipped);

            const string noHardware = "D3D11 requires a hardware adapter, got Microsoft Basic Render Driver.";
            var second = Auto(wgpu, () => throw new PlatformNotSupportedException(noHardware));
            using (var renderer = second.Create(NoFallback, out var reason))
            {
                Assert.Equal("wgpu", renderer.Info.Renderer);
                Assert.Null(reason);
            }
            Assert.Equal(2, preflights);
            Assert.Equal(1, wgpu.Created);
            Assert.Equal("d3d11 startup failed: " + noHardware, second.Direct3D11Skipped);

            var failing = new StubFactory(surface, "adapter lost");
            using (var renderer = Auto(failing, () => throw new PlatformNotSupportedException(noHardware))
                .Create(_ => new StubRenderer("software-gdi", true), out var reason))
            {
                Assert.Equal("software-gdi", renderer.Info.Renderer);
                Assert.Equal($"d3d11 startup failed: {noHardware}; wgpu CreateForSurface failed: adapter lost", reason);
            }

            var blocked = new RendererSelection.Startup(RendererSelection.Choice(null, RendererPreference.Auto),
                () => SurfacePreflight.Fail("no interactive desktop", SurfacePreflight.DxgiNotCurrentlyAvailable), Create,
                NoDirect3D11, key => key == "wgpu" ? wgpu : null);
            using (var renderer = blocked.Create(_ => new StubRenderer("software-gdi", true), out var reason))
            {
                Assert.Equal("software-gdi", renderer.Info.Renderer);
                Assert.True(reason?.Contains("swap-chain preflight failed: no interactive desktop") == true, reason);
            }
            Assert.Equal(1, wgpu.Created, "a failed preflight starts neither GPU renderer");
        });

        tests.Test("windows renderer: wgpu and CPU overrides win over Direct3D11", () =>
        {
            foreach (string name in new[] { "wgpu", "cpu" })
            {
                var factory = new StubFactory(surface);
                var startup = new RendererSelection.Startup(RendererSelection.Choice(name, RendererPreference.Direct3D11),
                    () => SurfacePreflight.Passed(), Create, NoDirect3D11, key => key == "wgpu" ? factory : null);
                using var renderer = startup.Create(_ => new StubRenderer("software-gdi", true), out var reason);
                Assert.Null(reason);
                Assert.Equal(name == "cpu" ? "software-gdi" : "wgpu", renderer.Info.Renderer);
                Assert.Equal(name == "cpu" ? 0 : 1, factory.Created);
            }
        });

        tests.Test("windows renderer: Direct3D11 reports session 0 and startup failures on software-gdi", () =>
        {
            foreach (bool session0 in new[] { true, false })
            {
                int creates = 0;
                var startup = new RendererSelection.Startup(RendererSelection.Choice(" D3D11 ", RendererPreference.Wgpu),
                    () => RendererSelection.Decide(null, !session0, session0 ? 0u : 1u, null),
                    Create, () => { creates++; throw new InvalidOperationException("CreateDevice HRESULT 0x887A0004"); },
                    _ => throw new Exception("unexpected factory lookup"));
                var previous = Console.Error;
                using var output = new StringWriter();
                try
                {
                    Console.SetError(output);
                    using var renderer = startup.Create(_ => new StubRenderer("software-gdi", true), out var reason);
                    Assert.Equal("software-gdi", renderer.Info.Renderer);
                    Assert.Equal(session0 ? 0 : 1, creates);
                    if (session0)
                    {
                        Assert.True(reason?.Contains("session 0") == true, reason);
                        Assert.True(reason?.Contains("HRESULT 0x887A0022") == true, reason);
                        Assert.False(reason!.Contains("wgpu"), reason);
                    }
                    else Assert.Equal("d3d11 startup failed: CreateDevice HRESULT 0x887A0004", reason);
                    Assert.Equal($"[gpx] renderer 'd3d11' requested; {reason}; falling back to 'software-gdi'.", output.ToString().Trim());
                }
                finally { Console.SetError(previous); }
            }
        });

        tests.Test("windows renderer: Direct3D11 composition buffer rounds up on resize with shrink hysteresis, hwnd stays exact", () =>
        {
            Assert.True(D3D11Presentation.WantsComposition(null));
            Assert.True(D3D11Presentation.WantsComposition(""));
            Assert.True(D3D11Presentation.WantsComposition("dcomp"));
            Assert.False(D3D11Presentation.WantsComposition("hwnd"));
            Assert.False(D3D11Presentation.WantsComposition(" HWND "));

            // Startup allocates exact client size.
            var start = D3D11Presentation.ChooseBufferSize(default, new(180, 110), composition: true);
            Assert.Equal(new IntSize(180, 110), start);
            // Growing rounds up to 256x192 steps.
            var grown = D3D11Presentation.ChooseBufferSize(start, new(210, 130), composition: true);
            Assert.Equal(new IntSize(256, 192), grown);
            // Further resizes inside the buffer keep the same backing size.
            Assert.Equal(grown, D3D11Presentation.ChooseBufferSize(grown, new(256, 192), composition: true));
            Assert.Equal(grown, D3D11Presentation.ChooseBufferSize(grown, new(100, 80), composition: true));
            // Crossing the boundary rounds up to the next step.
            var larger = D3D11Presentation.ChooseBufferSize(grown, new(700, 420), composition: true);
            Assert.Equal(new IntSize(768, 576), larger);
            // Shrinking within two spare steps (512x384) stays put; past two steps shrinks back.
            Assert.Equal(larger, D3D11Presentation.ChooseBufferSize(larger, new(256, 192), composition: true));
            Assert.Equal(new IntSize(256, 192), D3D11Presentation.ChooseBufferSize(larger, new(255, 192), composition: true));
            Assert.Equal(new IntSize(256, 192), D3D11Presentation.ChooseBufferSize(larger, new(256, 191), composition: true));
            // Non-composition (HWND / offscreen) always uses exact clamped client size.
            Assert.Equal(new IntSize(210, 130), D3D11Presentation.ChooseBufferSize(start, new(210, 130), composition: false));
            Assert.Equal(new IntSize(1, 16384), D3D11Presentation.ChooseBufferSize(start, new(0, 20000), composition: false));
        });

        tests.Test("windows renderer: Direct3D11 damage tracker diffs changed instances, order-moved suffixes, area limit and batch overlap", () =>
        {
            var tracker = new D3D11DamageTracker();
            var size = new IntSize(200, 100);
            var clip = new Bounds(0, 0, 200, 100);
            Quad Q(uint order, float x, float y, float w, float h, Rgba c) =>
                new() { Order = order, Bounds = new(x, y, w, h), ContentMask = clip, Background = c };

            int writes = 0, writtenBytes = 0;
            void Write(ReadOnlySpan<byte> _, int __, int count) { writes++; writtenBytes += count; }

            // Frame 1: first frame is always full.
            Quad[] f1 = [Q(0, 0, 0, 40, 20, Rgba.White), Q(1, 10, 10, 10, 10, Rgba.Black), Q(2, 150, 70, 20, 10, Rgba.White)];
            tracker.Begin(size, Rgba.Black, hasPreviousFrame: false, hasPathsOrSurfaces: false);
            tracker.DiffKind<Quad>(PrimitiveKind.Quad, f1, rewrite: false, Write);
            tracker.Finish();
            Assert.Null(tracker.Scissor());
            Assert.Equal(1, writes);

            // Frame 2: identical -> empty damage and zero uploads.
            writes = writtenBytes = 0;
            tracker.Begin(size, Rgba.Black, hasPreviousFrame: true, hasPathsOrSurfaces: false);
            tracker.DiffKind<Quad>(PrimitiveKind.Quad, f1, rewrite: false, Write);
            tracker.Finish();
            Assert.Equal(new IntBounds(0, 0, 0, 0), tracker.Scissor());
            Assert.Equal(0, writes);
            Assert.Equal(0, writtenBytes);

            // Frame 3: only middle quad changes -> uploads only that one quad, damage tightly bounds it.
            Quad[] f3 = [f1[0], Q(1, 12, 10, 10, 10, Rgba.White), f1[2]];
            writes = writtenBytes = 0;
            tracker.Begin(size, Rgba.Black, hasPreviousFrame: true, hasPathsOrSurfaces: false);
            int uploaded = tracker.DiffKind<Quad>(PrimitiveKind.Quad, f3, rewrite: false, Write);
            tracker.Finish();
            Assert.True(tracker.Scissor().HasValue);
            var sc3 = tracker.Scissor()!.Value;
            Assert.Equal(new IntBounds(9, 9, 14, 12), sc3);
            Assert.Equal(1, writes);
            Assert.Equal(System.Runtime.InteropServices.Marshal.SizeOf<Quad>(), uploaded);
            Assert.True(D3D11DamageTracker.BatchOverlaps<Quad>(f3, 0, 2, sc3));
            Assert.False(D3D11DamageTracker.BatchOverlaps<Quad>(f3, 2, 1, sc3));

            // Frame 4: inserting a small quad shifts trailing Order by +1; suffix is NOT damage.
            Quad[] f4 = [f3[0], f3[1], Q(2, 50, 50, 8, 8, Rgba.White), Q(3, 150, 70, 20, 10, Rgba.White)];
            tracker.Begin(size, Rgba.Black, hasPreviousFrame: true, hasPathsOrSurfaces: false);
            tracker.DiffKind<Quad>(PrimitiveKind.Quad, f4, rewrite: false, Write);
            tracker.Finish();
            Assert.Equal(new IntBounds(49, 49, 10, 10), tracker.Scissor());

            // Frame 5: damage over 60% of viewport falls back to full redraw.
            Quad[] f5 = [Q(0, 0, 0, 190, 90, Rgba.Black), f4[1], f4[2], f4[3]];
            tracker.Begin(size, Rgba.Black, hasPreviousFrame: true, hasPathsOrSurfaces: false);
            tracker.DiffKind<Quad>(PrimitiveKind.Quad, f5, rewrite: false, Write);
            tracker.Finish();
            Assert.Null(tracker.Scissor());

            // Frame 6: clear color change forces full redraw.
            tracker.Begin(size, Rgba.White, hasPreviousFrame: true, hasPathsOrSurfaces: false);
            tracker.DiffKind<Quad>(PrimitiveKind.Quad, f5, rewrite: false, Write);
            tracker.Finish();
            Assert.Null(tracker.Scissor());
        });

        tests.Test("windows renderer: Direct3D11 recognizes DXGI device-removed HRESULTs", () =>
        {
            Assert.True(D3D11Presentation.IsDeviceRemovedHResult(unchecked((int)0x887A0005))); // DXGI_ERROR_DEVICE_REMOVED
            Assert.True(D3D11Presentation.IsDeviceRemovedHResult(unchecked((int)0x887A0006))); // DXGI_ERROR_DEVICE_HUNG
            Assert.True(D3D11Presentation.IsDeviceRemovedHResult(unchecked((int)0x887A0007))); // DXGI_ERROR_DEVICE_RESET
            Assert.True(D3D11Presentation.IsDeviceRemovedHResult(unchecked((int)0x887A0020))); // DXGI_ERROR_DRIVER_INTERNAL_ERROR
            Assert.False(D3D11Presentation.IsDeviceRemovedHResult(0)); // S_OK
            Assert.False(D3D11Presentation.IsDeviceRemovedHResult(unchecked((int)0x80004005))); // E_FAIL
            Assert.False(D3D11Presentation.IsDeviceRemovedHResult(SurfacePreflight.DxgiNotCurrentlyAvailable));
        });
    }
}
