using static Gpx.TestShared.H;

namespace Gpx.Wgpu.Tests;

/// <summary>R14-WIN, on a real device: lazy pipelines with a prewarm that starts when the surface is configured, and the D3D12 descriptor heap cap.</summary>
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

        // R16-PREWARM: pipelines were created on first use, on the render thread, after the first present (FXC: 20-125 ms per
        // kind on the R16 Windows VM), so the first frame that showed a new kind (an image, a path, an underline) hitched.
        t.Test("prewarm starts when the surface is configured and creates every pipeline; no frame creates one afterwards", () =>
        {
            ResetWgpu();
            Assert.Equal(0, WgpuContext.References, "a fresh context (no other renderer holds one)");
            var s = new FakeSurface();
            int requests = 0;
            using var r = WgpuRenderer.CreateWithBackend(s, new IntSize(64, 48), 1);
            Assert.True(r.PartialRedraw, "partial redraw is on by default (GPX_WGPU_PARTIAL unset)");
            Assert.Equal(0L, r.PresentedFrames);
            r.Context.PrewarmRequested = _ => requests++;
            r.Context.WaitPrewarm();
            // Every kind, the path coverage pipeline, and partial redraw's replace-quad and blit pipelines.
            int expected = WgpuContext.KindCount + 3;
            Assert.Equal(expected, r.Context.PipelinesCreated, "pipelines created before the first frame");
            var set = r.Context.PipelinesFor(Enum.Parse<WGPUTextureFormat>(r.TargetFormat));
            for (int k = 0; k < WgpuContext.KindCount; k++) Assert.True(set.Handles[k] != 0, $"prewarm did not create {(PrimitiveKind)k}");
            var scene = NewScene(64, 48, Rgba.White);
            scene.Insert(Quad(new Bounds(8, 8, 20, 12), Red));
            r.Draw(scene);
            var next = NewScene(64, 48, Rgba.White);
            next.Insert(Quad(new Bounds(8, 8, 20, 12), Red));
            next.Insert(new Shadow { Bounds = new Bounds(30, 20, 20, 12), ContentMask = Everything, Color = new Rgba(0, 0, 0, 0.4f), BlurRadius = 4, CornerRadii = Corners.All(3) });
            next.Insert(new Underline { Bounds = new Bounds(8, 36, 40, 2), ContentMask = Everything, Color = Blue, Thickness = 1 });
            r.Draw(next);
            r.Draw(scene);
            Assert.True(r.PresentedFrames >= 3, $"presented {r.PresentedFrames}");
            Assert.True(r.PartialFrames + r.RetainedFullFrames > 0, "no frame went through the retained target (replace-quad, blit)");
            Assert.Equal(expected, r.Context.PipelinesCreated, "a frame created a pipeline on the render thread");
            Assert.Equal(0, requests, "prewarm was requested again for the same format");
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
