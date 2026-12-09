using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

/// <summary>Binding ABI checks: C# struct sizes/offsets equal clang's for the pinned headers; the loaded library is the pinned release.</summary>
static class AbiTests
{
    public static void Register(TestRegistry t) => t.Group("abi", t =>
    {
        // The probe is compiled by clang on a macOS build host only (GpxWgpuAbiProbe); a Windows/Linux build has no probe of its own,
        // and a Mac probe says nothing about another target's layout. Off macOS the check stays unverified instead of failing as "missing".
        // On macOS the build skips the probe (with a build message) when the wgpu-native headers are not fetched or GpxWgpu=false.
        const string abiName = "struct sizes and field offsets match clang probe of pinned headers";
        var path = Path.Combine(AppContext.BaseDirectory, "abi_probe.txt");
        if (!OperatingSystem.IsMacOS())
            t.Skip(abiName, "probe is built with clang on macOS hosts only; layout on this OS is unverified");
        else if (!File.Exists(path))
            t.Skip(abiName, $"abi_probe.txt was not built: fetch the headers with native/wgpu/fetch.sh osx-{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()} and build without -p:GpxWgpu=false");
        else t.Test(abiName, () =>
        {
            var probe = new Dictionary<string, long>();
            foreach (var line in File.ReadAllLines(path))
            {
                var parts = line.Split(' ');
                // "<Struct> size <n> align <n>" | "<Struct>.<field> <off>" | "enum <name> <value>"
                if (parts.Length == 5 && parts[1] == "size") probe[parts[0] + " size"] = long.Parse(parts[2]);
                else if (parts.Length == 3 && parts[0] == "enum") probe["enum " + parts[1]] = long.Parse(parts[2]);
                else if (parts.Length == 2) probe[parts[0]] = long.Parse(parts[1]);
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
            Assert.True(probe.Count > 300, $"probe too small ({probe.Count} entries)");
            Console.WriteLine($"    checked {probe.Count} sizes/offsets/enum values");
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
