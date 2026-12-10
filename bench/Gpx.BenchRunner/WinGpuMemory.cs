using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;

namespace Gpx.BenchRunner;

/// <summary>
/// Windows GPU memory and GUI handles of one process: the "GPU Process Memory" performance counters (Dedicated Usage and Shared
/// Usage, summed over the process's adapter instances pid_&lt;pid&gt;_luid_*) through PDH, and GDI and USER object counts.
/// </summary>
[SupportedOSPlatform("windows")]
static class WinGpuMemory
{
    const uint PdhFmtLarge = 0x400, PdhMoreData = 0x800007D2;
    static nint s_query, s_dedicated, s_shared;
    static bool s_failed;

    public static void Add(JsonObject o, int pid, nint process)
    {
        o["gdi_objects"] = GetGuiResources(process, 0);
        o["user_objects"] = GetGuiResources(process, 1);
        if (s_failed) return;
        if (s_query == 0)
        {
            if (PdhOpenQueryW(null, 0, out s_query) != 0
                || PdhAddEnglishCounterW(s_query, @"\GPU Process Memory(*)\Dedicated Usage", 0, out s_dedicated) != 0
                || PdhAddEnglishCounterW(s_query, @"\GPU Process Memory(*)\Shared Usage", 0, out s_shared) != 0)
            { s_failed = true; o["gpu_memory_reason"] = "GPU Process Memory counters unavailable"; return; }
        }
        if (PdhCollectQueryData(s_query) != 0) return;
        string prefix = $"pid_{pid}_";
        if (Sum(s_dedicated, prefix) is { } dedicated) o["gpu_dedicated_bytes"] = dedicated;
        if (Sum(s_shared, prefix) is { } shared) o["gpu_shared_bytes"] = shared;
    }

    static long? Sum(nint counter, string prefix)
    {
        uint size = 0;
        if (PdhGetFormattedCounterArrayW(counter, PdhFmtLarge, ref size, out _, 0) != PdhMoreData || size == 0) return null;
        nint buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PdhFmtLarge, ref size, out uint count, buffer) != 0) return null;
            long total = 0;
            bool any = false;
            // PDH_FMT_COUNTERVALUE_ITEM_W on x64: LPWSTR name, DWORD status (+4 padding), LONGLONG value = 24 bytes.
            for (int i = 0; i < count; i++)
            {
                nint item = buffer + i * 24;
                string? name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                if (name is null || !name.StartsWith(prefix, StringComparison.Ordinal) || Marshal.ReadInt32(item, 8) != 0) continue;
                total += Marshal.ReadInt64(item, 16);
                any = true;
            }
            return any ? total : null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source, nint userData, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint items);
    [DllImport("user32.dll")] static extern uint GetGuiResources(nint process, uint flags);
}
