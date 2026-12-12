using System.Runtime.InteropServices;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Input;
using Gpx.Platform.Windows.Interop;
using Gpx.Platform.Windows.Rendering;
using Gpx.Testing;
using Gpx.TestShared;

namespace Gpx.Windows.Tests;

/// <summary>W2: a swap chain that cannot be created (DXGI 0x887A0022 without an interactive desktop, RESULTS-WINDOWS.md bug 3)
/// gives the labelled software-gdi renderer, never a wgpu-native abort. Also Windows menu shortcut text (bug 6).</summary>
#pragma warning disable CA1416 // Windows-only bodies are guarded by W()
static class RendererFallbackTests
{
    sealed class CountingFactory(bool supports = true, Exception? fail = null) : IRendererFactoryBackend
    {
        public int Created;
        public string Name => "wgpu";
        public bool Supports(SurfaceKind kind) => supports && kind == SurfaceKind.Win32Hwnd;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        {
            Created++;
            throw fail ?? new InvalidOperationException("the fake factory must not be called after a failed preflight");
        }
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    static void W(TestRegistry t, string name, Action body) => t.WindowsOnly(name, "Windows only (Win32 window, DXGI)", body);

    const int NotAvailable = unchecked((int)0x887A0022);

    static IRenderer? TryCreateWgpu(DesktopRendererRequest request, IRendererFactoryBackend? factory, Func<SurfacePreflight> preflight,
        Func<IRendererFactoryBackend, IRenderer> create, out string? reason) =>
        new RendererSelection.Startup(request, preflight, create, () => throw new Exception("unexpected D3D11 startup"),
            _ => factory).TryCreateGpu(out reason);

    public static void Register(TestRegistry t)
    {
        t.Group("portable", t =>
        {
            t.Test("renderer/choice: GPX_RENDERER wins over the window option; Auto is auto", () =>
            {
                Assert.Equal("auto", RendererSelection.Choice(null, RendererPreference.Auto).Choice);
                Assert.Equal("wgpu", RendererSelection.Choice(null, RendererPreference.Wgpu).Choice);
                Assert.True(RendererSelection.Choice(null, RendererPreference.CoreGraphics).UsesCpu);
                Assert.Equal("d3d11", RendererSelection.Choice(null, RendererPreference.Direct3D11).Choice);
                Assert.Equal("software", RendererSelection.Choice("SOFTWARE", RendererPreference.Wgpu).Choice);
            });

            t.Test("renderer/a failed preflight (DXGI 0x887A0022) falls back before the wgpu factory is called", () =>
            {
                foreach (var choice in new[] { "auto", "wgpu" })
                {
                    var f = new CountingFactory();
                    int preflights = 0;
                    var r = TryCreateWgpu(new DesktopRendererRequest(choice), f,
                        () => { preflights++; return SurfacePreflight.Fail("no interactive desktop", NotAvailable); },
                        x => x.CreateForSurface(default, new IntSize(8, 8), 1), out var reason);
                    Assert.Null(r);
                    Assert.Equal(1, preflights);
                    Assert.Equal(0, f.Created, "wgpu-native never sees the surface");
                    Assert.True(reason!.Contains("swap-chain preflight failed: no interactive desktop") && reason.Contains("0x887A0022"), reason);
                }
            });

            t.Test("renderer/preflight passes: wgpu is created; a throwing factory becomes the reason", () =>
            {
                var ok = TryCreateWgpu(new DesktopRendererRequest("auto"), new CountingFactory(), () => SurfacePreflight.Passed(), _ => new StubRenderer(), out var none);
                Assert.True(ok is StubRenderer); Assert.Null(none);
                foreach (var choice in new[] { "auto", "wgpu" })
                {
                    var f = new CountingFactory(fail: new InvalidOperationException("adapter lost"));
                    var r = TryCreateWgpu(new DesktopRendererRequest(choice), f, () => SurfacePreflight.Passed(), x => x.CreateForSurface(default, new IntSize(8, 8), 1), out var reason);
                    Assert.Null(r);
                    Assert.Equal(1, f.Created);
                    Assert.Equal("wgpu CreateForSurface failed: adapter lost", reason);
                }
            });

            t.Test("renderer/unavailable GPU choices report a reason, explicit software does not", () =>
            {
                int preflights = 0;
                SurfacePreflight Pf() { preflights++; return SurfacePreflight.Passed(); }
                var cases = new (string Choice, IRendererFactoryBackend? Factory, string? Expect)[]
                {
                    ("auto", null, "no \"wgpu\" IRendererFactory registered"),
                    ("wgpu", new CountingFactory(supports: false), "does not support Win32Hwnd"),
                    ("software", new CountingFactory(), null),
                    ("cpu", new CountingFactory(), null),
                    ("metal", new CountingFactory(), "renderer 'metal' is not available on Windows"),
                };
                foreach (var c in cases)
                {
                    var r = TryCreateWgpu(new DesktopRendererRequest(c.Choice), c.Factory, Pf,
                        _ => throw new InvalidOperationException("unexpected factory call"), out var reason);
                    Assert.Null(r);
                    if (c.Expect is null) Assert.Null(reason);
                    else Assert.True(reason?.Contains(c.Expect, StringComparison.Ordinal) == true, c.Choice + ": " + reason);
                }
                Assert.Equal(0, preflights);
            });

            t.Test("renderer/preflight decision: forced failure, a window station that is not visible (session 0), DXGI probe outcomes", () =>
            {
                var forced = RendererSelection.Decide(NotAvailable, true, 1, null);
                Assert.False(forced.Ok); Assert.Equal(NotAvailable, forced.HResult);
                Assert.True(forced.Problem!.Contains(RendererSelection.ForceFailureVariable), forced.Problem);

                var session0 = RendererSelection.Decide(null, false, 0, null);
                Assert.False(session0.Ok); Assert.Equal(NotAvailable, session0.HResult);
                Assert.True(session0.Problem!.Contains("window station is not visible (session 0"), session0.Problem);
                // A probe result never overrides the window-station fact.
                Assert.False(RendererSelection.Decide(null, false, 0, DxgiProbeResult.FromHResult(0)).Ok);

                Assert.True(RendererSelection.Decide(null, true, 1, null).Ok, "visible, probe skipped");
                Assert.True(RendererSelection.Decide(null, true, 2, DxgiProbeResult.FromHResult(0)).Ok, "probe created a swap chain");
                var unavailable = RendererSelection.Decide(null, true, 2, DxgiProbeResult.FromHResult(NotAvailable));
                Assert.False(unavailable.Ok); Assert.Equal(NotAvailable, unavailable.HResult);
                var inconclusive = RendererSelection.Decide(null, true, 2, DxgiProbeResult.FromHResult(unchecked((int)0x887A0004)));
                Assert.True(inconclusive.Ok, "an inconclusive probe (DXGI_ERROR_UNSUPPORTED: no hardware device) still tries wgpu");
                Assert.True(inconclusive.Note!.Contains("inconclusive"), inconclusive.Note);
            });

            t.Test("renderer/GPX_WINDOWS_FORCE_SURFACE_FAILURE: unset, empty, 0 = off; 1/true = 0x887A0022; hex and decimal HRESULTs", () =>
            {
                foreach (var off in new[] { null, "", "0", "0x0" }) Assert.Null(RendererSelection.ParseForcedFailure(off));
                Assert.Equal(NotAvailable, RendererSelection.ParseForcedFailure("1"));
                Assert.Equal(NotAvailable, RendererSelection.ParseForcedFailure("TRUE"));
                Assert.Equal(unchecked((int)0x887A0005), RendererSelection.ParseForcedFailure("0x887A0005"));
                Assert.Equal(-5, RendererSelection.ParseForcedFailure("-5"));
                Assert.Equal(NotAvailable, RendererSelection.ParseForcedFailure("yes please"));
            });

            t.Test("renderer/DXGI_SWAP_CHAIN_DESC matches dxgi.h on 64-bit: 72 bytes, OutputWindow at 48, Flags at 64", () =>
            {
                if (IntPtr.Size != 8) throw new TestSkippedException("32-bit process: the layout differs");
                Assert.Equal(72, Marshal.SizeOf<DXGI_SWAP_CHAIN_DESC>());
                Assert.Equal(48, (int)Marshal.OffsetOf<DXGI_SWAP_CHAIN_DESC>(nameof(DXGI_SWAP_CHAIN_DESC.OutputWindow)));
                Assert.Equal(56, (int)Marshal.OffsetOf<DXGI_SWAP_CHAIN_DESC>(nameof(DXGI_SWAP_CHAIN_DESC.Windowed)));
                Assert.Equal(64, (int)Marshal.OffsetOf<DXGI_SWAP_CHAIN_DESC>(nameof(DXGI_SWAP_CHAIN_DESC.Flags)));
            });

            t.Test("keys/menu shortcut text uses Windows words (Ctrl+Shift+P), never macOS glyphs", () =>
            {
                Assert.Equal("Ctrl+S", WindowsKeyDisplay.Format("ctrl-s"));
                Assert.Equal("Ctrl+Shift+P", WindowsKeyDisplay.Format("ctrl-shift-p"));
                Assert.Equal("Ctrl+Alt+Del", WindowsKeyDisplay.Format("ctrl-alt-delete"));
                Assert.Equal("Win+Shift+Z", WindowsKeyDisplay.Format("cmd-shift-z"));
                Assert.Equal("Ctrl+K, Ctrl+S", WindowsKeyDisplay.Format("ctrl-k ctrl-s"));
                Assert.Equal("Alt+F4", WindowsKeyDisplay.Format("alt-f4"));
                Assert.Equal("Ctrl+PgDn", WindowsKeyDisplay.Format("ctrl-pagedown"));
                Assert.Equal("Esc", WindowsKeyDisplay.Format("escape"));
                Assert.Equal("Ctrl+-", WindowsKeyDisplay.Format("ctrl--"));
                Assert.Equal("", WindowsKeyDisplay.Format(null));
                foreach (var asWritten in new[] { "Ctrl+D", " ctrl-k then F4 " })
                    Assert.Equal(asWritten, WindowsKeyDisplay.Format(asWritten), "unrecognized shortcut text is shown as written");
                foreach (var s in new[] { "cmd-s", "ctrl-alt-shift-cmd-k", "alt-enter", "shift-tab" })
                {
                    var text = WindowsKeyDisplay.Format(s);
                    foreach (var glyph in new[] { "⌘", "⌥", "⇧", "⌃", "↩", "⇥" }) Assert.False(text.Contains(glyph, StringComparison.Ordinal), s + " → " + text);
                }
            });
        });

        W(t, "d3d11/fallback: session 0 opens a drawable software-gdi window without GPU retries", () =>
        {
            using var noOverride = Shared.WithoutRendererOverride();
            var previous = SwapChainPreflight.Override;
            // Use the real check on a service desktop. Simulate its result on an interactive machine.
            if (WindowsEnvironment.SessionId != 0 || WindowsEnvironment.WindowStationVisible)
                SwapChainPreflight.Override = () => RendererSelection.Decide(null, false, 0, null);
            WindowsWindow? w = null;
            try
            {
                w = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions { Title = "gpx-d3d11-fallback", Show = false,
                    Focus = false, Bounds = new(50, 50, 120, 80), Renderer = RendererPreference.Direct3D11 });
                Assert.Equal("software-gdi", w.RendererName);
                Assert.True(w.RendererInfo.IsSoftware);
                Assert.True(w.Preflight is { Ok: false, HResult: NotAvailable });
                Assert.True(w.FallbackReason?.Contains("session 0") == true, w.FallbackReason);
                Assert.True(w.FallbackReason?.Contains("0x887A0022") == true, w.FallbackReason);
                Assert.Null(w.Switcher);
                Assert.Null(w.SurfaceHost);
                w.Draw(new Scene { ViewportSize = w.DevicePixelSize, ScaleFactor = w.ScaleFactor });
                Assert.NotNull(w.CaptureFrame());
            }
            finally { SwapChainPreflight.Override = previous; w?.Dispose(); Shared.Pump(); }
        });

        t.Group("wgpu", t =>
        {
            W(t, "fallback: a forced preflight failure opens the window on software-gdi with the reason; the wgpu factory is never called", () =>
            {
                // The window's own choice (Wgpu) must reach the preflight: a CPU GPX_RENDERER lane would win before it.
                using var noOverride = Shared.WithoutRendererOverride();
                var previous = Renderers.FindBackend("wgpu");
                var counting = new CountingFactory();
                Renderers.Register(counting);
                SwapChainPreflight.Override = () => SurfacePreflight.Fail("forced by the test", NotAvailable);
                WindowsWindow? w = null;
                try
                {
                    w = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions { Title = "gpx-fallback-test", Show = false, Focus = false,
                        Bounds = new Bounds(new Point(50, 50), new Size(120, 80)), Renderer = RendererPreference.Wgpu });
                    Console.WriteLine("   renderer: " + w.RendererInfo + " | reason: " + w.FallbackReason);
                    Assert.Equal(0, counting.Created, "wgpu CreateForSurface was never called");
                    Assert.Equal("software-gdi", w.RendererName);
                    Assert.True(w.RendererInfo.IsSoftware, "labelled software");
                    var reason = w.FallbackReason ?? "";
                    Assert.True(reason.Contains("swap-chain preflight failed"), reason);
                    Assert.True(reason.Contains("0x887A0022"), "DXGI HRESULT is recorded in FallbackReason: " + reason);
                    Assert.True(w.Preflight is { Ok: false }, "window kept the preflight result");
                    Assert.True(w.SurfaceHost is null, "no GPU surface host on the CPU fallback");
                }
                finally
                {
                    SwapChainPreflight.Override = null;
                    if (previous is not null) Renderers.Register(previous);
                    w?.Dispose();
                    Shared.Pump();
                }
            });

            W(t, "fallback: GPX_WINDOWS_FORCE_SURFACE_FAILURE=1 in a child process: the app opens, draws on software-gdi and exits 0", () =>
            {
                var r = ChildProcess.Spawn("render-fallback", new Dictionary<string, string?> { [RendererSelection.ForceFailureVariable] = "1", ["GPX_RENDERER"] = null });
                var show = $"exit={(r.Exit?.ToString() ?? "TIMEOUT")}\n{r.Stdout.Trim()}\n--- stderr\n{r.Stderr.Trim()}";
                Console.WriteLine("   " + show.Replace("\n", "\n   "));
                Assert.Equal(0, r.Exit, show);
                Assert.True(r.Stdout.Contains("child: renderer=software-gdi"), show);
                Assert.True(r.Stdout.Contains("0x887A0022"), "reason names the HRESULT\n" + show);
                Assert.False(r.Stderr.Contains("panicked", StringComparison.Ordinal), "no wgpu panic\n" + show);
            });

            W(t, "preflight: the real preflight agrees with this session (not visible → fallback 0x887A0022; interactive desktop → DXGI probe passes)", () =>
            {
                var old = Environment.GetEnvironmentVariable("GPX_WINDOWS_SURFACE_PROBE");
                Environment.SetEnvironmentVariable("GPX_WINDOWS_SURFACE_PROBE", "1");
                try
                {
                    bool visible = WindowsEnvironment.WindowStationVisible;
                    var pf = SwapChainPreflight.Run();
                    Console.WriteLine($"   session={WindowsEnvironment.SessionKind} id={WindowsEnvironment.SessionId} visible={visible} ok={pf.Ok} hr=0x{pf.HResult:X8} problem={pf.Problem ?? "-"} note={pf.Note ?? "-"}");
                    if (!visible)
                    {
                        Assert.False(pf.Ok, "session without a visible window station must fall back");
                        Assert.Equal(NotAvailable, pf.HResult);
                    }
                    else
                    {
                        Assert.True(pf.Ok, "interactive desktop: " + pf.Problem);
                        var probe = SwapChainPreflight.Probe();
                        Console.WriteLine($"   DXGI probe: {probe.Outcome} {probe.Detail}");
                        Assert.True(probe.Outcome != DxgiProbeOutcome.SwapChainUnavailable, "DXGI probe on the interactive desktop: " + probe.Detail);
                    }
                }
                finally { Environment.SetEnvironmentVariable("GPX_WINDOWS_SURFACE_PROBE", old); }
            });
        });
    }
}
#pragma warning restore CA1416
