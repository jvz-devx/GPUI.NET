using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>R14-WIN: when the render-only rule's Vulkan context fails at a window's surface, the window lands on the default chain
/// (D3D12 on Windows), not on the software renderer. The rule's context is a real device marked as the rule's; the surfaces are
/// fakes, so a failure can be injected at creation, capabilities or the first configure's validation.</summary>
static class RenderOnlyFallbackTests
{
    static readonly IntSize Size = new(64, 48);

    // The ways a Vulkan surface can fail before its first configure (RDP sessions, ICDs that cannot present).
    static readonly (string Name, Func<FakeSurface>? Surface, string Why)[] s_failures = [
        ("surface creation fails", null, "wgpuInstanceCreateSurface"),
        ("capabilities unavailable", () => new FakeSurface { Caps = null }, "not compatible"),
        ("capabilities list no formats", () => new FakeSurface { Caps = FakeSurface.DefaultCaps with { Formats = [] } }, "not compatible"),
        ("first configure would be rejected", () => new FakeSurface { Caps = FakeSurface.DefaultCaps with { Usages = Usage.TextureCopySrc } }, "usage"),
    ];

    static void Start()
    {
        ResetWgpu();
        WgpuContext.ResetVulkanDemotion();
        Assert.Null(WgpuContext.Current, "no shared wgpu context may be alive when the test starts");
    }

    public static void Register(TestRegistry t) => t.Group("render-only-fallback", t =>
    {
        t.Test("a Vulkan surface failure under the rule turns the rule off and creates the window again on a default-chain context", () =>
        {
            foreach (var (name, failing, why) in s_failures)
            {
                Start();
                try
                {
                    WgpuContext? rule = null, otherWindow = null;
                    bool realRule = false;   // the R14 VM: the rule really put the first context on Vulkan
                    var contexts = new List<WgpuContext>();
                    var surfaces = new List<FakeSurface>();
                    WgpuContext Acquire()
                    {
                        var context = WgpuContext.Acquire();
                        contexts.Add(context);
                        if (rule is null)
                        {
                            realRule = context.RenderOnlyVulkan;
                            context.MarkRenderOnlyVulkan();
                            rule = context;
                            // Another window already presents on the rule's context: the retry must not get it back.
                            otherWindow = context.Retain();
                        }
                        return context;
                    }
                    ISurfaceBackend Surface()
                    {
                        if (surfaces.Count == 0 && failing is null)
                        {
                            surfaces.Add(new FakeSurface());
                            throw new InvalidOperationException("wgpuInstanceCreateSurface(Win32) failed");
                        }
                        var s = surfaces.Count == 0 ? failing!() : new FakeSurface();
                        surfaces.Add(s);
                        return s;
                    }
                    using (var r = WgpuRenderer.CreateWithBackends(Surface, Acquire, Size, 1))
                    {
                        Assert.Equal(2, contexts.Count, $"{name}: contexts acquired");
                        Assert.True(!ReferenceEquals(r.Context, rule), $"{name}: the retry got the rule's Vulkan context back");
                        Assert.False(r.Context.RenderOnlyVulkan, $"{name}: the retry's context is the rule's");
                        Assert.True(ReferenceEquals(WgpuContext.Current, r.Context), $"{name}: the retry's context is not the shared one");
                        string demotion = Assert.NotNull(WgpuContext.VulkanDemotion, $"{name}: the rule was not turned off");
                        Assert.True(demotion.Contains(why), $"{name}: demotion reason '{demotion}'");
                        // What the next Windows context runs, and what its GPX_DIAG backend_reason says.
                        var vm = WgpuBackendChoice.Decide([
                            new("Microsoft Basic Render Driver", 0x1414, 0x008C, false, 1), new("Intel(R) UHD Graphics", 0x8086, 0x46D1, false, 0)]);
                        Assert.SequenceEqual(new[] { Usage.InstanceBackendDX12 }, WgpuBackendChoice.Plan(vm, demotion), $"{name}: D3D12 is next");
                        Assert.True(WgpuBackendChoice.PlanReason(vm, demotion).Contains("Vulkan failed at a surface earlier"), name);
                        Console.WriteLine($"    {name}: retried on {r.Context.Info.Backend} ({r.Context.BackendReason})");
                        if (realRule)
                        {
                            // On Windows the retry's context ran the real plan after the demotion: D3D12, with the reason.
                            Assert.Equal("Dx12", r.Context.Info.Backend, $"{name}: the retry's backend");
                            Assert.True(r.Context.BackendReason.Contains("Vulkan failed at a surface earlier"), r.Context.BackendReason);
                        }
                        // The window works on the retry.
                        var scene = NewScene(Size.Width, Size.Height, Rgba.White);
                        scene.Insert(Quad(new Bounds(4, 4, 20, 12), Red));
                        r.Draw(scene);
                        Assert.Equal(1L, r.PresentedFrames, $"{name}: the retried window did not present");
                        surfaces[^1].AssertClean(name);
                    }
                    Assert.True(surfaces[0].Disposed || failing is null, $"{name}: the failed surface was not released");
                    var other = Assert.NotNull(otherWindow);
                    Assert.True(other.Device != 0, $"{name}: the rule's context was torn down while another window held it");
                    other.Release();
                    Assert.Equal((nint)0, other.Device, $"{name}: the rule's context outlived its last window");
                }
                finally { WgpuContext.ResetVulkanDemotion(); }
            }
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        t.Test("without the rule a surface failure is not retried and nothing is demoted (today's chain: the platform's software fallback)", () =>
        {
            foreach (var (name, failing, _) in s_failures)
            {
                Start();
                int acquires = 0;
                ISurfaceBackend Surface() => failing?.Invoke() ?? throw new InvalidOperationException("wgpuInstanceCreateSurface(Win32) failed");
                WgpuContext Acquire() { acquires++; var c = WgpuContext.Acquire(); c.MarkRenderOnlyVulkan(false); return c; }
                if (name == "first configure would be rejected")
                {
                    // Lazy as before: creation succeeds and the gate blocks the first frame without touching the surface.
                    using var r = WgpuRenderer.CreateWithBackends(Surface, Acquire, Size, 1);
                    r.Draw(NewScene(Size.Width, Size.Height, Rgba.White));
                    Assert.Equal(0L, r.PresentedFrames, name);
                    Assert.True(r.PresentBlockedReason?.Contains("usage") == true, $"{name}: {r.PresentBlockedReason}");
                }
                else
                {
                    var e = Assert.Throws<InvalidOperationException>(() => WgpuRenderer.CreateWithBackends(Surface, Acquire, Size, 1).Dispose());
                    Assert.False(e is WgpuRenderer.VulkanSurfaceException, $"{name}: {e.Message}");
                }
                Assert.Equal(1, acquires, $"{name}: retried without the rule");
                Assert.Null(WgpuContext.VulkanDemotion, name);
            }
        });

        t.Test("capabilities that fail between creation and the first frame under the rule demote Vulkan and request the fallback at once", () =>
        {
            Start();
            try
            {
                var s = new FakeSurface();
                WgpuContext? rule = null;
                using var r = WgpuRenderer.CreateWithBackends(() => s, () => { var c = WgpuContext.Acquire(); c.MarkRenderOnlyVulkan(); rule = c; return c; }, Size, 1);
                var requests = new List<string>();
                r.FallbackRequested += requests.Add;
                s.Caps = null;
                r.Draw(NewScene(Size.Width, Size.Height, Rgba.White));
                Assert.Equal(1, requests.Count, "fallback requests after the first blocked frame");
                Assert.True(WgpuContext.VulkanDemotion?.Contains("capabilities unavailable") == true, $"demotion: {WgpuContext.VulkanDemotion}");
                Assert.Null(WgpuContext.Current, "the rule's context is still shared after the demotion");
                Assert.Equal(0, s.Configures, "the surface was configured");
                s.AssertClean("blocked first frame");
            }
            finally { WgpuContext.ResetVulkanDemotion(); }
        });

        t.Test("after Vulkan configured the surface once, a later capability failure is handled as on any backend (no demotion)", () =>
        {
            Start();
            try
            {
                var s = new FakeSurface();
                using var r = WgpuRenderer.CreateWithBackends(() => s, () => { var c = WgpuContext.Acquire(); c.MarkRenderOnlyVulkan(); return c; }, Size, 1);
                r.FallbackAfter = TimeSpan.FromHours(1);
                var requests = new List<string>();
                r.FallbackRequested += requests.Add;
                r.Draw(NewScene(Size.Width, Size.Height, Rgba.White));
                Assert.Equal(1L, r.PresentedFrames);
                s.Caps = null;
                r.Resize(new IntSize(80, 60), 1);
                r.Draw(NewScene(80, 60, Rgba.White));
                Assert.True(r.PresentBlockedReason is not null, "the gate did not block");
                Assert.Equal(0, requests.Count, "fallback requested at once after a successful Vulkan configure");
                Assert.Null(WgpuContext.VulkanDemotion, "demoted after a successful Vulkan configure");
            }
            finally { WgpuContext.ResetVulkanDemotion(); }
        });
    });
}
