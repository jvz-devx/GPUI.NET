using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>R14-WIN, on a real device: lazy pipelines with prewarm after the first present, and the D3D12 descriptor heap cap.</summary>
static class PipelineTests
{
    public static void Register(TestRegistry t) => t.Group("pipelines", t =>
    {
        t.Test("shader validation rejects setup before an invalid pipeline can reach the queue", () =>
        {
            var context = WR.Context;
            var error = Assert.Throws<InvalidOperationException>(() => context.ValidateSetup(() => InvalidShader(context)));
            Assert.True(error.Message.Contains("wgpu initialization failed"), error.Message);
            Assert.Equal(0, WgpuContext.DrainErrors().Length, "setup errors must not poison a later attempt");
            context.ValidateSetup(static () => { });
        });

        t.Test("the first frame creates only the kinds it draws; prewarm starts after its present and creates the rest", () =>
        {
            ResetWgpu();
            Assert.Equal(0, WgpuContext.References, "a fresh context (no other renderer holds one)");
            var s = new FakeSurface();
            using var r = WgpuRenderer.CreateWithBackend(s, new IntSize(64, 48), 1);
            nint[]? atRequest = null;
            long presentedAtRequest = -1;
            int requests = 0;
            r.Context.PrewarmRequested = format =>
            {
                requests++;
                atRequest = (nint[])r.Context.PipelinesFor(format).Handles.Clone();
                presentedAtRequest = r.PresentedFrames;
            };
            var scene = NewScene(64, 48, Rgba.White);
            scene.Insert(Quad(new Bounds(8, 8, 20, 12), Red));
            r.Draw(scene);
            var first = Assert.NotNull(atRequest, "no prewarm after the first present");
            Assert.Equal(1L, presentedAtRequest, "prewarm was requested before the first frame was presented");
            for (int k = 0; k < WgpuContext.KindCount; k++)
                Assert.Equal(k == (int)PrimitiveKind.Quad, first[k] != 0, $"kind {(PrimitiveKind)k} at the first present");
            r.Draw(scene);
            Assert.Equal(1, requests, "prewarm is requested once per renderer");
            r.Context.WaitPrewarm();
            var set = r.Context.PipelinesFor(Enum.Parse<WGPUTextureFormat>(r.TargetFormat));
            for (int k = 0; k < WgpuContext.KindCount; k++) Assert.True(set.Handles[k] != 0, $"prewarm did not create {(PrimitiveKind)k}");
            Assert.Equal(first[(int)PrimitiveKind.Quad], set.Handles[(int)PrimitiveKind.Quad], "prewarm replaced the first frame's pipeline");
            Assert.True(r.Context.CoveragePipeline() != 0);
            s.AssertClean("prewarm");
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        t.Test("non-sampler binding cap: the device is granted the cap and the renderer's bindings fit it twice over", () =>
        {
            var context = WR.Context;
            int perRenderer = context.NonSamplerBindingsPerRenderer, perTexture = context.NonSamplerBindingsPerTextureGroup;
            long needed = WgpuContext.NonSamplerBindingsNeeded(perRenderer, perTexture, WgpuContext.EnvelopeRenderers, WgpuContext.EnvelopeTextureGroups);
            Console.WriteLine($"    granted {context.MaxNonSamplerBindings}; per renderer {perRenderer}, per texture group {perTexture}; envelope needs {needed}");
            // Kind groups (uniform + storage) x 8, path coverage (uniform + 2 storage), path texture (1), partial redraw's fill
            // group (uniform + storage) and retained-frame blit group (1).
            Assert.Equal(WgpuContext.KindCount * 2 + 3 + 1 + 3, perRenderer, "non-sampler bindings in one renderer's layouts");
            Assert.Equal(1, perTexture, "non-sampler bindings in an atlas page or surface group");
            Assert.True(2 * needed <= WgpuContext.NonSamplerBindingCap, $"the cap {WgpuContext.NonSamplerBindingCap} leaves less than 2x room over {needed}");
            Assert.Equal(WgpuContext.NonSamplerBindingCap, context.MaxNonSamplerBindings, "max_non_sampler_bindings the device was granted");
        });
    });

    static unsafe void InvalidShader(WgpuContext context)
    {
        var src = "@vertex fn bad() -> @builtin(position) vec4f { return unknown; }"u8;
        fixed (byte* code = src)
        {
            var wgsl = new WGPUShaderSourceWGSL { Chain = new WGPUChainedStruct { SType = SType.ShaderSourceWGSL }, Code = WGPUStringView.From(code, src.Length) };
            var desc = new WGPUShaderModuleDescriptor { NextInChain = &wgsl.Chain, Label = WGPUStringView.Null };
            var module = Gpx.Renderer.Wgpu.Native.Wgpu.wgpuDeviceCreateShaderModule(context.Device, &desc);
            if (module != 0) Gpx.Renderer.Wgpu.Native.Wgpu.wgpuShaderModuleRelease(module);
        }
    }
}
