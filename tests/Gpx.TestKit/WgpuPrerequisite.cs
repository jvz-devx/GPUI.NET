using System.Runtime.InteropServices;

namespace Gpx.Testing;

public sealed class WgpuPrerequisite(Func<string> readVersion, string pinnedVersion)
{
    static bool Required => Environment.GetEnvironmentVariable("GPX_REQUIRE_WGPU") == "1";

    readonly Lazy<string?> _missing = new(() =>
    {
        try { Assert.Equal(pinnedVersion, readVersion(), "incompatible wgpu-native version"); }
        catch (DllNotFoundException error) when (LibraryIsMissing(error))
        { return $"wgpu-native library not found: run native/wgpu/fetch.sh {RuntimeInformation.RuntimeIdentifier} and rebuild"; }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { throw new InvalidOperationException("incompatible wgpu-native library: " + error.Message, error); }
        return null;
    });

    static bool LibraryIsMissing(DllNotFoundException error)
    {
        string file = OperatingSystem.IsWindows() ? "wgpu_native.dll" : OperatingSystem.IsMacOS() ? "libwgpu_native.dylib" : "libwgpu_native.so";
        string?[] paths = [AppContext.BaseDirectory, AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string,
            OperatingSystem.IsWindows() ? Environment.SystemDirectory : null,
            Environment.GetEnvironmentVariable(OperatingSystem.IsWindows() ? "PATH" : OperatingSystem.IsMacOS() ? "DYLD_LIBRARY_PATH" : "LD_LIBRARY_PATH"),
            OperatingSystem.IsMacOS() ? Environment.GetEnvironmentVariable("DYLD_FALLBACK_LIBRARY_PATH") : null];
        if (paths.OfType<string>().SelectMany(path => path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            .Any(dir => File.Exists(Path.Combine(dir, file)))) return false;

        if (!OperatingSystem.IsLinux()) return true;
        const string notFound = ": cannot open shared object file: No such file or directory";
        var probes = error.Message.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Skip(1).ToArray();
        return probes.Length > 0 && probes.All(probe => probe.EndsWith(notFound, StringComparison.Ordinal) &&
            Path.GetFileName(probe[..^notFound.Length]) is "wgpu_native" or "libwgpu_native" or "wgpu_native.so" or "libwgpu_native.so");
    }

    public static void Unavailable(string reason)
    {
        if (Required) throw new AssertionException("GPX_REQUIRE_WGPU=1: " + reason);
        throw new TestSkippedException(reason);
    }

    public void Check()
    {
        if (_missing.Value is { } reason) Unavailable(reason);
    }

    // Keep the original callback visible to the runner's async-void check.
    public void Test(TestRegistry tests, string name, Action body) => tests.Test(name, (Action)Check + body);

    public void Register(TestRegistry tests, bool requireSkips, string? skipReason, params Action<TestRegistry>[] suites)
    {
        var nested = new TestRegistry();
        foreach (var suite in suites) suite(nested);
        foreach (var (name, body, skip) in nested.Tests)
        {
            if ((skipReason ?? skip) is { } reason)
            {
                if (requireSkips) tests.Test(name, () => Unavailable(reason));
                else tests.Skip(name, reason);
            }
            else Test(tests, name, body);
        }
    }
}
