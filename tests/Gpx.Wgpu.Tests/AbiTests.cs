namespace Gpx.Wgpu.Tests;

/// <summary>Binding ABI checks: C# struct sizes/offsets equal clang's for the pinned headers; the loaded library is the pinned release.</summary>
static class AbiTests
{
    public static unsafe void Register(TestRegistry t) => t.Group("abi", t =>
    {
        // Only compare with a probe compiled on the target host, never with a copied probe from another OS.
        const string abiName = "struct sizes and field offsets match clang probe of pinned headers";
        var path = Path.Combine(AppContext.BaseDirectory, "abi_probe.txt");
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
            t.Skip(abiName, "probe is built with clang on macOS and Linux only; layout on this OS is unverified");
        else if (!File.Exists(path))
            t.Skip(abiName, "abi_probe.txt was not built: run native/wgpu/fetch.sh and build without -p:GpxWgpu=false");
        else t.Test(abiName, () =>
        {
            var probe = new Dictionary<string, long>();
            foreach (var line in File.ReadAllLines(path))
            {
                var parts = line.Split(' ');
                // "<Struct> size <n> align <n>" | "<Struct>.<field> <off>" | "enum <name> <value>"
                if (parts is [var type, "size", var size, "align", var alignment])
                {
                    probe.Add(type + " size", long.Parse(size));
                    probe.Add(type + " align", long.Parse(alignment));
                }
                else if (parts is ["enum", var name, var value]) probe.Add("enum " + name, long.Parse(value));
                else if (parts is [var field, var offset]) probe.Add(field, long.Parse(offset));
                else throw new FormatException($"Invalid ABI probe line: {line}");
            }
            var managed = AbiLayout.Managed();
            var mismatches = new List<string>();
            foreach (var (key, value) in probe)
            {
                if (!managed.TryGetValue(key, out var m)) { mismatches.Add($"{key}: not mirrored in C#"); continue; }
                if (m != value) mismatches.Add($"{key}: C {value} vs C# {m}");
            }
            foreach (var key in managed.Keys) if (!probe.ContainsKey(key)) mismatches.Add($"{key}: missing from probe");
            Assert.True(mismatches.Count == 0, $"{mismatches.Count} ABI mismatches: " + string.Join("; ", mismatches));
            Assert.True(probe.Count >= 505, $"probe too small ({probe.Count} entries)");
            Console.WriteLine($"    checked {probe.Count} sizes/alignments/offsets/enum values");
        });

        t.Test("device requests favor memory without replacing limits or extensions", () =>
        {
            WGPULimits limits = default;
            WGPUChainedStruct tail = default;
            foreach (bool chained in new[] { false, true })
            {
                var desc = new WGPUDeviceDescriptor { RequiredLimits = &limits, NextInChain = chained ? &tail : null };
                WGPUDeviceExtras extras;
                WgpuContext.SetMemoryHint(ref desc, &extras);
                Assert.True(desc.NextInChain == &extras.Chain);
                Assert.Equal(0x00030001u, extras.Chain.SType);
                Assert.Equal(2u, (uint)extras.MemoryHints);
                Assert.True(extras.Chain.Next == (chained ? &tail : null) && desc.RequiredLimits == &limits);
                Assert.True(extras.TracePath.Data == null && extras.TracePath.Length == WGPUStringView.Strlen);
                Assert.Equal(0ul, extras.SuballocatedDeviceMemoryBlockSizeStart);
                Assert.Equal(0ul, extras.SuballocatedDeviceMemoryBlockSizeEnd);
            }
        });

        t.Test("scene primitive sizes match the WGSL storage layouts", () =>
        {
            // gpx.wgsl declares these as structs of 4-byte scalars; strides must equal the C# contract structs.
            Assert.Equal(72, System.Runtime.CompilerServices.Unsafe.SizeOf<Shadow>());
            Assert.Equal(136, System.Runtime.CompilerServices.Unsafe.SizeOf<Quad>());
            Assert.Equal(64, System.Runtime.CompilerServices.Unsafe.SizeOf<Underline>());
            Assert.Equal(88, System.Runtime.CompilerServices.Unsafe.SizeOf<MonochromeSpriteData>());
            Assert.Equal(96, System.Runtime.CompilerServices.Unsafe.SizeOf<PolychromeSpriteData>());
            Assert.Equal(80, System.Runtime.CompilerServices.Unsafe.SizeOf<SurfaceSprite>());   // GSurface in gpx.wgsl: 20 scalars
            Assert.Equal(104, System.Runtime.CompilerServices.Unsafe.SizeOf<InsetShadow>());    // GInsetShadow in gpx.wgsl: 26 scalars
            Assert.Equal(112, System.Runtime.CompilerServices.Unsafe.SizeOf<PathCoveragePlan.GPath>());
            // Both renderers read these layouts. A WGSL change also needs new SM5 bytecode.
            using var source = typeof(WgpuContext).Assembly.GetManifestResourceStream("Gpx.Renderer.Wgpu.gpx.wgsl")!;
            using var binary = typeof(Gpx.Platform.Windows.WindowsApiException).Assembly.GetManifestResourceStream("Gpx.Platform.Windows.gpx.dxbc")!;
            Span<byte> expected = stackalloc byte[32];
            binary.ReadExactly(expected);
            Assert.True(expected.SequenceEqual(System.Security.Cryptography.SHA256.HashData(source)),
                "The D3D11 shaders are stale. Run scripts/windows/d3d11-shaders.sh and d3d11-compile.ps1.");
        });
    });

    public static void RegisterNative(TestRegistry t) => t.Group("abi", t =>
    {
        t.Test("loaded wgpu-native is the pinned release", WgpuChecks.Offscreen);

        t.MacOnly("adapter is hardware Metal on this Mac", "macOS only: asserts the hardware Metal adapter of an Apple GPU; other hosts report Vulkan, Dx12 or GL", () =>
        {
            var info = H.WR.Info;
            Console.WriteLine($"    {info}  (context startup {H.WR.Context.StartupMs:F1} ms)");
            Assert.Equal("wgpu", info.Renderer);
            Assert.Equal("Metal", info.Backend);
            Assert.False(info.IsSoftware, "software adapter");
            Assert.True(info.DeviceType is "IntegratedGpu" or "DiscreteGpu", $"device type {info.DeviceType}");
            Assert.True(info.Adapter.Contains("Apple", StringComparison.OrdinalIgnoreCase), $"adapter '{info.Adapter}'");
            Assert.True(info.Driver.StartsWith("wgpu-native " + WgpuContext.PinnedVersion), info.Driver);
            var f = new WgpuRendererFactory();
            Assert.Equal("wgpu", f.Name);
            Assert.True(f.Supports(SurfaceKind.MetalLayer));
            Assert.False(f.Supports(SurfaceKind.Win32Hwnd));
        });
    });
}
