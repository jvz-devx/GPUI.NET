using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

/// <summary>R14-WIN: the Windows backend rule over DXGI adapter lists. Pure, so it runs on every host.</summary>
static class BackendChoiceTests
{
    static DxgiAdapter Intel(int? outputs) => new("Intel(R) UHD Graphics", 0x8086, 0x46D1, false, outputs);
    static DxgiAdapter Nvidia(int? outputs) => new("NVIDIA GeForce RTX 4070 Laptop GPU", 0x10DE, 0x2820, false, outputs);
    static DxgiAdapter BasicRender(int? outputs) => new("Microsoft Basic Render Driver", 0x1414, 0x008C, false, outputs);
    static DxgiAdapter Warp() => new("Microsoft Basic Render Driver", 0x1414, 0x008C, true, 0);

    static DxgiAdapter AnyAdapter(Gen g) => new(
        g.Pick("gpu", "Microsoft Basic Render Driver", "Microsoft Remote Display Adapter", "virtual display"),
        g.Pick(0x8086u, 0x10DEu, 0x1002u, 0x1414u, 0x1AB8u),
        g.Pick(0x008Cu, 0x46D1u, 0x2820u, 0x0000u),
        g.Chance(0.25),
        g.Chance(0.1) ? null : g.Pick<int?>(0, 0, 1, 2));

    public static void Register(TestRegistry t) => t.Group("backend-choice", t =>
    {
        t.Test("render-only GPU behind the basic display adapter (the R14 VM) tries Vulkan; hybrids, desktops and session 0 keep D3D12", () =>
        {
            // DXGI in the VM's interactive session: Basic Render 1414:008C with one output, Intel 8086:46D1 with none, then WARP.
            var vm = WgpuBackendChoice.Decide([BasicRender(1), Intel(0), Warp()]);
            Assert.True(vm.TryVulkan, vm.Reason);
            Assert.True(vm.Reason.Contains("8086:46D1"), vm.Reason);
            (string Name, DxgiAdapter[] Adapters)[] dx12 = [
                ("Optimus: the discrete GPU is render-only, the integrated GPU owns the screen", [Nvidia(0), Intel(1), Warp()]),
                ("desktop GPU owns the screen", [Nvidia(2), Warp()]),
                ("session 0: outputs unknown", [Intel(null), BasicRender(null), Warp()]),
                ("only WARP", [Warp()]),
                ("only Microsoft adapters", [BasicRender(1), Warp()]),
                ("no adapters", []),
                ("headless: no adapter owns an output", [Intel(0), BasicRender(0), Warp()]),
                ("an indirect display (not basic) owns the screen", [Intel(0), new("Microsoft Remote Display Adapter", 0x1414, 0x0000, false, 1), Warp()]),
            ];
            foreach (var (name, adapters) in dx12)
            {
                var choice = WgpuBackendChoice.Decide(adapters);
                Assert.False(choice.TryVulkan, $"{name}: {choice.Reason}");
                Assert.True(choice.Reason.Length > 0, name);
            }
        });

        t.Test("Vulkan only when every hardware adapter is render-only and only basic adapters own outputs; order never matters", () =>
            Prop.ForAll(g => (Adapters: g.List(0, 5, AnyAdapter), Seed: g.Int(0, 1000)), c =>
            {
                var choice = WgpuBackendChoice.Decide(c.Adapters);
                var hardware = c.Adapters.Where(a => a.Hardware).ToList();
                bool expected = c.Adapters.All(a => a.Outputs is not null) && hardware.Count > 0 && hardware.All(a => a.Outputs == 0)
                    && c.Adapters.Any(a => a.Outputs > 0)
                    && c.Adapters.Where(a => a.Outputs > 0).All(a => a.Software || (a.VendorId == 0x1414 && a.DeviceId == 0x008C));
                Assert.Equal(expected, choice.TryVulkan, choice.Reason);
                Assert.True(choice.Reason.Length > 0);
                var shuffled = c.Adapters.OrderBy(a => HashCode.Combine(a, c.Seed)).ToList();
                Assert.Equal(choice.TryVulkan, WgpuBackendChoice.Decide(shuffled).TryVulkan, "adapter order changed the choice");
                // A hardware GPU that owns an output (an Optimus iGPU, any desktop GPU) always keeps D3D12.
                foreach (var a in hardware)
                {
                    var withOutput = c.Adapters.Select(x => x == a ? x with { Outputs = 1 } : x).ToList();
                    Assert.False(WgpuBackendChoice.Decide(withOutput).TryVulkan, $"hardware {a} with an output");
                }
                // Vulkan is accepted only on one of the hardware adapters DXGI listed.
                foreach (var a in c.Adapters)
                    Assert.Equal(a.Hardware, WgpuBackendChoice.SameHardware([a], a.VendorId, a.DeviceId), a.ToString());
            }));

        t.Test("the rule only puts Vulkan in front of the default chain; after a Vulkan surface failure the default chain runs as is", () =>
            Prop.ForAll(g => (Adapters: g.List(0, 5, AnyAdapter), Demotion: g.Chance(0.5) ? null : g.Pick("surface is not compatible with the wgpu adapter", "x")), c =>
            {
                var choice = WgpuBackendChoice.Decide(c.Adapters);
                ulong[] defaultChain = WgpuBackendChoice.Plan(choice with { TryVulkan = false }, null);
                Assert.Equal(1, defaultChain.Length);
                Assert.Equal(Usage.InstanceBackendDX12, defaultChain[0], "today's chain is D3D12");
                var plan = WgpuBackendChoice.Plan(choice, c.Demotion);
                // Never shorter: the default chain is always the plan's tail.
                Assert.True(plan.AsSpan()[^defaultChain.Length..].SequenceEqual(defaultChain), "the plan does not end with the default chain");
                bool vulkanFirst = choice.TryVulkan && c.Demotion is null;
                Assert.Equal(defaultChain.Length + (vulkanFirst ? 1 : 0), plan.Length, "the rule adds at most one attempt");
                if (vulkanFirst) Assert.Equal(Usage.InstanceBackendVulkan, plan[0]);
                string reason = WgpuBackendChoice.PlanReason(choice, c.Demotion);
                Assert.True(reason.StartsWith(choice.Reason, StringComparison.Ordinal), reason);
                if (choice.TryVulkan && c.Demotion is not null)
                    Assert.True(reason.Contains(c.Demotion) && reason.EndsWith("D3D12", StringComparison.Ordinal), reason);
            }));

        t.Test("the R14 VM after a Vulkan surface failure: D3D12 is next, and backend_reason says why", () =>
        {
            var vm = WgpuBackendChoice.Decide([BasicRender(1), Intel(0), Warp()]);
            Assert.SequenceEqual(new[] { Usage.InstanceBackendVulkan, Usage.InstanceBackendDX12 }, WgpuBackendChoice.Plan(vm, null), "the rule's plan on the VM");
            const string why = "surface capabilities unavailable (wgpuSurfaceGetCapabilities failed or listed no formats)";
            Assert.SequenceEqual(new[] { Usage.InstanceBackendDX12 }, WgpuBackendChoice.Plan(vm, why), "the plan after the Vulkan surface failed");
            Assert.Equal($"{vm.Reason}; Vulkan failed at a surface earlier ({why}), D3D12", WgpuBackendChoice.PlanReason(vm, why));
        });
    });
}
